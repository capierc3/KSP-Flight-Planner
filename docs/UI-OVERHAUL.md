# UI overhaul: four workspaces, programs and multi-ship missions

Status: **phase 1 committed** on `ui-workspaces` (0.3.8); **phases 2–5 and 7 built** on
`mission-data` (0.3.9, stacked on phase 1, committed 42409ff); **phase 6 built** on `craft-sheet` (0.3.10, stacked on
`mission-data`, uncommitted). All wait for an in-game test. Plan written 2026-12-11.

Mockups (private design canvas): https://claude.ai/artifact/6n8STMg4hFSxPz5kovKREZ — Mission Control, Mission
Planning (program + multi-ship mission), Flight (one mission, several vessels), Engineering, Layouts, and
Mission Planning built from an existing save.

## Why

The app grew one feature at a time into 36 dockable panes (`App/Panes.cs`) split only into **Plan** and **Fly**.
The menus group panes by kind (Mission / Craft / Places / Flying, plus a mixed *Tools* menu), not by the job
you're doing. Agency work is scattered: the debris sweep is inside *From here*, relay keeping is inside *Relay
groups*, survey and science are *Tools* tabs, and haulers, crew duty and the refueler only have in-game windows.
Some panes depend on each other or repeat each other: *Calculators* switches its inputs to match the last tool
you looked at, Vessel and Engineering show the same stage table, and the Mission pane both builds the route
and starts flights.

A mission today is one route flown by one ship (`MissionDefinition` in `Core/MissionPlan.cs`: stops, phases,
legs, one `DesignPath`). That can't describe a program of numbered missions, several ships docking into one,
a shuttle releasing relays, or a mission that was already part-flown before the planner knew about it.

## What we decided

- **Four workspaces**, switched by buttons at top right (like Plan / Fly today), Ctrl+1…4:
  - **Mission Control**: the overseer desk. Programs and missions by status, the fleet, operations (haulers,
    sweeps, relay keeping, survey and science duty), what's coming up, alerts. It sends you to the other
    workspaces; it doesn't edit anything in depth.
  - **Engineering**: designs and vessels taken apart (stages, Δv, power, comms, parts and tech), checked
    against a mission's needs.
  - **Mission Planning**: programs and missions, edited step by step. Each leg's planner (transfer,
    rendezvous, deploy, landing) opens inside the step.
  - **Flight**: flying a mission's vessels, or a quick flight with no mission.
- **Docking stays.** Each workspace has a designed default layout. You can drag panes, float them onto
  another monitor and save named layouts (e.g. "Two-monitor planning": mission editor on screen 1; Vessels,
  Locations and Transfer windows on screen 2).
- **Look:** a rugged Windows tool, like Visual Studio or a NASA console: dock panes with title bars, document
  tabs, dense label/value rows, monospace numbers, square corners, the current dark theme and green accent.
  No soft cards or pill chips.
- **Programs → numbered missions** (Jool Exploration: JE I, JE II, JE III…). A mission can need earlier ones
  done first.
- **A mission has several vessels**, and every step says which one flies it. Step kinds: leg (transfer,
  rendezvous, land…), **dock** (merge into a named stack whose Δv comes from all its parts), **undock /
  release** (split), **task** (EVA, crew transfer, experiment: no Δv).
- **Flight with several vessels:** vessel cards, each with its next burn. "Switch KSP to…" moves the game to
  that vessel; "Fly it in the background" hands a released craft to the add-on. One mission clock lists every
  vessel's next events, and time warp stops before any of them.
- **Quick flights** (no mission) stay fully supported and can be saved as a mission afterwards.
- **Existing saves, with full control.** Missions can be built after the fact. You link vessels from the save,
  set state, start date and number by hand, write the steps and tick what's done. Ticked steps show as
  "marked by you", unlike steps flown through the planner. Past missions can be added to a program as done
  records, or a mission can **start from now** (from the vessels as they are). "Suggest from save" only offers
  ticks for you to accept; nothing is filled in on its own.

## Phases

Each phase is its own branch off `develop` (patch bump per branch, as usual), leaves a working app, is checked
in the UI sandbox, then tested by you in the game before it's committed. The whole overhaul is a candidate for
the next minor version at its `develop` merge (your call).

### Phase 1: workspaces and the window (no new features)

Goal: the four workspaces exist, every current pane has a home in one of them, and layouts can be saved. All
features work as they do now.

1. **Workspaces instead of modes.** `WorkMode { Plan, Fly }` (`App/Panes.cs`) becomes
   `Workspace { MissionControl, Engineering, MissionPlanning, Flight }`. `PaneInfo.Modes` becomes `Home` (the
   workspace it's listed under and opens in by default). Any pane can still be opened in any workspace from the
   Window menu. Pane ids stay the same, because saved layouts store them.
2. **Where today's panes go** (their home; shared panes can be opened anywhere):

   | Workspace | Panes |
   |---|---|
   | Mission Control | Vessels, Vessel, Locations, Location, Flight log, Flight report, Compare flights, Relay groups, Ore survey, Science |
   | Engineering | Rocket, Parts, Part, Engineering, Engine chart, CommNet, Power budget, Tech tree |
   | Mission Planning | Mission, Saved missions, Legs & phases, Δv map, Notes, Transfer Planner, Rendezvous, Resonant Orbits, Aerobraking, Calculators (until phase 3) |
   | Flight | Flights, Flight, From here |
   | Shared, any workspace | Vessels, Locations, Transfer windows, Flight log, Math guide |

3. **Layouts per workspace.** `DockWorkspace` keeps one layout file per workspace (`layout-{workspace}.v2.xml`
   in `%LocalAppData%/BrickRoadSoftware/KspFlightPlanner/`); the old plan/fly files are ignored. `Reset()`
   gets a designed default for each workspace, following the mockups.
4. **Named layouts and monitors.** Window › Layouts › "Save layout as…", a list of saved layouts, and "Reset
   this workspace". Saved layouts include floating windows and their screen positions (AvalonDock serialises
   both). Check that a layout saved on two monitors opens sensibly on one.
5. **Window chrome.** The workspace buttons replace the Plan / Fly radio buttons. The menu becomes File ·
   Window (workspaces, panes grouped by workspace, layouts) · KSP · Help. The *Tools* and *View* menus go,
   because every tool now lives in a workspace. The status bar stays.
6. **Mission clock strip** under the menu, in monospace: game time (UT), the next event with a T-minus
   countdown, the active vessel and the number of operations running. It's bound to what `KspLink` /
   `LiveGame` already report.
7. **Shared styles.** One resource dictionary for pane headers, grids, monospace values, status text (■ ▲ □
   in colour) and buttons, so the panes we touch in later phases come out the same.

Done when: all four workspaces open with their default layouts, every pane can be reached from the Window
menu, a two-monitor layout saves and reloads, and nothing that worked before is lost.

As built (2026-12-11):
- Panes that worked in both Plan and Fly are marked *shared* (`PaneInfo.Shared`): asked for from anywhere, they open
  where you are. Others switch to their home workspace unless they're already open in this one. The Window menu
  always opens a pane in the workspace on screen. Calculators is shared too, because the Engineering documents
  still keep their inputs there until phase 3.
- The workspace on screen when the app closes is the one it opens in (`workspace.txt`). Named layouts are per
  workspace, in `layouts/{workspace}/{name}.xml`. A floating window shows and hides with its workspace. One saved on a
  screen that isn't there any more is moved onto the main screen when the layout loads.
- The clock strip shows game time, the open flight's next burn (or the next node on the craft) and the active vessel.
  The **number of operations running** waits for phase 5: the add-on only reports its trips as free text today, so
  a structured "operations" call comes with the Operations grid.
- Shared styles are in `Themes/Workbench.xaml` (the old Label / Value / Note / FactRow / Panel styles moved there;
  Panel now has square corners).
- A pane can now be open in two workspaces at once (two views on one view model). Radio buttons bound to
  view-model flags no longer carry a `GroupName`, because WPF shares a group name across the whole window and the two
  copies fought each other (a stack overflow in the Power budget inputs). Don't add `GroupName` to bound radio buttons.

### Phase 2: mission data (programs, vessels, done marks)

Goal: the data can describe programs, several vessels per mission, vessels linked to the save, and history,
with the editor UI to match. The v1 schema is edited in place rather than migrated, since there's no real
user data yet.

1. **Schema** (`Data/Migrations.cs`):
   - New `programs` table: id, name, short code (JE), notes, ksp_save, sort order.
   - `saved_missions` gains program_id, number ("JE III"), state (Draft / Ready / InFlight / Done / Failed),
     started_ut, finished_ut, outcome, and an `is_record` flag (a past mission with no steps).
   - New `mission_vessels` table: mission id, tag (A, B, S…), name, design path, save vessel pid (the same
     pid `flight_logs.vessel_id` already uses), joins-at-step.
   - `flights` gains mission_id and vessel tag, so a flight is one vessel's part of a mission. Quick flights
     leave both null.
2. **Core model** (`Core/MissionPlan.cs`): `MissionDefinition.DesignPath` becomes a vessel list. Each leg gets
   a `FlownBy` vessel tag and an optional `Done` mark (Flown / Marked, with game time). Old JSON reads as
   one vessel, A, with the old design path. `MissionFlights` (Core) and the Δv budget work per vessel.
3. **Repositories:** `MissionRepository` gains programs, vessel links and done marks. `FlightRepository`
   gains the mission link.
4. **Mission Planning UI** (built on today's views, restyled in phase 3):
   - Missions pane becomes a tree: Program › missions by state, plus "No program". Buttons: ＋ Program, ＋
     Mission, ＋ Record a past mission.
   - Mission header: program, number, state, started date, all editable.
   - Vessels table and a "Link vessel from save" picker (search, checkboxes, hides vessels already used by
     other missions unless asked). Vessels come from `SaveSync` / the Vessels list.
   - Done checkbox on every step, plus "Mark done up to selected" and "Start from now instead…".
5. **Tests:** round-trip programs, vessels and done marks through the repositories. Old mission JSON loads as
   one vessel. Δv budgets per vessel.

Done when you can rebuild your own save's in-progress program by hand: a program, past missions as records,
a mission in flight with linked vessels and the steps already flown ticked off.

As built (2026-12-11):
- A mission's vessels, who flies each step and the done marks live in its `definition_json`, like the rest of
  the mission, so unsaved changes are found the same way. `mission_vessels` is an index of the vessels, rewritten
  on every save, so "vessels other missions use" is one query. Program, number, state, dates, outcome and the
  record flag are columns on `saved_missions`.
- "Flown by" and "Done" are on the **stop** (the leg into it), since a stop is the step you see in the Mission pane.
  The first vessel's design is the one the Rocket pane checks; old missions read as one vessel, A, with their design.
- Done marks are `Flown` or `Marked` with the game time (no time when no save or game is linked). Flying a mission
  starts at the first step of a stop not done. Marking steps Flown as a flight passes them comes with phase 3.
- Right-click a stop: *Mark done up to here*, *Start from here instead…* (drops the stops before it, sets the start
  date to now if there's none, and moves a Draft or Ready mission to In flight).
- Each vessel shows the Δv it flies and what's left after the done steps (`MissionPlanner.DvByVessel`). Phases
  are still one rocket's stages; per-vessel phases come with docking in phase 4.
- Dates are typed as game dates ("Year 1, Day 23", "Y1 D23 3:15").
- Program numbers count the program's missions and add a Roman numeral (JE IV).

### Phase 3: Mission Planning editor and Flight rebuilt

1. **Leg planners inside the step.** Split `MissionBuilderViewModel` (≈1,750 lines). Each step owns its
   planner view model (Transfer, Rendezvous, Resonant deploy, Landing), with inputs and results together.
   The **Calculators** pane goes; Engine chart, CommNet, Power budget and Aerobraking keep their inputs in
   their own documents.
2. **Mission document** as in the mockup: steps grid with "Flown by", Δv budget per vessel, checks, "Check the
   ship" (opens Engineering for that mission) and "Fly this mission" (moves the state to In flight and opens
   it in Flight).
3. **Flight document:** split `FlightViewModel` and `FromHereViewModel`. Flights tree (missions in flight,
   quick flights). Vessel cards, big next-burn readout, burns grid with Send, From here actions for the
   chosen vessel, live orbit.
4. **Switch KSP to a vessel** through kRPC (setting the active vessel), and "Fly it in the background" for
   vessels the add-on can fly. One mission clock across all the mission's vessels; warp stops before any of
   their burns.
5. The debris sweep's "fly in the background" moves out of From here into Mission Control › Operations
   (phase 5), and From here keeps a "Sweep debris" action that starts it.

As built so far (2026-12-11, on `mission-data` with phase 2, uncommitted). The Flight side was done first:
- Each mission step carries its stop's vessel (`MissionStep.VesselTag`); a mission flight keeps every vessel's
  craft (`Flight.Vessels`). When the flight moves to a step another vessel flies, the flight's craft becomes that
  vessel's (`Flight.WithStepVessel`) and the step is planned from it; the steps after it still follow on from where
  the step before leaves *a* craft, until release and dock steps (phase 4) say how vessels split and join.
- Flight document: a big next-burn readout; vessel cards (when a mission has more than one vessel) with the craft,
  the step it flies next, **Switch KSP to it** (kRPC `ActiveVessel`, flight view only) and **It's this one** (the
  craft being flown is that vessel).
- Flights pane: missions in flight first, then quick flights; a mission's line says its step and vessel.
- As a flight moves past a stop's last step, the saved mission marks that stop **flown** (a hand tick stays
  "marked by you") and the Mission pane shows it without making the mission unsaved. Fly this mission moves a
  Draft or Ready mission to In flight, started now.
- Clock strip: the next burn of any flight, with its craft; **Stop warp** (on by default, a setting) drops KSP's
  time warp before it, once per burn, with a lead of 2 min or two polls at the warp rate.

Then the Mission Planning side:
- The **Calculators pane is gone.** Each planner and engineering tool (Transfer Planner, Rendezvous, Resonant
  Orbits, Engine chart, CommNet, Power budget, Aerobraking) has its inputs on its left, behind a splitter, and its
  results on the right: one document. A step's leg tool (Open on the step) shows that planner locked to the step,
  as before, with its banner and Stop button; adding a leg opens the planner set up from where the mission is.
  Layout files went to v3, so each workspace starts from its new default once.
- Planners stay one instance each rather than one per step: a step's plan is saved in the mission, so opening
  another step just re-points the planner. Several steps' planners open at once is left for later if it's missed.
- **Check the ship** on the Mission pane opens Engineering (the first vessel's design against the mission).
- Legs & phases shows each step's vessel (with several) and its done mark beside "To stop N".
- `MissionBuilderViewModel.cs` is split: `StopViewModel.cs`, `LegRowViewModel.cs` (leg and deploy rows) and
  `MissionRows.cs` (phase rows and small records) moved out unchanged; the class itself is ~1,000 lines in four
  partial files. The flight's vessel parts are in `FlightViewModel.Vessels.cs`.

Left from phase 3: "Fly it in the background" (needs release steps, phase 4), item 5 (with phase 5), and splitting
`FromHereViewModel` further.

### Phase 4: multi-ship steps

1. **Dock** and **undock / release** steps. Docking makes a named stack; its Δv and TWR come from the combined
   parts. Steps after a release are flown by the released vessel.
2. **Task** steps (EVA, crew transfer, experiment): who, where, a note, ticked by hand. The add-on can tick
   them when it sees the result (e.g. new struts) — later.
3. **Program view:** missions in order, with what each needs from earlier ones ("JE III needs JE I and JE II
   in orbit").
4. **Suggest from save:** offers done ticks from vessel state (e.g. Relay A already circular at 2,800 km).
   You accept or ignore each one.
5. Engineering checks a stack against the mission (not just one design).

As built (2026-12-11, on `mission-data`, uncommitted):

- **Events at a stop** (`StopEvent`: Release, Dock, Task) instead of separate dock/release steps: they happen once
  the stop is reached, each with its vessels, a note and its own Done tick. Added from a stop's right-click menu.
- **Who really flies a step** (`MissionDefinition.CarrierOf` / `Flyer`): a vessel whose first event is a release
  rides its carrier from the start; a docking puts it on the one docked with until released. The Mission pane warns
  when the vessel picked for a stop is riding ("Relay B rides on Carrier here: Carrier flies this step"), and each
  vessel's Δv counts only what it flies.
- **Flight per vessel:** `MissionFlights.Plan` keeps a place per vessel. A released vessel starts from its carrier's
  place, and each vessel goes on from its own. Event steps have no burn, and passing one ticks its event. Flying a
  mission again replaces its last flight.
- **Needs:** a mission ticks the missions of its program it needs first (`needs` column); the header warns while one
  isn't done or flying. Picking a program shows its missions in order, with what each needs and a ⚠ when blocked.
- **Suggest from save** (`MissionDoneHints`): a linked vessel landed or in orbit where a later stop it goes to is
  offers "tick the steps up to stop N?" — *Tick them* or *Not now*. It matches body and landed/orbiting only, not
  the altitude.
- **Stack check** (`StackDeltaV`, docs/MATH.md §7.5): each vessel card shows its design's Δv, and with the vessels it
  carries counted as payload; red when that's less than it flies. The payload counts the whole way (on the safe
  side). It's on the Mission pane's vessel cards rather than in Engineering, which still checks one design.
- Not done: the add-on ticking tasks itself; dock/release as kRPC actions.

### Phase 5: Mission Control

1. Fleet tree by body and orbit, with the mission or operation each vessel is on.
2. Missions grid grouped by program.
3. **Operations grid:** hauler routes, debris sweeps, relay keeping, survey duty, science duty, each with
   state, what it's doing now and Start / Stop. Planning stays in the app; the add-on only reports and flies
   (see `docs/TRAFFIC-CONTROLLER.md`, `docs/DEBRIS-SWEEP.md`, `docs/RELAY-KEEPING.md`). The in-game Station
   and Traffic windows become read-outs.
4. **Coming up** (every burn, arrival, window and officer run, T-minus) and **Alerts** (relay out of slot,
   low fuel, officer off duty).

As built (2026-12-11, on `mission-data`, uncommitted): one **Overview** document, first in Mission Control
(`MissionControlViewModel`, logic in `MissionControlBoard`):

- **Missions** grid grouped by program, with state, steps done and what blocks each; double-click opens it in
  Mission Planning.
- **Fleet** tree by body (Kerbin first; landed before orbiting; debris, flags and asteroids left out), each craft
  with the mission that links it.
- **Operations**, read from the add-on with *Refresh* (and on connecting, then every 15 s; the last read is kept per save and shown, marked as such, while not connected): background trips, relay keeping
  (with Stop), Survey Engineers and Science Officers on duty. Starting one stays in its own pane. The add-on's
  trips are still free text, shown as they come.
- **Coming up**: every flight's own burns and the launch windows, soonest first, with T-minus.
- **Alerts**: a mission's linked craft gone from the save, a mission ready or flying while one it needs isn't, a
  mission in flight with no flight following it.
- Changed 2026-12-12 (0.3.16): Missions moved out to a **Programs** pane on the left of Mission Control (every
  program, empty ones too, each with its missions; double-click for the program or mission report; ＋ Program,
  ＋ Mission, Import), and the Fleet tree was dropped (the Vessels pane shows the same). The Overview is now
  Alerts, Operations and Coming up. Saved layouts went to v6, so every workspace starts from its default once.
- Not done: low-fuel and relay-out-of-slot alerts (they need the add-on's numbers on a timer), the officers' next
  runs in Coming up, and turning the in-game Station and Traffic windows into read-outs.

### Phase 6: Engineering

1. One **craft sheet** in place of the Vessel and Engineering documents, with tabs: Propulsion (stages, engine
   chart), Power & heat, Comms, Parts & tech.
2. Design library: VAB, SPH, and vessels in flight (stations and bases).
3. Needs strip from the open mission: Δv, TWR at each body, night power, comms cover.

As built (2026-12-11, on `craft-sheet`):

- **Craft sheet** (`CraftSheetViewModel`): one Engineering document with tabs **Propulsion** (the old Engineering
  document: stages, mass, parts, the mission check), **Engine chart**, **Power & heat** and **Comms**. The separate
  documents are gone. It keeps the old `engineering` pane id, so "Check the ship" opens it. The Rocket pane shows
  what's picked only while Propulsion is in front.
- **Needs strip** over the tabs: for the open mission, the Δv verdict and the worst landing or lift-off TWR from the
  mission's design check, then the power budget's verdict and the comms summary.
- Not done: vessels in flight in Engineering's design picker (the Mission's Rocket pane already offers them), and a
  separate Parts & tech tab (parts stay in Propulsion; the tech tree stays its own document).

### Phase 7: Toolbox

Ctrl+K palette: open any vessel, mission, program, location or tool by name. The calculators, Δv map,
transfer windows and Math guide live here, so they're one keystroke away in any workspace.

As built (2026-12-11, on `mission-data`): *Window › Go to…* (Ctrl+K) opens a palette over the window.
It lists every workspace, pane and document, saved mission, program, vessel and design, body and custom location.
Typing narrows it (`PaletteSearch`: every word must match; a name starting with it first, then a word in it, then
letters in order, so "trp" finds Transfer Planner). Enter opens the pick in its home workspace; Esc or clicking
away closes it. The tools stay where they are in their workspaces too: the palette is a way to them, not a new home.

## Add-on work still needed

The app side of the overhaul is built; these pieces wait on the game add-on (one add-on update after 0.4.0):

- **Fly a whole mission in the background:** the add-on flying dock and release steps on rails and in physics, so
  "Fly it in the background" can take a multi-ship mission, not just one trip (phase 3).
- **Dock and release as actions:** a call to dock two craft or let one go, for the Flight pane's steps (phase 4).
- **Ticking task steps itself:** the add-on reporting what it sees done (crew moved, an experiment run, new
  struts) so the mission ticks those steps without the player (phase 4).
- **Numbers for alerts:** craft fuel and each relay's offset from its slot, read on a timer, for Mission Control's
  low-fuel and relay-out-of-slot alerts (phase 5).
- **Officers' next runs:** when each Science Officer and Survey Engineer next runs, for Coming up (phase 5).
- **Read-outs in place of game windows:** the Station and Traffic windows' contents through calls, so Mission
  Control can show them and the in-game windows can shrink to read-outs (phase 5).
- **A trip's next burn as a time:** the trip summary only gives it as text ("next Y1, D249, 03:51:09"), which the
  app reads back; a field for it would be safer (the Next burn column).
- **Set a vessel's type in KSP** (for vessel roles, later): kRPC can read a vessel's type but not set it.
- **A port's route-craft access from the app** (the station docking map, docs/VESSELS.md): a call taking the part's
  uid, or the planner reading parts' persistent ids.

## Checking each phase

- `dotnet build` and `dotnet test`.
- Run the app on the scratch profile and drive it with UI Automation (no test window while KSP is running).
- You then test it against your save in the game; nothing is committed before that.
