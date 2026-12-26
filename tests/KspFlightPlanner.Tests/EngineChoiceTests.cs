using KspFlightPlanner.Traffic;

namespace KspFlightPlanner.Tests;

/// <summary>Which engine a ship's Δv is counted with (mod/KspFlightPlanner.AddOns/Traffic/EngineChoice.cs, built into the tests: it needs no KSP).</summary>
public class EngineChoiceTests
{
    private sealed record Kind(string Name, bool Lit, double Thrust);

    [Theory]
    [InlineData("LH2", true, true)]
    [InlineData("LOxAugmented", true, false)]
    [InlineData("LH2", false, false)]
    [InlineData("LOxAugmented", false, true)]
    [InlineData("Other", true, true)]
    [InlineData("Other", false, true)]
    public void Only_the_mode_it_is_in_counts(string engine, bool runningPrimary, bool counts) =>
        Assert.Equal(counts, EngineChoice.InMode(engine, "LH2", "LOxAugmented", runningPrimary));

    /// <summary>Kerb Shuttle mk3 with a lander docked (2026-12-25): three NV-50s lit, the lander's stronger Poodle off.</summary>
    [Fact]
    public void A_docked_landers_engine_that_is_off_is_not_flown_on()
    {
        var kinds = new[] { new Kind("Poodle", false, 250), new Kind("NV-50", true, 240) };
        Assert.Equal("NV-50", EngineChoice.Best(kinds, k => k.Lit, k => k.Thrust)?.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Otherwise_the_most_thrust(bool lit)
    {
        var kinds = new[] { new Kind("NV-50", lit, 240), new Kind("Poodle", lit, 250) };
        Assert.Equal("Poodle", EngineChoice.Best(kinds, k => k.Lit, k => k.Thrust)?.Name);
        Assert.Null(EngineChoice.Best(Array.Empty<Kind>(), k => k.Lit, k => k.Thrust));
    }
}
