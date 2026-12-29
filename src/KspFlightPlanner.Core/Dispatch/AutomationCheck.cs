using System.Globalization;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>A ship as the check knows it: where it is, its fuel, and what it could hold. Twr: its thrust over its weight on the surface it uses.</summary>
/// <param name="AtPlaceId">The station it's docked at, or the base whose pad it's on; "" for neither.</param>
public sealed record CheckShip(string Id, string Name, string Body, string AtPlaceId, double DeltaV, double FullDeltaV, double Mono, double MonoMax, double MassT, double Twr, bool HasKlaw)
{
    /// <summary>Its orbit; null on the ground.</summary>
    public OrbitalElements? Orbit { get; init; }
    public (double LatitudeDeg, double LongitudeDeg, double HeightM) Ground { get; init; }

    /// <summary>Some of its tanks are ticked as cargo.</summary>
    public bool HasCargo { get; init; }

    /// <summary>Its Δv with what a <see cref="FuelPick"/> picks full and its other fuel gone (true), or that gone and the rest full (false).</summary>
    public Func<FuelPick, bool, double>? DvWith { get; init; }

    internal double DvFilled(FuelPick p) => p.IsAll ? FullDeltaV : DvWith?.Invoke(p, true) ?? 0;
    internal double DvLeft(FuelPick p) => p.IsAll ? 0 : DvWith?.Invoke(p, false) ?? FullDeltaV;
}

public sealed record CheckPad(int Number, string Name, double LatitudeDeg, double LongitudeDeg, double HeightM);

/// <summary>A station (its orbit), or a base (its pads).</summary>
public sealed record CheckPlace(string Id, string Name, string Body, OrbitalElements? Orbit, IReadOnlyList<CheckPad> Pads);

/// <summary>What the check looks things up in. Ids are those the steps have. <paramref name="Plan"/> throws <see cref="ArgumentException"/> saying why there's no trip.</summary>
public sealed record CheckWorld(IReadOnlyDictionary<string, CheckShip> Ships, IReadOnlyDictionary<string, CheckPlace> Places, double Now, Func<TripRequest, TripPlan> Plan)
{
    /// <summary>How many pieces of debris there are to clean up round a body.</summary>
    public Func<string, int> DebrisRound { get; init; } = _ => 0;
}

public enum CheckLevel { Fine, Warning, Problem }

/// <summary>What the check says of a step (from 0; -1: of the whole automation).</summary>
public sealed record CheckLine(int Step, CheckLevel Level, string Text);

/// <param name="LeastDv">The least a ship has left over a trip's need, and after which step; null when no trip could be planned.</param>
public sealed record CheckResult(IReadOnlyList<CheckLine> Lines, (double Dv, int Step)? LeastDv)
{
    /// <summary>It can't work as it is: it may be saved, but not run.</summary>
    public bool CantRun => Lines.Any(l => l.Level == CheckLevel.Problem);

    public string Summary
    {
        get
        {
            if (Lines.FirstOrDefault(l => l.Level == CheckLevel.Problem) is { } p) return (p.Step >= 0 ? $"Can't work yet. Step {p.Step + 1}: " : "Can't work yet. ") + p.Text;
            var spare = LeastDv is { } l ? $" Tightest: {Math.Max(0, l.Dv).ToString("N0", CultureInfo.CurrentCulture)} m/s to spare on step {l.Step + 1}." : "";
            var warned = Lines.Count(x => x.Level == CheckLevel.Warning);
            return (warned == 0 ? "This works." : "This can run, with something to look at.") + spare;
        }
    }
}

/// <summary>
/// Whether an automation can work (docs/DISPATCHER.md "The check"): it follows each ship through the steps, twice round,
/// planning the trips for real and keeping count of the fuel. An If is followed both ways, with only just the fuel it asks
/// for. Certain faults are problems; what hangs on things that can change is a warning.
/// </summary>
public static class AutomationCheck
{
    /// <summary>Where a ship is and what it has, at some point of the walk.</summary>
    /// <param name="Sure">The Δv is known: false after debris, whose fuel it takes, or a trip that couldn't be planned.</param>
    private sealed record At(string PlaceId, string Body, OrbitalElements? Orbit, (double, double, double) Ground, double Dv, bool Sure, bool FromIf);

    private sealed record State(IReadOnlyDictionary<string, At> Ships, bool IfHeld)
    {
        public State With(string id, At at) => this with { Ships = new Dictionary<string, At>(Ships) { [id] = at } };

        public string Key => IfHeld + "|" + string.Join("|", Ships.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}:{s.Value.PlaceId}:{s.Value.Body}:{s.Value.Dv:0}:{s.Value.FromIf}"));
    }

    /// <summary>Ways through the Ifs followed at once, at most.</summary>
    private const int MaxStates = 12;

    private static string N(double x) => x.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>What's missing or makes no sense in the steps themselves: no planning, so it's checked as they're edited.</summary>
    public static IReadOnlyList<CheckLine> Settings(Automation a, IReadOnlyDictionary<string, string> actions, CheckWorld world)
    {
        var lines = new List<CheckLine>();
        void Bad(int i, string text) => lines.Add(new CheckLine(i, CheckLevel.Problem, text));
        if (a.Steps.Count == 0) Bad(-1, "Add a Job.");
        for (var i = 0; i < a.Steps.Count; i++)
        {
            var s = a.Steps[i];
            var action = actions.GetValueOrDefault(s.JobId) ?? "";
            var place = world.Places.GetValueOrDefault(s.PlaceId);
            if (!JobActions.InAutomations(action)) { Bad(i, "An automation can't do this Job."); continue; }
            if (s.CraftId.Length == 0) { Bad(i, "Pick a ship."); continue; }
            if (!world.Ships.TryGetValue(s.CraftId, out var ship)) { Bad(i, $"{s.CraftName} isn't in the save."); continue; }
            if (action == JobActions.CleanUp)
            {
                if (!ship.HasKlaw) lines.Add(new CheckLine(i, CheckLevel.Warning, $"{ship.Name} doesn't seem to have a klaw (Advanced Grabbing Unit) to hold debris with."));
            }
            else if (s.PlaceId.Length == 0) Bad(i, action == JobActions.Refuel ? "One side has to be a station or base, the other a ship." : "Pick where it goes.");
            else if (place is null) Bad(i, $"{s.PlaceName} isn't in the save.");
            else if (action == JobActions.Rendezvous && place.Orbit is null) Bad(i, $"{place.Name} is on the ground: use Land at.");
            else if (action == JobActions.Land && place.Orbit is not null) Bad(i, $"{place.Name} is in orbit: use Rendezvous.");
            else if (action == JobActions.Land && place.Pads.Count == 0) Bad(i, $"{place.Name} has no unfolded landing pad within 200 m.");
            else if (action == JobActions.Land && s.Settings.GetValueOrDefault(StepSettings.Pad) is { Length: > 0 } pad && place.Pads.All(p => p.Number.ToString(CultureInfo.InvariantCulture) != pad))
                Bad(i, $"{place.Name} has no unfolded pad {pad}.");
            else if (action == JobActions.Refuel && FuelPick.Of(s) is { IsNone: true }) Bad(i, "Tick a fuel to move.");
            else if (action == JobActions.Refuel && FuelPick.Of(s).Tanks.Length > 0 && !ship.HasCargo) Bad(i, $"{ship.Name} has no cargo tanks yet: tick them on its page in Vessels, or pick all its tanks.");

            var when = StepIf.Of(s);
            if (when.When is StepIf.Same or StepIf.Else && (i == 0 || StepIf.Of(a.Steps[i - 1]).When == StepIf.Always)) Bad(i, $"\"{when.Text}\" needs a step with an If above it.");
            else if (when.When == StepIf.Same && StepIf.Of(a.Steps[i - 1]).When == StepIf.Else) Bad(i, "\"Under the same If\" has to come before the Otherwise steps.");
            foreach (var test in when.When == StepIf.If ? when.Any : [])
            {
                if (test is { HasValue: true, Value: <= 0 }) Bad(i, "Give the If a number over 0.");
                else if (test.Kind == StepIf.CargoOver && !ship.HasCargo) Bad(i, $"{ship.Name} has no cargo tanks yet: tick them on its page in Vessels.");
                else if (test is { Kind: StepIf.CargoOver, Value: >= 100 }) Bad(i, "Nothing is over 100% full: give the If a lower number.");
                else if (test.Kind == StepIf.MonoUnder && ship.MonoMax > 0 && test.Value >= ship.MonoMax)
                    lines.Add(new CheckLine(i, CheckLevel.Warning, $"{ship.Name} only holds {N(ship.MonoMax)} monopropellant, so this If holds every time. Give it a lower number."));
                else if (test.Kind == StepIf.PadFree && action != JobActions.Land) Bad(i, "Only a Land at step has a pad that can be free.");
            }
            if (action == JobActions.Refuel && s.Settings.GetValueOrDefault(StepSettings.To) != StepSettings.ToPlace && FuelPick.Of(s).Mono && SentFor(a, s.CraftId) is { } sent
                     && Math.Min(double.TryParse(s.Settings.GetValueOrDefault(StepSettings.NeedMono), NumberStyles.Float, CultureInfo.InvariantCulture, out var need) ? need : 0, ship.MonoMax) <= sent)
                lines.Add(new CheckLine(i, CheckLevel.Warning, $"It's done with as little monopropellant as an If sends it here for (under {N(sent)}), so it could leave with none taken on and come straight back. Ask for more than {N(sent)}: {ship.Name} holds {N(ship.MonoMax)}."));
        }
        return lines;
    }

    /// <summary>The most monopropellant an If "mono under" of a ship asks about; null for none.</summary>
    private static double? SentFor(Automation a, string ship) =>
        a.Steps.Where(s => s.CraftId == ship).SelectMany(s => StepIf.Of(s).Any).Where(w => w is { When: StepIf.If, Kind: StepIf.MonoUnder }).Select(w => (double?)w.Value).Max();

    /// <summary>The whole check: <see cref="Settings"/>, then the walk with trips planned.</summary>
    public static CheckResult Run(Automation a, IReadOnlyDictionary<string, string> actions, CheckWorld world)
    {
        var lines = Settings(a, actions, world).ToList();
        return lines.Any(l => l.Level == CheckLevel.Problem) ? new CheckResult(lines, null) : new Walk(a, actions, world).Go(lines);
    }

    private sealed class Walk(Automation a, IReadOnlyDictionary<string, string> actions, CheckWorld world)
    {
        private readonly Dictionary<int, CheckLine> _said = [];
        private readonly Dictionary<string, (TripPlan? Plan, string Why)> _trips = [];
        private (double Dv, int Step)? _least;
        private bool _first = true;

        /// <summary>The worst thing said of a step stands; the first of equals.</summary>
        private void Say(int i, CheckLevel level, string text)
        {
            if (!_said.TryGetValue(i, out var had) || level > had.Level) _said[i] = new CheckLine(i, level, text);
        }

        public CheckResult Go(IEnumerable<CheckLine> settings)
        {
            foreach (var l in settings) Say(l.Step, l.Level, l.Text);
            var n = a.Steps.Count;
            var ships = a.Steps.Select(s => s.CraftId).Distinct().ToDictionary(id => id, id =>
            {
                var s = world.Ships[id];
                return new At(s.AtPlaceId, s.Body, s.Orbit, s.Ground, s.DeltaV, true, false);
            });
            // Going round, a refuel is where a ship's fuel is known: begin there, as if it had come round to it.
            var begin = a.Repeats ? Enumerable.Range(0, n).FirstOrDefault(i => actions[a.Steps[i].JobId] == JobActions.Refuel && StepIf.Of(a.Steps[i]).When == StepIf.Always, 0) : 0;
            var states = new List<State> { new(ships, false) };
            foreach (var id in ships.Keys)
            {
                var first = Enumerable.Range(0, n).Select(k => (begin + k) % n).First(i => a.Steps[i].CraftId == id);
                var step = a.Steps[first];
                if (actions[step.JobId] != JobActions.Refuel) continue;
                if (ships[id].PlaceId != step.PlaceId)
                    states[0] = states[0].With(id, Placed(world.Places[step.PlaceId], step, ToPlace(step) ? world.Ships[id].FullDeltaV : ships[id].Dv, true, false));
                else if (ToPlace(step)) states[0] = states[0].With(id, ships[id] with { Dv = Math.Max(ships[id].Dv, world.Ships[id].FullDeltaV) });
            }
            for (var k = 0; k < (a.Repeats ? 2 * n : n) && states.Count > 0; k++)
            {
                _first = k < n;
                var i = (begin + k) % n;
                var when = StepIf.Of(a.Steps[i]);
                var next = new List<State>();
                foreach (var state in states)
                    foreach (var (s, goes) in Split(state, a.Steps[i].CraftId, when))
                        if (!goes) next.Add(s);
                        else if (Do(s, i) is { } done) next.Add(done);
                states = next.DistinctBy(s => s.Key).Take(MaxStates).ToList();
            }
            return new CheckResult(_said.OrderBy(s => s.Key).Select(s => s.Value).ToList(), _least);
        }

        /// <summary>An If both ways: with only just the fuel it asks for, or only just too little.</summary>
        private static IEnumerable<(State, bool Goes)> Split(State state, string ship, StepIf when)
        {
            switch (when.When)
            {
                case StepIf.Always: return [(state, true)];
                case StepIf.Same: return [(state, state.IfHeld)];
                case StepIf.Else: return [(state, !state.IfHeld)];
            }
            // Yes by each of its tests on its own; no only when they all say no.
            var now = state.Ships[ship];
            return [.. when.Any.Select(t => (state.With(ship, After(now, t, true)) with { IfHeld = true }, true)),
                    (state.With(ship, when.Any.Aggregate(now, (at, t) => After(at, t, false))) with { IfHeld = false }, false)];

            static At After(At at, StepIf test, bool holds)
            {
                At Just() => at with { Dv = test.Value, Sure = true, FromIf = true };
                return test.Kind is not (StepIf.DvOver or StepIf.DvUnder) || test.Kind == StepIf.DvUnder == holds && at.Dv <= test.Value ? at : Just();
            }
        }

        private static string InTanks(FuelPick p, string before) => p.Tanks.Length == 0 ? "" : before + (p.Tanks == FuelPick.Cargo ? "cargo tanks" : "engine tanks");

        private static bool ToPlace(AutomationStep s) => s.Settings.GetValueOrDefault(StepSettings.To) == StepSettings.ToPlace;

        private static double Number(AutomationStep s, string key) =>
            double.TryParse(s.Settings.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;

        private static CheckPad? PadOf(CheckPlace place, AutomationStep s) =>
            place.Pads.FirstOrDefault(p => p.Number.ToString(CultureInfo.InvariantCulture) == s.Settings.GetValueOrDefault(StepSettings.Pad)) ?? place.Pads.FirstOrDefault();

        private static At Placed(CheckPlace place, AutomationStep step, double dv, bool sure, bool fromIf) =>
            new(place.Id, place.Body, place.Orbit, PadOf(place, step) is { } p ? (p.LatitudeDeg, p.LongitudeDeg, p.HeightM) : default, dv, sure, fromIf);

        private string Where(At at) => at.PlaceId.Length > 0 ? "at " + (world.Places.GetValueOrDefault(at.PlaceId)?.Name ?? "another place")
            : at.Orbit is null ? "on the ground on " + at.Body : "in orbit round " + at.Body;

        /// <summary>Does a step: the state after it, or null when it can't be done.</summary>
        private State? Do(State state, int i)
        {
            var step = a.Steps[i];
            var ship = world.Ships[step.CraftId];
            var at = state.Ships[ship.Id];
            var place = world.Places.GetValueOrDefault(step.PlaceId);
            switch (actions[step.JobId])
            {
                case JobActions.Refuel:
                    if (at.PlaceId != step.PlaceId)
                    {
                        Say(i, CheckLevel.Problem, $"{ship.Name} isn't at {place!.Name} by then: it's {Where(at)}. " + (place.Orbit is null ? "Land it there first." : "Add a Rendezvous before it."));
                        return null;
                    }
                    var pick = FuelPick.Of(step);
                    if (!ToPlace(step))
                    {
                        if (pick.Mono && Number(step, StepSettings.NeedMono) is var mono && mono > ship.MonoMax && ship.MonoMax > 0)
                            Say(i, CheckLevel.Warning, $"{ship.Name} only holds {N(ship.MonoMax)} monopropellant: filled to that.");
                        if (pick.IsAll)
                        {
                            Say(i, CheckLevel.Fine, $"Fills {ship.Name} to about {N(ship.FullDeltaV)} m/s.");
                            return state.With(ship.Id, at with { Dv = ship.FullDeltaV, Sure = true, FromIf = false });
                        }
                        // What else is aboard isn't known: at least what these tanks give, or what it had.
                        var gives = ship.DvFilled(pick);
                        Say(i, CheckLevel.Fine, $"{ship.Name} takes on {pick.FuelsText}{InTanks(pick, " in its ")}: at least {N(Math.Max(gives, at.Dv))} m/s then.");
                        return state.With(ship.Id, gives > at.Dv ? at with { Dv = gives, Sure = true, FromIf = false } : at);
                    }
                    var keep = Number(step, StepSettings.KeepDv);
                    var left = Math.Max(keep, ship.DvLeft(pick));
                    if (!pick.IsAll)
                    {
                        Say(i, CheckLevel.Fine, $"Hands over the {pick.FuelsText}{InTanks(pick, " in its ")}{(keep > 0 ? $", keeping {N(keep)} m/s" : "")}.");
                        return state.With(ship.Id, at.Dv <= left ? at : at with { Dv = left, Sure = true, FromIf = false });
                    }
                    if (keep >= ship.FullDeltaV) Say(i, CheckLevel.Problem, $"{ship.Name} holds {N(ship.FullDeltaV)} m/s when full, so keeping {N(keep)} leaves nothing to hand over.");
                    else Say(i, CheckLevel.Fine, $"Hands over all but {N(keep)} m/s.");
                    return state.With(ship.Id, at with { Dv = Math.Min(at.Dv, keep), Sure = true, FromIf = false });
                case JobActions.CleanUp:
                    return CleanUp(state, i, ship, at);
                default:
                    return Go(state, i, step, ship, at, place!);
            }
        }

        private State? Go(State state, int i, AutomationStep step, CheckShip ship, At at, CheckPlace place)
        {
            if (at.PlaceId == place.Id)
            {
                Say(i, CheckLevel.Fine, $"{ship.Name} is at {place.Name} already.");
                return state;
            }
            var land = actions[step.JobId] == JobActions.Land;
            if (land && at.Orbit is null)
            {
                Say(i, CheckLevel.Problem, $"{ship.Name} is {Where(at)} by then: it lands from orbit. Add a Rendezvous before it.");
                return null;
            }
            if (at.Body != place.Body && (land || at.Orbit is null))
            {
                Say(i, CheckLevel.Problem, $"{ship.Name} is {Where(at)} by then, and {place.Name} is {(land ? "on" : "round")} {place.Body}: " +
                                           (land ? "it lands only from orbit round the same body." : "it lifts off only to a station round the same body for now."));
                return null;
            }
            var pad = PadOf(place, step);
            var request = new TripRequest("0", 0, false, land ? TripKind.Land : at.Orbit is null ? TripKind.LiftOff : TripKind.Meet, world.Now, ship.Name, land ? pad!.Name : place.Name, 1e6, ship.Twr, at.Body, place.Body)
            {
                FromOrbit = at.Orbit, ToOrbit = place.Orbit,
                Ground = land ? (pad!.LatitudeDeg, pad.LongitudeDeg, pad.HeightM) : at.Ground,
            };
            var (plan, why) = Trip($"{i}:{at.PlaceId}:{at.Body}", request);
            if (plan is null)
            {
                Say(i, CheckLevel.Warning, "The trip couldn't be planned now: " + why);
                return state.With(ship.Id, Placed(place, step, at.Dv, false, at.FromIf));
            }
            return Pay(i, ship, at, plan, $"{(land ? "Lands" : at.Orbit is null ? "Lifts off and docks" : "Flies there and docks")} for about {N(plan.NeedDv)} m/s with the margin")
                ? state.With(ship.Id, Placed(place, step, Math.Max(0, at.Dv - plan.NeedDv), at.Sure, at.FromIf)) : null;
        }

        private State? CleanUp(State state, int i, CheckShip ship, At at)
        {
            if (at.Orbit is null)
            {
                Say(i, CheckLevel.Problem, $"{ship.Name} is {Where(at)} by then: it cleans up debris from orbit.");
                return null;
            }
            var after = at with { PlaceId = "", Sure = false };
            var pieces = world.DebrisRound(at.Body);
            if (pieces == 0)
            {
                Say(i, CheckLevel.Warning, $"There's no debris round {at.Body} now: it waits here till there is.");
                return state.With(ship.Id, after);
            }
            var request = new TripRequest("0", 0, false, TripKind.Sweep, world.Now, ship.Name, "debris", 1e6, ship.Twr, at.Body, at.Body) { FromOrbit = at.Orbit, CraftMassT = ship.MassT };
            var (plan, why) = Trip($"{i}:{at.PlaceId}:{at.Body}", request);
            if (plan is null)
            {
                Say(i, CheckLevel.Warning, "No sweep could be planned now: " + why);
                return state.With(ship.Id, after);
            }
            var paid = Pay(i, ship, at, plan, $"{pieces} {(pieces == 1 ? "piece" : "pieces")} round {at.Body}. The next, {plan.Sweep?.Piece.Name ?? "debris"}, takes about {N(plan.NeedDv)} m/s with the margin; it's picked afresh each time");
            return paid ? state.With(ship.Id, after with { Dv = Math.Max(0, at.Dv - plan.NeedDv) }) : null;
        }

        /// <summary>Whether the ship has the fuel for a trip. Short on the first round with fuel that's known, it can't work.</summary>
        private bool Pay(int i, CheckShip ship, At at, TripPlan plan, string what)
        {
            var spare = at.Dv - plan.NeedDv;
            if (spare < 0)
            {
                var sweeps = actions[a.Steps[i].JobId] == JobActions.CleanUp;
                if (at.FromIf) Say(i, CheckLevel.Warning, $"With only just {N(at.Dv)} m/s, as an If above lets it, {ship.Name} can't do this: it needs about {N(plan.NeedDv)}. Change that number.");
                else if (!_first || !at.Sure || sweeps)
                    Say(i, CheckLevel.Warning, $"{ship.Name} may run short of fuel here{(_first ? "" : " the second time round")}: about {N(at.Dv)} m/s left, and it needs {N(plan.NeedDv)}. Refuel it on the way, or with an If.");
                else Say(i, CheckLevel.Problem, $"{ship.Name} has about {N(at.Dv)} m/s by then and needs {N(plan.NeedDv)} with the margin.");
                return at.FromIf || !_first || !at.Sure || sweeps;
            }
            if (at.Sure && (_least is not { } l || spare < l.Dv)) _least = (spare, i);
            Say(i, CheckLevel.Fine, what + $", leaving {N(spare)}.");
            return true;
        }

        private (TripPlan? Plan, string Why) Trip(string key, TripRequest r)
        {
            if (_trips.TryGetValue(key, out var had)) return had;
            try { return _trips[key] = (world.Plan(r), ""); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return _trips[key] = (null, ex.Message); }
        }
    }
}
