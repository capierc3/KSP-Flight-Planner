# Landing pad

A part for landing on at a base: the **LP-16 Folding Landing Pad** (Ground parts, Advanced Landing tech). It travels as a crate and unfolds on the ground into a level, round, 16 m pad. Status 2026-12-23: first test version, medium round only, with the fuel line and landings on it; none of it tried in game yet.

![Markings](images/landing-pad-markings.png)

## Using it

- **The crate** is 2.5 m across, 0.8 m tall and 0.35 t. It has nodes on its top and bottom and attaches to the side of a part by its bottom. Engineers can move it in EVA construction (one is enough on the Mun and smaller: it weighs 570 N there, under KSP's 588 N limit per kerbal). It doesn't fit in cargo storage. Put down partly in the ground it lifts itself out; KSP blew one up for that (2026-12-24).
- **Unfold landing pad** (right-click, from up to 200 m, no kerbal needed): the crate must be off the ship, resting on the ground, with nothing under or within 0.5 m of the deck's circle, up to 2 m above the deck. That goes by the real shape of parts (their colliders), so a radiator reaching over from a base counts; it says which part it is. The ramp's path is checked too: *Shortest* takes the shortest side that's clear, a side you picked is refused if it isn't. **Ground here** shows the slope first, and **Ramp side** picks where the ramp goes (*Shortest* is usually the high side).
- **Pad number** and **Name on the pad...** can be changed at any time. The number starts at the lowest one no other pad within 400 m has. The name is the nearest landed base's within 200 m and follows that base if it's renamed; your own text stays as typed, and an empty one paints nothing.
- **Lamps** are green when the pad is free and red with a craft on it. **On the pad** names the craft.
- **Fold landing pad** turns it back into a crate where it stands.
- The craft becomes "Min Base Pad 1", a Base, so KSP's debris limit never clears it. A name you give the craft yourself is left alone.

## Standing level

Heights come from rays down onto the terrain (KSP's layer 15) over the pad's circle, eight rings of 24:

```
deck underside = highest ground under the pad + 0.2 m       deck 0.3 m thick
leg i          = deck underside − ground under foot i       six legs, 6.6 m out; refused over 3 m
slope          = largest atan(|h(a) − h(a + 180°)| / 16 m) over opposite points of the edge
ramp           = shortest run L with deck top − L·tan 15° ≤ the ground across the ramp's width − 0.4 m, up to 14 m
                 (as deep as it gets, if there's no room for 0.4 m)
```

Worked example: a plane sloping 8° has 16·tan 8° = 2.25 m between the edges. The longest leg is 2.15 m, the shortest 0.50 m, and the ramp on the high side runs 2.3 m. At 14° a leg would need 3.6 m, so the pad doesn't unfold.

The first pads stood tilted toward the low side (3.3° on a 5.1° slope, 2026-12-24): KSP turns the part back toward the slope, even with its physics body frozen (what does it isn't found). So the body is kinematic while unfolded, and the deck, legs and ramp are pinned to their saved place and angle every frame, apart from the part.

The ramp's end is buried so that uneven ground, or ground drawn a little off the solid ground (Parallax), doesn't leave it hanging. The log has a line after each unfolding and loading with the pad's tilt and how far its feet and ramp are from the solid ground.

The legs are for looks. The pad holds because it's frozen to the ground the way KSP's ground anchor is (`ModuleGroundPart`: `RigidbodyConstraints.FreezeAll`, `PermanentGroundContact`), and kinematic besides. Unfolded it counts as 40 t, so no kerbal can carry it off.

**Loading.** When KSP takes a lone landed part off rails it moves it to suit the ground under its middle and tilts it to the slope (`Vessel.CheckGroundCollision`). So the pad saves its latitude, longitude, altitude and rotation against the body, and goes back to them in the same frame, on `onVesselGoOffRails`.

**A craft on the pad** counts as landed, because KSP passes "landed" on from a landed craft it's touching (`Part.LandedCollisionChecks`).

## Paint

The deck texture is drawn north up, and its spots on the mesh are turned to where north is from the pad. The name and numbers are painted onto it in game from a sheet of letters. The deck picture's alpha is how much paint is left at each spot, so the letters wear with the rest.

## Landing on it

**In the planner:** From here › Land at a spot lists unfolded pads first, as "Min Base Pad 1 (Unfolded pad)", free ones before taken ones, then by number. The spot is the middle of the deck and its height is the deck's top, so the burns are planned to the deck. Pads come from the save, so a pad just unfolded shows after KSP next saves. Missions' landing stops list them too.

In the Vessels pane a pad is listed under its base (the add-on's rule: the base stored with it while within 200 m, else the nearest), with "free" or who is on it. The base's report lists its pads under **Landing pads built here**; spots typed by hand are a separate list below, while editing.

**In the game:** Traffic Control looks for a pad when a landing starts, and again as the descent begins. A spot within 8 m of a pad's middle means that pad.

- **Flown near you:** the deck is the ground once it's within 12 m of the middle. It holds 6 m up until it's within 2 m of the middle and slower than 0.5 m/s across (40 s at most), then sets down level. Low on fuel, it comes straight down as before. The pad is let load from 60 km for this.
- **On rails:** it's set down with its feet over the deck instead of the ground.
- **Taken:** with another craft on the pad, it lands on the ground 35 m from the pad's middle, on the side away from the base if that's clear by 20 m, and says so.
- **Loading later:** if KSP sets a craft on the ground because the pad under it hasn't loaded yet (`Vessel.CheckGroundCollision`), `PadKeeper` puts it back where it stood.

## The fuel line

A pad within 200 m of a landed craft of type Base is joined to that base's fuel: the one picked under **Name on the pad...** if it's in reach, else the nearest. FUEL is painted on the deck while there is one. The craft on the pad stays a craft of its own (nothing docks), and the Refueler lists it with the base's as "STOT-01, on pad 1": in its own window (flying either one), the Station window, and the base's page in the planner. Fill and unload are started by hand.

**Unload** is a plain pump, at the standard port's rate. **Fill** goes on until the craft is full:

| | What the craft gets | The base's own tanks |
|---|---|---|
| Base loaded | Pumped from the base's unlocked tanks as KSP's converters fill them | Drained by that, filled by KSP |
| Nobody at the base | What the base would make, added to the craft | Left alone; KSP catches them up at the next visit, as far as they have room |

A base that isn't making fuel just pumps from its tanks, near or away. The job ends when the craft is full of what the base can give, or 10 s after it leaves the pad.

**The rate** is read every 2 s while the base is loaded and there's a pad joined to it, and kept in the save (`MADE` nodes in the Refueler scenario). So a base must be visited once with its pad set up.

```
drill      ore/s = efficiency · ore abundance here · bonus · heat          (ModuleResourceHarvester)
recipe     ore/s, fuel/s = the recipe's own ratios · bonus · heat           (ModuleResourceConverter, ore and power in only)
share      s = min(1, Σ drills' ore ÷ Σ ore wanted by the recipes with room for all they make)
fuel/s     = Σ recipe's fuel · s, recipes stopping as the craft fills
```

- **Stored ore isn't counted:** it would run the converters faster only for a while.
- **Bonus** is the crew's (KSP's own multiplier). **Heat** is what KSP's thermal curve leaves: as seen while the part works with its core up to temperature, or at its goal temperature until that's been seen. With the tanks full nothing works and the cores cool, which isn't the rate it has.
- **Power:** drills and recipes are both scaled by the share of their charge the base can make averaged over a day and night, after everything else it runs, from the same figures as the Station window's Power section. The Refueler says so when it's under 100%.

Worked example: three Planetary Base ISRUs on LF+Ox take 0.4 ore/s each and make 0.36 LF and 0.44 Ox. With drills bringing up 0.3 ore/s, s = 0.3 ÷ 1.2 = 0.25, so the base makes 0.27 LF/s and 0.33 Ox/s. An empty tanker of 4,590 LF and 5,610 Ox is full in 4,590 ÷ 0.27 = 17,000 s, about 4.7 hours.

## Not done yet

- Square pads and the other sizes.
- Starting the fill, and the trip back up, on their own (the Dispatcher).

## Code

| File | What |
|---|---|
| `mod/KspFlightPlanner.AddOns/LandingPad/ModuleFoldingLandingPad.cs` | The part: unfolding, ground lock, names, lamps, menu |
| `.../Pads.cs` | Finding pads, who is on them and their base, loaded or not; `PadKeeper` |
| `mod/.../Refueler/BaseProduction.cs`, `PadFill.cs` | What a base makes; filling a craft from it (tested in `PadFillTests`) |
| `src/KspFlightPlanner.Core/Landing.cs`, `Ksp/KspSave.cs` | Pads read from the save and offered as spots |
| `.../PadGround.cs` | Deck height, legs, ramp (tested in `PadGroundTests`) |
| `.../PadShape.cs`, `PadPaint.cs`, `PadArt.cs` | Shapes, painting, loading the art |
| `.../padCrate.cfg`, `padCrate.mu`, `padCrate.png`, `PluginData/` | The part's config, model and art |
| `tools/landing-pad-art.py` | Makes the model and all the art (Pillow, numpy) |

- Source: KSP 1.12.5's `ModuleGroundPart`, `Vessel.CheckGroundCollision`, `Part.LandedCollisionChecks` and `PartReader` (the .mu layout), read from Assembly-CSharp
