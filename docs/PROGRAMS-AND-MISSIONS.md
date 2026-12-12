# Programs and missions: wizards and reports

Agreed 2026-12-11, starting from a sample program charter (FROST, "Frontier Research and Outer System Telemetry").
Programs and missions read as real agency reports; how much of each the player fills in is up to them. Branch
`programs-wizard` off `release/0.4.0`, merged back into it; the version goes to 0.4.0 only when the release
branch goes into develop.

Each part of a report is one of:

- **written**: the player types it (free text), as much or as little as they like;
- **picked**: chosen from a list, so the app can use it;
- **worked out**: filled in by the app from missions, flights and the save; never typed.

An empty written or picked section is left out of the report.

## The program

A high-level shell: name, aims and where it's going. Missions are added to it, now or later.

| § | Section | Filled | Notes |
|---|---|---|---|
| — | Title, code (FROST), motto | written | The code numbers its missions (FROST-01). |
| — | Flag / emblem | uploaded | See [Flags](#flags). |
| 01 | Status | picked | Proposed, Active, On hold, Complete, Cancelled. |
| 01 | Program type | picked | Crewed, Uncrewed, Mixed. |
| 01 | Classification | picked or written | Science, infrastructure, crew, tech demo… |
| 01 | Director | picked | A kerbal from the save, or none. |
| 01 | Established / end | worked out or picked | Game dates: created on, or the first launch; the end can be open-ended. |
| 01 | Destinations | picked | Bodies, the first the main one (feeds §07). |
| 02 | Overview | written | |
| 03 | Objectives (OBJ-01…) | written | Title, description; optional priority and status. The broad aims, ticked by hand. |
| 04 | Statistics | worked out | Missions started and done, bodies targeted, arrivals, science returned. No money (science-mode saves). |
| 05 | Mission registry | worked out | From its missions (see below). |
| 06 | Milestones | picked or written | Picked: a body and an event the app can see (enter SOI, orbit, land, plant a flag, return, first science from), ticked by itself with the date. Written: anything else, ticked by hand. |
| 07 | Destinations | picked + written | Body, research focus (written), status worked out: Proposed → Initiated → Visited. |
| 08 | Risks & dependencies | written | Pairs. Later: suggested from the checks (comms range, power far out, Δv). |
| 09 | Success criteria | written | |
| 10 | Related programs | picked + written | Another program and how they relate. |

Left out: finances (science mode has no money); the document's revision (the app knows when it last changed).

### New Program wizard

A pop-up with Back / Next; only the first page is needed.

1. **Identity:** name, code (from the name's initials, editable), motto, type, classification, status (Proposed).
2. **Destinations:** the bodies, the main one first, each with an optional research focus.
3. **Overview and objectives:** the overview, and a first few objectives.
4. **Milestones:** a first few, picked or written.
5. **Flag:** upload one (optional).
6. **Finish:** *Create the first mission now* (opens the New Mission wizard in this program) or *Add missions later*.
   Either way the program's report opens.

## The mission

| § | Section | Filled | Notes |
|---|---|---|---|
| — | Number, name, patch, program, purpose line | number worked out (FROST-02); the rest written; patch uploaded | The patch falls back to the program's flag. |
| 01 | Status | worked out | Draft, Ready, In flight, Done. |
| 01 | Mission type | picked | Flyby, orbiter, lander, rover, sample return, crew transport, station or base build, relay, tanker, tech demo. |
| 01 | Destinations, return planned | worked out | From the stops. |
| 01 | Crew | worked out | From the design or the linked craft. |
| 01 | Planned launch / arrival | worked out | From the plan. |
| 01 | Actual launch / arrival / end | worked out | From the flight and done ticks; by hand for records. |
| 02 | Purpose | written | |
| 03 | Objectives | written | Each may be tagged with the program objective or milestone it serves. |
| 04 | Spacecraft | worked out | Per vessel: design, mass, Δv, seats, instruments (the design's experiments), status from the save. |
| 05 | Flight plan | worked out | Route, Δv budget, timeline (Mission Planning's own). |
| 06 | Mission log | worked out + written | Done ticks with dates, flight-recorder events (SOI changes, landings, dockings), the player's notes. |
| 07 | Science results | worked out (later) | Science gained at its destinations, from the save; approximate per mission. |
| 08 | Risks | written | |
| 09 | Outcome | picked + written | Success, Partial, Failure, Lost; a summary. Success criteria written. |

Missions feed the program: statistics, registry, destination status, and milestones (a done stop that matches one
ticks it).

### New Mission wizard

1. **Identity:** program (set when started from one), number, name, type, purpose, patch.
2. **Destination and route:** a body and what to do there (fly by, orbit at an altitude, land at a spot, plant a
   flag), and whether to come back; it builds the stops (Kerbin LKO › Eeloo 100 km), refined in Mission Planning.
3. **Spacecraft:** vessels by design, or linked to a craft in the save.
4. **Objectives:** a few lines, tagged with the program's objectives and milestones.
5. **Needs:** earlier missions in the program.
6. **Review**, then Create as Draft: it opens in Mission Planning.

*Record a past mission* uses pages 1–3, then dates and outcome.

**As built (0.3.12).** File › New Mission (Ctrl+N), ＋ Mission in Saved missions and the New Program wizard's "first
mission now" all open it, in the program picked in the tree (or just made).
- *Identity:* name, program, number (the program's next, until typed over), type (follows the route — lands and comes
  home is a sample return — until picked) and purpose. The patch waits for flags (phase 3).
- *Route:* starts on the pad or already in low orbit of home; destinations in order, each a body and fly by / orbit
  (low) / land; comes home to low orbit, to the surface, or not at all. "Use the program's destinations" makes one
  orbit stop per program destination. The stops it makes show as you pick (`RoughRoute` in
  `MissionReport.cs`), with a note for a body that isn't on the Δv map. Picking a program moves the untouched first
  stop to the program's main destination.
- *Spacecraft:* vessels A, B…, each a name, a design and (optionally) the craft in the save it is; the name falls back
  to the craft's or design's.
- *Objectives:* lines, each tagged with a program objective (OBJ-01 …) or milestone it serves; success criteria.
- *Needs:* the program's other missions, ticked.
- *Create mission* saves it as a Draft (with its report in `saved_missions.report_json`) and opens it in Mission
  Planning with the default phases. Not yet: the record path (＋ Record still makes a blank past mission) and showing
  the report (phase 5).

### A mission already flying

Missions can be written up after launch, for a craft already in the save (0.3.12).
- *Starting it:* the wizard's route page has a third start, **Already flying: [craft]**, and a craft's Vessel page has
  **Make a mission for it…**, which opens the wizard with that craft picked.
- *The route:* the rough route from home's surface, plus a stop where the craft has got to if the route has none, with
  the stops up to it ticked (`UnderWay` in `MissionReport.cs`). It goes by the body whose sphere the craft is in, and
  whether it's landed, on a closed orbit or passing:
  - on home's surface: nothing flown;
  - in orbit around home: up to home's low orbit;
  - at a destination: up to its intercept (passing), low orbit (in orbit) or surface (landed);
  - anywhere else outside home's sphere (escaping home, round the star, a planet off the route): up to home's escape,
    taken to be on the way to the first destination; destinations already visited are ticked by hand;
  - at one of home's moons off the route: nothing ticked, with a note to tick by hand.
- *What's made:* vessel A is linked to the craft; the mission is In flight from the craft's launch time (the save's
  `lct`); the ticks are "marked by you" at the game time the mission was made.
- *The linked craft in the Mission pane:* each linked vessel's card shows where it is and when it launched (from the
  save), its flight logs (found as the Vessels pane finds them, through renames; click to open the Flight report),
  KSP alarms whose title names it (as Mission Control last read them), and its next maneuver node while it's the craft
  being flown (kRPC only reads the active vessel's nodes).
- *The Rocket pane* checks a craft in flight against the legs it hasn't flown: legs to stops ticked done are left
  out, so a craft already in orbit isn't checked against the launch it made. A saved design is still checked against
  the whole mission.

## Report pages

A program and a mission each get a page that reads as their report and is edited in place after creation (built in
0.3.13; phases 2 and 5 below). The Program report opens from **Program report** under a program picked in Saved
missions, or from "program report ›" on a Mission report; it shows the program picked in the tree, or the open
mission's. Double-click a mission in its registry to open that mission's report. In Mission Control's **Programs**
pane (every program, with or without missions), double-clicking a mission opens its Mission report and
double-clicking a program opens its Program report.

**Mission report** (document "Mission report", in Mission Planning and Mission Control, for the open mission):
- *Header:* patch, number, name, program, type, state, launch date and mission time; the stops done of the stops.
- *Purpose, objectives* (each ticked done by hand, with what it serves in the program), *success criteria*, *risks &
  dependencies*, *outcome* (Success / Partial / Failure / Lost, and a summary). All editable; saved with the mission
  as route edits are (on their own once the mission has been saved; a new one's first save is Ctrl+S).
- *Now:* each vessel's place from the save, its next node and KSP alarms with countdowns, and the next burn of the
  flight flying the mission.
- *Flight logs:* the linked craft's logs, opening in the Flight report.
- *Route:* the stops, ticked or not, and the Δv still to fly.
- *Needs:* the missions it needs first, and their state.

**Program report** (document "Program report", for the program picked in Saved missions or Mission Control):
- *Header:* flag, name, code, motto, status, type, crew, classification, director, established.
- *Overview, objectives* (ticked by hand), *milestones* (picked ones tick themselves later, phase 6; written ones by
  hand), *destinations* with their status worked out from missions (Proposed / Initiated / Visited), *risks*, *success
  criteria*, *related programs*. All editable; a program saves as you edit.
- *Mission registry:* the program's missions with number, name, type, state, vessels and dates; open one.
- *Statistics:* missions by state, stops flown, bodies visited (worked out in `ProgramDocument`, Data project).
- *Export to Markdown.* A destination is *Initiated* once a mission past Draft has a stop there, *Visited* once a
  stop there is ticked done. The registry sorts numbers as numbers (FROST-2 before FROST-10, JE IV before JE X).

## Import and export

A mission (or a whole program) goes to one file, `<name>.kspmission`, a zip with a `manifest.json` (format, level, app
version) and JSON for what it holds. Three levels, picked on export:

| Level | What goes in |
|---|---|
| **Brief** | Name, number, type, purpose, objectives, success criteria, risks; a program's report. |
| **Plan** | Brief, plus the route (stops, places it uses, leg tools), phases, vessels (tags, names, design names) and what each mission needs (by number). |
| **Full** | Plan, plus each vessel's craft file and the program and mission flags. |

Never exported: links to vessels in a save, done ticks (stops, events, objectives, milestones), flight logs, dates,
outcome, and a program's related programs (they belong to the database they were made in). Designs travel by file
name (`VAB/Probe.craft`); a craft in flight has none. A stop at a Locations-pane place carries the place as one of the
mission's own.

**Export…** (Saved missions toolbar, or File) exports what's picked there: a program with all its missions, or one
mission. **Import…** shows what the file holds, then adds the missions as Drafts to the program picked: a new one made
from the file (keeping its numbers; a code already used here gets a number, FROST → FROST2), a program here (numbered
after its own), or none. What a mission needs first is kept between missions in the file. A Brief has no route: its
missions start as Kerbin › low Kerbin orbit. Craft files are copied into the save's `Ships/VAB` (or `SPH`) only when
ticked, never over a file there (a clash gets " (imported)"); a vessel's design then points at the copy, or at a
craft of that name already in the save, else none. Built in 0.3.14 (`MissionPackage`, Data project).

A file can also be one plain JSON file (no craft files or flags), written by hand or by another tool: see
[KSPMISSION-FORMAT.md](KSPMISSION-FORMAT.md), with an example that a test imports. Export saves that form when the
file name ends in `.json`. Import is a wizard that walks through what won't import as meant: unknown places, objectives
serving what the program doesn't have, unlisted vessels, missing designs, gaps, and needs on missions already here
(see [KSPMISSION-FORMAT.md, "The import wizard"](KSPMISSION-FORMAT.md#the-import-wizard)).

## Flags

KSP reads PNG flags (256 × 160) from any `Flags` folder under GameData, at start-up only. A program's flag (or a
mission's patch) is picked as any picture on its report page (the box left of the title) and kept with it in the
database as a 256 × 160 PNG: a picture near that shape is scaled to it; one far off asks whether to crop its middle
to fill the flag or fit all of it with see-through edges (`Services/FlagImage.cs`). A saved mission's patch is stored
at once, an unsaved one's with its first save; a program's at once. **Send to KSP** writes it
to `GameData/KspFlightPlanner/Flags/<code>.png` (FROST.png, FROST-01.png), after asking, replacing one it sent before
under that name; a new flag shows after KSP restarts.
It's then in KSP's pickers (agency flag, a craft's flag in the editors, planted flags). Setting a craft's flag from
the app needs the add-on (see [UI-OVERHAUL.md, "Add-on work still needed"](UI-OVERHAUL.md#add-on-work-still-needed)).

## Phases

1. **Program data and the New Program wizard** (pages 1–4 and 6; the mission choice opens today's blank mission
   until phase 4).
2. **Program report:** its page (see "Report pages"), sections editable in place, statistics and registry worked
   out; Markdown export. *Built in 0.3.13.*
3. **Flags:** upload, crop, Send to KSP; shown in the reports. *Built in 0.3.13 (Mission Control and the tree don't
   show them yet).*
4. **Mission data and the New Mission wizard**, with the rough route. *Built in 0.3.12, see above.*
5. **Mission report:** its page (see "Report pages"): sections, objectives ticked, outcome, now, logs. *Built in
   0.3.13.*
6. **Worked-out ticks:** milestones and destination status from missions and the save.
7. **Import and export** (see above): Brief, Plan, Full. *Built in 0.3.14.*
8. Later: science results per mission and program; suggested risks.
