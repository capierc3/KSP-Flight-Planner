using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Dispatcher;
using GamePick = KspFlightPlanner.Refueler.FuelPick;

namespace KspFlightPlanner.Tests;

/// <summary>Cargo tanks, and Refuel steps that move some fuels or some tanks only (docs/DISPATCHER.md "What a Refuel moves").</summary>
public class FuelPickTests
{
    private static AutomationStep Refuel(bool toPlace, FuelPick pick, params (string Key, string Value)[] more)
    {
        var settings = new Dictionary<string, string> { [StepSettings.To] = toPlace ? StepSettings.ToPlace : StepSettings.ToShip };
        pick.Put(settings);
        foreach (var (k, v) in more) settings[k] = v;
        return new AutomationStep(BuiltInJobs.Refuel, "5", "OST-02", "8", "Kerb Station", settings, []);
    }

    private static AutoStep InGame(AutomationStep step)
    {
        var sheet = AutomationSheet.Of([new Automation(1, "Cleanup", true, false, [step])], ["11", "12"]);
        var book = AutoBook.Parse(sheet.Stamp, sheet.Lines)!;
        Assert.Equal([11u, 12u], book.CargoTanks.Order());
        return book.Automations.Single().Steps.Single();
    }

    private static Seen Docked() => new() { Now = 200, CraftFound = true, PlaceFound = true, AtPlace = true, Mono = 80, MonoMax = 360, DeltaV = 3000, PickedT = 5 };

    private static StepState Decide(AutoStep step, Seen s) => RunLogic.Decide(step, RunLogic.ActionOf("refuel", step), false, new RunState { AutoId = 1, Running = true, StepUt = 100 }, s).State;

    [Fact]
    public void The_game_reads_what_the_planner_wrote()
    {
        var pick = GamePick.Of(InGame(Refuel(false, new FuelPick(true, false, true, FuelPick.Engine))));
        Assert.True(pick.Takes("LiquidFuel", false) && pick.Takes("MonoPropellant", false));
        Assert.False(pick.Takes("LiquidFuel", true) || pick.Takes("Oxidizer", false) || pick.Takes("ElectricCharge", false));
        var plain = Refuel(false, new FuelPick());
        Assert.Equal([StepSettings.To], plain.Settings.Keys); // steps from before are the same as ever
        Assert.True(GamePick.Of(InGame(plain)).IsAll);
        Assert.Equal(new FuelPick(false, true, false, FuelPick.Cargo), FuelPick.Of(Refuel(true, new FuelPick(false, true, false, FuelPick.Cargo))));
    }

    [Fact]
    public void A_fill_is_done_when_what_it_moves_is()
    {
        var step = InGame(Refuel(false, new FuelPick(true, false, true, FuelPick.Engine), (StepSettings.NeedMono, "360")));
        var s = Docked();
        Assert.Equal(StepState.Working, Decide(step, s)); // mono still short
        s.Mono = 360;
        Assert.Equal(StepState.Done, Decide(step, s));
        s.LiquidShare = 0.5;
        Assert.Equal(StepState.Working, Decide(step, s));
        var liquid = InGame(Refuel(false, new FuelPick(true, false, false, FuelPick.Engine)));
        (s.LiquidShare, s.Mono) = (1, 0);
        Assert.Equal(StepState.Done, Decide(liquid, s)); // mono isn't its business
    }

    [Fact]
    public void Cargo_is_handed_over_whole_and_a_full_station_can_be_passed_by()
    {
        var waits = InGame(Refuel(true, new FuelPick(Tanks: FuelPick.Cargo)));
        var goes = InGame(Refuel(true, new FuelPick(Tanks: FuelPick.Cargo), (StepSettings.IfFull, StepSettings.GoOn)));
        var s = Docked();
        (s.DeltaV, s.Mono) = (0, 0); // little left aboard says nothing about the cargo
        Assert.Equal(StepState.Working, Decide(waits, s));
        (s.PumpEnd, s.PumpEndUt) = ("StationFull", 150);
        Assert.Equal(StepState.Blocked, Decide(waits, s));
        Assert.Equal(StepState.Done, Decide(goes, s));
        (s.PumpEnd, s.PickedT) = ("", 0);
        Assert.Equal(StepState.Done, Decide(waits, s));
    }

    [Fact]
    public void An_If_asks_how_full_the_cargo_is()
    {
        var step = new AutoStep();
        step.ReadWhen("if=cargo-over:80");
        Assert.True(RunLogic.Holds(step, new Seen { CargoShare = 0.81 }));
        Assert.False(RunLogic.Holds(step, new Seen { CargoShare = 0.8 }));
    }

    /// <summary>Clean up; if (mono &lt; 100 || cargo &gt; 80%) { rendezvous; refill mono; unload the cargo }.</summary>
    private static Automation Cleanup()
    {
        AutomationStep Do(string job, StepIf when, string place, params (string Key, string Value)[] settings) =>
            new(job, "5", "OST-02", place, place.Length > 0 ? "Kerb Station" : "", settings.ToDictionary(x => x.Key, x => x.Value), when.ToConditions());
        var mono = new Dictionary<string, string>();
        new FuelPick(false, false, true).Put(mono);
        return new Automation(1, "Cleanup", true, false,
        [
            Do(BuiltInJobs.CleanUp, new StepIf(StepIf.Always), ""),
            Do(BuiltInJobs.Rendezvous, StepIf.AnyOf([(StepIf.MonoUnder, 100), (StepIf.CargoOver, 80)]), "8"),
            Do(BuiltInJobs.Refuel, new StepIf(StepIf.Same), "8", [.. mono.Select(m => (m.Key, m.Value)), (StepSettings.To, StepSettings.ToShip), (StepSettings.NeedMono, "360")]),
            Do(BuiltInJobs.Refuel, new StepIf(StepIf.Same), "8", (StepSettings.To, StepSettings.ToPlace), (StepSettings.Tanks, FuelPick.Cargo), (StepSettings.IfFull, StepSettings.GoOn)),
        ]);
    }

    [Theory]
    [InlineData(300, 0.5, 0)] // neither: round again to the debris
    [InlineData(90, 0.5, 1)]
    [InlineData(300, 0.9, 1)]
    [InlineData(90, 0.9, 1)]
    public void An_If_holds_when_any_of_its_tests_does(double mono, double cargo, int goesTo)
    {
        var sheet = AutomationSheet.Of([Cleanup()]);
        Assert.Contains("OR\tcargo-over:80", sheet.Lines);
        var steps = AutoBook.Parse(sheet.Stamp, sheet.Lines)!.Automations.Single().Steps;
        var run = new RunState { AutoId = 1, Running = true, Step = 1 };
        Assert.True(RunLogic.Enter(run, steps, true, 10, _ => new Seen { CraftFound = true, Mono = mono, CargoShare = cargo }, out _));
        Assert.Equal(goesTo, run.Step);
        if (goesTo == 0) return;
        // Both station steps follow, whatever sent it there.
        for (var i = 2; i <= 3; i++)
        {
            RunLogic.Advance(run, 4, true, 10 + i);
            Assert.True(RunLogic.Enter(run, steps, true, 10 + i, _ => new Seen { CraftFound = true, Mono = 360, CargoShare = 0 }, out _));
            Assert.Equal(i, run.Step);
        }
    }

    [Fact]
    public void At_the_station_a_step_with_nothing_to_do_is_done_at_once()
    {
        var sheet = AutomationSheet.Of([Cleanup()]);
        var steps = AutoBook.Parse(sheet.Stamp, sheet.Lines)!.Automations.Single().Steps;
        var s = Docked();
        (s.Mono, s.PickedT) = (360, 0);
        Assert.Equal(StepState.Done, Decide(steps[2], s));
        Assert.Equal(StepState.Done, Decide(steps[3], s));
    }

    [Fact]
    public void An_or_is_kept_and_read_out()
    {
        var when = StepIf.AnyOf([(StepIf.MonoUnder, 100), (StepIf.CargoOver, 80), (StepIf.Debris, 0)]);
        Assert.Equal("If the ship has mono under 100 units or the cargo tanks are over 80% full or there's debris to clean up", when.Text);
        Assert.Equal(when, StepIf.Of(new AutomationStep("x", "", "", "", "", new Dictionary<string, string>(), when.ToConditions())));
    }

    [Fact]
    public void Burns_take_the_cargo_first()
    {
        double[] tanks = [800, 400, 600];
        GamePick.DrawCargoFirst(tanks, [false, true, true], 500);
        Assert.Equal([800, 200, 300], tanks);
        GamePick.DrawCargoFirst(tanks, [false, true, true], 600);
        Assert.Equal([700, 0, 0], tanks);
    }

    [Fact]
    public void The_check_knows_what_each_leaves_aboard()
    {
        var orbit = new OrbitalElements(100_000, 0, 0, 0, 0, 0, 0);
        CheckResult Check(bool hasCargo, params AutomationStep[] steps) => AutomationCheck.Run(new Automation(0, "Cleanup", false, false, steps), BuiltInJobs.All.ToDictionary(j => j.Id, j => j.Action),
            new CheckWorld(new Dictionary<string, CheckShip>
            {
                ["5"] = new("5", "OST-02", "Kerbin", "8", 4900, 6200, 303, 360, 40, 1, true) { Orbit = orbit, HasCargo = hasCargo, DvWith = (p, filled) => filled == (p.Tanks == FuelPick.Engine) ? 3800 : 2000 },
            }, new Dictionary<string, CheckPlace> { ["8"] = new("8", "Kerb Station", "Kerbin", orbit, []) }, 0, _ => new TripPlan("", 0) { NeedDv = 3700 }) { DebrisRound = _ => 1 });
        var empty = Refuel(true, new FuelPick(Tanks: FuelPick.Cargo), (StepSettings.KeepDv, "0"));
        var sweep = new AutomationStep(BuiltInJobs.CleanUp, "5", "OST-02", "", "", new Dictionary<string, string>(), []);
        var r = Check(true, empty, sweep);
        Assert.False(r.CantRun);
        Assert.Equal((100.0, 1), r.LeastDv); // the engine tanks' 3,800 left, 3,700 needed
        Assert.Contains("cargo tanks", Check(false, empty).Summary);
        Assert.True(Check(true, Refuel(false, new FuelPick(false, false, false))).CantRun);
    }
}
