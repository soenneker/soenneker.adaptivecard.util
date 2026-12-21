using System.Collections.Generic;
using AwesomeAssertions;
using Soenneker.AdaptiveCard.Util.Abstract;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.AdaptiveCard.Util.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class AdaptiveCardUtilTests : HostedUnitTest
{
    private readonly IAdaptiveCardUtil _util;

    public AdaptiveCardUtilTests(Host host) : base(host)
    {
        _util = Resolve<IAdaptiveCardUtil>(true);
    }

    [Test]
    public void Null_rows_with_constant_getters_still_throw()
    {
        System.Action build = () => _util.BuildTable("Items", new List<ConstantRow> { null! });
        build.Should().ThrowExactly<System.NullReferenceException>();
    }

    [Test]
    public void Table_formats_value_properties_and_nulls()
    {
        var card = _util.BuildTable("Items", new List<ConstantRow> { new() });
        var row = (AdaptiveCards.AdaptiveColumnSet)card.Body[2];
        ((AdaptiveCards.AdaptiveTextBlock)row.Columns[0].Items[0]).Text.Should().Be("42");
        ((AdaptiveCards.AdaptiveTextBlock)row.Columns[1].Items[0]).Text.Should().BeEmpty();
        ((AdaptiveCards.AdaptiveTextBlock)row.Columns[2].Items[0]).Text.Should().BeEmpty();
        ((AdaptiveCards.AdaptiveTextBlock)row.Columns[3].Items[0]).Text.Should().Be("True");
    }

    [Test]
    public void Indexed_properties_are_excluded_from_tables()
    {
        var card = _util.BuildTable("Items", new List<List<int>> { new() { 1, 2 } });
        var header = (AdaptiveCards.AdaptiveColumnSet)card.Body[1];
        header.Columns.Count.Should().Be(2);
    }

    [Test]
    public void Empty_tables_keep_the_title()
    {
        var card = _util.BuildTable("Items", new List<string>());
        ((AdaptiveCards.AdaptiveTextBlock)card.Body[0]).Text.Should().Be("Items");
    }

    [Test]
    public void Truncation_preserves_surrogate_pairs_and_omits_empty_facts()
    {
        string prefix = new string('x', 4999);
        var card = _util.Build("Title", facts: new Dictionary<string, string?> { ["missing"] = null },
            additionalBody: prefix + "\U0001F600" + new string('y', 28000));
        ((AdaptiveCards.AdaptiveTextBlock)card.Body[1]).Text.Should().Be(prefix);
    }

    [Test]
    public void AdaptiveCard_should_serialize_and_deserialize_with_newtonsoft()
    {
        AdaptiveCards.AdaptiveCard adaptiveCard = _util.Build(Faker.Commerce.ProductName());

        string serialized = adaptiveCard.ToJson();

        AdaptiveCards.AdaptiveCard result = AdaptiveCards.AdaptiveCard.FromJson(serialized).Card;

        result.Should().NotBeNull();
    }
}
