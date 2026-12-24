# Science gaps

> Status: stage 1 (the table, committed), stage 2 (the map), stage 3 (upcoming passes) and stage 4 ("Scan now" in game) built 2026-11-15 on branch `science`, not yet tried in game. Stage 5 (crew and links) is still a plan. Stage 6, the pane rebuilt around where to land next with Land here, built 2026-12-20 on branch `science-screen` (0.3.26), not yet tried in game. The sums are under [How the numbers are worked out](#how-the-numbers-are-worked-out).

Running the gravioli detector over every biome just to find out whether it still pays is tedious. The planner already knows what the game knows: which experiment has earned what, where. This feature puts that on a map and tells you **when** the vessel you're flying (probe, station or ship) is over somewhere that still pays, so you press the button then and not at random.

## What the game does (KSP 1.12, checked against ScienceDefs.cfg and the Protogen save)

- **A subject** is one experiment in one situation, sometimes in one biome: `gravityScan@MinmusInSpaceLowLowlands`, `infraredTelescope@KerbinInSpaceHigh`. The save keeps one record per subject anyone has collected, under `SCENARIO { name = ResearchAndDevelopment › Science { id, sci, cap, sbv, scv, dsc } }`.
  - `sbv`: the body's multiplier for that situation (Kerbin space high 1.5, Minmus space low 4).
  - `cap`: the experiment's `scienceCap` × `sbv` (gravity scan 22 × 1.5 = 33).
  - `sci`: science earned so far. `scv`: what's left as a fraction, 1 − sci/cap (16.8 of 33 → 0.491).
  - A subject with no record has never been collected, so all of it is still there.
- **Situations** are bits: landed 1, splashed 2, flying low 4, flying high 8, space low 16, space high 32. Each experiment has a `situationMask` (where it works) and a `biomeMask` (where biome matters). The boundaries are per body: the atmosphere's flying-high line and the space-high line.
- **Stock experiments** (from `GameData/Squad/Resources/ScienceDefs.cfg`):

| Experiment | Works | Biome matters | Base / cap |
|---|---|---|---|
| Gravity scan (gravioli) | landed, splashed, space low, space high | all of them | 20 / 22 |
| Seismic scan | landed | yes | 20 / 22 |
| Temperature scan | everywhere | landed, splashed, flying low | 8 / 8 |
| Barometer | everywhere | landed, splashed | 12 / 12 |
| Mystery goo, materials bay | everywhere | landed, splashed | 10 / 13, 25 / 32 |
| Crew report | everywhere | landed, splashed, flying low | 5 / 5 |
| Atmosphere analysis | landed, flying low/high (needs air) | same | 20 / 24 |
| Infrared telescope | space high | no | 15 / 22 |
| Magnetometer | space low, space high | no | 45 / 45 |

  The gravioli detector is the one that pays most for checking biomes from orbit: biome matters even in space high.
- **Data carried but not yet home** isn't in the R&D records. It sits on vessels in the save as `ScienceData { subjectID, data, ... }` inside experiment parts and containers. A second copy of the same subject is worth less when it comes home, so the planner counts what's aboard as already taken.
- **Transmitting** gives a fraction of the value (each experiment part's `xmitDataScalar`; a carried copy keeps it as `xmit`), and only what it earned fills the subject. Sending again pays less each time, and stops paying altogether once the subject holds about that fraction of its cap ([below](#what-a-run-of-an-experiment-earns)). Recovering gives all of it. A probe that never comes home only ever transmits.

## The planner's rules

**What's left** in a subject = cap − sci − (what carried copies will earn); counted sent, it's the sending ceiling − sci − (what the copies will earn sent). One run now earns base × sbv × (1 − earned ÷ cap) recovered, or that × the part's transmit fraction sent home, up to the sending ceiling; carried copies are counted first, the same way ([below](#what-a-run-of-an-experiment-earns)). KSP's `GetSubjectValue` was checked: it's exactly 1 − earned ÷ cap. The save's career science multiplier (`ScienceGainMultiplier`, 1 in Protogen) isn't applied.

**Experiments aboard** come from the vessel's parts (`ModuleScienceExperiment` and its `experimentID`), so modded experiments count if they use the stock module. Crew report needs crew. EVA report and surface sample need a kerbal outside and aren't part-based, so they get their own line: "EVA here pays N".

### 1. The Science pane (Tools › Science)

The pane answers one question: **where should this ship go next for science?** Every number on it is science **still to earn** from one more run of each experiment. Nothing on it counts what you already have.

- **The game's data first.** The experiment list, which parts run which (and each part's transmit fraction), each body's multipliers, biomes and atmosphere, and where Breaking Ground's surface features stand come from the game once per save, through the add-on's `PlannerScience` service. The pane fetches them on its own the first time it sees the live link (and again once if the catalog has no surface features yet), or with *Fetch science data from KSP*. Kept in the database (`science_catalogs`), so after that it works without the game.
- **Ship, Going to, Results** across the top.
  - *Ship*: every vessel in the save that carries an experiment, or "Any ship (every experiment)". It starts on the ship you're flying and follows it until you pick one by hand. Only what the ship carries is counted (its parts, and with crew the EVA report and surface sample).
  - *Going to*: the body. Picking a ship moves it to where the ship is.
  - *Results*: **Bring home** (recovered, the full value) or **Transmit** (sent by antenna, a share set by each part). A result earns one or the other, never both, so only one number is shown. Picking a ship sets it: transmit for an uncrewed one, bring home for a crewed one.
- **Where next?** (closed at first, worked out only when opened) compares every world with ground: what its best biome still pays in one landing, every biome together, the Δv from where the ship is (or the launch pad) down to its surface, and from its surface back to Kerbin's, both off the Δv map with aerobraking where the map allows it. Worlds that pay about the same (within 5%) are ordered by Δv there. Clicking a row goes to that world.
- **The map** shows the body flattened (north up, 180° W on the left), each biome by what one run still pays in the situation picked above it, Landed to start with on a body with ground. Brighter amber is more to earn; near black is nothing left; dark grey is where nothing can run. Landed ships and bases (▲), flags (⚑) and the numbered best spots are marked on it; the spot picked is ◎. Hover for the biome and what it pays; click to pick a spot there. The "Map of" box narrows the whole pane to one experiment. Where the biomes are comes from the add-on's `BiomeGrid` on a 1° grid, once per body per save (`science_biome_maps`); it's fetched on its own when the body is picked while connected, or with *Fetch biome map from KSP*.
- **Best spots to land**: the best spot in each biome, best first ([below](#where-to-land)). Each row has what landing there still pays, with a second biome next door when there is one ("Highlands + East Crater"), about the Δv to land from the ship's orbit (or the map's low orbit), and the ground's steepness when the body is baked. Picking a row picks that spot.
- **The spot picked**, beside the map (under it in a narrow pane): the biome, where it is, what it still pays and each experiment's share, the biome next door, the ground, the landing Δv, and for a ship around the body whether its fuel covers landing and, bringing the results home, getting back to Kerbin (Δv map). Surface features that stand in that biome and experiments run by deployed ground equipment are listed apart, *not counted* in the total ([Extras](#extras-not-counted-in-a-place)).
- **Land here**:
  - The ship is in a closed orbit around the body: From here (Flight) opens with the ship picked, Land at a spot chosen, the spot ("Highlands science") first in its list, and the landing planned. You pick the way down there, then fly it or hand it to Traffic Control. Nothing is flown until you say.
  - The ship (or "Any ship") is anywhere else on the Δv map: **Plan a mission here** makes a draft mission and opens it in Mission Planning: from the ship's low orbit or surface (the launch pad for "Any ship"), a landing at the spot with the experiments as its task, then back to Kerbin's surface when the results are brought home. The ship is linked as its vessel. Fly this mission flies it.
  - The ship is already on the ground there, or passing the body without being captured: the button says why it can't (hops across the ground aren't planned).
- **From orbit: upcoming passes** for the picked ship, worked out from its orbit, the body's rotation and the altitude lines ([below](#when-an-orbit-passes-over-somewhere-that-pays)). The ground track and biome lookup are the same ones ore coverage uses. For example:
  - "now, for 6m · 80 · Lowlands, space low · Gravity Scan 80"
  - "in 19m, for 12m · 50 · Midlands, space high · Gravity Scan 50" (an elliptical orbit crosses the space-high line, so that changes too)

  - It covers the next 3 orbits, from the vessel's orbit in the save (or the live game's clock when connected), and follows the "Map of" box.
  - Only stretches that pay at least 1 point and last at least 5 seconds are listed. Where no experiment's subject depends on the biome (the magnetometer), a whole situation is one stretch.
  - It needs the body's biome map, and the vessel in a closed orbit around the picked body. It stops where the orbit meets the ground.
  - This is also how a probe in the background is planned for: the game can only run experiments on the vessel you're flying, so the pane tells you when it's worth switching to it.
- **Every biome**: the full table, one row per biome, then KSC's buildings (landed only, marked "(KSC)"), then *Anywhere* for experiments whose subject has no biome in that situation. One column per situation the experiments can use at that body. Each cell is what one run of each experiment still earns there, counted as picked; ✓ means under 1 point; hover for each experiment's brought-home and transmitted values, what's left of its cap, and copies already aboard.

#### Extras: not counted in a place

Two kinds of experiment need more than being there, so they're never in a place's total, the table or the map:

- **Surface features** (Breaking Ground's `ROCScience_…`: Mun stones, Kerbin's baobab trees, Dres's craters) can only be scanned on their own world, in the biomes they stand in, and only once you find one. Each has one subject per body, with no biome. The add-on's `SurfaceFeatures` call reads where each kind stands from the game (`ROCManager`'s definitions: body and biomes). Until a catalog has that, a feature goes by its name: "MunStone" is the Mun's, "DunaEjectaOnIke" is Ike's, and it's listed for every biome there. They used to be counted in every body's *Anywhere* row, which put a Baobab Tree Scan on the Mun (2026-12-20).
- **Deployed experiments** (`deployed…`: the seismic sensor, weather station, goo observation and ion collector) are run by equipment set out on the ground, not by a visiting craft's parts.

They're listed under the spot picked, with what each still pays brought home. Code: `ScienceExtras` (src/KspFlightPlanner.Core/Ksp/ScienceTrips.cs).

### 2. "Scan now" in game

Part of the add-on (`mod/KspFlightPlanner.AddOns`, new `Science/` folder) and runs in game, so it works without the app open. It asks the game directly for the active vessel's biome and situation and the R&D records, which is more exact than polling over kRPC.

- When the active vessel enters a biome or situation where something aboard still pays at least the threshold, it puts up a screen message. Every vessel, crewed or not, is judged by what sending the result home earns ("Scan now: over Minmus Lowlands (space low): Gravity Scan 32 sent"). Science that pays only when brought home isn't told: the alerts are for what can be sent (2026-12-14; it used to say "(bring it home)"). It shows once per entry (and on switching vessels), not every frame. It looks twice a second.
- What counts: each working experiment part aboard (`ModuleScienceExperiment`, not inoperable), the crew report only with crew, and with crew aboard the EVA report and surface sample, marked "(EVA)". Copies of the same subject already in the vessel's parts count as taken, as in the pane. KSC's buildings count as their own biomes when landed on them, the way the game names subjects.
- Settings, per save, in KSP's difficulty settings under *KSP Flight Planner › Science*: *Scan now alerts* (on) and *Alert when a run pays at least* (1 point). Career and science saves only; sandbox keeps no science.
- It doesn't press any buttons. Running the experiment stays your call.
- Code: `mod/KspFlightPlanner.AddOns/Science/ScanNow.cs`, `ScienceSettings.cs`.

## How the numbers are worked out

### What a run of an experiment earns

A subject is one experiment in one situation at one body, sometimes in one biome. Its cap is the experiment's science cap times the body's multiplier for that situation, and each result earns less as the subject fills up:

```
cap      = scienceCap × m                        (m: the body's multiplier for the situation, the save's sbv)
ref      = data ÷ dataScale × m                  (one run = baseValue × dataScale of data, so ref = baseValue × m)
next     = min(ref × (1 − earned ÷ cap) × x, cap)        (x: the part's transmit fraction, xmitDataScalar; 1 recovered)
ceiling  = Lerp(ref, cap, x) × x                 (= cap recovered; about x × cap sent)
earns    = max(0, min(earned + next, ceiling) − earned)
```

`1 − earned ÷ cap` is the save's `scv`. KSP's `ResearchAndDevelopment.GetSubjectValue` is exactly this, with no floor, so the planner never lets a value go below 0. Data a vessel is still carrying hasn't been counted in `earned` yet. The planner brings each carried copy home first, in turn, and works out the next run from what's left after them. Sent home, a result earns its value × x, and only that much is added to `earned`, so the subject fills more slowly. **Sending can never take a subject past the ceiling.** Once it's there, sending earns 0 and only recovering the data gets the rest. A subject already filled past it by recovered data pays nothing sent. For the sent figure the carried copies are sent too, each with its own x (the save's `xmit`).

Worked example (gravity scan: baseValue 20, scienceCap 22, dataScale 3):

1. Kerbin, space high over Grasslands: m = 1.5, so cap = 22 × 1.5 = **33**. The save has earned 16.8, so the next run earns 20 × 1.5 × (1 − 16.8 ÷ 33) = 30 × 0.491 = **14.73**, and 33 − 16.8 = 16.2 is left
2. Kerbin, space high over Highlands, never scanned: the first run earns 20 × 1.5 = **30** of 33
3. Minmus, space low over Lowlands (m = 4, cap 88), nothing earned yet, but a probe carries one run (60 data). That copy will earn 60 ÷ 3 × 4 × 1 = 80, leaving 8. Another run would earn 20 × 4 × (1 − 80 ÷ 88) = **7.27**
4. The same, but the probe only sends (the gravioli detector's x = 0.4): the ceiling is Lerp(80, 88, 0.4) × 0.4 = 83.2 × 0.4 = **33.28**. The copy earns 80 × 0.4 = 32, under it. Another run sent would be 80 × (1 − 32 ÷ 88) × 0.4 = 20.4, but only 33.28 − 32 = **1.28** fits under the ceiling (`Sending_home_earns_the_parts_share_and_fills_the_subject_only_that_much`)
5. The Mun, landed in the Midlands (m = 4, cap 88), 44.8 already in from recovered data. Sent with the gravioli detector it earns **0**: 44.8 is past the 33.28 ceiling. Recovered, a run would still earn 80 × (1 − 44.8 ÷ 88) = 39.3. Science Officers sent this three times for nothing on 2026-11-20, before the ceiling was counted (`Sending_pays_nothing_once_the_subject_is_past_the_sending_ceiling`)

- Code: `ScienceGaps.Entry`, `.Value`, `.SendingCeiling`, `.TransmitFractions` (src/KspFlightPlanner.Core/Ksp/Science.cs); in game, `ScanNow.Value` and `.WhatPays` (mod/KspFlightPlanner.AddOns/Science/ScanNow.cs), used by Science Officers too
- Source: KSP 1.12's `ResearchAndDevelopment.GetScienceValue`, `GetReferenceDataValue` and `GetSubjectValue` (read from the game's Assembly-CSharp on 2026-11-20), and the save's `Science { sci, cap, sbv, scv }` records (scv = 1 − sci ÷ cap in every record); experiment values from `GameData/Squad/Resources/ScienceDefs.cfg`

### When an orbit passes over somewhere that pays

The vessel's place over the ground is the same ground track as a survey pass ([SURVEY.md “What a pass maps”](SURVEY.md#what-a-pass-maps)): position r(t) from its orbit, latitude φ = asin(r_z / |r|), longitude λ = atan2(r_y, r_x) − θ₀ − ω·t. The biome is the biome map's nearest grid point to (φ, λ). The situation comes from the altitude h = |r| − R, the way KSP works it out for a craft in flight:

```
h < atmosphere height       →  flying: low below the flying-high line, high above it
otherwise                   →  space:  low below the space-high line, high above it
```

At each step the pass's value is the biome's cell plus the "Anywhere" cell for that situation (above). Only a biome where some experiment's subject depends on it starts a new stretch; where none does, the whole situation is one stretch. A stretch is shown when it pays at least 1 point and lasts at least 5 s (shorter ones are biome edges flickering on the 1° grid). The walk covers the next 3 orbits, in steps of half a grid degree over the ground at the current height, Δt = 0.5° / (h_orbit / |r|² + ω) with h_orbit = √(μ a (1 − e²)), and never longer than T / 720 so the altitude lines aren't stepped over. It stops where the orbit meets the ground.

Worked example — Minmus (μ = 1.7658 × 10⁹ m³/s², R = 60 km, space-high line 30 km, multipliers space low 4 and space high 2.5), gravity scan with nothing earned, a map split into a northern and a southern biome:
1. **20 km circular polar**: a = 80 km, T = 2π√(a³/μ) = 2π × 538.5 = **3,383 s**. The vessel is always space low, so it's 20 × 4 = **80** in each biome, alternating every half orbit (**1,692 s**) as it crosses the equator (`A_polar_orbit_alternates_hemispheres_in_space_low`)
2. **10 × 100 km**: a = 115 km, e = 45 / 115 = 0.391, T = **5,831 s**. It's below 30 km within true anomaly ±acos((a(1 − e²)/(R + 30 km) − 1)/e) = ±77.9° of periapsis, which by Kepler's equation is **1,218 s** of each orbit: space low there (80 a biome), space high (20 × 2.5 = **50**) the rest (`An_elliptical_orbit_crosses_the_space_high_line`)

- Code: `SciencePasses.Upcoming`, `ScienceBody.InFlightAt` (src/KspFlightPlanner.Core/Ksp/Science.cs). Tested in `SciencePassTests`
- Source: [SURVEY.md “What a pass maps”](SURVEY.md#what-a-pass-maps); KSP's `ScienceUtil.GetExperimentSituation` (flying below the atmosphere's edge, `flyingAltitudeThreshold`, `spaceAltitudeThreshold`)

## Where to land

These are the planner's own rules for picking spots, not orbital mechanics; the landing Δv they use is in [MATH.md §2.6](MATH.md).

- **A spot's value** is what one run of each experiment still earns landed in its biome, plus the *Anywhere* row's landed cell.
- **Inside its biome**: only grid points whose eight neighbours on the 1° map are the same biome are candidates, so a landing a little off the spot is still in it.
- **Next door**: the most rewarding other biome (still paying at least 1 point) within 10 km, or 3 grid steps where that's further (a big world: about 31 km on Kerbin), measured along the surface. A spot's total is its own value plus that one's. The same two biomes aren't listed twice.
- **Water**: on a body with an ocean, a point under the datum on the surface bake is sea; without a bake, biomes named Water, Sea, Ocean, Shallows, Bay or Lake are. Neither is a spot or a next door.
- **Order**: most science first, counting totals within 5% of each other as equal; then not steep (over 8° across the bake's grid, from the heights one step north, south, east and west); then the least landing Δv (to 10 m/s); then nearest the equator.
- **Landing Δv**, an estimate (From here plans the real one): a plane change when the orbit doesn't reach the spot's latitude, 2·v·sin(Δi/2) from the inclination to |latitude| + 1° (MATH.md §2.3, as `LandingFlights` decides it), then the deorbit and braking of `Landing.Plan` at the ship's orbit height (the semi-major axis), or the map's low orbit there with an equatorial orbit when the ship isn't around the body. Worked example: from a 14 km equatorial orbit of the Mun (v = √(6.5138 × 10¹⁰ / 214,000) = 551.7 m/s), a spot at 30° N costs 2 × 551.7 × sin(15.5°) = **294.9 m/s** more than one on the equator (`Landing_away_from_the_orbits_plane_costs_the_tilt`).
- Code: `ScienceSpots`, `ScienceTrips` (src/KspFlightPlanner.Core/Ksp/ScienceTrips.cs); tested in `ScienceTripTests`.

## Pieces

- **Core:** save reading for R&D subjects and carried `ScienceData`; `ScienceGaps` (what's left per biome × situation for a set of experiments); `SciencePasses`; `ScienceExtras`, `ScienceSpots`, `ScienceTrips` (spots, worlds and the mission made).
- **Add-on:** `PlannerScience` kRPC calls for the experiment definitions, parts, bodies and surface features; the biome grid; the in-game "Scan now" watcher.
- **Data:** the catalog and biome maps per save, fetched once from the game. Subjects are read fresh from each save update, so a quickload just shows what the save says.
- **App:** `KspLink.Science.cs`, the Science pane (`ScienceViewModel`, `ScienceViewModel.Landing.cs`, `ScienceView`), From here's `LandAt`, wired in App.xaml.cs.

## Stages

1. **Gap table from the save.** Subjects + carried data + definitions → per-biome table for a body. Needs only the save and one fetch of definitions. Built.
2. **Map.** Colour the biome grid by what's left. Built.
3. **Upcoming passes** for a picked vessel. Built.
4. **Scan now** in game. Built.
5. **Crew and links** (built 2026-11-15, not tried in game). A Science Officer on duty at a station, or at KSC for Kerbin's SOI, runs and sends the experiments of linked probes you aren't flying: same SOI and a CommNet path. The rules are in [KERBIN-RESOURCES.md “Survey and science roles”](KERBIN-RESOURCES.md#survey-and-science-roles).
6. **Where to land next** (built 2026-12-20, 0.3.26, not tried in game). The pane rebuilt around picking a spot: one number at a time, best spots with a second biome next door, extras kept apart, Land here into From here or a new mission, Where next across worlds. The add-on's `SurfaceFeatures` call needs the add-on installed again (`-p:Install=true`) and KSP restarted.

## Open questions

- KSC's mini-biomes (the buildings around the space centre) are biomes too. Show them, or leave them out of the map and list them separately?
- Science labs: data processed in a Mobile Processing Lab earns separately and doesn't use up the subject. Out of scope for the first cut?
- Asteroid and comet samples: per-object subjects, out of scope for now.
