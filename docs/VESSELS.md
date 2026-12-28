# Tracking: roles, notes, pictures and reports

The **Tracking** pane (it was *Vessels*) lists everything in the linked KSP save (craft, stations, relays, and with the
tick debris, asteroids and flags). Saved designs are in Engineering's *Designs* pane ([DESIGNS.md](DESIGNS.md)). Picking one opens its **report** in the *Report* tab, titled
after it ("DOS-01 Report"): a report you can copy or save as a picture.

## Reports

- **The Report tab** follows what's picked in Tracking; its title follows too (like an editor's preview tab).
- **Keeping one:** double-click a row, right-click › *Open report in a new tab*, or *Keep open in a tab* on the
  report's toolbar. The report you're looking at stays where it is, now in a tab of its own; the next row you pick opens
  in the Report tab beside it. So: click KRS-01, double-click it, click MunLink Mk1 C, and the two sit side by side;
  drag a tab to split the middle. Picking a row that's kept brings its tab forward. Kept tabs follow the save as it
  changes and close with their ×. They aren't reopened on the next start.
- Saved window layouts keep a pane's id, not its old title: a layout saved when the pane was called *Vessels* shows
  *Tracking*.
- **A template per kind.** A vessel's report is built from shared sections (header with picture, role and notes;
  headline figures; docked note; station; mass, propulsion and equipment; status, orbit sketch and flights), and each kind
  has its own template that picks the sections it needs. The kind comes from KSP's type, then the report's contents,
  then the role (`VesselDetailViewModel.ReportKind`):

  | Kind | Template | What it shows |
  |---|---|---|
  | Station (a station with its station section) | `StationReportBody` | the craft report plus docking map, ports, station fuel and refuelling |
  | Relay (role Relay) | `RelayReportBody` | the craft report plus the relay group it flies in and that group's state |
  | Asteroid / comet | `AsteroidReportBody` | tracking and signal, class and mass, passes by Kerbin ([ASTEROIDS.md](ASTEROIDS.md)) |
  | Debris, flag, kerbal on EVA, surface experiment | `SimpleReportBody` | header and status |
  | Anything else | `CraftReportBody` | header, figures, docked note, propulsion, status |

  A relay group's row has its own report (below). `ReportBodySelector` picks the
  template named `{kind}ReportBody`, so a new kind of report (a base, a rover) is a new template with that key, built
  from the sections, without touching the others.

## Roles

KSP's vessel types are too coarse. A sweeper, a science satellite and a tanker all show up as *Probe* or *Ship*. So each
vessel can have a **role** that says what it's for.

- You set it with the **Role** box on the Vessel page. Pick one from the list (Station, Station Module, Tanker, Sweeper,
  Science satellite, Survey satellite, Hauler, Crew transfer, Tug, Relay, …) or type your own.
- A docked vessel's role also says whether it's part of the station (see "Stations").
- Until you pick one, the vessel goes by KSP's own type. Clearing the box, or typing KSP's type, goes back to it.
- The planner never guesses a role from routes, relay groups or sweeps. Only you set it.
- A role belongs to its save, like the rest of the planner's data.

**Fleet view.** The Tracking pane has a search box (it matches a vessel's name or role), a role
filter (only the roles in use in the save are listed), and **Group by**: *Body* (as before) or *Role*. Each vessel's line
shows its role in place of KSP's type. Each line starts with a small icon for its role, docked craft included: ▣ station, ▤ station
module, ⌂ base, ◉ relay (◎ a relay group), ◆ probe, ◈ science or survey satellite, ▲ ship or crew transfer, ⏏ lander,
▬ rover, ✈ plane, ⛽ tanker or hauler, ➤ tug, ⛏ miner, ⚙ refinery, ⚗ lab, ⊘ sweeper, ✕ debris, ☄ asteroid or comet,
⚑ flag; a role of your own gets ◇ (`VesselProfiles.GlyphFor`). The list doesn't scroll sideways: long lines are cut,
and the whole line is in the tooltip.

**Setting the type in KSP** comes later. kRPC can read a vessel's type but can't set it, so it needs a new add-on call
(see UI-OVERHAUL.md, "Add-on work still needed").

## Notes and picture

- **Notes:** your own text about the craft. It's stored when the box loses focus.
- **Picture:** one image per vessel, shown framed at the top of the report. There are three ways to set it:
  - *Paste picture* or **Ctrl+V** on the page. Win+Shift+S copies part of the screen; a copied image file works too.
  - *Add picture…* opens a file dialog in KSP's `Screenshots` folder, where F1 saves screenshots.
  - Drag an image file onto the picture frame.

  Click the picture to see it full size. Pictures over 15 MB are stored as JPEG. *Remove picture* asks first.

## The report as an image

*Copy report as image* puts the whole report on the clipboard as a picture, ready to paste into Discord, a forum post
or a document. *Save report as PNG…* writes the same picture to a file, named after the vessel. The image is drawn at
twice screen resolution on the theme's background. In the image the Role and Notes fields show as plain text, the
footer reads "KSP Flight Planner · Vessel report", and the empty picture frame is left out when there's no picture.

## What the report shows

- **Header:** picture, the save's name, the vessel's name, its role badge and where it is, then role and notes.
- **Headline figures:** Δv left (vacuum), mass (and dry mass), thrust and acceleration, crew, parts, mission time.
- **Status:** situation, orbit (Pe × Ap, inclination, eccentricity) or position if landed, launch date, mission time and
  crew. For a closed orbit there's a **to-scale sketch**: the body in its own colour, the orbit with the body at one
  focus, periapsis on the right and apoapsis on the left.
- **Mass & propulsion, fuel and resources, engines, flight log:** as before.
- **Equipment** (below the engines), in place of the full parts list: only the parts that say what it can do. The whole
  list (struts, lights, hinges…) is the design's business, in Engineering. One line each, left out when it has none
  (`VesselEquipment`):

  | Line | Parts | Figure |
  |---|---|---|
  | Science | catalog category *Science* (experiments, scanners, the lab) | how many |
  | Comms | parts with an antenna other than a command part's own | *relays* or *no relay*, its combined antenna rating, and its relay rating when that's less (CommNet, MATH.md / ROCKETS-AND-MISSIONS.md) |
  | Power | solar panels, RTGs, fuel cells | EC/s made (solar at Kerbin's distance, facing the Sun) and EC its batteries store |
  | Command & crew | probe cores, pods, crew cabins | seats |
  | Docking | parts with a docking port | ports |
  | Mining & ISRU | drills and converters | |

  A craft whose only antenna is its probe core's or pod's own says so, with that antenna's rating. A station's report
  lists the station's own parts (its modules, not craft parked there).
- **Balance RCS** (below the engines, for anything with RCS, not in the image): asks the game to set thrust limiters on
  its RCS blocks so a push moves it without turning it, as the Traffic panel's button does (`PlannerTraffic.BalanceRcs`).
  KSP needs the ship loaded: you're flying it, or it's within a couple of kilometres. A piece docked into a stack is
  balanced as the whole stack.
- **Crew** (below the docked note, and below the docking map for a station): who sits in which part, with free seats
  (a station's own seats apart from each docked ship's), their job on duty (last known while offline),
  and moving a kerbal to another part while connected. See KERBIN-RESOURCES.md "Moving crew".
- **Signal home** and **Power through the night** (below Equipment): where it is now, worked out from the save. A
  starting point for Engineering later (pick where a build will go, see what dish and panels it needs); for now, the
  craft as they fly. Sections below.

## Signal home

Does the craft's signal reach the tracking station from where it is (`SignalHome`)?

- **Its range home** is √(P_craft · P_DSN), KSP's CommNet rule (ROCKETS-AND-MISSIONS.md, "Antenna range and signal"):
  P_craft its antennas combined (with the save's range setting), P_DSN the tracking station at the save's level (2, 50,
  250 Gm, with the save's DSN setting).
- **How near and far from home** it gets, over every point of its orbit and Kerbin's: each is moved up to the body both
  are in (a moon's orbit is added to its planet's, a planet's to the Sun's), and at each step a point at distance r from a
  body that is itself between r_pe and r_ap from its parent is between max(0, r_pe − r_far, r_near − r_ap) and r_ap + r_far
  from the parent (the triangle inequality). The tracking station is on Kerbin's surface (r = Kerbin's radius); a landed
  craft is on its body's. Orbits are taken in one plane and at any phase, so it's the widest the gap can be.

  Worked example, 250 km over the Mun (r = 450 km): the Mun is 12,000 km from Kerbin, so home is 12,000 − 450 − 600 =
  10,950 km away at nearest and 12,000 + 450 + 600 = 13,050 km at farthest. MunLink Mk1 C's RA-2 (2 Gm) gives
  √(2 Gm · 250 Gm) = 22.4 Gm of range: in reach all the time, at 100%.
- **The verdict:** *all the time* if the range covers the farthest (with the signal strength there, KSP's
  x²(3 − 2x), x = 1 − d/range); *part of the time* if it covers only the nearest; else *out of reach*.
- **Through a relay:** when it can't reach home all the time, the save's relays (craft with relay antennas) are tried:
  the link to the relay is √(P_craft · P_relay's relay antennas), the relay's own range home as above, each against how
  near and far the two get. The best is shown: one that holds all the time first, then the strongest weakest link. One
  hop only.
- Not modelled: planets and moons blocking the line of sight, the craft's actual position now, and relay chains.

## Power through the night

What share of the time its loads have power where it is (`VesselPower`), on the power budget of POWER-AND-HEAT.md
("Power through the longest night"): its orbit taken as circular at its average height (the longest night
t = T · asin(R / a) / π), half a solar day on the ground, no night in orbit round the Sun; panels facing the Sun and
scaled by distance from it, fuel cells off, batteries from the parts' full capacity.

| Load | What | Shown as |
|---|---|---|
| Core | keeping control: probe cores and pods | EC/s and the share of the time it has power |
| Secondary | work that can wait for daylight: the lab, drills, converters (all running) | extra EC/s and the share of the time the core and these all have power |
| Transmitting | the antenna it would send through (the hungriest) | EC/s while sending, whether the panels keep up in sunlight, and how long full batteries keep it sending in the dark |

Transmitting isn't a share of the time: it comes in bursts. An RA-2 draws 68.6 EC/s while sending, so MunLink Mk1 C's
210 EC sends for about 3 s in the dark.

**Share of the time**, once day and night have settled into a pattern (`VesselPower.Coverage`), with made in sunlight
P_s, in the dark P_d, used L, battery B, day D and night N:

- Day: all of it if P_s ≥ L, else D · P_s / L.
- Night: all of it if P_d ≥ L. Otherwise the batteries hold E = min(B, (P_s − L) · D) at dusk (none without a surplus), last
  t = min(N, E / (L − P_d)), and after that the loads run P_d / L of the time: t + (N − t) · P_d / L.
- Share = (day + night) / (D + N).

Worked example: uses 1 EC/s, panels 3 EC/s, nothing in the dark, 300 EC of batteries, 1,200 s of day and 600 s of night:
the day leaves a 2,400 EC surplus but the batteries hold 300, which lasts 300 s of the night: (1,200 + 300) / 1,800 = 83%.

## Stations

A station's page has a station section after the headline figures. That means a vessel of type Station or Base, or anything
with vessels docked to it. A craft docked into a station gets no station section on its own page. The first three parts
come from the save, so they work without the game:

- **Docking map:** one block per vessel in the stack. *CORE* is the vessel the stack is named for, *MODULE* is a docked
  vessel that counts as part of the station, and *CRAFT* is one parked there. Each block shows its type, parts, mass,
  crew (and Δv for a craft), its fuel, and every docking port it has. A port's line gives its size (Junior, Standard or
  Senior), whether it's ■ docked (and to which vessel), □ free, or ─ built in (joined in the editor), and which route
  craft the add-on lets dock there. A docked pair shows on both sides, so you can read it from either vessel.
- **Station:** the modules, the craft parked, the station's ports in use and free, and the crew aboard.
- **Station fuel:** liquid fuel, oxidizer and monopropellant in the core and modules (not in the parked craft).
- **Station ports:** the station's own ports (core and modules) that are free or have a craft on them. Ports joining a
  module to the station, and ports built in, are left out. Each row has the port's runway-style *name*, the vessel it's
  on, its size, which way it *faces*, its *route craft* setting, where it points *right now*, and what's docked there
  (with that craft's Δv and fuel), or *free*.
  - **Faces.** A port pointing within 45° of the station's long axis is *Top* or *Bottom*. Any other port is a side,
    given its compass heading looking down from the top: *000°*, *090°* to its right, then *180°* and *270°*. Headings
    are to the nearest degree, so ports set at an angle read in between (such as 045°). The reference is the core's
    first part, its root from the editor. Every part's place in the save is measured from that part, and "Control from
    here" doesn't move it, so a port's heading never changes. A port faces along its part's +Y
    (`StationLayout.Heading`; tested in `StationHeadingTests`). Two ports docked together face opposite ways.
  - **Name.** Like a runway: the heading in tens of degrees (*09* for 090°, *36* for 000°), or *TOP* / *BTM* for the
    ends. Open ports that share one get letters like parallel runways, left to right as a pilot coming in sees them
    (the station's top up; for end ports the 000° side up). Two get L and R, three get L, C and R, and more get A, B, C….
    Level with each other, the higher one comes first (`StationLayout.RunwayNames`; tested in `PortNameTests`). Kerb
    Station's open ports read BTM, 18, 27 and 09 (the Electrical module's outer port). A port's number on the docking
    map stays as well; hover the name to see it.
  - **In the game.** While connected, the page puts each open port's name on its right-click menu ("Port: 09"), which
    also shows when you click it from a ship close by. Ports that are no longer open lose their name. It's sent once
    each time the page opens, and only for ports whose name in the save differs
    (`PlannerTraffic.SetPortNames(stack pid, part persistentIds, names)`, which answers how many it named). On rails the
    names reach the save the next time KSP writes it; no save is forced.
  - Ports are numbered once over the whole stack: the core's ports first, then each docked vessel's in turn. The
    docking map uses the same numbers.
  - *Route craft* is the add-on's port setting: Any craft, Crew & supplies only, Tankers only, or No route craft. It
    only limits craft the add-on flies; you can always dock by hand. While connected it's a dropdown, and a change goes
    to the game straight away (`PlannerTraffic.SetPortAccess(stack pid, port part persistentId, Any|CrewSupplies|Tankers|Closed)`,
    which answers "" or why not; on rails it writes the save). Otherwise it shows as text, read from the save.

**Live approach direction.** While connected, *Right now* gives the navball direction each port faces (prograde,
retrograde, normal, anti-normal, radial out or radial in) and how far off it is, plus the way to point your ship to
dock there (the opposite direction). A line under the table says whether that will hold:
- **SAS holding an orbit direction** (loaded): the directions stay put.
- **SAS off or only holding stability** (loaded): the station drifts, so check again on final approach.
- **On rails:** the station keeps its attitude, so the directions turn slowly as it goes round its orbit.

The game works it out in one call for the whole stack: `PlannerTraffic.PortDirections(stack pid)` answers
`ORBIT, loaded|rails, SAS mode` and then `PORT, part persistentId, along prograde, along normal, along radial out` per
port. Prograde is the orbital velocity, radial out is away from the body's centre, and normal is radial × prograde
(KSP's world axes). Loaded ports use their part's current +Y. On rails it uses the vessel's turn against its body times
each part's turn (`PortDirections`; tested in `PortDirectionTests`).

How often it asks: every call to the game runs on KSP's main thread, so the page asks little. One refuel read and one
direction read, each a single call for the whole stack, go every 5 s, and nothing goes while the page isn't shown.
Only while fuel is moving does the refuel read speed up to every 2 s. An add-on too old to answer is asked once, then
not again until the page is opened again.

**Module or craft.** Each docked vessel is one or the other, decided in this order:

1. Its **Counts as** on its own page, if you've picked one (not "Automatic").
2. Its **role**. *Station Module* (or *Station*) makes it part of the station. Any other role you give it (Ship, Tanker,
   Probe, Relay, …) makes it a craft parked there.
3. Its **tick in the game's Refueler**, if you've changed it there: unticked is a craft, ticked is part of the station.
   Read from the save, so it shows after KSP next saves.
4. Otherwise, **the type rule**. A ship, lander, rover or plane with a command part and an engine is a craft, and
   anything else is part of the station. Modules that flew up on a probe core are typed Probe in KSP, so the rule keeps
   them in the station; giving them the Station Module role says so for certain.

"Automatic" on a docked vessel's page shows which one applies ("by its role: …", "as ticked in the game's Refueler: …"). The planner uses the same split
everywhere docked craft are picked out (Fly, Rendezvous, the Vessels pane). While connected, it also tells the game's
Refueler, so the station-tank ticks follow.

**A station's own figures.** On a station's page with craft parked, the Δv, mass, thrust, crew and parts tiles, plus
*Station mass & propulsion*, *Station fuel & resources* and *Station engines*, count only the core and modules. The
mass tile also gives the mass with the craft. Each craft's own figures are in *Station ports* and on its own page.
(`StationLayout.StationOnly`; tested in `StationLayoutTests`.)

How the stack is split: SAVE-AND-LIVE-GAME.md §4 (`DockedCraft.Pieces`). A port is docked when its state starts
"Docked" and the other part (`dockUId`) is in another piece. The size comes from the part: `dockingPort3` is the Junior,
`dockingPortLarge` the Senior, anything else Standard. Code: `StationLayout`, `StationViewModel`; tested in
`StationLayoutTests`.

## Refuelling from the app

With the live link up, the station section has a **Refuelling** panel. It does what the Refueler in the in-game Station
window does, through the add-on's kRPC service `PlannerRefueler`. The pumping itself is still a job in the game's
`RefuelerScenario`, so it carries on with the app closed, on rails and through time warp, and the Station window shows it
too.

- **Tanks:** the station's core, then every docked vessel, modules included, each with a tick for "station tank", as in
  the game's Refueler. A fill takes from every ticked tank and the station's, each giving in proportion to
  what it holds; an unload puts into them, each taking in proportion to its room. Ticking a craft tells the game's
  Refueler and sets the vessel's "Counts as" in the planner (a station tank is part of the stack); changing "Counts as"
  on a docked vessel's page tells the game's Refueler too, while connected. The station's own row is always ticked.
  The ticks are locked while fuel is moving.
- **The pump:** pick a craft, then *Fill it* (from the station) or *Unload to the station*, keeping at least so much Δv
  in the craft. The panel shows the craft's fuel and, while pumping, the kg left and the time to go at the port's flow
  (game time). *Start* and *Stop* work as in the game. When a job ends, how it ended is shown.
  Several craft can be pumped at once: the panel shows the picked one, with a line for the others, and *Stop* stops only
  the picked one. If a Job rule isn't met (docs/DISPATCHER.md), it says who is needed.
- **At a base with landing pads:** a line says whether it makes fuel, and what stops or slows it.
- The panel reads the game every 5 s (2 s while pumping) while the page is open, redrawing only what changed. Without the link it says so, and the figures above stay
  as the save has them.
- **Not in the report image:** the panel is left out when the report is copied or saved as a picture.

The calls (`mod/…/Refueler/RefuelerService.cs`):

```
Stack(vesselId)            STACK name · JOB craft unload keep kg-left kg/s mono-kept doing waiting (one a craft) ·
                           NOTE text craft unload result ut (one a craft) · BASE works ore/s power seen-ut now problems ·
                           PIECE name type station mark dv kg/s through LF LFmax Ox Oxmax Mono Monomax · STATION LF … Monomax
Start(vesselId, craft, unload, keepDv)   "" when started, else why not
Stop(vesselId)             stops every job there; false if nothing was running
StopCraft(vesselId, craft) stops one craft's
SetMark(name, mark)        1 station tank, 0 craft, -1 back to the rule
```

`vesselId` is the save id (pid). The stack is found loaded, on rails or only in the save (at the space centre). The app
reads the answer with `RefuelStack.Parse` (tested in `RefuelStackTests`).

## Cargo tanks

On a ship's page (not a station's or a base's), tick the tanks whose fuel is **cargo**: fuel it collects or delivers, not its own. Tanks of the same part holding the same fuels are one row. The add-on gets the list with the automations, so it's known with the planner closed.

- **Refuel steps** can fill or empty them apart from the engine tanks ([DISPATCHER.md "What a Refuel moves"](DISPATCHER.md#what-a-refuel-moves)).
- **Clean up debris** takes every fuel they hold, not just what the engine burns. The engine tanks are topped up first. On rails, oxidizer and the like are left behind if the weight would keep the ship from climbing back. The planner's own sweep plan counts only what the engine burns.
- **Background trips** burn their fuel first, so the engine tanks stay full while there's cargo to burn. When KSP flies the burn, the engine tanks are topped up from them once it ends.

## Relay groups

In the fleet list, relays flying together sit under one **relay group** row ("◎ MinLink · Relay group · 3 relays ·
358 km"), where the first of them would be. It works with either **Group by**.

- **Which vessels are relays:** those whose role is *Relay*, or, without a role, those KSP calls a relay.
- **Relay groups you made** (in the Relay groups pane, docs/RELAY-KEEPING.md, or by naming one here) keep exactly their
  members, found by each craft's `persistentId`. A group with one relay left still shows.
- **Relays in no group** are put together when they fly the same orbit round the same body. The limits are the Relay
  groups pane's own (`RelayRing`): semi-major axes within 2%, the same plane (tilt within 1°, and the ascending node
  within 2° unless both orbits are equatorial, below 1°), and eccentricities within 0.05 of each other. Two or more
  make a group.
- **Its name:** a stored group's own; otherwise what the members' names start with ("MinLink A", "MinLink B",
  "MinLink C" → *MinLink*; "KRS-01", "KRS-02" → *KRS*), or *Relay network* if they share less than three letters.

Each group row ends with its **state** ("… · 358 km · Completed").

**State.** It's read from Traffic Control's spacing jobs, which the add-on keeps in the save (`SPACING_JOB` under
`TrafficScenario`, read as `KspSave.SpacingJobs`), so it shows with the game closed, as of KSP's last save. A group's job
is the one the Relay groups pane sent for it (`relaygroup-<id>`), else one that shares a relay with it.

| State | When |
|---|---|
| **In progress** | Traffic Control is spacing it: a relay is flying to its slot or parked waiting for its lock. Says who and how many are locked. |
| **Completed** | Every relay is locked on the shared orbit by Traffic Control, or there's no job at all and the group is **stable** and **evenly spread** (taken as done: nothing says it was worked, and it doesn't need it). |
| **Needs attention** | The job ended with a relay failed, moved or gone; or relays were added or removed since it was locked; or, with no job, a relay drifts or the gaps are uneven. |

**Stable** means no relay drifts more than 0.01° a Kerbin day against the group (under 4° a Kerbin year). Drift comes
from each relay's period against the group's average (MATH.md §12.2). A locked relay's period matches exactly, so it has
none. **Evenly spread** means every gap is within 5° of an even share.

Checked against the saves: in Protogen, MinLink is *Completed* (locked by Dunwise Noodleman, no drift), and KRS and
MunLink Mk1 are *In progress* (jobs still flying in that save). In Protogen Hauler Test there are no jobs; all three
groups drift a little (KerbLink mk1 C by 0.0105° a day, MunLink Mk1 C by 0.97° a day), so they *Need attention*.

Picking the row opens the **group page**:

- **State** at the top, coloured green, blue or amber, with the reason.
- **Name.** Typing a name and leaving the box renames a stored group. For a group found by its orbits it **stores the
  group** under that name (body and members), so it shows in the Relay groups pane as well. A blank box changes nothing;
  a stored group is deleted in the Relay groups pane.
- **Relays:** each relay's height (Pe – Ap, or one figure when they're within 1 km), tilt, how far round the orbit it is
  from the first (the way they fly, at the save's time), the gap to the next, its **drift** (°/day, marked when over the
  stable limit) and its **Traffic Control** state and note in the job. Click a name to open its page.
- **Add a relay / Remove.** *Add a relay* lists relays round the same body in the group's plane (the job never changes a
  plane) that aren't in it; one in another group moves here, as in the Relay groups pane. *Remove* takes one out (not
  the last). Either stores a group found by its orbits first, under the name it shows. A group that was locked then
  shows *Needs attention* until it's spaced again.
- **Space with Traffic Control…** stores the group if need be and opens the Relay groups pane at its body. That pane
  plans each relay's move from where it is now (it needs the link to the game for each relay's fuel), checks there's a
  Traffic Controller round the body, and its *Space in background* sends the job: that button is the one approval,
  with the plan and its cost in front of you.
- **Spacing:** "evenly spread", or the biggest gap, with the gaps more than 5° off marked (MATH.md §12.1).

- Code: `RelayGroups` (Core/Ksp), `RelayGroupViewModel`, `VesselsViewModel` (App); tested in `RelayGroupTests`.
  `RelayGroupRepository.Changed` keeps the fleet list and the Relay groups pane in step.

## Storage

The `vessel_profiles` table, one row per save and vessel: role, notes, picture and the picture's file name, landing spots and cargo tanks. It's keyed by
the vessel's save id (`pid`). The vessel's name is kept too, because KSP makes a new vessel with a new id on undocking.
When a profile's vessel is gone from the save and exactly one vessel now has its name (and no profile of its own), the
profile moves to that vessel. A profile with nothing left in it is deleted. It's carried over when the database is
rebuilt.

- Code: `VesselProfileRepository` (Data), `VesselProfiles` (App/Services), `VesselDetailViewModel`, `VesselsView`,
  `OrbitSketch`; tested in `VesselProfileTests`
