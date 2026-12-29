using System.Globalization;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>
/// A piece of work an automation can ask for (docs/DISPATCHER.md "Jobs"): a row of the <c>jobs</c> table, read by the
/// Dispatcher and by Kerbal Resources. <see cref="Action"/> names the add-on's function that does it, the only part that's
/// code; several Jobs can share one, each with its own settings and needs.
/// </summary>
/// <param name="Id">What automations and rules refer to it by; the built-in ones are in <see cref="BuiltInJobs"/>.</param>
/// <param name="IsBuiltIn">Comes with the planner (every save has it); false for the player's own, which belong to one save.</param>
public sealed record DispatchJob(string Id, string Name, string Action, IReadOnlyDictionary<string, string> Settings, bool IsBuiltIn = false);

/// <summary>Where the kerbals a Job needs must be.</summary>
public enum JobPlace
{
    /// <summary>On duty at the station or base the Job is done at.</summary>
    Place,

    /// <summary>On duty aboard the craft the Job is done with.</summary>
    Craft,

    /// <summary>On duty anywhere in the sphere of influence it's done in.</summary>
    Soi,
}

/// <summary>When a Job's need is checked.</summary>
public enum JobWhen
{
    Start,

    /// <summary>All the way through: the work pauses while it isn't met.</summary>
    Throughout,
}

/// <summary>
/// One rule of Kerbal Resources for a Job: a row of <c>job_needs</c>. A Job with none can be done with nobody on duty.
/// </summary>
/// <param name="Trait">"Engineer", "Pilot"…; "" for any.</param>
/// <param name="Title">The end of their title on duty ("Traffic Controller"); "" for any.</param>
/// <param name="CheckedBy">"" for Kerbal Resources' own check, or the add-on that checks it itself ("traffic": the rules in docs/TRAFFIC-CONTROLLER.md).</param>
public sealed record JobNeed(string Id, string JobId, int Count, string Trait, string Title, JobPlace Place, JobWhen When, bool Enabled = true, string CheckedBy = "");

/// <summary>A routine of steps the Dispatcher runs through (docs/DISPATCHER.md).</summary>
public sealed record Automation(long Id, string Name, bool Repeats, bool AskBeforeTrips, IReadOnlyList<AutomationStep> Steps);

/// <summary>
/// One step: a Job, the craft that does it and the place it's done at (save ids, with the names they had then), the
/// Job's settings for this step, and any conditions beyond the Job's own.
/// </summary>
public sealed record AutomationStep(string JobId, string CraftId, string CraftName, string PlaceId, string PlaceName,
    IReadOnlyDictionary<string, string> Settings, IReadOnlyList<StepCondition> Conditions);

/// <summary>
/// A condition on a step: what it decides (<see cref="StepIf"/>'s If, Same or Else: whether the step is done this time round),
/// its kind, and that kind's values.
/// </summary>
public sealed record StepCondition(string Decides, string Kind, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// Whether a step is done this time round, asked once when its turn comes. A step with an If may be followed by steps under
/// the same If, then by steps done otherwise. docs/DISPATCHER.md "If and Otherwise".
/// </summary>
/// <param name="When"><see cref="Always"/>, <see cref="If"/>, <see cref="Same"/> or <see cref="Else"/>.</param>
/// <param name="Kind">What an If looks at: one of <see cref="Kinds"/>.</param>
/// <param name="Or">Another If that will do in its place, and so on; null for none.</param>
public sealed record StepIf(string When, string Kind = "", double Value = 0, StepIf? Or = null)
{
    public const string Always = "", If = "if", Same = "same", Else = "else";

    /// <summary>What a condition after the first decides (<see cref="StepCondition.Decides"/>): the If holds when it does, too.</summary>
    private const string OrToo = "or";

    /// <summary>The If and those joined to it by "or"; just itself for the other choices.</summary>
    public IEnumerable<StepIf> Any
    {
        get
        {
            for (var t = this; t is not null; t = When == If ? t.Or : null) yield return t;
        }
    }

    /// <summary>One If of several, any of which will do.</summary>
    public static StepIf AnyOf(IEnumerable<(string Kind, double Value)> tests) =>
        tests.Reverse().Aggregate((StepIf?)null, (rest, t) => new StepIf(If, t.Kind, t.Value, rest)) ?? new StepIf(Always);

    /// <summary>What an If can look at; the add-on's RunLogic.Holds knows the same.</summary>
    public const string DvOver = "dv-over", DvUnder = "dv-under", MonoOver = "mono-over", MonoUnder = "mono-under", PadFree = "pad-free", Debris = "debris", CargoOver = "cargo-over";

    /// <summary>Each kind, in words, and the unit of its number ("" for none).</summary>
    public static readonly IReadOnlyList<(string Kind, string Text, string Unit)> Kinds =
    [
        (DvOver, "the ship has over", "m/s"), (DvUnder, "the ship has under", "m/s"),
        (MonoOver, "the ship has mono over", "units"), (MonoUnder, "the ship has mono under", "units"),
        (CargoOver, "the cargo tanks are over", "% full"),
        (PadFree, "the pad is free", ""), (Debris, "there's debris to clean up", ""),
    ];

    public static StepIf Of(AutomationStep step) =>
        step.Conditions.FirstOrDefault(c => c.Decides is If or Same or Else) is not { } c ? new StepIf(Always)
        : c.Decides == If ? AnyOf(step.Conditions.Where(o => o == c || o.Decides == OrToo).Select(o => (o.Kind, Number(o))))
        : new StepIf(c.Decides);

    private static double Number(StepCondition c) => double.TryParse(c.Values.GetValueOrDefault("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;

    public IReadOnlyList<StepCondition> ToConditions() => When == Always ? []
        : Any.Select((t, i) => new StepCondition(i == 0 ? When : OrToo, When == If ? t.Kind : "",
            When == If && t.HasValue ? new Dictionary<string, string> { ["value"] = t.Value.ToString("0.###", CultureInfo.InvariantCulture) } : [])).ToList();

    public bool HasValue => Kinds.Any(k => k.Kind == Kind && k.Unit.Length > 0);

    /// <summary>"If the ship has under 500 m/s or the pad is free", "Under the same If", "Otherwise"; "" for always.</summary>
    public string Text => When switch
    {
        If => "If " + string.Join(" or ", Any.Select(t => t.Asks)),
        Same => "Under the same If",
        Else => "Otherwise",
        _ => "",
    };

    private string Asks => Kinds.FirstOrDefault(k => k.Kind == Kind) is { Text: not null } k ? k.Text + (k.Unit.Length > 0 ? $" {Value.ToString("0.###", CultureInfo.CurrentCulture)}{(k.Unit[0] == '%' ? "" : " ")}{k.Unit}" : "") : Kind;
}

/// <summary>
/// What an action can be in an automation: the only thing about a Job the step editor has to know beyond its row, so a new
/// Job with one of these actions shows up there by itself.
/// </summary>
public static class JobActions
{
    public const string Refuel = "refuel", Rendezvous = "rendezvous", Land = "land", CleanUp = "sweep";

    public static bool InAutomations(string action) => action is Refuel or Rendezvous or Land or CleanUp;
}

/// <summary>The Jobs every save has, and the needs they come with.</summary>
public static class BuiltInJobs
{
    public const string MakeFuel = "make-fuel", Refuel = "refuel", Rendezvous = "rendezvous", CleanUp = "clean-up", LiftOff = "lift-off", Burn = "burn", Dock = "dock", Undock = "undock", Land = "land";

    /// <summary>The needs Traffic Control checks itself (<see cref="JobNeed.CheckedBy"/>).</summary>
    public const string Traffic = "traffic";

    private static DispatchJob Job(string id, string name, string? action = null) => new(id, name, action ?? id, new Dictionary<string, string>(), true);

    public static readonly IReadOnlyList<DispatchJob> All =
    [
        Job(Refuel, "Refuel"), Job(Rendezvous, "Rendezvous"), Job(Land, "Land at"), Job(CleanUp, "Clean up debris", JobActions.CleanUp),
        Job(MakeFuel, "Make fuel"), Job(LiftOff, "Lift off"), Job(Burn, "Make a burn"), Job(Dock, "Dock"), Job(Undock, "Undock"),
    ];

    /// <summary>Only what the game asks for today. Refueling needs nobody.</summary>
    public static readonly IReadOnlyList<JobNeed> Needs =
    [
        new("burn-traffic", Burn, 1, "", "Traffic Controller", JobPlace.Soi, JobWhen.Start, true, Traffic),
        new("dock-traffic", Dock, 1, "", "Traffic Controller", JobPlace.Place, JobWhen.Start, true, Traffic),
        new("undock-traffic", Undock, 1, "", "Traffic Controller", JobPlace.Place, JobWhen.Start, true, Traffic),
    ];
}
