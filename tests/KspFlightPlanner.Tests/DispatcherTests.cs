using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Dispatcher;

namespace KspFlightPlanner.Tests;

/// <summary>What an automation does next (docs/DISPATCHER.md), on the fuel run Min Base → Min Station.</summary>
public class DispatcherTests
{
    private static readonly string[] Actions = ["fill", "dock", "unload", "land"];

    private static AutoEntry FuelRun()
    {
        return Sent(new Automation(3, "Min fuel run", true, true,
        [
            Step(BuiltInJobs.Refuel, true, ("to", "ship"), ("needMono", "70")), Step(BuiltInJobs.Rendezvous, false),
            Step(BuiltInJobs.Refuel, false, ("to", "place"), ("keepDv", "400"), ("keepMono", "70")), Step(BuiltInJobs.Land, true),
        ]));
        static AutomationStep Step(string job, bool atBase, params (string, string)[] settings) =>
            new(job, "42", "STOT-01", atBase ? "7" : "9", atBase ? "Min Base" : "Min Station", settings.ToDictionary(s => s.Item1, s => s.Item2), []);
    }

    private static AutoEntry Sent(Automation a)
    {
        var sheet = AutomationSheet.Of([a]);
        return AutoBook.Parse(sheet.Stamp, sheet.Lines)!.Automations.Single();
    }

    private static string ActionOf(AutoStep s) => RunLogic.ActionOf(BuiltInJobs.All.Single(j => j.Id == s.JobId).Action, s);

    private static AutomationStep Cleaner(string job, StepIf when, params (string Key, string Value)[] settings) =>
        new(job, "5", "Street Sweeper", job == BuiltInJobs.CleanUp ? "" : "8", job == BuiltInJobs.CleanUp ? "" : "Kerb Station", settings.ToDictionary(s => s.Key, s => s.Value), when.ToConditions());

    /// <summary>Clean up with over 500 m/s; otherwise go and refuel.</summary>
    private static AutoEntry Sweeping() => Sent(new Automation(4, "Kerbin SOI Cleanup", true, false,
    [
        Cleaner(BuiltInJobs.CleanUp, new StepIf(StepIf.If, StepIf.DvOver, 500), ("alert", "Sweeper stuck; please advise")),
        Cleaner(BuiltInJobs.Rendezvous, new StepIf(StepIf.Else)), Cleaner(BuiltInJobs.Refuel, new StepIf(StepIf.Else), ("to", "ship")),
    ]));

    private static bool Enter(RunState run, AutoEntry a, double dv, out bool idle) =>
        RunLogic.Enter(run, a.Steps, a.Repeats, 200, _ => new Seen { CraftFound = true, DeltaV = dv }, out idle);

    [Fact]
    public void A_cleared_alert_stays_away_till_it_comes_back_or_gets_worse()
    {
        var run = At(0);
        RunAlert Slow(AlertLevel level = AlertLevel.Warning) => new() { Key = "base", Level = level, Text = "slow" };
        RunAlert Ask() => new() { Key = "ask", Level = AlertLevel.Blocked, Text = "Leaves in 2h." };
        RunLogic.Merge(run, [Slow(), Ask()], 100);
        RunLogic.Dismiss(run, "");
        Assert.Equal("ask", run.Alerts.Single(a => a.Shown).Key); // a question still waits
        Assert.Empty(RunLogic.Merge(run, [Slow()], 200));
        Assert.DoesNotContain(run.Alerts, a => a.Shown);
        Assert.Single(RunLogic.Merge(run, [Slow(AlertLevel.Blocked)], 300)); // worse
        Assert.Single(run.Alerts, a => a.Shown);
        RunLogic.Dismiss(run, "base");
        RunLogic.Merge(run, [], 400);
        Assert.Single(RunLogic.Merge(run, [Slow()], 401 + RunLogic.ToldS)); // gone, and back much later
        Assert.Single(run.Alerts, a => a.Shown);
    }

    [Fact]
    public void An_if_picks_the_steps_and_is_asked_once()
    {
        var a = Sweeping();
        Assert.Equal(("if", "dv-over", 500.0), (a.Steps[0].When, a.Steps[0].IfKind, a.Steps[0].IfValue));
        Assert.Equal(["sweep", "dock", "fill"], a.Steps.Select(ActionOf));
        var run = At(0);
        Assert.True(Enter(run, a, 900, out _));
        Assert.Equal(0, run.Step);
        Assert.True(Enter(run, a, 100, out _)); // under way: not asked again
        Assert.Equal(0, run.Step);
        RunLogic.Advance(run, 3, true, 300);
        Assert.True(Enter(run, a, 100, out _)); // round again past the two done otherwise, and now it's low
        Assert.Equal((1, 1), (run.Step, run.Trips));
        RunLogic.Advance(run, 3, true, 400);
        Assert.True(Enter(run, a, 5000, out _));
        Assert.Equal(2, run.Step); // still by the If above, whatever the fuel is by now
    }

    [Fact]
    public void With_no_if_holding_it_waits_where_it_is_or_ends()
    {
        var a = Sent(new Automation(4, "x", true, false, [Cleaner(BuiltInJobs.CleanUp, new StepIf(StepIf.If, StepIf.DvOver, 500))]));
        var run = At(0);
        Assert.False(Enter(run, a, 100, out var idle));
        Assert.Equal((true, true, 0, 0), (idle, run.Running, run.Step, run.Trips));
        a.Repeats = false;
        Assert.False(Enter(run, a, 100, out _));
        Assert.False(run.Running);
    }

    [Fact]
    public void Were_here_does_the_step_whatever_its_if_says()
    {
        var a = Sweeping();
        var run = At(0);
        RunLogic.Here(run, a.Steps, 1, 100);
        Assert.True(Enter(run, a, 5000, out _));
        Assert.Equal(1, run.Step);
        RunLogic.Advance(run, 3, true, 200);
        Assert.True(Enter(run, a, 5000, out _));
        Assert.Equal(2, run.Step);
    }

    [Fact]
    public void A_sweep_waits_for_debris_goes_and_is_done_once_swept()
    {
        var step = Sweeping().Steps[0];
        var run = At(0);
        var s = new Seen { Now = 200, CraftFound = true, Where = "in space near Kerbin", Body = "Kerbin", DeltaV = 900 };
        Verdict Next() => RunLogic.Decide(step, "sweep", false, run, s);
        Assert.Equal((StepState.Working, RunAct.None), (Next().State, Next().Act));
        s.Debris = 3;
        (s.Trip, s.TripSwept) = (TripState.Finished, true); // the last round's
        Assert.Equal(RunAct.AskPlan, Next().Act);
        s.TripWhyNot = "Clean up debris needs a pilot on duty.";
        Assert.Equal((StepState.Blocked, "rule"), (Next().State, Next().Alerts.Single().Key));
        (s.TripWhyNot, s.Trip) = (null, TripState.Active);
        Assert.Equal(StepState.Working, Next().State);
        s.Trip = TripState.Finished;
        Assert.Equal(StepState.Done, Next().State);
        s.TripSwept = false;
        Assert.Equal("trip-gone", Next().Alerts.Single().Key);
    }

    [Fact]
    public void The_players_words_stand_for_what_stops_it_but_not_for_a_question()
    {
        var step = Sweeping().Steps[0];
        var v = new Verdict().Tell("trip-stopped", AlertLevel.Blocked, "out of fuel", "Refuel it.").Tell("ask", AlertLevel.Blocked, "Leaves in 2h.", "").Tell("base", AlertLevel.Note, "slow", "");
        RunLogic.OwnWords(step, v);
        Assert.Equal(["Sweeper stuck; please advise".Replace(';', ','), "Leaves in 2h.", "slow"], v.Alerts.Select(x => x.Text));
        Assert.Equal("out of fuel Refuel it.", v.Alerts[0].Fix);
    }

    private static Verdict Decide(RunState run, Seen s, bool asks = false)
    {
        var step = FuelRun().Steps[run.Step];
        return RunLogic.Decide(step, ActionOf(step), asks, run, s);
    }

    private static RunState At(int step) => new() { AutoId = 3, Running = true, Step = step, StepUt = 100, FuelUt = 100 };

    private static Seen OnPad() => new() { Now = 200, CraftFound = true, PlaceFound = true, AtPlace = true, OnPad = true, LiquidShare = 0.5, OxidizerShare = 0.4, Mono = 600, MonoMax = 640, FuelT = 20, DeltaV = 1500 };

    private static Seen InOrbit() => new() { Now = 200, CraftFound = true, PlaceFound = true, Where = "in orbit round Minmus", DeltaV = 1500, FreePad = "Min Base Pad 1" };

    [Fact]
    public void The_sheet_reads_back_as_the_automation()
    {
        var a = FuelRun();
        Assert.Equal((3, "Min fuel run", true, true), (a.Id, a.Name, a.Repeats, a.AskBeforeTrips));
        Assert.Equal(Actions, a.Steps.Select(ActionOf));
        Assert.Equal((42u, 7u, "Min Base"), (a.Steps[0].CraftPart, a.Steps[0].PlaceId, a.Steps[0].PlaceName));
        Assert.Equal((400.0, 70.0), (a.Steps[2].Number("keepDv", 0), a.Steps[2].Number("keepMono", 0)));
        Assert.Null(AutoBook.Parse("x", ["WHAT\t1"]));
    }

    [Fact]
    public void Fill_starts_the_pump_and_is_done_at_99_percent()
    {
        var run = At(0);
        var s = OnPad();
        Assert.Equal(RunAct.StartPump, Decide(run, s).Act);
        s.Pumping = true;
        Assert.Equal((StepState.Working, RunAct.None), (Decide(run, s).State, Decide(run, s).Act));
        (s.LiquidShare, s.OxidizerShare) = (0.991, 0.995);
        Assert.Equal((StepState.Done, RunAct.StopPump), (Decide(run, s).State, Decide(run, s).Act));
        s.Mono = 50;
        Assert.Equal(StepState.Working, Decide(run, s).State);
    }

    [Fact]
    public void Fill_says_why_no_fuel_comes()
    {
        var run = At(0);
        var s = OnPad();
        s.Pumping = true;
        s.BaseWorks = false;
        s.BaseProblems = ["its drills are switched off"];
        var v = Decide(run, s);
        Assert.Equal(StepState.Working, v.State);
        Assert.Contains("drills are switched off", v.Alerts.Single().Text);
        s.Now += RunLogic.StalledS + 1;
        v = Decide(run, s);
        Assert.Equal(StepState.Blocked, v.State);
        Assert.Contains(v.Alerts, a => a.Key == "stalled");
        s.FuelT += 0.1; // it flows again
        Assert.Equal(StepState.Working, Decide(run, s).State);
    }

    [Fact]
    public void A_rule_or_a_pump_stopped_by_hand_blocks()
    {
        var run = At(0);
        var s = OnPad();
        s.PumpWhyNot = "Needs an Engineer on duty.";
        Assert.Equal((StepState.Blocked, RunAct.None), (Decide(run, s).State, Decide(run, s).Act));
        s.PumpWhyNot = null;
        (s.PumpEnd, s.PumpEndUt, s.Now) = ("Stopped", 150, 1e6);
        Assert.Equal("stopped", Decide(run, s).Alerts.Single().Key);
        run.Restart(s.Now); // Carry on
        Assert.Equal(RunAct.StartPump, Decide(run, s).Act);
    }

    [Fact]
    public void A_craft_somewhere_else_blocks_the_step()
    {
        var v = Decide(At(0), InOrbit());
        Assert.Equal(StepState.Blocked, v.State);
        Assert.Contains("in orbit round Minmus", v.Text);
    }

    [Fact]
    public void Unload_waits_at_a_full_station_and_tries_again()
    {
        var run = At(2);
        var s = OnPad();
        s.OnPad = false;
        Assert.Equal(RunAct.StartPump, Decide(run, s).Act);
        (s.PumpEnd, s.PumpEndNote, s.PumpEndUt) = ("StationFull", "no room for oxidizer.", 200);
        var v = Decide(run, s);
        Assert.Equal((StepState.Blocked, "full"), (v.State, v.Alerts.Single().Key));
        s.Now = 200 + RunLogic.RetryS;
        Assert.Equal(RunAct.StartPump, Decide(run, s).Act);
        (s.PumpEnd, s.PumpEndUt) = ("KeptReached", s.Now);
        Assert.Equal(StepState.Done, Decide(run, s).State);
    }

    [Fact]
    public void A_trip_is_planned_asked_about_flown_and_done()
    {
        var run = At(1);
        var s = OnPad();
        (s.AtPlace, s.OnPad, s.Landed, s.Where) = (false, false, true, "on Min Base's pad 1");
        Assert.Equal((StepState.NeedsPlan, RunAct.AskPlan), (Decide(run, s, true).State, Decide(run, s, true).Act));
        (run.Proposal, run.ProposalUt) = ("Lifts off in 2 h", 5000);
        Assert.Equal((StepState.NeedsYou, RunAct.None), (Decide(run, s, true).State, Decide(run, s, true).Act));
        var token = run.Token;
        s.Now = 5001; // that window is gone
        Assert.Equal(RunAct.AskPlan, Decide(run, s, true).Act);
        Assert.NotEqual(token, run.Token);
        run.Approved = true;
        Assert.Equal(RunAct.AskPlan, Decide(run, s, true).Act);
        (s.Trip, s.TripText) = (TripState.Active, "climbing");
        Assert.Equal((StepState.Working, "climbing"), (Decide(run, s, true).State, Decide(run, s, true).Text));
        s.Trip = TripState.Finished;
        s.AtPlace = true;
        Assert.Equal(StepState.Done, Decide(run, s, true).State);
    }

    [Fact]
    public void A_stopped_trip_blocks_till_carry_on_but_an_old_one_doesnt()
    {
        var run = At(1);
        var s = InOrbit();
        (s.Trip, s.TripText) = (TripState.Stopped, "out of fuel");
        Assert.Equal(RunAct.AskPlan, Decide(run, s).Act); // stopped before this step began
        run.TripSeen = true;
        Assert.Equal((StepState.Blocked, RunAct.None), (Decide(run, s).State, Decide(run, s).Act));
        run.Restart(s.Now);
        Assert.Equal(RunAct.AskPlan, Decide(run, s).Act);
    }

    [Fact]
    public void It_doesnt_leave_for_a_taken_pad_and_landing_beside_it_isnt_done()
    {
        var run = At(3);
        var s = InOrbit();
        (s.FreePad, s.PadsTakenBy) = (null, "Min Tanker 01");
        var v = Decide(run, s);
        Assert.Equal((StepState.Blocked, RunAct.None, "pad-taken"), (v.State, v.Act, v.Alerts.Single().Key));
        s.FreePad = "Min Base Pad 1";
        Assert.Equal(RunAct.AskPlan, Decide(run, s).Act);
        run.TripSeen = true;
        (s.Trip, s.Landed) = (TripState.Finished, true);
        Assert.Equal("off-pad", Decide(run, s).Alerts.Single().Key);
        (s.AtPlace, s.OnPad, s.Landed) = (true, true, false);
        Assert.Equal(StepState.Done, Decide(run, s).State);
    }

    [Fact]
    public void The_planners_problem_or_silence_is_told_while_it_keeps_asking()
    {
        var run = At(1);
        var s = InOrbit();
        s.PlannerSilent = true;
        Assert.Equal((StepState.Blocked, RunAct.AskPlan), (Decide(run, s).State, Decide(run, s).Act));
        run.Problem = "Not enough fuel.";
        Assert.Equal((RunAct.AskPlan, "plan"), (Decide(run, s).Act, Decide(run, s).Alerts.Single().Key));
    }

    [Fact]
    public void Steps_go_round_and_count_trips_and_stop_when_told()
    {
        var run = At(3);
        Assert.True(RunLogic.Advance(run, 4, true, 900));
        Assert.Equal((0, 1, 900.0), (run.Step, run.Trips, run.StepUt));
        run.StopAfterStep = true;
        Assert.False(RunLogic.Advance(run, 4, true, 950));
        Assert.Equal((1, false), (run.Step, run.StopAfterStep));
        run = At(3);
        Assert.False(RunLogic.Advance(run, 4, false, 900));
    }

    [Fact]
    public void An_alert_is_told_once_even_if_it_comes_and_goes()
    {
        var run = At(0);
        RunAlert Full() => new() { Key = "full", Level = AlertLevel.Blocked, Text = "full" };
        Assert.Single(RunLogic.Merge(run, [Full()], 100));
        Assert.Empty(RunLogic.Merge(run, [Full()], 200));
        Assert.Empty(RunLogic.Merge(run, [], 300));
        Assert.Empty(RunLogic.Merge(run, [Full()], 400));
        Assert.Equal((100, true), (run.Alerts.Single().SinceUt, run.Alerts.Single().Active));
        RunLogic.Merge(run, [], 500);
        Assert.Single(RunLogic.Merge(run, [Full()], 500 + RunLogic.ToldS + 1));
    }

    [Fact]
    public void Find_it_goes_by_where_the_craft_is()
    {
        var steps = FuelRun().Steps;
        int Find(Func<int, Seen> look) => RunLogic.Find(Actions, steps, Enumerable.Range(0, 4).Select(look).ToList());
        Assert.Equal(0, Find(i => i is 0 or 3 ? OnPad() : InOrbit()));
        Assert.Equal(2, Find(i => i is 1 or 2 ? OnPad() : InOrbit()));
        Assert.Equal(1, Find(_ => InOrbit()));
        Assert.Equal(3, Find(_ => { var s = InOrbit(); s.DeltaV = 390; return s; }));
        Assert.Equal(-1, Find(_ => new Seen()));
    }

    [Fact]
    public void Steps_follow_one_another_from_the_one_under_way()
    {
        double Takes(int i, double start) => i == 3 && double.IsNaN(start) ? double.NaN : 100 * (i + 1);
        var t = RunLogic.Times(4, 1, true, 1000, 1500, Takes);
        Assert.Equal([1500.0, 1800, 2200, 2300], new[] { t[1].EndUt, t[2].EndUt, t[3].EndUt, t[0].EndUt });
        Assert.Equal((1000.0, 500.0, 1800.0), (t[1].StartUt, t[1].TakesS, t[3].StartUt));
        // Not knowing when this one ends, a pump's length is still known, but not when.
        t = RunLogic.Times(4, 1, true, 1000, double.NaN, Takes);
        Assert.Equal(300, t[2].TakesS);
        Assert.True(double.IsNaN(t[1].TakesS) && double.IsNaN(t[2].EndUt) && double.IsNaN(t[3].TakesS));
        // No next round, no times for it.
        Assert.True(double.IsNaN(RunLogic.Times(4, 1, false, 1000, 1500, Takes)[0].TakesS));
    }
}
