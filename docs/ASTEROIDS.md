# Asteroids and comets

Two places show asteroids and comets:

- The **Asteroids pane** (a tab in Mission Control) lists them all in one table: capture candidates, passes by a chosen
  planet or moon, signals running out. Picked rows make a draft mission, or a program with a mission each.
- The *Tracking* pane lists them once **Show debris, asteroids & flags** is ticked. Picking one opens its
  **asteroid report**; so does double-clicking a row in the Asteroids pane.
 Everything comes from the save, so it works with the game closed. kRPC doesn't list asteroids
at all, so the live link adds nothing here.

## What the save knows, and what you know

KSP's save keeps every object it has spotted, tracked or not. Each one carries a `DISCOVERY` node:

| Field | What it is |
|---|---|
| `state` | What the player knows, as flags: 1 presence, 4 name, 8 orbit, 16 size. **29** = all four (tracked); **1** = only detected; **−1** = yours (grabbed or docked) |
| `lastObservedTime` | When it was last watched (UT) |
| `lifetime` | How long its signal lasts from then (s) |
| `refTime` | Its lifetime at full signal strength (s) |
| `size` | Its class, 0–8 = A–I |

So the save has the name, class and orbit of an object the player has only detected. **The app shows only what KSP
shows**:

- An object that's only detected is an **Unknown object**, as in KSP's Tracking Station. Its class, orbit and passes stay
  hidden, though the save has them. Track it in the Tracking Station to see them.
- A tracked one shows its name, class, orbit and passes.

## Tracking and the signal

**Tracking keeps an object; only objects nobody tracks fade.** KSP gives every object it spots a lifetime, its signal. An
object that isn't tracked fades as that runs down, and KSP removes it once it's gone; that's how KSP keeps space from
filling with rocks. Pressing **Start Tracking** in KSP's Tracking Station keeps an object for as long as it stays tracked
(Stop Tracking lets it fade again). An object that's yours (grabbed or docked) is kept too. Tracking is the orbit flag
(8) in `state`: 29 is tracked; 1 is only detected; one whose tracking was stopped keeps its name but not its orbit.

The save fits this: on Year 1, Day 246 every asteroid's `lastObservedTime` was still when it appeared, so tracking never
reset it, and the tracked ones were kept well past it. KSP also removes an object, tracked or not, once it reaches a
planet's atmosphere.

| Where | Tracked | Not tracked |
|---|---|---|
| Tracking tree | "Asteroid · class E · tracked" | "Not tracked · fades in 45d 2h" |
| Report | Signal: kept while it's tracked | Signal strength, and the date it fades out (time left over `refTime`, as KSP's own signal bar) |
| Asteroids pane | "tracked" | "fades in …", and listed under *Fading (not tracked)* |

A pass that comes after an untracked object fades says so. Planned missions are only made for tracked ones.

## Class, size and mass

| Class | A | B | C | D | E | F | G | H | I |
|---|---|---|---|---|---|---|---|---|---|
| About this wide (m) | 2.5 | 6 | 13 | 20.5 | 35 | 58 | 97 | 162 | 270 |
| Mass (t), wiki estimate | 2.1–9.5 | 9.5–42.5 | 42.5–190.6 | 190.6–854 | over 854 | | | | |

The widths are the sizes of the drag cubes in the stock part file (`GameData/Squad/Parts/Misc/PotatoRoid/part.cfg`,
TypeA … TypeI). The masses are the KSP wiki's estimate for A–D; masses vary a lot within a class, and the wiki gives no
figure above D.

**The save's 150 t is a placeholder.** Every asteroid's part holds `mass = 150` until KSP first loads it, when a ship
comes within physics range. From then on its part carries `ModuleAsteroid` and its real mass, and
`ModuleAsteroidResource` its ore. The report shows the real mass and ore once they're in the save; until then, the
wiki's range for its class and KSP's 80–95% ore. (No asteroid in the Protogen save had been loaded yet, so the real-mass
path hasn't been seen in a save.)

## Passes by planets and moons

KSP spawns asteroids on paths that fly by Kerbin, so most pass inside its sphere of influence. The report lists every
pass through any planet's or moon's sphere in the next year:

| Column | |
|---|---|
| Body | The planet or moon passed |
| When / In | The date of its closest, and how long until then |
| Closest | Its lowest height above the surface, once the body's gravity bends its path. **hits** in red if that's below the surface; *(in the air)* inside the atmosphere |
| v∞ | Its speed relative to the body far out: what a capture has to cancel |
| Catch | The burn at its closest that leaves it caught, in an orbit reaching half the sphere of influence out (MATH.md §13.3). None for a pass that hits or goes through the air |

A pass that comes after an untracked object fades out says so: start tracking it, or it'll be gone before it arrives. The
headline tiles show the next pass, how close, and the catch burn. With no pass at all, its closest to Kerbin is shown.
How it's worked out: MATH.md §13.

Only planets whose orbit comes within their sphere of the asteroid's nearest and farthest from the Sun are checked, and
moons only when their planet is.

**KSP's map can miss an encounter.** In the Protogen save, HGR-565 passes about 5,000 km from Kerbin's centre on Year 1,
Day 306 (it hits Kerbin), yet KSP's map showed no encounter for it. Stock KSP finds encounters from where the two orbits
come closest, and that can fail when the two orbits nearly match. Asteroids that fly by Kerbin often do. The
[PatchedConicFixes](https://github.com/lamont-granquist/PatchedConicFixes) mod addresses it; the app doesn't rely on KSP's
method at all, but steps both orbits round the Sun hour by hour. Trust the date in the report; the map may only show
the encounter once it's close.

Checked against the game: TFF-207 2,693 km here against 2,805 km on KSP's map; KKU-354 8,484 km against 9,750 km; both
on the right day.

Only objects round the Sun get passes. One orbiting Kerbin or another body (captured) says so instead.

## Asteroids pane

One table of every asteroid and comet in the save, read from the save (so it works with the game closed), refreshed
when the save is read again.

**Show** picks the list:

| View | What it lists |
|---|---|
| Capture candidates | Tracked ones with a pass high enough to catch (not into the ground or the air), cheapest catch first |
| Passing a body | Every known one passing the body picked, soonest first |
| Fading (not tracked) | Every object nobody tracks, soonest to fade first: press Start Tracking in KSP's Tracking Station to keep one |
| All tracked | Every one KSP shows you, by next pass |
| Unknown objects | The detected-only ones, with nothing but how long until they fade: KSP hasn't shown more |

**passing** narrows the passes to one planet or moon (*Any body*: the next of all), and **within** how far ahead to look
(30 days to 2 years). Columns sort with a click: class, mass, signal, when, closest, v∞, reach, catch, tug. The Note
column says when a pass comes after an untracked object fades, or hits.

### Capture Δv

A capture is three costs:

| Step | Column | Flown by |
|---|---|---|
| Launch to low Kerbin orbit | (the Δv map's, about 3,400 m/s) | the craft alone |
| From low orbit (80 km) to it at its closest, matching its speed | **Reach** | the craft alone |
| Slowing it into a Kerbin orbit at its closest | **Catch** | the craft *and the rock* |

Reach is the best case (MATH.md §13.4): launched into the plane of its pass, meeting it at its closest. It's only
worked out for passes by Kerbin itself.

The catch is small in m/s but moves the whole rock, which is usually far heavier than the craft. **Tug** picks a saved
design to check against: each stage's Δv is flown in order, the launch and reach alone, then the catch with the rock's
mass added. *starts full in low Kerbin orbit* leaves the launch out (a tug refuelled in orbit). The Tug column says:

| Says | When |
|---|---|
| catches it · N m/s spare (green) | It catches even the heaviest of its class (or its real mass, once KSP has loaded it), with N left over |
| only if under N t (amber) | It catches rocks up to N t, inside the class's range: the real mass, shown once a ship is close, decides |
| too heavy (up to N t) | Even the lightest of its class is too much |
| can't reach it (N m/s short) | Not enough Δv for the launch and reach alone |

The mass to check is its real mass once KSP has loaded it, else its class's range (A–D from the KSP wiki; E and up
only "over 854 t"). With a tug picked, Capture candidates sort by what it can do, best first; without one, by reach + catch.

With rows picked (Ctrl or Shift for several):

- **Open report**: its asteroid report in Tracking (or double-click the row).
- **Plan a mission to it**: a Draft mission, saved and opened (in the program picked in the Programs tree, if any).
  - Passing Kerbin or one of its moons high enough to catch: *Capture Ast. X*. It goes from Kerbin's surface to low
    Kerbin orbit, where the stop says to wait for the pass, with its date, closest, v∞ and catch burn, and a task to meet
    and grab it. Its report has a purpose, three objectives (be in orbit before the day, grab it, catch it), a risk if
    it isn't tracked, and success: in orbit round the body. Its notes say to keep it tracked until it's caught.
  - Otherwise: *Meet Ast. X*, going to the mission's own place at its orbit round the Sun, linked to it in the save.
  - The tug picked, if any, is the mission's craft (vessel A). Reach + catch go in the last phase's **Extra** Δv, so the
    budget and the Rocket pane's check count them (that check doesn't know the rock's mass: the Tug column does). The
    notes give both. A pass by a moon has no reach worked out; its notes say to add the burns by hand.
- **Make a program…**: a new program, *Asteroid captures* (code AC, or AC2… if taken), Proposed, with a Draft mission
  each, numbered AC I, AC II… Each asteroid is a program objective (OBJ-01…) that its mission's objectives serve; each
  pass that hits is a risk. Objects that aren't tracked are left out.

The program is a starting point: rename it, add a craft to each mission, and plan the legs in Mission Planning.

## Status

The Status column shows where it is (round the Sun: its nearest and farthest from the Sun's centre in Gm, to set against
Kerbin's 13.6 Gm), its inclination and eccentricity, and when KSP first spotted it (`lct`). There's no orbit sketch, no
crew or mission time, and no flight log.

## Code

- Save reading: `KspSaveReader.ReadVessel` fills `SavedVessel.Discovery`, `.AsteroidLoaded`, `.OreAbundance`
- Rules and passes: `Asteroids` (Core/Ksp), tested in `AsteroidTests`
- Passes by every body: `PassFinder` (Core/Ksp, in Asteroids.cs), tested in `AsteroidTests`
- Draft missions: `AsteroidMissions.Plan` (Core/Ksp), tested in `AsteroidTests`
- Capture Δv and the tug check: `AsteroidCapture` (Core/Ksp), tested in `AsteroidCaptureTests`; the phase extra is set by
  `MissionBuilderViewModel.WithExtraDv`
- The report: `AsteroidReportViewModel`, the `AsteroidReportBody` template in `VesselsView.xaml`; the tree line is
  `VesselsViewModel.AsteroidSubtitle`
- The pane: `AsteroidsViewModel`, `AsteroidsView`; missions and programs are saved by
  `MissionBuilderViewModel.NewMissionFrom` / `.NewProgramWith`
