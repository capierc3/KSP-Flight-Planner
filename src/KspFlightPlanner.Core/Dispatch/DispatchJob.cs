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

/// <summary>An extra condition on a step: what it decides ("start", "done" or "alert"), its kind, and that kind's values.</summary>
public sealed record StepCondition(string Decides, string Kind, IReadOnlyDictionary<string, string> Values);

/// <summary>The Jobs every save has, and the needs they come with.</summary>
public static class BuiltInJobs
{
    public const string MakeFuel = "make-fuel", Fill = "fill", Unload = "unload", LiftOff = "lift-off", Burn = "burn", Dock = "dock", Undock = "undock", Land = "land";

    /// <summary>The needs Traffic Control checks itself (<see cref="JobNeed.CheckedBy"/>).</summary>
    public const string Traffic = "traffic";

    private static DispatchJob Job(string id, string name) => new(id, name, id, new Dictionary<string, string>(), true);

    public static readonly IReadOnlyList<DispatchJob> All =
    [
        Job(MakeFuel, "Make fuel"), Job(Fill, "Fill"), Job(Unload, "Unload"), Job(LiftOff, "Lift off"),
        Job(Burn, "Make a burn"), Job(Dock, "Dock"), Job(Undock, "Undock"), Job(Land, "Land"),
    ];

    /// <summary>Only what the game asks for today. Filling and unloading need nobody.</summary>
    public static readonly IReadOnlyList<JobNeed> Needs =
    [
        new("burn-traffic", Burn, 1, "", "Traffic Controller", JobPlace.Soi, JobWhen.Start, true, Traffic),
        new("dock-traffic", Dock, 1, "", "Traffic Controller", JobPlace.Place, JobWhen.Start, true, Traffic),
        new("undock-traffic", Undock, 1, "", "Traffic Controller", JobPlace.Place, JobWhen.Start, true, Traffic),
    ];
}
