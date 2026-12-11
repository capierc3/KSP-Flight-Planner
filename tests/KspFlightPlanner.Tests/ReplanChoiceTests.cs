using KspFlightPlanner.Core;

namespace KspFlightPlanner.Tests;

public sealed class ReplanChoiceTests
{
    // (Δv, arrival UT) candidates a course correction could pick from.
    private static readonly (double Dv, double Arrive)[] Candidates =
    [
        (900, 1_000_000), // on time, dear
        (400, 1_002_000), // 33 min late, cheap
        (150, 1_200_000), // two days late, cheapest
        (1_300, 900_000), // a day early, dearest
    ];

    private static (double Dv, double Arrive) Pick(CorrectionGoal? goal) => CorrectionGoal.Pick(Candidates, c => c.Dv, c => c.Arrive, goal);

    [Fact]
    public void Cheapest_is_the_default()
    {
        Assert.Equal(150, Pick(null).Dv);
        Assert.Equal(150, Pick(CorrectionGoal.Cheapest()).Dv);
    }

    [Fact]
    public void Keep_takes_the_cheapest_within_an_hour_of_the_nearest_to_the_plan()
    {
        Assert.Equal(400, Pick(CorrectionGoal.Keep(1_000_000)).Dv);
        Assert.Equal(150, Pick(CorrectionGoal.Keep(1_199_000)).Dv);
    }

    [Fact]
    public void Soonest_is_the_earliest_within_the_budget()
    {
        Assert.Equal(900_000, Pick(CorrectionGoal.Soonest(2_000)).Arrive);
        Assert.Equal(1_000_000, Pick(CorrectionGoal.Soonest(1_000)).Arrive);
        Assert.Equal(1_200_000, Pick(CorrectionGoal.Soonest(100)).Arrive); // nothing fits: the cheapest
        Assert.Equal(1_200_000, Pick(CorrectionGoal.Soonest(null)).Arrive); // 1.5 × the cheapest = 225 m/s
    }

    private static Flight Plan(double now, params (double Ut, double Dv)[] burns) => new()
    {
        Burns = burns.Select(b => new FlightBurn("b", b.Ut, new NodeBurn(b.Dv, 0, 0))).ToList(),
        PlannedArrivalUt = burns.Max(b => b.Ut),
    };

    [Fact]
    public void Small_changes_are_close_and_big_ones_are_not()
    {
        const double now = 1_000_000;
        var limits = new ReplanLimits(ReplanLimits.DefaultDv, ReplanLimits.DefaultHours * 3600);
        var was = ReplanLimits.Measure(Plan(now, (now - 5_000, 999), (now + 10_000, 300), (now + 2_000_000, 1_500)), now)!.Value;
        Assert.Equal(1_800, was.DeltaV); // the burn already flown doesn't count

        var near = ReplanLimits.Measure(Plan(now, (now + 11_000, 320), (now + 2_010_000, 1_540)), now)!.Value;
        Assert.True(limits.Close(was, near, now)); // +60 m/s, next burn +17 min, arrival +2.8 h of 23 days (1 % = 5.6 h)

        var dearer = ReplanLimits.Measure(Plan(now, (now + 10_000, 300), (now + 2_000_000, 1_650)), now)!.Value;
        Assert.False(limits.Close(was, dearer, now));

        var later = ReplanLimits.Measure(Plan(now, (now + 20_000, 300), (now + 2_000_000, 1_500)), now)!.Value;
        Assert.False(limits.Close(was, later, now)); // the next burn moved 2.8 h
    }
}
