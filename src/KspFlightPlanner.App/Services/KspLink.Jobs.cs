using KRPC.Client;
using KspFlightPlanner.Core.Dispatch;

namespace KspFlightPlanner.App.Services;

/// <summary>The planner's Jobs and rules, sent to its add-on ("PlannerJobs", mod/…/Jobs), docs/DISPATCHER.md.</summary>
public sealed partial class KspLink
{
    private const string JobsService = "PlannerJobs";

    /// <summary>The stamp of the Jobs the game has: "" for none yet, null in a scene the add-on doesn't run in. Throws RPCException when the add-on is older than the call.</summary>
    public async Task<string?> JobsStampAsync() =>
        await CallAsync(c => (string)Encoder.Decode(c.Invoke(JobsService, "Stamp", []), typeof(string), c)) is var stamp and not "-" ? stamp : null;

    public Task SendJobsAsync(JobSheet sheet) =>
        CallAsync(c =>
        {
            c.Invoke(JobsService, "SetJobs", [Encoder.Encode(sheet.Stamp, typeof(string)), Encoder.Encode(sheet.Lines.ToList(), typeof(IList<string>))]);
            return true;
        });
}
