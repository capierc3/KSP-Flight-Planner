# Designs: saved designs and the ships built from them

Saved designs (the `.craft` files in the linked save's `Ships/VAB` and `Ships/SPH`) live in **Engineering**, not in
Tracking: Tracking is what's flying; Designs is what's on the drawing board. This is the first, small step; a bigger
Engineering update is planned for later.

## The Designs pane and the Design report

- **Designs** (left side of Engineering, beside Rocket and Parts) lists every design by building, VAB then SPH, with its
  vacuum Δv, stage count and launch mass. The search box matches a design's name.
- Picking one opens it in the **Design report** tab, titled after it ("Kerb Shuttle mk2 Report"): total Δv, the stages in
  firing order, fuel at launch, mass and parts (worked out as in ROCKETS-AND-MISSIONS.md, "A saved design's
  stage-by-stage Δv"). The Craft sheet is still where a design is taken apart in depth.
- A layout saved before the Designs pane existed gets the Designs pane and the Design report added once
  (`DockWorkspace.AddedPanes`); close them and they stay closed.

## Ships built from it

The Design report lists the ships in the save built from that design, each with its role and where it is. Click a name
for its report in Tracking. A ship gets there in one of two ways:

| Link | Made by | Undone by |
|---|---|---|
| **Mission** | A mission vessel with both a design and a save vessel picked (Mission pane). Several missions are listed together. | Changing the mission's vessel |
| **By hand** | *Link* on the Design report, picking a ship in the save | *Unlink* on that row |

- A ship has at most one hand link: linking it to another design moves it (the list says which design it's linked to now).
- A hand link wins over a mission's for the same ship, so no ship is listed twice.
- A mission vessel linked to a craft in flight without a design (`vessel:<id>`) is no design link.
- A mission's ship that's gone from the save isn't listed; a hand-linked one is, as "not in the save now", so it can be
  unlinked.
- Mission links are read again whenever the Design report comes to the front.

Storage: hand links are `vessel_profiles.design_path` (by save and vessel id, with the vessel's role, notes and picture);
mission links are read from `mission_vessels` (`MissionRepository.DesignLinks`). Code: `DesignsViewModel`,
`DesignDetailViewModel` (Ships), `DesignListView`.
