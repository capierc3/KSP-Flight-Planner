using KRPC.Client;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.Services;

/// <summary>Kerbin Resources' calls to the planner's add-on ("PlannerCrew", mod/…/KerbinResources), docs/KERBIN-RESOURCES.md.</summary>
public sealed partial class KspLink
{
    private const string CrewService = "PlannerCrew";

    /// <summary>
    /// Who sits where aboard a craft or docked stack, by its save id, as the game has it now; empty when it isn't in the
    /// game. Throws RPCException when the add-on is older than the call.
    /// </summary>
    public async Task<IReadOnlyList<CrewPart>> CrewAboardAsync(string vesselId) =>
        CrewAboard.Parse(await CallAsync(c => Crew<IList<string>>(c, "Aboard", vesselId)));

    /// <summary>Moves a kerbal into another part of the craft they're aboard (a docked stack counts as one). Returns "" when done, else why not.</summary>
    public Task<string> MoveCrewAsync(string vesselId, string kerbal, string toPartId) =>
        CallAsync(c => Crew<string>(c, "MoveCrew", vesselId, kerbal, toPartId));

    /// <summary>Every kerbal on the roster with where they sit and their duty (PlannerCrew.Roster).</summary>
    public async Task<IReadOnlyList<RosterKerbal>> RosterAsync() =>
        CrewRoster.Parse(await CallAsync(c => Crew<IList<string>>(c, "Roster")));

    /// <summary>One kerbal's file (PlannerCrew.Kerbal): the data card, duty, trips, flights, shifts, routes; null when there's no such kerbal.</summary>
    public async Task<KerbalFile?> KerbalFileAsync(string name) =>
        CrewRoster.ParseFile(name, await CallAsync(c => Crew<IList<string>>(c, "Kerbal", name)));

    /// <summary>The calendar's week now (PlannerCrew.Week); null when it can't be read.</summary>
    public async Task<CalendarWeek?> WeekAsync() =>
        CrewRoster.ParseWeek(await CallAsync(c => Crew<IList<string>>(c, "Week")));

    /// <summary>Puts a kerbal on duty where they are now (KSC or their craft). Returns "" when done, else why not.</summary>
    public Task<string> PutOnDutyAsync(string kerbal) => CallAsync(c => Crew<string>(c, "PutOnDuty", kerbal));

    /// <summary>Takes a kerbal off duty.</summary>
    public Task TakeOffDutyAsync(string kerbal) => CallAsync(c =>
    {
        c.Invoke(CrewService, "TakeOffDuty", [Encoder.Encode(kerbal, typeof(string))]);
        return true;
    });

    /// <summary>The shift settings and every post's rota (PlannerCrew.Rotas).</summary>
    public async Task<ShiftRotas> RotasAsync() =>
        ShiftRotaPlanner.Parse(await CallAsync(c => Crew<IList<string>>(c, "Rotas")));

    /// <summary>The agency calendar (PlannerCrew.CalendarInfo).</summary>
    public async Task<KerbinCalendar> CalendarAsync() =>
        KerbinCalendar.Parse(await CallAsync(c => Crew<IList<string>>(c, "CalendarInfo")));

    /// <summary>Replaces one post's rota (PlannerCrew.SetRota). Returns "" when done, else why not.</summary>
    public Task<string> SetRotaAsync(string postId, string postName, IReadOnlyList<RotaSlot> slots) =>
        CallAsync(c => Crew<string>(c, "SetRota", postId, postName, ShiftRotaPlanner.ToLines(slots).ToList()));

    private static T Crew<T>(Connection c, string procedure, params object[] args)
    {
        var encoded = args.Select(a => Encoder.Encode(a, a.GetType())).ToList();
        return (T)Encoder.Decode(c.Invoke(CrewService, procedure, encoded), typeof(T), c);
    }
}
