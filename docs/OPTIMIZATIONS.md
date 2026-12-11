# Optimizations (the game add-on)

KSP runs on old Unity Mono: almost everything happens on one main thread, and its garbage collector neither sorts memory by age nor compacts it. Time our add-on spends in a frame holds that frame up, and every bit of garbage it makes brings a collection stutter closer. This page lists where the add-on does more than it needs to, what's been fixed, and the plan for the rest.

Started 2026-11-20 on branch `debris-sweep` (0.3.4), after KSP froze when a relay probe was decoupled.

Memory is not the problem: KSP's RAM is textures, parts and other mods (gigabytes); the add-on's own data is kilobytes. The aim is less work per frame and less garbage.

## Done

### CommNet paths froze the game
Survey Engineers, Science Officers and Traffic Controllers asked KSP's `CommNetwork.FindPath` whether a station reaches a craft. That method keeps its working state on the nodes themselves; asked about a craft just split off (its node not wired in yet), its walk back went round in a circle, growing a list of `CommLink` until KSP froze (a 16 GB memory dump, 2026-11-20). `CommLinks.Path` now searches the links CommNet already made, read only, passing only through nodes that relay, and says "no link" while the network is rebuilding.

### Science Officers checked every probe every second
An idle officer used to go through every vessel each second: a link search per probe, then each experiment's value where the probe was, looking each subject up in R&D's list.

Now a **timetable** (`ProbeTimetable`) keeps, per probe, the first moment it will be over a place that still pays:
- Worked out by following the orbit ahead (3 turns, at most 6 hours, half a degree a step), turning the ground below by the body's spin. Each place (situation and biome) is valued once, not each step.
- Landed probes: due now, or not until something changes.
- Worked out again when its orbit changes, after it sends something, when *Pays at least* changes, when the look-ahead runs out, or when it was due but had nothing after all (the pass ended, or someone sent it meanwhile).
- At most 2 probes worked out per second, so a long list fills over a few seconds instead of one long frame.
- Each officer's linked probes are found every 10 s instead of every second; a due probe's link is checked for real before work starts.

An idle officer now costs a clock comparison per probe.

## To do

Ordered by how much they're likely to matter. Not yet measured in game (see *Measuring*).

### 1. Traffic routes: work every frame
`TrafficScenario.Update` goes through every route every frame. Per route that's several `Ships.Find` calls (each walks the whole vessel list), `WatchArrival` building a new list of burns, and, while sweeping or just after an undock, `VesselOfPart` walking every part of every loaded vessel. Stopped and finished routes still go through part of it.

Plan:
- One vessel lookup per frame (id → vessel), used by every route.
- Skip stopped and finished routes at the top.
- Checks that don't need every frame (arrival, docking while away, off-course, debris watch) about 4 times a second.
- While sweeping, keep the klaw's part and check only that it's still on the same vessel.

### 2. Stations list rebuilt on every redraw
At the space centre and tracking station, `StationWindow.DrawList` rebuilds `StationView.All()` (every vessel, every route) on every redraw, two or more times a frame. Build it once a second in `Look()`, as the details already are.

### 3. Styles made on every redraw
`TrafficPanel` (the controllers' heading and each controller's line) and `PowerHeatWindow` (the body name) make a new `GUIStyle` per redraw. Make each once and keep it, as the other windows do.

### 4. Route logs never shrink
`Route.Log` gains a line per note and is never trimmed, and a held trip carries the old log into the new one. It's saved in the save. Small today, but haulers running for months keep adding. Keep the last 200 lines.

### 5. Kerbin Resources window
Rebuilds the roster and the picked kerbal's history on every redraw. Fine for a small roster; build it once every 1 to 2 seconds as recruits grow.

### 6. Physics autopilot reads engines every physics frame
While it flies a route craft near the player, `PhysicsFlyer` looks up the craft's engines part by part each physics frame. Read them when it takes the craft, and again when the craft changes (staging, the klaw).

### 7. Survey Engineers' 10-second look
`SurveyRoles.Workers` walks every vessel and searches links for each surveyor every 10 s. Cheap enough now; if the number of probes grows, share the linked list with the Science Officers' (same posts, same probes).

## Moving work to the planner app

The app runs on .NET 10 in its own process, on every core, with a modern garbage collector: heavy maths there costs KSP nothing. But the game can't call the app. The app calls the game through kRPC, and every call also runs on KSP's main thread. So work moves well only when it's big and what passes between is small: the add-on posts what it needs, the app works it out and sends the answer back. Off-course replans already work this way (`ReplanRequests` → the app plans → `StartRoute`).

Good to move: look-aheads and planning (the probe timetable could be worked out by the app's `SciencePasses.Upcoming` from the biome maps it already has, and sent as a few numbers per probe), Dispatch, survey coverage. Keep in the game: anything timed to the frame (the autopilot, burns, the klaw, docking, stopping time warp), the CommNet check at the moment of a burn, and anything that must go on while the app is closed. The game keeps the last answer it was given (stored in the save) and carries on with it; the app refreshes it when it's back.

## Measuring

Before working down the list, a timer around each add-on `Update` that writes to KSP.log whenever one takes over 2 ms would show which of these really cost frame time, and confirm the timetable did its job.

## Code map

- `CommLinks` (the path search); `Roles/ProbeTimetable`, `Roles/ScienceOfficers` (`Start`, `LinkedProbes`, `PlaceAt`)
- To do: `Traffic/TrafficScenario.Update`, `Traffic/Ships.Find`/`VesselOfPart`, `Traffic/StationWindow.DrawList`, `Traffic/TrafficPanel.DrawControllers`, `PowerHeat/PowerHeatWindow.DrawPlace`, `Traffic/Route.Log`, `KerbinResources/CrewWindow`, `Traffic/PhysicsFlyer.Fly`, `Roles/SurveyRoles.Workers`
