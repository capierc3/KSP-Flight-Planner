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

    private static T Crew<T>(Connection c, string procedure, params object[] args)
    {
        var encoded = args.Select(a => Encoder.Encode(a, a.GetType())).ToList();
        return (T)Encoder.Decode(c.Invoke(CrewService, procedure, encoded), typeof(T), c);
    }
}
