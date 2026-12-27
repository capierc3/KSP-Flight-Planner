using System;
using System.Collections.Generic;
using System.Linq;
using KSP.UI.Screens;
using KspFlightPlanner.Dispatcher;
using KspFlightPlanner.Traffic;
using UnityEngine;

namespace KspFlightPlanner.Refueler
{
    /// <summary>
    /// The Refueler window, in flight: its own button on KSP's toolbar, apart from the Traffic Controller window. For the stack
    /// you're flying, or another station or base picked at the top, it lists each docked vessel with a tick for "station tank" (whose fuel is the station's), and moves
    /// fuel between one docked craft and those station tanks, either way, started and stopped by hand (<see cref="RefuelerView"/>).
    /// Other craft docked at the station are left alone. Unloading stops by itself when the craft is down to the Δv you said
    /// to keep. The pump runs in <see cref="RefuelerScenario"/>, so it carries on when you fly something else or leave the
    /// scene; the Station window has the same controls in the tracking station and at the space centre.
    /// docs/TRAFFIC-CONTROLLER.md, "Fuel transfer and RCS balance".
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class RefuelerPanel : MonoBehaviour
    {
        private ApplicationLauncherButton _button;
        private Texture2D _icon;
        private bool _open;
        private Rect _window = new Rect(Screen.width - 940, 80, 440, 380);
        private Vector2 _scroll;
        private bool _resizing;

        // The station shown: 0 for the one you're at. The places to pick from, read now and then on layout events only, so a
        // frame's layout and repaint draw the same rows.
        private uint _picked;
        private bool _picking;
        private uint _flying;
        private List<KeyValuePair<uint, string>> _places = new List<KeyValuePair<uint, string>>();
        private float _nextPlaces;

        // The controls, shared with the Station window; the pumping itself runs in RefuelerScenario.
        private readonly RefuelerView _view = new RefuelerView();

        private void Start()
        {
            _icon = MakeIcon();
            if (ApplicationLauncher.Ready) AddButton();
            else GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (_button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(_button);
            if (_icon != null) Destroy(_icon);
            _view.Dispose();
        }

        private void AddButton()
        {
            if (_button != null || ApplicationLauncher.Instance == null) return;
            _button = ApplicationLauncher.Instance.AddModApplication(() => _open = true, () => _open = false, null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW, _icon);
        }

        private void OnGUI()
        {
            if (!_open) return;
            GUI.skin = null;
            PanelWindow.FollowResize(ref _window, ref _resizing);
            _window = GUILayout.Window(GetInstanceID(), _window, DrawWindow, "Refueler", GUILayout.Width(_window.width), GUILayout.Height(_window.height));
        }

        private void DrawWindow(int id)
        {
            var stack = FlightGlobals.ActiveVessel;
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            // Standing on a landing pad: the base's controls, this craft among them.
            var home = stack == null ? 0 : LandingPad.Pads.BaseUnder(stack.persistentId);
            var here = home != 0 ? home : stack != null ? stack.persistentId : 0;
            DrawPicker(here);
            var shown = _picked != 0 ? _picked : here;
            DispatcherStrip.Draw(false, shown);
            if (shown == 0) GUILayout.Label("Not flying a vessel: pick a station above.");
            else _view.Draw(shown);
            GUILayout.EndScrollView();
            if (PanelWindow.CloseButton()) _button?.SetFalse();
            PanelWindow.Grip(_window, ref _resizing);
            GUI.DragWindow();
        }

        /// <summary>The station or base shown, and a list to pick another from: every station and base with a pad, and wherever fuel is being pumped.</summary>
        private void DrawPicker(uint here)
        {
            if (Event.current.type == EventType.Layout)
            {
                // Flying something else: back to where you are.
                if (_flying != here)
                {
                    _flying = here;
                    _picked = 0;
                    _nextPlaces = 0;
                }
                if (Time.realtimeSinceStartup >= _nextPlaces)
                {
                    _nextPlaces = Time.realtimeSinceStartup + 1;
                    _places = StationView.All();
                    foreach (var job in RefuelerScenario.Instance?.Jobs ?? new List<PumpJob>())
                        if (_places.All(p => p.Key != job.StackId)) _places.Add(new KeyValuePair<uint, string>(job.StackId, job.StackName));
                    _places.RemoveAll(p => p.Key == here);
                    if (_picked != 0 && _places.All(p => p.Key != _picked)) _picked = 0;
                }
            }
            var name = _picked == 0 ? "where you are" : _places.Where(p => p.Key == _picked).Select(p => p.Value).FirstOrDefault() ?? "";
            if (GUILayout.Button((_picking ? "▼ " : "▶ ") + "Station: " + name)) _picking = !_picking;
            if (!_picking) return;
            GUILayout.BeginVertical(GUI.skin.box);
            if (GUILayout.Toggle(_picked == 0, "Where you are" + Pumping(here), GUI.skin.button) && _picked != 0) Pick(0);
            foreach (var p in _places)
                if (GUILayout.Toggle(_picked == p.Key, p.Value + Pumping(p.Key), GUI.skin.button) && _picked != p.Key) Pick(p.Key);
            GUILayout.EndVertical();
        }

        /// <summary>Shown from the next frame on: this one's rows are laid out already.</summary>
        private void Pick(uint id)
        {
            _picked = id;
            _picking = false;
            _scroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }

        private static string Pumping(uint id) => RefuelerScenario.Instance?.JobsAt(id).Any() == true ? "  (pumping)" : "";

        /// <summary>A plain toolbar icon drawn in code: a fuel drop, in KSP's green.</summary>
        private static Texture2D MakeIcon()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0, 0, 0, 0);
            var green = new Color(0.55f, 0.9f, 0.35f, 1);
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                // A round bottom (circle at y = 14) with a point on top (y = 32); texture rows count up from the bottom.
                var dx = x - 19f;
                var round = dx * dx + (y - 14f) * (y - 14f) <= 81f;
                var point = y >= 14 && y <= 32 && Math.Abs(dx) <= 9f * (32 - y) / 18f;
                tex.SetPixel(x, y, round || point ? green : clear);
            }
            tex.Apply();
            return tex;
        }
    }
}
