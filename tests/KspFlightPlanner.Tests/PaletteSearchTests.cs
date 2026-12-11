using KspFlightPlanner.Core;

namespace KspFlightPlanner.Tests;

public sealed class PaletteSearchTests
{
    private static readonly (string Title, string Kind)[] Items =
    [
        ("Transfer Planner", "Tool"), ("Transfer windows", "Tool"), ("JE II  Relays", "Mission"), ("Relay B", "Vessel"),
        ("Mun", "Location"), ("Rendezvous", "Tool"), ("Mun base", "Mission"), ("Flight report", "Tool"),
    ];

    private static IEnumerable<string> Find(string q) => PaletteSearch.Rank(q, Items, i => i.Title, i => i.Kind).Select(i => i.Title);

    [Fact]
    public void A_title_starting_with_the_word_comes_first() => Assert.Equal(["Mun", "Mun base"], Find("mun"));

    [Fact]
    public void Every_word_must_match_and_a_kind_counts() => Assert.Equal(["Mun base"], Find("mun mission"));

    [Fact]
    public void A_word_inside_beats_letters_in_order()
    {
        Assert.Equal(["Relay B", "JE II  Relays"], Find("relay"));
        Assert.Equal("Transfer Planner", Find("trp").First());
    }

    [Fact]
    public void An_empty_query_lists_everything_in_order() => Assert.Equal(Items.Select(i => i.Title), Find("  "));
}
