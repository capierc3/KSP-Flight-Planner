namespace KspFlightPlanner.Core.Ksp;

/// <summary>Where a seat is, for the jobs Kerbin Resources gives there.</summary>
public enum SeatPlace
{
    /// <summary>A station's own parts (core and modules): its post.</summary>
    Station,

    /// <summary>A ship docked to a station: its own seats, not the station's.</summary>
    DockedShip,

    /// <summary>A craft that isn't a station (a ship, lander, base on its own).</summary>
    Craft,
}

/// <summary>A job a seat can be worked from, and the trait it needs.</summary>
public sealed record SeatJob(string Title, string Trait);

/// <summary>What a seat says about the kerbal in it: a warning (they can't do this seat's job) or a hint (a better seat).</summary>
public sealed record SeatAdvice(string Text, bool IsWarning);

/// <summary>
/// The jobs each seat can be worked from, as the planner's add-on gives them today (docs/KERBIN-RESOURCES.md "Who gets
/// which job" and "Where they have to sit"; the add-on's CrewRules.JobOf and SurveyRoles.JobOf):
/// <list type="bullet">
/// <item>A command part (cupola, pod, cockpit) of a station's own parts: Traffic Controller, for a pilot. In a ship (docked or
/// not) or any other craft: Shuttle pilot, for a pilot.</item>
/// <item>A research lab, anywhere but a docked ship: Science Officer (a scientist) and Survey Engineer (an engineer; it also
/// needs a scanner aboard or on a linked probe).</item>
/// <item>Any other seat (a hitchhiker can, a habitat): no job.</item>
/// </list>
/// A kerbal on duty in a seat with no job for their trait shows as Awaiting orders in the game.
/// </summary>
public static class SeatJobs
{
    public const string Pilot = "Pilot", Scientist = "Scientist", Engineer = "Engineer", Tourist = "Tourist";

    public static readonly SeatJob TrafficController = new("Traffic Controller", Pilot);
    public static readonly SeatJob ShuttlePilot = new("Shuttle pilot", Pilot);
    public static readonly SeatJob ScienceOfficer = new("Science Officer", Scientist);
    public static readonly SeatJob SurveyEngineer = new("Survey Engineer", Engineer);

    /// <summary>The jobs a seat in this part can be worked from.</summary>
    public static IReadOnlyList<SeatJob> For(CrewPart part, SeatPlace place)
    {
        var jobs = new List<SeatJob>();
        if (part.Command) jobs.Add(place == SeatPlace.Station ? TrafficController : ShuttlePilot);
        if (part.Lab && place != SeatPlace.DockedShip)
        {
            jobs.Add(ScienceOfficer);
            jobs.Add(SurveyEngineer);
        }
        return jobs;
    }

    /// <summary>
    /// What to say about <paramref name="kerbal"/> in a seat of <paramref name="part"/>: a warning when the seat has jobs
    /// and none is for their trait, a hint when they'd have a job in another kind of seat aboard (<paramref name="others"/>,
    /// the other parts of the same craft or stack with their places). Null when there's nothing to say.
    /// </summary>
    public static SeatAdvice? Advice(AboardKerbal kerbal, CrewPart part, SeatPlace place, IEnumerable<(CrewPart Part, SeatPlace Place)> others)
    {
        var jobs = For(part, place);
        var trait = kerbal.Trait;
        if (trait.Length == 0) return null; // not in the roster read: nothing to go on
        if (jobs.Any(j => j.Trait == trait)) return null;
        if (jobs.Count > 0)
            return new SeatAdvice(trait == Tourist
                ? $"A tourist: not trained for {Titles(jobs)}."
                : $"Not trained for {Titles(jobs)}: that needs a {Traits(jobs)}.", true);
        // A seat with no job: say where their trait would have one.
        var better = others.Where(o => o.Part.PartId != part.PartId)
            .SelectMany(o => For(o.Part, o.Place).Where(j => j.Trait == trait).Select(j => (o.Part, Job: j)))
            .FirstOrDefault();
        return better.Job is null ? null : new SeatAdvice($"No job in this seat: move to {better.Part.Title} to work as {better.Job.Title}.", false);
    }

    private static string Titles(IEnumerable<SeatJob> jobs) => Join(jobs.Select(j => j.Title).ToList(), "or");

    private static string Traits(IEnumerable<SeatJob> jobs) => Join(jobs.Select(j => j.Trait.ToLowerInvariant()).Distinct().ToList(), "or");

    private static string Join(IReadOnlyList<string> items, string last) =>
        items.Count <= 1 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + $" {last} " + items[^1];
}
