using System.Diagnostics.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using AdaptiveCards;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Soenneker.AdaptiveCard.Util.Abstract;
using Soenneker.AdaptiveCard.Util.Utils;
using Soenneker.Extensions.DateTimeOffsets;
using Soenneker.Extensions.String;
using Soenneker.Utils.Environment;
using Soenneker.Utils.TimeZones;

namespace Soenneker.AdaptiveCard.Util;

/// <inheritdoc cref="IAdaptiveCardUtil"/>
public sealed class AdaptiveCardUtil : IAdaptiveCardUtil
{
    private readonly ILogger<AdaptiveCardUtil> _logger;

    // Cache these; reading config repeatedly is extra work and can allocate depending on providers.
    private readonly string? _environment;
    private readonly string? _projectName;
    private readonly int _footerSize;

    private const int _maxErrorBytes = 27 * 1024;
    private const int _truncateChars = 5000;

    // Static UTF8 instance (Encoding.UTF8 property is already cached, but keep local reference).
    private static readonly Encoding _utf8 = Encoding.UTF8;

    // Avoid per-card anonymous object allocation; keep same JSON shape ("width": "Full").
    private static readonly MsTeamsCardProps _msTeamsProps = new();

    public AdaptiveCardUtil(ILogger<AdaptiveCardUtil> logger, IConfiguration config)
    {
        _logger = logger;
        _environment = config.GetValue<string>("Environment");
        _projectName = config.GetValue<string>("ProjectName");
        _footerSize = 2 + (string.IsNullOrEmpty(_environment) ? 0 : 1) + (string.IsNullOrEmpty(_projectName) ? 0 : 1);
    }

    public AdaptiveCards.AdaptiveCard Build(string title, string? summary = null, Dictionary<string, string?>? facts = null, Exception? exception = null,
        string? additionalBody = null)
    {
        AdaptiveCards.AdaptiveCard card = CreateCard();

        card.Body.EnsureCapacity(1 + _footerSize + (summary.IsNullOrEmpty() ? 0 : 1) + (facts is { Count: > 0 } ? 1 : 0)
            + (exception is null ? 0 : 1) + (additionalBody.IsNullOrEmpty() ? 0 : 1));
        AddHeader(card, title, summary);
        AddFacts(card, facts);

        // exception.ToString() can be big; we only materialize if exception exists.
        if (exception is not null)
            AddTextBlock(card, exception.ToString());

        AddTextBlock(card, additionalBody);
        AddFooter(card);

        return card;
    }

    public AdaptiveCards.AdaptiveCard BuildTable<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(string title, List<T> items, string? summary = null)
    {
        AdaptiveCards.AdaptiveCard card = CreateCard();

        if (items.Count == 0)
            AddHeader(card, title, summary);
        else
        {
            TableMeta<T> meta = TableCache<T>.Meta;
            card.Body.EnsureCapacity(items.Count + _footerSize + (summary.IsNullOrEmpty() ? 2 : 3));
            AddTableHeader(card, title, summary, meta.Names);

            Func<T, object?>[] getters = meta.Getters;
            for (int i = 0; i < items.Count; i++)
            {
                T item = items[i];
                // A nonvirtual open delegate can otherwise run a constant getter on a null row.
                if (!typeof(T).IsValueType && item is null && getters.Length != 0)
                    throw new NullReferenceException();

                var row = new AdaptiveColumnSet();

                row.Columns.Capacity = getters.Length;

                for (int p = 0; p < getters.Length; p++)
                {
                    object? raw = getters[p](item);
                    string value = raw as string ?? raw?.ToString() ?? string.Empty;

                    row.Columns.Add(CreateColumn(value, false));
                }

                card.Body.Add(row);
            }
        }

        AddFooter(card);
        return card;
    }

    private static AdaptiveCards.AdaptiveCard CreateCard() => new(new AdaptiveSchemaVersion(1, 2))
    {
        AdditionalProperties =
        {
            ["msteams"] = _msTeamsProps
        }
    };

    private static void AddHeader(AdaptiveCards.AdaptiveCard card, string title, string? summary)
    {
        card.Body.Add(new AdaptiveTextBlock
        {
            Text = title,
            Size = AdaptiveTextSize.Medium,
            Weight = AdaptiveTextWeight.Bolder,
            Wrap = true
        });

        if (!summary.IsNullOrEmpty())
        {
            card.Body.Add(new AdaptiveTextBlock
            {
                Text = summary!,
                Size = AdaptiveTextSize.Small,
                Wrap = true
            });
        }
    }

    private static void AddFacts(AdaptiveCards.AdaptiveCard card, Dictionary<string, string?>? facts)
    {
        if (facts is null || facts.Count == 0)
            return;

        AdaptiveFactSet? factSet = null;

        foreach (KeyValuePair<string, string?> kvp in facts)
        {
            string? value = kvp.Value;

            if (value.IsNullOrEmpty())
                continue;

            if (factSet is null)
            {
                factSet = new AdaptiveFactSet();
                factSet.Facts.EnsureCapacity(facts.Count);
            }
            factSet.Facts.Add(new AdaptiveFact(kvp.Key, value));
        }

        if (factSet is not null)
            card.Body.Add(factSet);
    }

    private void AddTextBlock(AdaptiveCards.AdaptiveCard card, string? content)
    {
        if (content.IsNullOrEmpty())
            return;

        // Fast paths to avoid GetByteCount() in the common case.
        // A surrogate pair encodes to four bytes across two UTF-16 code units.
        int len = content.Length;
        if (len > (_maxErrorBytes / 3))
        {
            // If length alone already exceeds max bytes, it must be too big (UTF8 bytes >= chars).
            bool tooBig = len > _maxErrorBytes;

            // Otherwise compute exact bytes only when we have to.
            if (!tooBig)
            {
                int textBytes = _utf8.GetByteCount(content);
                tooBig = textBytes > _maxErrorBytes;

                if (tooBig)
                    _logger.LogError("Truncating large text block for MS Teams. Size: {Size} bytes", textBytes);
            }
            else
            {
                // We know it's too big without counting bytes; still log something useful.
                _logger.LogError("Truncating large text block for MS Teams. Content length: {Length} chars", len);
            }

            if (tooBig)
            {
                int length = _truncateChars;
                if (char.IsHighSurrogate(content[length - 1]) && char.IsLowSurrogate(content[length]))
                    length--;

                content = content[..length];
            }
        }

        card.Body.Add(new AdaptiveTextBlock
        {
            Text = content,
            Size = AdaptiveTextSize.Small,
            Wrap = true
        });
    }

    private static void AddTableHeader(AdaptiveCards.AdaptiveCard card, string title, string? summary, string[] names)
    {
        AddHeader(card, title, summary);

        var headerRow = new AdaptiveColumnSet { Spacing = AdaptiveSpacing.ExtraLarge };

        headerRow.Columns.Capacity = names.Length;
        for (int i = 0; i < names.Length; i++)
        {

            headerRow.Columns.Add(CreateColumn(names[i], true));
        }

        card.Body.Add(headerRow);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AdaptiveColumn CreateColumn(string text, bool header)
    {
        var column = new AdaptiveColumn();
        column.Items.Capacity = 1;
        var block = new AdaptiveTextBlock(text) { Wrap = true };
        if (header)
            block.Weight = AdaptiveTextWeight.Bolder;
        column.Items.Add(block);
        return column;
    }

    private void AddFooter(AdaptiveCards.AdaptiveCard card)
    {
        AddFooterText(card, _environment);
        AddFooterText(card, _projectName);

        try
        {
            string machineName = EnvironmentUtil.GetMachineName();
            AddFooterText(card, machineName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving machine name");
        }

        string timestamp = DateTimeOffset.UtcNow.ToTzDateTimeFormat(Tz.Eastern);
        AddFooterText(card, timestamp);
    }

    private static void AddFooterText(AdaptiveCards.AdaptiveCard card, string? text)
    {
        if (text.IsNullOrEmpty())
            return;

        card.Body.Add(new AdaptiveTextBlock
        {
            Text = text,
            Size = AdaptiveTextSize.Small,
            IsSubtle = true,
            Spacing = AdaptiveSpacing.Small
        });
    }
}
