using KspFlightPlanner.Traffic;

namespace KspFlightPlanner.Tests;

/// <summary>Coming in to a station (mod/KspFlightPlanner.AddOns/Traffic/ApproachRules.cs, built into the tests: it needs no KSP).</summary>
public class ApproachRulesTests
{
    [Theory]
    [InlineData(false, false, 150, true)]   // cleared
    [InlineData(true, true, 2200, true)]    // called, not answered yet, far out
    [InlineData(true, true, 390, false)]    // still no answer near the zone: its edge
    [InlineData(true, false, 2200, false)]  // told to wait
    public void It_heads_straight_in_unless_it_has_to_wait(bool mustWait, bool awaiting, double distance, bool straightIn) =>
        Assert.Equal(straightIn, ApproachRules.HeadsStraightIn(mustWait, awaiting, distance, 200));

    [Theory]
    [InlineData(3.2, false, 90, true)]   // big: the engine, turning first
    [InlineData(0.8, false, 0, false)]   // small: RCS
    [InlineData(0.8, true, 5, true)]     // the end of an engine burn: finished on it
    [InlineData(0.8, true, 40, false)]   // the engine no longer points along it
    [InlineData(0.1, true, 0, false)]    // down to the last of it
    public void An_engine_burn_is_finished_on_the_engine(double deltaV, bool was, double off, bool engine) =>
        Assert.Equal(engine, ApproachRules.OnEngine(deltaV, was, off));

    /// <summary>200 m below Kerb Station at 102 km: 0.64 m/s, over the 0.3 m/s that counts as still (Kerb Shuttle mk3, 2026-12-27).</summary>
    [Fact]
    public void The_waiting_point_moves_with_the_station()
    {
        var speed = Math.Sqrt(3.5316e12 / 701_900);
        Assert.Equal(0.64, speed * ApproachRules.LaneShare(200, 701_900), 2);
        Assert.Equal(0, ApproachRules.LaneShare(200, 0));
    }

    [Theory]
    [InlineData("Minmus Min Base Pad 1", "Minmus Min Base Pad 1")]
    [InlineData("Min Base", "Minmus Min Base")]
    [InlineData("", "Minmus")]
    public void A_landing_names_the_body_once(string spot, string said) => Assert.Equal(said, ApproachRules.Place("Minmus", spot));
}
