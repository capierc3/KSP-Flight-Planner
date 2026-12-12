# The .kspmission format

How to write a mission file the planner can import, by hand or with another tool (an AI chat included). For what
import and export do in the app, see [PROGRAMS-AND-MISSIONS.md, "Import and export"](PROGRAMS-AND-MISSIONS.md#import-and-export).

A file comes in one of two forms. Both import with **Import…** in Saved missions (or File › Import Missions…):

- **One JSON file** (`.json` or `.kspmission`): easiest to write. It can't carry craft files or flags.
- **A zip** (`.kspmission`), as **Export…** writes it: `manifest.json`, `program.json`, `missions/01.json`…,
  `flags/*.png`, `crafts/VAB|SPH/*.craft`. Use it to carry craft files and flags (the Full level).

A complete example that imports as it is: [examples/outer-relay-program.kspmission.json](examples/outer-relay-program.kspmission.json).
A unit test imports it, so it stays correct.

## The JSON file

```json
{
  "format": "kspmission",
  "version": 1,
  "level": "Plan",
  "program": { ... },
  "missions": [ { ... }, { ... } ]
}
```

| Field | Needed | What it is |
|---|---|---|
| `format` | yes | Always `"kspmission"`. |
| `version` | yes | `1`. |
| `level` | no | `"Brief"` (words only) or `"Plan"` (with routes). Left out, it's Plan if any mission has a `definition`. |
| `program` | no | The program the missions belong to. Left out, they're loose missions. When you import, you choose whether they join a new program made from this one, one of yours, or none. |
| `missions` | yes | The missions, in order. |

Property names are case-insensitive. Unknown properties are ignored. Leave out anything you don't need: lists default to
empty and text to blank.

### program

```json
{
  "name": "Outer Relay Network",
  "code": "ORN",
  "overview": "What the program is and why.",
  "report": {
    "motto": "Every whisper carries home",
    "status": "Proposed",
    "crew": "Uncrewed",
    "classification": "Communications",
    "director": "Gene Kerman",
    "numbering": "Numbered",
    "destinations": [ { "body": "Duna", "focus": "Relay in high orbit" } ],
    "objectives":   [ { "title": "Relay coverage at Duna", "description": "Optional detail", "priority": "High" } ],
    "milestones":   [ { "title": "First relay in Duna orbit", "body": "Duna", "event": "Orbit" }, { "title": "Network complete" } ],
    "risks":        [ { "risk": "Signal too weak at Jool", "dependency": "RA-100 antennas researched" } ],
    "successCriteria": "When the program counts as a success."
  }
}
```

- `code`: a short code in capitals. Missions are numbered with it (ORN-01, or ORN I). If you already have a program
  with that code, the new one gets a number added (ORN2).
- `status`: `Proposed`, `Active`, `OnHold`, `Complete` or `Cancelled`.
- `crew`: `Uncrewed`, `Crewed` or `Mixed`.
- `numbering`: `Roman` (ORN I, ORN II) or `Numbered` (ORN-01, ORN-02). It only affects missions numbered later in the app.
- `classification`: any text. The app offers Planetary science, Exploration, Crewed exploration, Infrastructure,
  Resource mining, Communications, Technology demonstration and Logistics.
- `destinations[].body`: a body name as KSP spells it (see [Places](#places)).
- `milestones[].event` (optional, with `body`): `EnterSoi`, `Orbit`, `Land`, `PlantFlag`, `ReturnFrom` or
  `FirstScience`. A milestone without an event is ticked by hand.
- Objectives are referred to as OBJ-01, OBJ-02… in list order. A mission objective's `serves` uses these numbers.

### missions[]

```json
{
  "name": "Duna Relay",
  "number": "ORN-01",
  "report": {
    "type": "Relay",
    "purpose": "Put one relay in a high Duna orbit.",
    "objectives": [ { "title": "Reach Duna orbit", "serves": "OBJ-01" } ],
    "risks": [ { "risk": "Capture burn longer than planned", "dependency": "Optional" } ],
    "successCriteria": "The relay links Duna's surface to Kerbin."
  },
  "definition": {
    "stops":   [ { "nodeKey": "kerbin.surface" }, { "nodeKey": "kerbin.lo" }, { "nodeKey": "duna.lo", "note": "Raise to 2,000 km" } ],
    "vessels": [ { "tag": "A", "name": "Duna Relay 1" } ]
  },
  "needs": [ 0 ]
}
```

- `number`: kept when the missions come in as a new program. Missions added to one of your own programs are numbered
  after its existing missions instead.
- `report.type`: `Flyby`, `Orbiter`, `Lander`, `Rover`, `SampleReturn`, `CrewTransport`, `StationBuild`, `BaseBuild`,
  `Relay`, `Tanker`, `TechDemo` or `Other`.
- `report.objectives[].serves`: the program objective it works toward (`OBJ-01`), or a milestone's exact title.
- `needs`: the missions in this file that must fly first, by their **0-based position** in `missions` (`[0]` = the
  first mission).
- `definition` (the Plan level): the route. Leave it out for a Brief. A mission without one starts as
  Kerbin surface › low Kerbin orbit, to plan in the app.

### definition

| Field | What it is |
|---|---|
| `stops` | The route, in order: where the mission goes. Each stop is `{ "nodeKey": "...", "note": "..." }`. If the first stop isn't on a surface, the route gets Kerbin's surface added at the start. |
| `stops[].flownBy` | The tag of the vessel that flies the leg *into* this stop. Left out, it's the first vessel. |
| `stops[].events` | What happens once at the stop, in order: `{ "kind": "Release", "vessel": "B", "other": "A" }` (B comes off A), `{ "kind": "Dock", "vessel": "B", "other": "A" }` (B docks with A), or `{ "kind": "Task", "vessel": "A", "note": "EVA to plant a flag" }`. |
| `vessels` | The ships it flies: `{ "tag": "A", "name": "Carrier" }`. Tags are short (A, B, S1). A vessel that's carried and released later is listed too. Left out, there's one vessel, A. |
| `vessels[].joinsAtStop` | The stop (0-based) a vessel joins the mission at, when it doesn't fly from the start (e.g. it's already in orbit). |
| `vessels[].designPath` | A craft file by name, `"VAB/Duna Relay.craft"`. On import it links to the craft of that name in your save, if there is one. |

The app works out the burns, phases and Δv from the stops. Phases and leg tools (`phases`, `legs`, `transfer`,
`landing`…) are what **Export…** writes when a plan has them. Don't write them by hand. Once imported, refine the
route in Mission Planning (landing spots, rendezvous, constellations).

Never put these in a file; they belong to the save a mission is flown in: links to vessels in a save, done ticks,
dates and outcomes. Imported missions start as Drafts with no vessels linked, unless you link a vessel to a craft already flying on the
wizard's Vessels & craft page.

## Places

A stop's `nodeKey` is a place on the stock Δv map: `<body>.<where>`, all lower case.

| Where | Key | Notes |
|---|---|---|
| On the ground | `<body>.surface` | `kerbin.surface` is the launch pad. Not on Jool or Kerbol. |
| Low orbit | `<body>.lo` | 80 km at Kerbin; each body's own height elsewhere. |
| Intercept | `<body>.intercept` | Arrived in the body's SOI, not captured: a flyby. |
| Elliptical capture | `<body>.elliptical` | Eve, Duna and Jool only: a cheap high orbit first. Their moons are reached from here. |
| Keostationary | `kerbin.keo` | 2,863 km over Kerbin. |
| Kerbin escape | `kerbin.soi` | On the way out of Kerbin's SOI. |

Bodies: `kerbin`, `mun`, `minmus`, `kerbol` (the Sun), `moho`, `eve`, `gilly`, `duna`, `ike`, `dres`, `jool`,
`laythe`, `vall`, `tylo`, `bop`, `pol`, `eeloo`.

A route doesn't need every step in between. `kerbin.surface` → `kerbin.lo` → `duna.lo` is enough: the app fills in
the escape, the transfer and the capture. To land, end with `duna.surface`; to come home, add `kerbin.lo` and
`kerbin.surface` after it.

When you import, the wizard lists any key the map doesn't have (a typo, or a planet pack the file was written for)
and suggests the place meant (see below).

## The import wizard

**Import…** opens a wizard. Each page shows what the file holds for each mission, ready to edit, much like the New
Mission wizard. ⚠ marks anything that won't import as written, and the best fix is already picked. The step list
shows a count of ⚠ on each page, or ✓ when there are none. **Import** can be clicked from any page. Nothing is saved
until Import, and the edits go into the missions before they're stored. The checks are in `Data/ImportReview.cs`
and the wizard is `ImportWizardViewModel`.

| Page | What it shows | ⚠ and the fix |
|---|---|---|
| **File** | What the file holds and its missions | Pick the program the missions join: a new one from the file, one of yours (numbered after its missions), or none. Choose whether to copy craft files into the save. |
| **Route** | Each mission's stops: the place, the vessel flying in, the note, and what happens there (releases, docks, tasks) | A key the Δv map doesn't have. Pick the place meant or drop the stop. Suggestions put the same body first and read common words: `duna.low` and `eve.orbit` suggest the low orbit, `land` suggests the surface, `capture` suggests the elliptical orbit. |
| **Objectives** | Every objective (title editable) and what it serves in the program picked | A `serves` that isn't one of the program's objectives (OBJ-01…) or milestones, including an OBJ number it doesn't have. Pick one of them (a title differing only in case, or the closest by shared words, is picked), add the written text as a new milestone, or serve nothing in particular. With no program, every `serves` is cleared. Rechecked when the program on File changes. |
| **Vessels & craft** | Every vessel (name editable) and its design: the craft from the file, a craft file in the save, or a craft already flying in the save (✈, with where it is and any mission already using it). A flying craft with the vessel's name is pre-picked. Linking one makes the mission come in as In flight, started at the craft's launch; tick the stops it has already flown in the Mission pane | A design named that's neither in the file nor the save: pick the craft meant (one of the same name in the other editor is pre-picked) or none. A vessel a step names but the mission doesn't list: add it under a name, or give its steps to another vessel. "Release B from B" would make no sense, so a step like that is dropped. |
| **Details** | Each mission's name, type, purpose, success criteria and risks; ticks for missions already in the joined program that it needs first (e.g. DAWN III needs DAWN I) | A missing type, purpose, objectives or route: fill in or leave for later. |
| **Review** | Each mission in a line, the fixes picked, and what's still to fill in | Import. |

## Asking an AI to write one

Give it this page and say what you want, for example: *"Write a .kspmission JSON file for a program of three uncrewed
missions to Eeloo: a flyby, an orbiter, and a lander that needs the orbiter first."* Save the reply as
`something.kspmission.json` and import it.
