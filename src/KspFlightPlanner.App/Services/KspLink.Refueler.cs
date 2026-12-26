using KRPC.Client;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.Services;

/// <summary>The Refueler's calls to the planner's add-on ("PlannerRefueler", mod/…/Refueler), docs/VESSELS.md "Refuelling from the app".</summary>
public sealed partial class KspLink
{
    private const string RefuelerService = "PlannerRefueler";

    /// <summary>A docked stack's fuel by its save id; null when it isn't in the game. Throws RPCException when the add-on is older than the call.</summary>
    public async Task<RefuelStack?> RefuelStackAsync(string stackId) =>
        RefuelStack.Parse(await CallAsync(c => Refueler<IList<string>>(c, "Stack", stackId)));

    /// <summary>
    /// Starts filling (or unloading, down to <paramref name="keepDv"/> and leaving <paramref name="keepMono"/> units of
    /// monopropellant for its RCS) a craft docked at the stack. Returns "" when started, else why not.
    /// </summary>
    public Task<string> StartRefuelAsync(string stackId, string craft, bool unload, double keepDv, double keepMono) =>
        CallAsync(c => Refueler<string>(c, "StartKeeping", stackId, craft, unload, keepDv, keepMono));

    /// <summary>Stops one craft's fill or unload at the stack; others there carry on.</summary>
    public Task<bool> StopRefuelAsync(string stackId, string craft) => CallAsync(c => Refueler<bool>(c, "StopCraft", stackId, craft));

    /// <summary>The player's say on a docked vessel for the Refueler: true station tank, false craft, null the rule.</summary>
    public Task SetRefuelMarkAsync(string name, bool? station) =>
        CallAsync(c =>
        {
            c.Invoke(RefuelerService, "SetMark", [Encoder.Encode(name, typeof(string)), Encoder.Encode(station switch { true => 1, false => 0, null => -1 }, typeof(int))]);
            return true;
        });

    private static T Refueler<T>(Connection c, string procedure, params object[] args)
    {
        var encoded = args.Select(a => Encoder.Encode(a, a.GetType())).ToList();
        return (T)Encoder.Decode(c.Invoke(RefuelerService, procedure, encoded), typeof(T), c);
    }
}
