# Surface traffic: lift-offs and landings by Traffic Control

**Status (2026-12-14):** first flying built (0.3.25), not tried in game yet. Branch `surface-traffic`, off `kerbin-resources` (a5a34ee). Uncommitted until tried.

**Decided 2026-12-14:**
- Test first on open ground in front of Min Base's "front door" port. A typed latitude/longitude is enough for now; a landing pad part comes later.
- Traffic Control flies **probes**, and crewed craft with a **pilot in a command part** (pod or cockpit).
- **No controller rules** for these legs yet: lift-offs and landings (and the burns of a landing) skip them (`Route.NoControllers`). Rules come after the flying is proven.
- Flown **only near the player** (physics on) for now. Nothing is made on rails: a landing or lift-off nobody is near is called off, said in game.

**How to try it (built):**
- **Landing:** From here › Land at a spot (type the lat/lon), pick a way, then **Fly it in the background**. The burns down are flown as usual; the braking is not a burn: the add-on starts the descent about two minutes plus a braking burn's length before the planner's braking time, brakes, steers onto the spot and sets it down. A craft docked in the stack you're flying (Plan for: the docked craft) is undocked when it's sent, backs off, and you're switched to it, since it would otherwise drift out of range before a burn hours away.
- **Lift off into orbit:** with the landed craft in flight, From here shows **Lift off into orbit round …**: heading, orbit height, seconds from now, **Lift off**.
- **Lift off to meet a station:** Rendezvous pane, launch from the landed craft, pick a lift-off, **Lift off with Traffic Control**. Once round, the route goes "off course" on purpose, the planner (running) plans the meeting from the real orbit, and it flies on to dock as any trip.

Traffic Control (TC) already flies a route craft from orbit to orbit: burns, coming in, docking and leaving ([TRAFFIC-CONTROLLER.md](TRAFFIC-CONTROLLER.md)). This adds the surface end of a trip on **airless bodies**, starting with the **Mun and Minmus**:

| Trip | What TC flies |
|---|---|
| **Station → base** | Undock and back off (built), deorbit and track-fix burns (planned by §2.9, flown as ordinary burns), then the **braking burn and touchdown** (new) |
| **Base → station** | **Lift-off and climb** at the right time and heading (new), then the meeting, coming in and docking (built) |
| **Base → orbit** | **Lift-off and climb** into an orbit at a chosen height and heading or inclination (new), ending like a Go to orbit trip ([MATH.md §10.4](MATH.md#104-trips-that-end-in-an-orbit)) |

Plus a helper for flying it by hand: a **heading marker on the navball** and a countdown to lift-off.

Out of scope for now: bodies with air (no drag model yet), pilots at a base acting as controllers, Kerbin launches.

- **Lift off to meet the station, from From here:** fly the landed craft, target the station in KSP, pick **Rendezvous with the target** and **Plan it**. It lists the lift-offs (into the station's plane going north or south, or due east for the shortest wait) with time and heading; pick one and **Fly it in the background**. Traffic Control lifts off then, climbs to an orbit 3 km under the station's low point, and the planner plans the meeting from there; it docks as any trip does.

## What already exists

| Piece | Where | Use here |
|---|---|---|
| When to lift off and which heading, from any surface spot to a craft in orbit | `Rendezvous.LaunchOptions`, `AscentProfile.Typical` ([MATH.md §4.5](MATH.md#45-when-and-where-to-launch) "Launching from anywhere") | The lift-off time and heading for Base → station. The Mun turns once in 38.6 h, Minmus in 11.2 h, so a base passes under a station's plane twice per turn; between those, a lift-off now pays a plane change |
| Heading for an inclination, and the extra Δv | `LaunchInclination.Plan` ([MATH.md §2.7](MATH.md#27-launching-into-an-inclined-orbit)) | Base → orbit at an inclination (written for Kerbin, works from any spot) |
| Landing at a spot from a real orbit: deorbit, track fix, braking | `LandingFlights.Options` / `.Plan` ([MATH.md §2.9](MATH.md#29-landing-at-a-spot-from-where-you-are)) | The burns of Station → base. The braking node is where the new descent flying takes over |
| Spots: landed craft, flags, waypoints, survey spots, landmarks, typed lat/lon | `Landing.Targets` | Landing zones (below) |
| Ground height and approach terrain | Surface bake, `Landing.ApproachPeak` | Climb clearance and the descent's low point |
| Burns, coming in, docking, leaving, course checks, re-plans | Rails and physics flyers | Everything once the craft is in orbit |
| Controllers: upload, slots, priority, critical burns, CommNet, departure approval | `Traffic/Controllers.cs` | The same rules, extended to lift-offs and landings |
| Fly mode: By hand / TC per step, Hand over | Mission Traffic Control (0.3.17) | Landing and launch steps become TC-capable |

## Landing zones

A landing aims at a **zone**: a spot plus a radius it must stop inside, and a clear ring round anything already there.

- **A typed latitude and longitude**, or any spot `Landing.Targets` lists. Radius 50 m by default.
- **A base's pad.** Stock has no landing pad part, so a pad is a part on a landed vessel with a **Landing pad** setting in its right-click menu, added by a ModuleManager patch the way port settings are (`TrafficPorts.cfg`). Patched onto the **Stamp-O-Tron Ground Anchor** (`groundAnchor`, stock, Squad/Parts/Cargo) so a dropped anchor marks a pad by itself, and offered on any part of a landed vessel so a base can name its own. The craft doesn't land *on* the part: it lands on the open ground beside it, at the pad's offset (default 30 m from the part, on the side away from the base, clear of the base's size plus 20 m).
- **Booking.** A pad is booked like a port: one craft per pad from the deorbit burn until it has moved off or lifted off. With all of a base's pads booked, a lander waits in orbit for the next pass.
- **Slope.** The surface bake gives the ground height; the slope at the spot comes from heights 10 m apart (from the bake's grid where it's fine enough, otherwise from the game when the body is loaded). Over 10° the zone gets a warning in the planner.

Parallax is installed with collidable scatter rocks, so touchdown has to cope with a small rock under one leg: the last metres are flown slowly and the craft is held level with SAS after touchdown.

## Lift-off and climb (new maths, MATH.md)

For an airless body the climb has no drag to fight, so the cheapest is to turn sideways as soon as the ground allows:

1. **Lift-off time and heading.** Base → station: from `Rendezvous.LaunchOptions` (in-plane pass, or lift off now and fix the plane in orbit, whichever the Least Δv / Sooner choice picks). Base → orbit: from §2.7 at the spot's latitude, given an inclination; or given a compass heading, the inclination it leads to is cos i = cos φ · sin az, shown in the planner.
2. **Rise** straight up until clear of the terrain ahead: the highest ground along the first few km of the ground track (surface bake), plus a margin.
3. **Pitch over** along the heading and burn until the apoapsis reaches the target height. A simple pitch law to start (pitch from the vertical speed wanted to keep clear of the ground), measured against the Δv the Δv map and `AscentProfile.Typical` assume.
4. **Coast and circularise** at apoapsis (an ordinary burn), then the trip goes on as any route from that orbit.

The planner works out the climb's Δv and end orbit ahead, so the meeting with the station is planned from the orbit the climb will leave it on, as today's rendezvous plan does with a climb time and downrange angle.

## Descent and touchdown (new maths, MATH.md)

The deorbit and track-fix burns are §2.9's and are flown like any burn. From the low point:

1. **Braking.** Hold surface retrograde with the vertical speed near zero, as §2.6 step 5 plans, aiming to stop a short way before and above the zone.
2. **Approach.** Steer the remaining horizontal speed so the stopping point falls on the zone (aim off surface retrograde by the miss, limited to a tilt that keeps the vertical speed in hand).
3. **Over the spot:** hover-slew sideways onto it at a few m/s.
4. **Down:** descend at a speed that falls with height (e.g. max(1.5 m/s, h / 10 s)), legs and lights deployed by about 200 m, throttle off on touchdown, SAS on.

Throughout, a ground guard: if the time to hit the ground at the present sink rate gets shorter than the time to stop, full upward thrust. The craft's own TWR decides whether the landing is possible at all; the planner already checks TWR at every landing ([MATH.md §7.2](MATH.md#72-twr-at-every-landing-and-lift-off)) and the add-on refuses a lander under 1.3 local TWR.

## Landing spots

A landing pad part ([LANDING-PAD.md](LANDING-PAD.md)) is a spot by itself: unfolded, it's offered first, at its deck's height. Without one, a base keeps a list of landing pads, each a name and a latitude and longitude, in its profile in the planner (with its role and notes, per save):

- **On its report page** (Vessels): its location ("49.587° N, 147.096° W on Minmus") under the heading and, while editing, **Landing spots by hand** with **＋ Pad**. A new pad is named the next free letter ("Pad A", "Pad B"…) and starts where the base sits, to nudge off it (on Minmus 0.03° is about 30 m). Each pad has its name, latitude and longitude to edit, ✕ to remove it, and how far it is from the base.
- **In From here › Land at a spot:** pads come first in Spot as "Min Base · Pad A". **Save spot** adds the latitude and longitude typed as a new pad of the nearest craft landed on that body within 5 km (the same spot twice isn't added again). With a base targeted in KSP, its first pad is picked.

## On rails (nobody watching)

Built 2026-12-15 (`SurfaceRails.cs`), modelled on the rails flyer for trips: a leg is flown with physics when the craft is loaded near the player, and made on rails when it isn't (the tracking station, the space centre, or flying something else out of range). With the player near it but the physics never coming on, it's called off as before.

- **Landing:** its burns down are made at their times as any trip's (the rocket equation on its tanks, the orbit set as the burn leaves it). At the braking time it pays for braking and touchdown, then is set down **landed, upright** at the spot: its long axis along the local up, its root over the ground by the height measured when the landing started (root to lowest collider along that axis, plus 2.5 m, since it was measured with the legs up and deployed legs reach lower; it drops onto its legs when it loads, at 1.6 m/s on Minmus, 2.9 m/s on the Mun), legs down (their saved deploy state too, so it loads standing on them) and wheel brakes on, in the save's copy too.
- **Lift-off:** at its time it pays for the climb and is put where the engines would cut, 30% of the way up (higher [over high ground](#over-high-ground)) and a little downrange along its heading, **coasting up to an apoapsis at the planned height**; legs up. The circularising burn there is then made as any trip's burn (on rails, or flown if the player comes near), as after a physics climb. Then the meeting with the station is planned from there (the planner running), or it's done when it only went to orbit.
- **Mid-flight:** the player leaving during a physics climb or descent finishes it on rails from where it is (the rest of the orbit's speed paid; or set down, paying for its speed and height).

```
landing   Δv = (|v| at the braking time + √(2 g h)) · 1.15 + 20 m/s      h: its height over the ground at the spot
lift-off  Δv = v_cut · 1.1 − v_ground · sin(heading)                      v_cut = √(μ (2/r_cut − 1/a)) on the orbit from r_p = R/2 up to r_a = R + h_orbit
downrange angle = ½ v_orbit · t_climb / r,  t_climb = clamp(v_orbit / (0.7 a), 30 s, 600 s)
```

Example (Minmus, R = 60 km, μ = 1.766 × 10⁹ m³/s², a 10 km orbit, from the ground at 0.4 km): r_a = 70 km, r_p = 30 km, a = 50 km; the engines cut 0.4 + 0.3 × 9.6 = 3.3 km up, r_cut = 63.3 km, so v_cut = √(1.766e9 × (2/63,300 − 1/50,000)) = **143.1 m/s**; the ground turns at 2π × 60,000 × cos 49.6° / 40,400 s = 6.0 m/s, so heading east the climb costs 143.1 × 1.1 − 6.0 = **151.4 m/s**, and circularising at 70 km about 36 m/s more. A landing at 160 m/s from 1 km up (g = 0.36 at 70 km) costs (160 + √(2 × 0.36 × 1,000)) × 1.15 + 20 = **234.8 m/s**.

**Course check.** As a trip's: a landing that has been in physics (pushed clear of the station, or flown near the player) is checked once it's back on rails. When the landing starts, the add-on notes where the plan has the craft when braking starts, on the ground's own frame (latitude, longitude, height). A push of a few m/s leaves it a little ahead or behind on the same path: half an orbit on, the Min Bus was 90 s ahead and crossed the spot before its braking time (2026-12-15). The check works out its path from where it really is, with the burns still to come, and finds the time shift (within ±10 minutes) that brings it to that braking point; its remaining burns and the braking move by that much. Ahead of the plan means earlier. Within 100 m it's left alone; if no shift brings it within 3 km it says so (plan it again).

**Switching between physics and rails.** As with trips between stations, any mix of watching works:

| Player | What they see |
|---|---|
| At the station | The craft undocks and backs off in physics, then its burns and the landing are made on rails as it drifts out of range. |
| At the base (a landed craft within 20 km of the spot) | It undocks on rails at the station. Its burns are made on rails, then KSP is let load it from 60 km out, so it comes into view and the physics flyer brakes and lands it. Time warp stops 7 minutes before the braking time, since KSP loads nothing under warp. If it hasn't loaded by the braking time, it's set down on rails then (waiting longer let it coast on past the spot). |
| Tracking station, or far off | Everything on rails, seen in the map. |
| Station, then switched to the base | Physics at the station, rails between, physics again at the base. |
| Lift-off watched from the base | Climbs in physics, kept loaded to 60 km. If it packs or you leave, it's put into its orbit on rails from where it is; the meeting and docking go on as any trip. |

Any landed craft that is loaded but still packed at its lift-off or landing time is done on rails too.

**The ground on rails.** KSP destroys a craft on rails whose path goes through the ground. Once its burns down are made, a landing on rails looks along its path each frame (a few seconds ahead, more under time warp, the ground turning under it); if it would come within 100 m of the ground before the braking time, it's set down at the spot then, with a note. The test of 2026-12-15 lost Min Tanker 01 this way: its course check had no braking point (recorded from the orbit of the craft just split off, which had none yet, so NaN; it's now taken from the station's), so nothing moved its braking time, and its path met higher ground first.

The cheats: the way down and up isn't flown (on the way down, no ground check; the planner raised the low point over high ground, and the start checks counted the fuel), and the climb's spot doesn't turn under it in the minute or two it takes. A landing undocks only with its station loaded; once it drifts out of range, it goes on on rails.

## Traffic Control rules

Following the user's rule for this stage: **a Traffic Controller on duty in that SOI** (a station's) handles it. Pilots at the base don't count yet.

- A **landing** needs a controller from the deorbit burn to touchdown, and a **lift-off** from lift-off to the circularisation burn, with a CommNet link at the start (the craft carries the plan after that, as with burns). Each holds one controller slot for its whole length, as a craft in a station's zone does.
- The braking burn and touchdown are **critical** (priority 1): skipping it crashes the craft. The deorbit burn isn't (skipping it leaves the craft in orbit), so with no controller the landing simply doesn't start: the craft stays in orbit and the next pass is planned.
- A lift-off with no controller is **held** on the ground ("holding at Mun Base for clearance"), like a held departure, and lifts off on the next suitable pass once someone is on duty.
- Departure approval checks the whole trip as now, the lift-off and landing included.
- The controller log gets "landing" and "lift-off" entries, which count towards their experience.

## Planner

- **Missions:** a landing step (Land at a spot) and a lift-off step can be By hand or TC, as trips are today, with Hand over.
- **From here**, for a craft in orbit: Land at a spot › **Land in background**. For a landed craft: **Lift off to meet** a craft (rendezvous and dock) or **Lift off into orbit** (height plus heading or inclination), each **… in background**.
- **Landing zones** in the Locations / spot picker, with each base's pads and whether they're booked.

## Hand-flying helper: the navball marker

For a lift-off flown by hand, the planner sends the plan to the game (Rendezvous pane or From here: **Show on navball**). The add-on then:

- puts a **marker on the navball** at the heading to fly and the pitch for the moment (straight up, then the pitch-over), like the maneuver marker;
- shows a small countdown: lift off in mm:ss, heading, target apoapsis; after lift-off, apoapsis and the next step ("pitch to 45°", "cut at Ap 12 km", "circularise in 2:10");
- clears itself once the orbit is reached.

A landing version later: the marker points where to steer to bring the stopping point onto the zone.

This is new in-game UI, asked for by the user.

## Build stages

Each stage builds and tests on its own, and the user tries it in game before the next.

| # | Stage | Where |
|---|---|---|
| 1 | **Lift-off plan for airless bodies** (built on the existing §4.5 launch options and §2.9 landings for the first test): base → station and base → orbit (heading or inclination), climb Δv and end orbit; MATH.md section; tests | Core |
| 2 | **Navball marker and countdown**, sent from the planner (Show on navball) | Add-on + App |
| 3 | **Physics flyer: lift-off and climb**, handing over to the existing trip (built 0.3.25) | Add-on |
| 4 | **Physics flyer: braking and touchdown** onto a typed spot (built 0.3.25) | Add-on |
| 5 | **Landing zones**: pads (Ground Anchor patch + right-click setting), booking, slope warning | Add-on + App |
| 6 | **On rails**: landing and lift-off without the player | Add-on |
| 7 | **Controller rules** for lift-offs and landings; **planner** buttons and TC mission steps | Add-on + App |

## How the numbers are worked out

The add-on's own flying, not orbital mechanics: it belongs here, not in MATH.md. Every physics tick the flyer works out a push vector **a** (m/s²) from the ship's state; the ship is turned to it and the throttle set to |**a**| / a_max, with a_max = F / m from the lit engines (limiters set to 100%). Up **û** is away from the body's centre; g = μ / r².

### The climb

At lift-off the plane to climb into is fixed (in the non-turning frame orbits use): the heading's direction on the ground **ĥ** = cos H·**north** + sin H·**east**, times the circular speed at the target height, plus the ground's own turning speed **v_spin** (`getRFrmVel`) is the way the orbit goes, **ĝ**; the plane's normal is **n** = r × ĝ.

```
rise:        straight up until 60 m over the ground
g_eff      = max(0.1 g, g − v_flat² / r)                     gravity less what the sideways speed already holds up
v_up_want  = min( √(2 · g_eff · (h_target − h)),  max(15, 0.08 · v_circ) )     coasts up to the apoapsis wanted, kept low
             at least 15 + (500 − h_ground_ahead)/20 m/s while within 500 m of the ground ahead (next 2–20 s of the path)
a_up       = clamp(g_eff + (v_up_want − v_up) / 1.5 s, 0, a_max)
sideways   = √(a_max² − a_up²) along the plane (n × û), less up to a third to take out speed across it (v·n / 1.5 s)
cut-off    : throttle eases over the last 1 km of apoapsis, off at the target; then a circularising burn at the apoapsis
legs     : up (the Gear action group off, wheel brakes off) once it's 100 m over the ground
```

Example, the Mun (μ = 6.5138 × 10¹⁰, R = 200 km) to 10 km: v_circ = 557 m/s, so after the rise it wants min(√(2 · 1.63 · 9,940), 44.6) = **44.6 m/s** up, and the rest of the push goes sideways. As the sideways speed grows g_eff falls (at 400 m/s across, g − 400²/210,000 = 1.48 − 0.76 = 0.72 m/s²) and less push goes up.

### Over high ground

`ClimbPath.cs`, for both kinds of lift-off. The ground's height is read along the path, the body turning under it, and the path has to stay 300 m over it.

- **On rails:** the engines cut at the usual height if the climb to there and the coast to the apoapsis clear the ground. If not, 250 m higher at a time, up to the apoapsis itself, then with the apoapsis 1 km higher at a time. The steeper climb costs √(2 g Δh) more, Δh being how much higher the engines cut (an estimate, on the high side). It stays on the ground only when the fuel doesn't reach orbit that way, or no way over is found.
- **In physics:** with the apoapsis high enough, the engines cut only once the coast clears the ground; till then it pushes straight up, which raises the apoapsis a little.

Before 2026-12-28 the rails lift-off didn't look: Mun Lander 02, leaving East Crater (2.9 km) due east, was put 5.0 km up where the ground is about 5.1–5.5 km, and KSP destroyed it. It's now put at about 5.5–5.8 km, for 40–50 m/s more.

The circularising burn is the Δv from the velocity at the apoapsis to the circular one along the same horizontal: an ordinary burn, flown by the burn flyer ([TRAFFIC-CONTROLLER.md "Flying a burn"](TRAFFIC-CONTROLLER.md#the-physics-flyer-flying-a-burn)). The orbit it leaves becomes the trip's goal, so it ends like a Go to orbit trip.

### The descent

After the burns down (MATH.md §2.9), it coasts until braking would stop it at the spot, then brakes on speed profiles down to a **gate**, a height just over the spot, and drops from there. (The first version, tried 2026-12-15 on Minmus, braked to a hover and crept sideways onto the spot from over 1 km up, turning round on the way: about 50 m/s more than planned. It reached the spot dry and fell onto the base. The second, steering on a least-effort path to the gate fixed in time, overshot by 430 m, fell at 40 m/s and bounced back up off the ground check.)

The planner fills the lander's TWR in from the craft as this braking flies it (√((0.75 √(a² − g²))² + g²) / g), so the plan's low point comes where the braking starts; with TWR 2 for a tanker that has 20, the low point came kilometres early and the craft rose again before braking.

```
a_brake  = 0.75 · √(a_max² − g²)
gate     = max(60 m, ridge + 40 m + 0.5 s · v_flat − ground at the spot) over the spot's ground
coast    : until d ≤ v_flat² / (2 · a_brake) + 300 m (or the ground ahead is within 200 m, or high ground under the path, or
           it's rising again past the low point), pointed the way braking will push, so it starts without a turn
braking  : across  v_want = toward the spot · min( √(2 · a_brake · d),  d / 6 s,  max(v_flat, 8 m/s) )     never speeds up across
           down    t_left = √(2 d / a_brake) + 6 s;   v_up_want = −(h_spot − gate) / t_left   (up at (gate − h_spot) / 5 s when below it)
                   never faster down than min(30 m/s, √(2 · 0.5 (a_max − g_eff) · (h − 40 m))), h the lower of the ground below and ahead
           a_up = clamp(g_eff + (v_up_want − v_up) / 1.5 s, 0, a_max);  sideways (v_want − v_flat) / 1.5 s within what's left
the drop : once within 25 m of the spot at under 3 m/s across, or within 300 m and down to the gate; from then on it only goes down:
           v_down_want = clamp( √(2 · 0.6 (a_max − g_eff) · (h − 12 m)),  3 m/s,  30 m/s above 150 m, else 12 m/s ) above 12 m;
           below, easing from 3 m/s at 12 m to 1.0 m/s at 4 m and under
           still over 25 m off: down no faster than max(2 m/s, (h − 4 m) / (d / 8 m/s)), so it gets there before it's down
           a_up = g_eff + (−v_down_want − v_up) / 1 s
           across: toward the spot at min(d / 4 s, 8 m/s); on RCS where it has 2 m/s of monopropellant while it's under 1.5 m/s
           off, else the engine leans (never both at once), sideways up to 0.3 · a_max, the tilt kept under 15° below 30 m
low fuel : once Δv left < v_flat + |v_down| + 1.3 √(2 g_eff h) + 10 m/s (and what going on to the spot would take): no more steering
           to the spot; it stops where it is and drops there
turning  : full throttle only within 10° of the push, 30% within 30°, none beyond; a push under 5% of a_max keeps the way it points
legs     : down (the Gear action group) as braking starts, or below 400 m whatever happens
touchdown: on the ground (or 0.3 m over it under 1 m/s): throttle eased to nothing over 2 s, wheel brakes on, the craft held square
           to the ground's slope (from the ground 3 m north and east; not if it's tipped over 25° from it)
down     : still (under 0.15 m/s and 0.02 rad/s) for 2 s once the throttle is off, or 20 s on: done
```

The drop falls at the speed it could still stop from with 60% of its spare push, so it spends little time held up against gravity; at Minmus (g = 0.49) with 10 m/s² of push, from 60 m it may fall at √(2 × 0.6 × 9.5 × 56) = 25 → capped at **12 m/s**, slowing to 1.2 m/s for the last 4 m.

The landing is started only with fuel for the plan + 5% + 30 m/s, and 15% of the braking + 20 m/s more for flying it (a 200 m/s braking: 50 m/s more than a trip would keep). The planner shows it with each landing (From here › Land at a spot: "247 m/s + 92 m/s to fly the braking and touchdown"), worked out the same way (`LandingFlights.FlyingMargin`), and says when the craft has enough for the burns but not for Traffic Control.

**The ground under the path** (after the 2026-12-15 test on Minmus, where the coast after the burns ran into a hill at 178 m/s before the descent began: the deorbit's low point is 1 km over the *spot's* ground, and higher ground lay on the way). Once a second during the coast, the orbit as it is is sampled every 2 s for the next 15 minutes; each point's ground is read where the body will have turned to by then (longitude − 360° · t / T_rot). The first point within **300 m** of the ground is the hit time t_hit, and the descent starts at the earlier of the planned time and t_hit − (speed across / a_brake) − 60 s. While braking, the gate it steers to is kept over the ground on the way:

```
ridge  = the highest ground on the great circle to the spot, out to the stopping distance + 2 km (every 250 m, at most 80 points),
         and under the next 5–30 s of the path
gate  ≥ ridge + 40 m + 0.5 s · v_flat − ground at the spot (above)
```

At 180 m/s across that's 40 + 90 = **130 m** over the highest ground on the way.

Heights are measured from the ship's lowest point: the bottom of its parts' collider boxes along down, refreshed every second. d is the distance over the ground: the angle between the ship and the spot from the body's centre, times R.

Example: a lander with 4 m/s² of push on the Mun (g = 1.63) brakes at 0.75 × √(16 − 2.66) = **2.74 m/s²**. Coming in at 560 m/s across, braking starts 560² / 5.48 + 300 = **57.5 km** out, with t_left = √(2 × 57,500 / 2.74) + 6 = **211 s** to lose the height over the gate.

- Code: `PhysicsFlyer.Surface.cs` (`Pilot.Surface`, `WaitToLift`, `Climb`, `EndClimb`, `MeetAfterLiftOff`, `Descend`, `BottomBelowCom`), `SurfaceWatch.cs` (warp stops, legs nobody can fly called off), `TrafficService.StartLanding`, `.StartLiftOff`, `.SurfaceMayFly`; `Route.Lands`/`LiftsOff`/`NoControllers` (mod/KspFlightPlanner.AddOns/Traffic). Planner: `FromHereViewModel.Surface.cs`, `RendezvousViewModel.LiftOff.cs`, `KspLink.StartLandingAsync`/`StartLiftOffAsync`.
- Source: a velocity-profile lander and gravity-turn climb of the kind kOS and MechJeb scripts use; MATH.md §2.6, §2.9 and §4.5 for the plan it follows.

## Open questions

- The navball marker and countdown for hand-flown lift-offs (stage 2) is still to build.
- Landing pads: Ground Anchor patch and/or a setting on any part, once typed spots work.
