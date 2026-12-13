# Vessels: roles, notes, pictures and the vessel report

The Vessels pane lists every vessel in the linked KSP save and every saved design. Picking a vessel opens its **Vessel
page**: a report on that craft that you can copy or save as a picture.

## Roles

KSP's vessel types are too coarse. A sweeper, a science satellite and a tanker all show up as *Probe* or *Ship*. So each
vessel can have a **role** that says what it's for.

- You set it with the **Role** box on the Vessel page. Pick one from the list (Tanker, Sweeper, Science satellite,
  Survey satellite, Hauler, Crew transfer, Tug, Relay, …) or type your own.
- Until you pick one, the vessel goes by KSP's own type. Clearing the box, or typing KSP's type, goes back to it.
- The planner never guesses a role from routes, relay groups or sweeps. Only you set it.
- A role belongs to its save, like the rest of the planner's data.

**Fleet view.** The Vessels pane has a search box (it matches a vessel's name or role, and a design's name), a role
filter (only the roles in use in the save are listed), and **Group by**: *Body* (as before) or *Role*. Each vessel's line
shows its role in place of KSP's type.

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
- **Mass & propulsion, fuel and resources, engines, flight log, parts:** as before.

## Storage

The `vessel_profiles` table, one row per save and vessel: role, notes, picture and the picture's file name. It's keyed by
the vessel's save id (`pid`). The vessel's name is kept too, because KSP makes a new vessel with a new id on undocking.
When a profile's vessel is gone from the save and exactly one vessel now has its name (and no profile of its own), the
profile moves to that vessel. A profile with nothing left in it is deleted. It's carried over when the database is
rebuilt.

- Code: `VesselProfileRepository` (Data), `VesselProfiles` (App/Services), `VesselDetailViewModel`, `VesselsView`,
  `OrbitSketch`; tested in `VesselProfileTests`
