# Debris sweep

A craft whose only job is clearing debris (Protogen's **Space Sweeper**) goes from piece to piece in low orbit, deorbits each one and moves on. The planner picks the next piece and plans the burns. The game's add-on can fly the whole sweep on its own.

Started 2026-11-19 on branch `debris-sweep` (0.3.4). Flights are still sent by hand, one piece at a time. Picking up the next job by itself is for Dispatch (still to be designed), not this tool.

## The sweep, the way it's flown

This is the way the user cleared their first two pieces by hand, and the tool copies it:

1. **Meet the debris** (a rendezvous).
2. **Klaw on** near the middle of its open tank end. Most debris is spent first and second stages.
3. **Take its fuel through the klaw.** The klaw passes fuel, so the sweeper refuels from what's left in the debris.
4. **Deorbit with the debris's own engine** if it has one with fuel, which saves the sweeper's fuel. Otherwise the sweeper's engine pushes both.
5. **Burn until the periapsis is 20–25 km** (22 km on Kerbin: 0.314 × the air's 70 km).
6. **Let go** and drift clear.
7. **Climb back** straight away to a stable orbit, not circular: a periapsis 4 km over the lowest safe pass (75 km on Kerbin). The planner plans it 30 s after the deorbit burn, along the horizon. Waiting costs: from 80 km it's 48 m/s after 30 s and 86 m/s after two minutes ([MATH.md §4.8](MATH.md#48-sweeping-debris-the-cheapest-a-meeting-can-be-deorbit-and-climb-back)). No burn lifts the periapsis above where it's made, so debris met lower than that (a 72 km orbit) climbs back to half a km under where it lets go instead. Letting go below the lowest safe pass can't be climbed back from, and the plan says to pick another piece.

Burn the deorbit gently. Low thrust keeps the klaw and the debris steady. The climb back, with the klaw off, can go at full thrust.

## Nearest debris (Rendezvous pane)

In the Rendezvous document's inputs (on its left), start from a craft in orbit (the sweeper), then click **Nearest debris** under the target list.

- **Which pieces:** every piece of debris in the save that orbits the sweeper's body. Pieces whose periapsis is already below the lowest safe pass are left out: they're coming down anyway, and meeting them there isn't safe. Debris only the live game knows about (not saved yet) is left out, because the background sweep needs its save id. So is debris the save still has but the live game no longer lists: it came down, or was swept, since KSP last wrote the save. This is only known in flight, where kRPC lists the game's vessels. Debris too small for the klaw is left out too: a piece needs a tank, an engine or a pod/probe core of 1.25 m or more (`DebrisSweep.Graspable`). A lone decoupler, a nose cone or a 0.625 m tank isn't worth the trip (on 2026-11-20 the sweeper met a piece that was just a decoupler). Parts the catalog doesn't know count as graspable. The add-on makes the same check when a sweep starts and refuses such a piece.
- **Every piece is checked.** First comes the cheapest the meeting could possibly be: the plane change alone ([MATH.md §4.8](MATH.md#48-sweeping-debris-the-cheapest-a-meeting-can-be-deorbit-and-climb-back)). Then pieces are planned in full, cheapest floor first, in batches. The search stops once the next piece's floor is higher than the best Balanced score found so far, because no piece from there on can win. In the test with 44 low-orbit pieces, 24 were planned in full, 20 were ruled out, and it took 0.4 s.
- **Each piece is planned three ways:** with the planner's own phasing pick, waiting for the window instead, and with the phasing orbit that meets soonest.
- **Fuel against time:** score = Δv + (m/s an hour) × hours to the meeting. The default is 5 m/s an hour, so a day is worth 120 m/s. That makes 100 m/s to meet in 2 h beat 20 m/s to meet in a day, as the user wanted. The rate can be set next to the button; 0 means always the cheapest.
- **The picks:**
  - **Balanced:** the lowest score. It's applied straight away.
  - **Cheapest:** the lowest Δv.
  - **Meets soonest:** the earliest meeting among pieces whose Δv alone is no more than the Balanced pick's whole score. Anything dearer isn't worth the time it saves.

  When one piece wins under more than one label, it's shown once with the labels joined ("Balanced, meets soonest"). Picking a row plans that piece with the same phasing it was found with.
- **The sweep finish** comes on by itself for a debris target, under *Afterwards*: "Sweep X: klaw, deorbit to 22 km, let go, climb to 75 km". It replaces *Deorbit the last target*. The plan gets a **Sweep** section with the deorbit burn and **Let go and climb back**, plus a note on the fuel:
  - what the klaw takes (only what the sweeper's engines burn, up to the room in its tanks)
  - whose engine deorbits, and how much the debris must keep for that
  - the sweeper's Δv at the meeting and after climbing back
  - a warning if it would run dry before it has climbed back

  The fuel sums are in [MATH.md §4.8](MATH.md#48-sweeping-debris-the-cheapest-a-meeting-can-be-deorbit-and-climb-back).
- **Fly this plan** hands it to the Flight pane as "Sweep X", to fly by hand. *Re-plan* keeps the climb back.

## Fly in background

The game must be linked and the sweeper must be in the save. The Sweep section then offers **Fly in background**. The meeting's burns go to the add-on (`PlannerTraffic.StartSweep`), and the add-on does the sweep itself when it gets there:

- **The debris is found by its save id** (pid), because debris often share a name. A sweep planned again on the way (off course) finds its debris again from the craft's last route to it.
- **It must have a klaw** (ModuleGrappleNode), or it isn't started.
- **No port:** port booking, traffic control and docking clearance are skipped for debris.

**On rails** (nobody near either craft, the usual case), the sweep happens all at once at the meeting:
1. It checks that the sweeper has the fuel to deorbit (if it has to) and climb back. If it hasn't, it parks beside the debris and stops, saying why.
2. Fuel moves across, keeping back what the debris's own engine needs: what the sweeper burns, monopropellant, and whatever its [cargo tanks](VESSELS.md#cargo-tanks) hold.
3. The deorbit burn pushes both craft, from the debris's tanks or the sweeper's. After a burn from the debris's tanks, whatever is left in them comes across too.
4. The debris goes onto its new orbit. The sweeper climbs back from the same spot, 30 m behind it.
5. Once the debris is past its periapsis, if KSP hasn't removed it in the air yet, the add-on removes it.

**Near the player**, the physics flyer flies it for real. This needs RCS.
1. It comes in like a station approach, to a hold point near the debris, but with no port, lane or clearance.
2. It picks a free stack node along the debris's long axis (its engines' axis), in this order:
   - the **front end**, away from its engines: the open tank end, or a stack decoupler left on top. Tanks and the heaviest first.
   - else the **engine's nozzle end**. A side booster's front is a nose cone, which the klaw can't hold (and which usually has no free node at all), and its only other free node is a radial decoupler on its side. A front-end node only counts as the front end on a part with a flat end: a tank or a stack decoupler. With the klaw on the nozzle, the debris's engine stays off and the sweeper's own engine makes the deorbit (step 3).
   - else any other free node along the axis.

   It never picks a radial decoupler, a node pointing sideways, or an engine's top. (On 2026-11-20 it went for a side booster's TT-70 radial decoupler.) It lines the klaw up straight out from that node, arms the klaw, and comes in along that axis on RCS, slowing to 0.15 m/s. Final approach starts only lined up (within 0.3 m and 3°). Once started, it keeps closing until the klaw touches. It allows up to 0.75 m and 9° of drift, and the klaw may go 2.5 m past the node into an open end, since the node sits at the rim. If it does drop out close in, it backs off only 4 m straight out and lines up again. (On 2026-11-20 it re-checked the starting limits every frame and turned back to the lineup point just short of contact, over and over.)
3. Once the klaw holds, it waits 3 s, then moves the fuel across and lights the deorbit engine. That's the debris's own if it can do the burn and every nozzle blows the way the klaw faces (within about 25°), so the exhaust goes clear and the debris is pushed back onto the klaw. Otherwise it's the sweeper's. The other kind is shut down. (On 2026-11-20 the klaw went onto a nozzle end and the debris's engine was lit, which blew up the klaw.)
4. It burns retrograde at no more than 1.5 m/s² until the periapsis is down. The burn is aimed by the lit engines' thrust, not the sweeper's nose. The debris faces away from the sweeper, so with the debris's engine burning retrograde, the sweeper's nose points prograde. Only one side's engines burn: every frame, any engine on the other side that's been lit (staging, an action group) is shut down, so the two never push against each other. If the debris's engine runs dry, its engines are shut down and the sweeper's takes over, turning round first.
5. It shuts the debris's engines down. If the debris's own engine made the burn, what's left in it (the margin kept for the burn) comes across too, up to the room in the sweeper's tanks. That's instant, as at the grab. Then it turns the joined pair so the debris trails behind: the klaw faces back along the horizon, away from where the climb will burn. After a deorbit with the debris's own engine that's a half turn, since the debris was ahead. Once within 10° it lets go (after 90 s it lets go anyway).
6. It moves clear on RCS at 1 m/s. It goes on only once the climb's path is clear: the debris behind, or more than both craft's sizes plus 5 m to the side of the line the climb burns along. With the debris behind, it backs straight away for at most 25 s. With it ahead, it moves sideways off that line first, straight up if it's dead ahead, for at most 100 s. Both waits (the turn and this) are cut short to leave the climb at least 60 s before the craft would reach the air. That time is found from its orbit when the deorbit burn ends: about 4 minutes from 80 km with the periapsis at 22 km.
7. It climbs back at full thrust along the horizon until the periapsis is safe.

The pilot follows the klaw's vessel throughout. When the klaw joins the two craft, KSP may keep either one's vessel id, and letting go makes another; the route takes whichever holds the klaw.

**If the autopilot can't do it** (no RCS, no klaw, or it gives up), it waits beside the debris. Grab it by hand, or leave the area and it's swept on rails.

## Not done yet

- Not tried in game. The on-rails deletion height and the klaw's real behaviour (arming, catching, which vessel survives) are the things to watch.
- A klaw still holding the debris when the player leaves can't be let go on rails. It says so and waits for the player to come back.
- Picking the next piece by itself after each sweep belongs to Dispatch.

## Code map

- Core: `DebrisSweep` (`Nearest`, `Ways`, `Picks`, `PlaneChangeFloor`, `ClimbBack`, `Fuel`); `RendezvousRequest.ClimbPeriapsisAltitudeM`, `RendezvousPlan.Climb`, `ManeuverKind.ClimbBack`; `RendezvousFlights.Burns`; `Flight.ClimbPeriapsisAltitudeM`
- App: `RendezvousViewModel.Sweep.cs` (Nearest debris, the sweep finish, the fuel note, Fly in background); `KspLink.StartBackgroundSweepAsync`; `RendezvousView.xaml` (inputs and results)
- Mod: `SweepFlyer` (on rails, lining up, the debris watch); `PhysicsFlyer.Sweep.cs` (the klaw, flown); `TrafficService.StartSweep`, `.FindMeet`; `Route.Sweep*`, `RouteState.Swept`
- Tests: `DebrisSweepTests`
