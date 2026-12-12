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

## Flags

KSP reads PNG flags (256 × 160) from any `Flags` folder under GameData, at start-up only. A program's flag (or a
mission's patch) is uploaded as any image, cropped to 3:2 with a preview, and kept with it. **Send to KSP** writes it
to `GameData/KspFlightPlanner/Flags/<code>.png` (FROST.png, FROST-01.png); a new flag shows after KSP restarts.
It's then in KSP's pickers (agency flag, a craft's flag in the editors, planted flags). Setting a craft's flag from
the app needs the add-on (see [UI-OVERHAUL.md, "Add-on work still needed"](UI-OVERHAUL.md#add-on-work-still-needed)).

## Phases

1. **Program data and the New Program wizard** (pages 1–4 and 6; the mission choice opens today's blank mission
   until phase 4).
2. **Program report:** its page in Mission Planning, sections editable in place, statistics and registry worked
   out; Markdown export.
3. **Flags:** upload, crop, Send to KSP; shown in the reports and Mission Control.
4. **Mission data and the New Mission wizard**, with the rough route.
5. **Mission report:** sections, outcome, log.
6. **Worked-out ticks:** milestones and destination status from missions and the save.
7. Later: science results per mission and program; suggested risks.
