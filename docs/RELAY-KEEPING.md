# Relay keeping (plan)

A group of relays round one body, meant to share one orbit evenly spaced, slowly bunches up. In the planner's **Relay groups** pane you plan where each relay goes: one shared orbit, evenly spaced, within each relay's fuel. **Space in background** hands the plan to the game as a job for a Traffic Controller on duty there. The game flies each relay's burns on its own, and once every relay is parked the add-on locks their orbits so they never drift again. The job is done once per group, and again only when the group changes (a relay added or lost) or you pick a new orbit for it.

All the planning and decisions are in the planner, like a debris sweep's: the add-on only reports the relays, flies what it's sent, and keeps the lock. The planner is the mission planning and operations tool; the game carries out what it's sent.

Planned 2026-11-20 on branch `debris-sweep`. All four stages built 2026-11-20; not yet tried against the live game. The decisions are at the end.

## Why relays drift, and why locking them works

KSP moves craft on rails along fixed Kepler orbits: nothing perturbs them. Relays drift apart only because their **periods differ a little**, from imperfect insertion burns. Each orbit, the faster one gains on the slower by 360° × ΔT ÷ T.

Example, a ring at Kerbin's synchronous altitude, 2,863 km (T = 21,549 s, about one orbit a Kerbin day). A period 2 s shorter gains 360 × 2 ÷ 21,549 = 0.033° an orbit: about 1.4° in 42 days, and it never stops.

The same fact gives the fix: two craft on rails with **exactly** the same orbit, offset only in phase, keep that offset forever. So once the burns have put each relay in its slot (to a few cm/s), the add-on writes the exact shared orbit into each one, changing only its phase. That last step is a tidy-up of rounding, not a free manoeuvre: a relay is only locked once it has flown its burns.

Fixing a period alone is nearly free: 2 s at 2,863 km round Kerbin is v × ΔT ÷ (3T) = 1,009.8 × 2 ÷ 64,648 ≈ **0.03 m/s**. Moving a relay round the ring is what costs, and changing the ring's altitude costs most.

## The group

A **relay group** is a named set of craft round one body, kept in the planner's database for the KSP save (like constellations and missions). Two ways to make one, in the Relay groups pane, from the craft the add-on reports over the live link:

- **Find relays in a matching orbit.** It suggests groups by itself: craft with a relay antenna (`ModuleDataTransmitter`, antenna type RELAY), round the same body, in nearly the same orbit. Proposed limits: semi-major axis within 2%, inclination within 1°, LAN within 2° (when inclined), eccentricity under 0.01. Each suggestion lists its members and current spacing, and is accepted with one click.
- **Pick the relays** yourself: tick craft round the body. Any craft can be added (a probe without a relay antenna too). Picking relays at different altitudes is fine when the group is being moved to a new orbit (below).

Either way, every member must share one **plane**: inclination within 1°, LAN within 2° (when inclined). The job never changes the plane, so a polar relay doesn't group with an equatorial one, and craft outside the plane limits can't be ticked (the list says why). Bringing a relay into the plane is the player's job, flown or planned as usual.

## The formation

Each group has a target orbit and evenly spaced slots.

**The orbit**, chosen with one control in the Relay groups pane:

| Choice | Altitude |
|---|---|
| **Where they are** (default) | The members' average |
| **Synchronous** | Period = the body's sidereal day (MATH.md §2.4, `CelestialBody.SynchronousAltitudeM`). It's stationary only on an equatorial orbit; on an inclined one the ground track is a figure eight. Not offered when it lies outside the body's sphere of influence (tidally locked moons such as the Mun) |
| **Semi-synchronous** | Period = half the sidereal day. Same SOI check |
| **Set altitude** | Typed in km, or nudged with ± buttons |
| **From a constellation** | A constellation saved in the planner's Resonant Orbit pane: its altitude and count |

The control shows, for the chosen altitude and the current members:
- **Line of sight:** whether neighbours see each other over the body, from the minimum altitude altitude_min = R·k ÷ cos(π/n) − R (MATH.md §5.1, `OrbitMath.MinimumLineOfSightAltitude`). Below it, the ring has gaps behind the body.
- **Range:** the distance between neighbours, 2r·sin(π/n), against the game's relay range for those two craft (KSP's CommNet rule from their antennas' power). Too far and the ring doesn't link up.
- **Cost:** each relay's Δv for the job and the fuel it has, with any that are short listed for a decision (see *Fuel*).

**The plane** isn't changed: inclination and LAN cost far more to fix and rarely matter for coverage. The group keeps its members' average plane, and the view shows each member's plane error.

**Spacing:** even, 360° ÷ n along the orbit (by argument of latitude: from the ascending node, or from the reference direction on equatorial orbits).

**Slots:** members keep their order round the ring, and slot k sits at θ₀ + k·360°/n. The ring of slots is turned (θ₀ chosen) to suit **the relays' fuel**, not just the smallest total movement: the turn where the member worst off spends the smallest share of its usable Δv, then the least Δv in all (a 2° sweep, then 0.1° round the best). So the long moves go to the relays with the most Δv to spare; a newly launched relay usually takes the biggest move. With members locked in place, the ring is turned to fit them instead (their circular mean); it can also be turned by hand.

## Fuel

Before planning, each member's Δv is worked out from what it has on board (as the debris sweep and refueler already do on rails). Nothing is left out on its own: **the user decides.**

Any relay that can't fly its move is shown in the Relay groups pane, with its planned Δv, the Δv it has, and the shortfall. *Space in background* stays off until each one has a decision:

- **Leave it out.** It's marked "left out: no fuel" in the group and keeps drifting on its own. The others are spaced without it.
- **Lock it where it sits.** Offered only when it's already in the target orbit (within 0.5% of its radius, eccentricity under 0.01) and can afford the period fix (a few cm/s, as above). It becomes a fixed slot, and the others are spaced into the gaps round it. With several locked, they rarely sit exactly evenly: the ring is turned to fit them as well as it can, and each one's distance from an even slot is shown.
- **Change the plan.** Edit the formation and the costs are worked out again straight away:
  - a longer time limit (more laps, smaller phasing burns);
  - a different orbit (closer to where the dry relays already are);
  - turn the slot ring by hand, or pin a relay to its current position, so the dry one's move is shorter.

  If every relay can now make its move, the list clears; if not, it still shows who's short.

Example, Kerbin today: 6 relays, 3 new and 3 old. The view lists the 3 old ones as short. If they're near the target orbit and have a scrap of monoprop, you can lock them in place and the 3 new ones fill the gaps: a ring of 6. If they're dry or at another altitude, you leave them out and the 3 new ones are spaced 120° apart. Or you change the plan, say by moving the ring to the old relays' altitude.

Since the job runs once, it may take its time to save fuel: up to a time limit (proposed default 30 days, changeable in the plan) of laps before it must be done.

**Running short during the job** (a burn costs more than planned): that relay's trip stops, it isn't locked, and it's shown in the Relay groups pane and the Traffic Controller window as short. The others carry on. The group is marked "needs spacing", so you make the same decision for it before the next job.

## The burns

All burns are along each relay's path, so the plane is never touched. The sums are in MATH.md §5.3; `RelayPlanner` in Core does them. Each moving relay has two kinds of way to its slot:

- **Wait, then transfer:** it waits in its own orbit until a Hohmann transfer from where it is lands it in its slot, then circularises. The respacing is free, but with the two periods close (little or no altitude change) the wait runs far past the time limit, so this is mostly how a ring changes altitude.
- **Phase, then transfer:** at its next periapsis (any time on a circular orbit), at least 15 minutes ahead so a controller can upload it, it burns into a phasing orbit for k laps, then into the transfer, then circularises. For each k, the phasing period that costs least; its far side stays above the body's safe parking altitude and inside 90% of the SOI. Staying at the same altitude, the transfer is nothing and this is two burns: phase, and back to the ring's orbit.

Of the ways that end within the time limit, a relay flies **the cheapest, or the soonest of those within 10% (+0.2 m/s) of it**: relays carry little fuel and nothing refills it, so a few extra laps are better than spending more. A relay is **short** when that Δv is more than 90% of what it has (10% kept in reserve). Members locked in place get one burn at their next periapsis: the period fix.

Tried on Kerbin's synchronous ring (`RelayPlannerTests`): three relays bunched at 0°, 100° and 250° take 0.5 m/s each over about 17 laps; a ring moved up from 1,000 km costs only the Hohmann transfer (459 m/s each); a 4th relay joining moves the three by 0.3–4 m/s.

## Flying it and locking

- **Space in background:** the button at the foot of each group's plan, like *Fly in background* on a sweep. It's on once the link is up, every check passes, every relay in the ring can make its move (each short one decided) and a **Traffic Controller** (a pilot on duty in a station round the group's body, or at KSC for Kerbin) covers the body; the line above it says which of these is missing, or what it will do. Pressing it reads the game again and plans from where the relays are that moment, then sends the plan.
- **One approval:** pressing the button is the approval. The trips skip departure approval and are flown with no further asking.
- **The job in the game** (`Traffic/Spacing.cs`, kept in the save with the routes): it goes to the first controller covering the body, whose job title reads *Spacing [group] · [post] Traffic Controller* while it runs. Sending a group again replaces its job (its trips still flying stop).
- **The trips:** each relay with burns gets a background trip that ends in its slot's orbit (the same kind of trip as `StartOrbitRoute`), found by its id since relays often share a name. So each is shown in the Traffic Controller window, can be cancelled there, uses the controller's burn slots and needs the usual CommNet link for each upload. Spacing trips differ from other trips in three ways:
  - **Fuel:** they need only the Δv planned (the planner kept its 10% reserve already), not the usual 5% + 30 m/s margin.
  - **RCS:** a burn is made on the main engine when its fuel covers it, else on RCS when the monopropellant does (old relays often have only that). On rails only: a relay you're flying near is flown by the physics flyer as usual.
  - **Off course:** the planner plans the trip again, as it does any trip (RouteWatch): a meeting with the relay's slot on the ring, with the fuel it has and no margin, sent back by id (`ReplanOrbitTrip`). The relay stays *flying* ("off course: being planned again"). Only a trip that stops (out of fuel, say) marks it *failed*, and the group needs planning again. (Changed after the first live test, 2026-11-20: trips to an orbit used to stop when off course.)
- **Lock:** a relay whose trip is done (or that had nothing to fly) is *parked*. Once it's on rails, the add-on puts it on the exact shared orbit with its slot's phase (`Ships.PlaceOnOrbit`), provided it's within 0.2% of the ring's size and 1% of its radius of where the lock puts it; further off, the lock would be a manoeuvre, so it's marked *moved* instead. A message says when the whole group is locked.
- **Visits:** switching to a relay loads it into physics, which can nudge its orbit. When a locked relay goes back on rails it's checked against its lock:
  - within 0.1 m/s (of speed its size difference is worth, v·Δa/2a) and 1 km: locked again quietly;
  - further: taken out of the lock (*moved*), and the group needs spacing again.
- **Status in the pane:** each group shows its job: being spaced (by whom, how many locked), spaced and locked, or needing spacing again, with each relay's state (*Flying*, *Parked*, *Locked*, *Failed*, *Moved*, *Gone*) and note. It says too when the group's members have changed since it was spaced. *Stop spacing* stops the job: trips stop where they are, and the relays are no longer locked.
- **Changes:** sending the group again plans from where the relays are now: going from 3 to 4 relays moves the 3 a little and the new one most.

## Where it runs

**In the planner (app):** everything you look at and decide.
- The **Relay groups** pane (Tools › Relay groups): the groups round a body, each member's spacing, drift, plane error and Δv; *Find relays in a matching orbit* and *Pick relays*; per group, **Plan spacing**: the orbit choice (with an altitude box, or a saved constellation to follow), the time limit, the slots turned by hand or for the fuel, the checks, each member's move, cost and decision (*Move to its slot*, *Lock where it sits*, *Leave out*), the total Δv and when it'll be done; *Space in background*; the job in the game and *Stop spacing*.
- Groups kept in the planner database per KSP save (`relay_groups` with each group's formation and decisions, `relay_group_members`). The formation is saved as it's changed, so a group keeps its orbit, constellation link, time limit and decisions.
- The sums in Core (`RelayRing`, `RelayPlanner`), with tests.

**In the game (add-on, `PlannerTraffic` kRPC service):**
- `RelayCraft(body)`: the craft in orbit round a body, one tab-separated line each: persistent id, name, game time, whether it carries a relay antenna, its relay power, its engine, RCS and total Δv on rails, and its orbit (KSP's elements). The app can't read antennas and fuel this well from the save file.
- `StartSpacing(jobId, name, body, lines)`: one line per relay: persistent id, the seven elements of the orbit it's locked on, then each burn as game time, prograde Δv, title (`RelayPlanner.SpacingLines`).
- `SpacingJobs()`: "J" lines for jobs (id, name, body, controller, state, started) and "M" lines for their relays (job id, vessel id, name, state, note).
- `SpacingController(body)`: who a job round the body would go to ("" with nobody, "-" with controller rules off). `CancelSpacing(jobId)`.
- The trips, the lock and the visit check keep going with the planner closed.

The phasing formula and the period-fix Δv are in [MATH.md](MATH.md) §5.3 with their sources and worked examples. The fuel rules, the slot rule, the lock and the job are in this doc.

## Stages

1. **Groups in the app** (built: `Traffic/RelayCraft.cs` and `PlannerTraffic.RelayCraft` in the add-on; `RelayRing` and `RelayGroup` in Core, `RelayGroupRepository` in Data, `RelayGroupsViewModel` / `RelayGroupsView` in the app, Tools › Relay groups; tests in `RelayRingTests`). The add-on's `RelayCraft` call. The pane reads the game when the link comes up, when the body changes, every 15 s while linked, and on *Read the game*. Groups in the planner database. The Relay groups pane with a body to look at, its groups, *Find relays in a matching orbit*, *Pick relays* / *Edit members*, and each member's readout:
   - *Find*: relays not in a group yet, eccentricity under 0.01, semi-major axis within 2% of the lowest one's, same plane; two or more make a suggestion, made into a group with one click.
   - *Pick* / *Edit*: any craft in orbit round the body; one outside the ticked craft's plane can't be ticked, and says why. A craft in another group moves to this one.
   - Each group: its name, average altitude, period and plane, and its worst spacing error. Each member: altitude, its error from an even slot (members keep their order; the slot ring is turned to sit closest to everyone, a stand-in until stage 2's fuel-aware choice), its period against the group's average and the drift that gives (degrees a day), its plane error, and its Δv (main engine plus RCS, or "no fuel for corrections"). Members not in orbit round the body now are listed with why.
   - Angles round the ring are the argument of latitude, or the true longitude on an equatorial ring (inclination under 1°).
2. **Formation and burns (Core)** (built: `RelayPlanner` in Core, tests in `RelayPlannerTests`, MATH.md §5.3): the orbit choice (`TargetAltitude`: where they are, synchronous, semi-synchronous, set altitude, a constellation's) and the checks (above the air and peaks, inside the SOI, line of sight, neighbours in relay range from each pair's reported relay power); the fuel-aware slot choice; each member's burns, when it's done, its final orbit (for the trip to the game), whether it's short, and whether it can be locked in place; the decisions (move, lock in place, leave out) and a hand-turned ring as inputs.
3. **Planning in the pane** (built): the orbit picker, each relay's burns and Δv, the short relays and their decisions, the formation saved per group (`RelayGroupRow`, `RelayPlanRow` in `RelayGroupsViewModel`).
4. **Space in background** (built): the button; the add-on's `StartSpacing`, `SpacingJobs`, `SpacingController` and `CancelSpacing`; the trips under a Traffic Controller (by id, the planner's fuel rule, RCS when needed, no departure approval); the lock, the visit check and the job's status in the pane; following a saved constellation's altitude.

## Decisions (2026-11-20)

- **Who:** Traffic Controllers only.
- **Limits:** groups are found within 2% in semi-major axis, 1° in inclination, 2° in LAN, eccentricity under 0.01. The job may take up to 30 days by default. Plane differences are never fixed by the job: the player brings relays closer first.
- **Approval:** once. Pressing *Space in background* approves every trip in it.
- **Where:** planning, groups and decisions in the planner; the game only reports, flies and locks.
- **Relays that can't make their move:** shown in the app; the player leaves each out, locks it in place, or changes the plan (see *Fuel*).
