using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Tests;

/// <summary>Whether an automation can work (docs/DISPATCHER.md "The check"), with trips of a set price.</summary>
public class AutomationCheckTests
{
    private static readonly Dictionary<string, string> Actions = BuiltInJobs.All.ToDictionary(j => j.Id, j => j.Action);
    private static readonly OrbitalElements Orbit = new(100_000, 0, 0, 0, 0, 0, 0);

    private static CheckWorld World(double up = 480, double down = 293, double sweep = 200, int debris = 3, double dv = 900) => new(
        new Dictionary<string, CheckShip>
        {
            ["1"] = new("1", "STOT-01", "Minmus", "base", 300, 1500, 70, 640, 20, 4, false) { Ground = (1, 2, 3) },
            ["2"] = new("2", "Street Sweeper", "Kerbin", "", dv, 3000, 70, 100, 10, 1, true) { Orbit = Orbit },
        },
        new Dictionary<string, CheckPlace>
        {
            ["base"] = new("base", "Min Base", "Minmus", null, [new CheckPad(1, "Min Base Pad 1", 1, 2, 3)]),
            ["min"] = new("min", "Min Station", "Minmus", Orbit, []),
            ["kerb"] = new("kerb", "Kerb Station", "Kerbin", Orbit, []),
        }, 0, r => new TripPlan("", 0) { NeedDv = r.Kind switch { TripKind.LiftOff => up, TripKind.Land => down, TripKind.Sweep => sweep, _ => 100 } })
        { DebrisRound = _ => debris };

    private static AutomationStep Step(string job, string ship, string place, StepIf? when = null, params (string Key, string Value)[] settings) =>
        new(job, ship, ship == "1" ? "STOT-01" : "Street Sweeper", place, place, settings.ToDictionary(s => s.Key, s => s.Value), (when ?? new StepIf("")).ToConditions());

    private static Automation FuelRun(string keep = "400", string pad = "1") => new(0, "Min fuel run", true, false,
    [
        Step(BuiltInJobs.Refuel, "1", "base", null, ("to", "ship"), ("needMono", "70")), Step(BuiltInJobs.Rendezvous, "1", "min"),
        Step(BuiltInJobs.Refuel, "1", "min", null, ("to", "place"), ("keepDv", keep), ("keepMono", "70")), Step(BuiltInJobs.Land, "1", "base", null, ("pad", pad)),
    ]);

    private static CheckResult Check(Automation a, CheckWorld? world = null) => AutomationCheck.Run(a, Actions, world ?? World());

    private static Automation Sweeps(params AutomationStep[] steps) => new(0, "Kerbin SOI Cleanup", true, false, steps);

    [Fact]
    public void The_fuel_run_works_and_says_what_it_has_to_spare()
    {
        var r = Check(FuelRun());
        Assert.False(r.CantRun);
        Assert.All(r.Lines, l => Assert.Equal(CheckLevel.Fine, l.Level));
        Assert.Equal((107.0, 3), r.LeastDv);
        Assert.StartsWith("This works.", r.Summary);
    }

    [Fact]
    public void Keeping_too_little_for_the_way_back_cant_work()
    {
        var r = Check(FuelRun("250"));
        Assert.True(r.CantRun);
        Assert.Equal((3, CheckLevel.Problem), (r.Lines.Last().Step, r.Lines.Last().Level));
        Assert.True(Check(FuelRun("400", "2")).CantRun); // no pad 2
    }

    [Fact]
    public void A_step_somewhere_the_ship_isnt_is_a_problem()
    {
        var a = FuelRun();
        var r = Check(a with { Steps = [a.Steps[0], a.Steps[2], a.Steps[3]] }); // no Rendezvous
        Assert.Contains("isn't at Min Station by then", r.Lines.Single(l => l.Level == CheckLevel.Problem).Text);
        // Left at the station with nothing to bring it home, the first step of the next round can't be done.
        r = Check(a with { Steps = [a.Steps[0], a.Steps[1], a.Steps[2]] });
        Assert.Equal(0, r.Lines.Single(l => l.Level == CheckLevel.Problem).Step);
        Assert.False(Check(a with { Steps = [a.Steps[0], a.Steps[1], a.Steps[2]], Repeats = false }).CantRun);
    }

    [Fact]
    public void Cleaning_up_alone_runs_with_a_warning_about_fuel()
    {
        var r = Check(Sweeps(Step(BuiltInJobs.CleanUp, "2", "")), World(dv: 300));
        Assert.False(r.CantRun);
        Assert.Equal(CheckLevel.Warning, r.Lines.Single().Level);
        Assert.Contains("waits here", Check(Sweeps(Step(BuiltInJobs.CleanUp, "2", "")), World(debris: 0)).Lines.Single().Text);
        Assert.Contains("klaw", AutomationCheck.Settings(Sweeps(Step(BuiltInJobs.CleanUp, "1", "")), Actions, World()).Single().Text);
    }

    [Fact]
    public void An_if_is_followed_both_ways_with_only_just_the_fuel_it_asks_for()
    {
        Automation With(double dv) => Sweeps(Step(BuiltInJobs.CleanUp, "2", "", new StepIf(StepIf.If, StepIf.DvOver, dv)),
            Step(BuiltInJobs.Rendezvous, "2", "kerb", new StepIf(StepIf.Else)), Step(BuiltInJobs.Refuel, "2", "kerb", new StepIf(StepIf.Else), ("to", "ship")));
        var r = Check(With(500));
        Assert.Equal([CheckLevel.Fine, CheckLevel.Fine, CheckLevel.Fine], r.Lines.Select(l => l.Level));
        r = Check(With(150)); // over 150 isn't enough for a sweep that takes 200
        Assert.False(r.CantRun);
        Assert.Contains("Change that number", r.Lines[0].Text);
    }

    [Fact]
    public void Sent_for_monopropellant_it_has_to_take_more_than_it_was_sent_for()
    {
        CheckResult With(double under, string least) => Check(Sweeps(
            Step(BuiltInJobs.Rendezvous, "2", "kerb", new StepIf(StepIf.If, StepIf.MonoUnder, under)), Step(BuiltInJobs.Refuel, "2", "kerb", new StepIf(StepIf.Same), ("to", "ship"), ("needMono", least)),
            Step(BuiltInJobs.Rendezvous, "2", "kerb", new StepIf(StepIf.If, StepIf.DvUnder, 600)), Step(BuiltInJobs.Refuel, "2", "kerb", new StepIf(StepIf.Same), ("to", "ship"), ("needMono", least)),
            Step(BuiltInJobs.CleanUp, "2", "")));
        Assert.All(With(50, "90").Lines, l => Assert.Equal(CheckLevel.Fine, l.Level));
        var low = With(50, "50");
        Assert.False(low.CantRun);
        Assert.Equal([1, 3], low.Lines.Where(l => l.Level == CheckLevel.Warning).Select(l => l.Step));
        Assert.Contains("more than 50", low.Lines[1].Text);
        Assert.Contains("holds every time", With(100, "100").Lines[0].Text); // it holds 100
        Assert.Equal("If the ship has mono under 100 units", new StepIf(StepIf.If, StepIf.MonoUnder, 100).Text);
    }

    [Fact]
    public void Ifs_that_hang_on_nothing_are_problems()
    {
        Assert.True(Check(Sweeps(Step(BuiltInJobs.CleanUp, "2", "", new StepIf(StepIf.Else)))).CantRun);
        Assert.True(Check(Sweeps(Step(BuiltInJobs.CleanUp, "2", "", new StepIf(StepIf.If, StepIf.PadFree)))).CantRun);
        Assert.True(Check(Sweeps()).CantRun);
        Assert.Equal("If the ship has under 500 m/s", new StepIf(StepIf.If, StepIf.DvUnder, 500).Text);
        var s = Step(BuiltInJobs.CleanUp, "2", "", new StepIf(StepIf.If, StepIf.DvUnder, 500));
        Assert.Equal(new StepIf(StepIf.If, StepIf.DvUnder, 500), StepIf.Of(s));
    }
}
