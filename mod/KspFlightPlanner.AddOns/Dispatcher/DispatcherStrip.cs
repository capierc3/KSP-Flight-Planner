using System.Collections.Generic;
using System.Linq;
using KspFlightPlanner.Refueler;
using UnityEngine;

namespace KspFlightPlanner.Dispatcher
{
    /// <summary>
    /// The planner's automations in the game's own windows (docs/DISPATCHER.md "In the game"): one at a pumping step shows in
    /// the Refueler window at its station, one whose trip is still being planned, or needs the player, in the Traffic Controller window, with
    /// how long it has left and the button that answers it. Once it flies, its trip is in that window's list like any other. Everything else about them is in the planner.
    /// </summary>
    internal static class DispatcherStrip
    {
        private sealed class Row
        {
            internal string Id, Title, Text, Time, Button, ButtonText;
        }

        // Read on layout events only, so a frame's layout and repaint draw the same rows; one list for each window.
        private static readonly Dictionary<bool, List<Row>> Rows = new Dictionary<bool, List<Row>>();
        private static GUIStyle _rich;

        /// <param name="trips">Automations at a trip; false: at a pumping step.</param>
        /// <param name="placeId">Only those at this station (0: all).</param>
        internal static void Draw(bool trips, uint placeId = 0)
        {
            var scenario = DispatcherScenario.Instance;
            if (scenario == null) return;
            if (Event.current.type == EventType.Layout) Rows[trips] = Read(scenario, trips, placeId);
            if (!Rows.TryGetValue(trips, out var rows)) return;
            if (_rich == null) _rich = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            foreach (var row in rows)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label("<b>" + row.Title + "</b>", _rich);
                GUILayout.Label(row.Text, _rich);
                GUILayout.Label(row.Time, _rich);
                if (row.Button.Length > 0 && GUILayout.Button(row.ButtonText))
                {
                    var why = DispatcherService.Press(row.Id, row.Button, 0);
                    if (why.Length > 0) ScreenMessages.PostScreenMessage(why, 6f, ScreenMessageStyle.UPPER_CENTER);
                }
                GUILayout.EndVertical();
            }
        }

        private static List<Row> Read(DispatcherScenario scenario, bool trips, uint placeId)
        {
            var list = new List<Row>();
            foreach (var pair in scenario.Under(trips))
            {
                var auto = pair.Key;
                var run = pair.Value;
                var step = auto.Steps[run.Step];
                if (placeId != 0 && step.PlaceId != placeId) continue;
                var now = scenario.NowOf(auto.Id);
                var time = now.Times != null && run.Step < now.Times.Length ? now.Times[run.Step] : null;
                if (trips && run.TripSeen && now.Verdict?.State == StepState.Working) continue; // flying: listed as any other trip
                var blocked = run.Alerts.Where(a => a.Active && a.Level == AlertLevel.Blocked).ToList();
                var ask = blocked.Any(a => a.Key == "ask");
                list.Add(new Row
                {
                    Id = auto.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Title = auto.Name + ", step " + (run.Step + 1) + " of " + auto.Steps.Count + ": " + DispatcherScenario.NameOf(step),
                    Text = now.Verdict?.Text ?? "looking",
                    Time = time == null || double.IsNaN(time.TakesS) ? "Time left: not known yet" : "Time left: about " + RefuelerScenario.Span(time.TakesS) + ", done " + KSPUtil.dateTimeFormatter.PrintDateCompact(time.EndUt, true, true),
                    // A departure without a controller is answered in its own box and in the planner.
                    Button = ask ? "go" : blocked.Count > 0 && blocked.All(a => a.Key != "approval") ? "carryon" : "",
                    ButtonText = ask ? "Fly it in the background" : "Carry on",
                });
            }
            return list;
        }
    }
}
