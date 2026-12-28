using KRPC.Client;
using KspFlightPlanner.Core.Dispatch;

namespace KspFlightPlanner.App.Services;

/// <summary>The Dispatcher's calls to the planner's add-on ("PlannerDispatcher", mod/…/Dispatcher), docs/DISPATCHER.md.</summary>
public sealed partial class KspLink
{
    private const string DispatcherService = "PlannerDispatcher";

    /// <summary>The stamp of the automations the game has: "" for none yet, null in a scene the add-on doesn't run in. Throws RPCException when the add-on is older than the call.</summary>
    public async Task<string?> AutomationsStampAsync() => await CallAsync(c => Dispatcher<string>(c, "Stamp")) is var stamp and not "-" ? stamp : null;

    public Task<int> SendAutomationsAsync(AutomationSheet sheet) => CallAsync(c => Dispatcher<int>(c, "SetAutomations", sheet.Stamp, (IList<string>)sheet.Lines.ToList()));

    /// <summary>How each automation is going.</summary>
    public Task<IReadOnlyList<RunStatus>> AutomationStatusAsync() => CallAsync(c => RunStatus.Parse(Dispatcher<IList<string>>(c, "Status")));

    /// <summary>One of the Dispatcher's buttons (DispatcherService.Press). Returns "" or why not.</summary>
    public Task<string> PressAutomationAsync(long automationId, string button, int step = 0) => CallAsync(c => Dispatcher<string>(c, "Press", Id(automationId), button, step));

    /// <summary>The trips to plan now; asking also tells the game the planner is there.</summary>
    public Task<IReadOnlyList<TripRequest>> TripRequestsAsync() =>
        CallAsync<IReadOnlyList<TripRequest>>(c => Dispatcher<IList<string>>(c, "Requests").Select(TripRequest.Parse).OfType<TripRequest>().ToList());

    /// <summary>Asks to start the trip planned for a request: "" to go ahead, else why not.</summary>
    public Task<string> ClaimTripAsync(TripRequest r) => CallAsync(c => Dispatcher<string>(c, "Claim", r.AutomationId, r.Token));

    public Task TripStartedAsync(TripRequest r) => Tell("Started", r.AutomationId, r.Token);

    public Task TripProposedAsync(TripRequest r, string text, double goodTillUt) => Tell("Proposed", r.AutomationId, r.Token, text, goodTillUt);

    public Task TripProblemAsync(TripRequest r, string why) => Tell("Problem", r.AutomationId, r.Token, why);

    /// <summary>When the trip proposed or started should be over.</summary>
    public Task TripExpectAsync(TripRequest r, double endUt) => Tell("Expect", r.AutomationId, r.Token, endUt);

    /// <summary>The debris an automation's sweeper could clean up now, as the game has it.</summary>
    public Task<IReadOnlyList<DebrisPiece>> DebrisToSweepAsync(TripRequest r) =>
        CallAsync<IReadOnlyList<DebrisPiece>>(c => Dispatcher<IList<string>>(c, "Debris", r.AutomationId).Select(DebrisPiece.Parse).OfType<DebrisPiece>()
            .Select(d => d with { Name = d.Name.Length > 0 ? d.Name : "debris" }).ToList());

    /// <summary>Trips to come whose length the game would like to know: the step (from 0) is the token, and Now is when it should begin.</summary>
    public Task<IReadOnlyList<TripRequest>> TripForecastRequestsAsync() =>
        CallAsync<IReadOnlyList<TripRequest>>(c => Dispatcher<IList<string>>(c, "ForecastRequests").Select(TripRequest.Parse).OfType<TripRequest>().ToList());

    /// <summary>The answer: over at <paramref name="endUt"/>, or 0 when it can't be worked out.</summary>
    public Task TripForecastAsync(TripRequest r, double endUt) => Tell("Forecast", r.AutomationId, r.Token, r.Now, endUt);

    private static string Id(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Task Tell(string procedure, params object[] args) => CallAsync(c =>
    {
        c.Invoke(DispatcherService, procedure, Encoded(args));
        return true;
    });

    private static List<Google.Protobuf.ByteString> Encoded(object[] args) =>
        args.Select(a => Encoder.Encode(a, a is IList<string> ? typeof(IList<string>) : a.GetType())).ToList();

    private static T Dispatcher<T>(Connection c, string procedure, params object[] args) => (T)Encoder.Decode(c.Invoke(DispatcherService, procedure, Encoded(args)), typeof(T), c);
}
