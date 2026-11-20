# Relay keeping (plan)

A group of relays round one body, meant to share one orbit evenly spaced, slowly bunches up. A pilot on duty at a station gets a standing order to keep the group in formation: when the spacing has drifted too far, they send each relay a small correction, and the game flies it on its own.

Planned 2026-11-20 on branch `debris-sweep`. Not built yet. The open questions are at the end.

## Why relays drift

KSP moves craft on rails along fixed Kepler orbits: nothing perturbs them. Relays drift apart only because their **periods differ a little**, from imperfect insertion burns. Each orbit, the faster one gains on the slower by 360° × ΔT ÷ T.

Example, the KerbLink ring at about 2,863 km round Kerbin (T ≈ 3 h 20 m). A period 2 s shorter gains 360 × 2 ÷ 12,000 = 0.06° an orbit, which is 0.43° a Kerbin day and about 18° in six weeks.

So the fix has two parts:
1. Bring every relay's period to the same value (to a fraction of a second).
2. Space them evenly again.

Once that's done, the group holds for years of game time. The order is a check now and then, and a correction only when it's needed.

## The group

A **relay group** is a named set of craft round one body, kept in the save (add-on scenario). Two ways to make one, in the Station window:

- **Find relays in a matching orbit.** It suggests groups by itself: craft with a relay antenna (`ModuleDataTransmitter`, antenna type RELAY), round the same body, in nearly the same orbit. Proposed limits: semi-major axis within 2%, inclination within 1°, LAN within 2° (when inclined), eccentricity under 0.01. Each suggestion lists its members and current spacing, and is accepted with one click.
- **Pick the relays** yourself: tick craft round the body. Any craft can be added (a probe without a relay antenna too).

Each group has its **formation**:
- **Orbit:** the members' average by default, or a set altitude. It can also come from a constellation saved in the planner's Resonant Orbit pane, which gives the altitude and count.
- **Spacing:** even, 360° ÷ n along the orbit (by argument of latitude: from the ascending node, or from the reference direction on equatorial orbits).
- **Slots:** each member goes to the nearest slot, with the slot ring turned so the total phase change is smallest. Nobody crosses over anybody.

## The order

On the duty roster, a **Traffic Controller** (a pilot on duty in a station round the group's body, or at KSC for Kerbin) can be given the standing order **Keep [group] in formation**. Their job title shows it. One controller can hold several groups.

- **Checking:** once every game hour, the controller works out each member's period and phase error. It's cheap: a few numbers per relay, no look-ahead.
- **When to act:** when any member's spacing is off by more than a set amount (say 2°), or its period is off by enough to drift that far within 30 days (proposed limits).
- **The correction** (per relay, two burns, both along its path at the same point of the orbit):
  1. **Phasing burn:** a slightly longer or shorter period for k orbits, T_ph = T* × (1 − Δθ ÷ (360° × k)), where Δθ is how far it's off its slot (ahead or behind). Picking k trades fuel against time: more orbits, smaller burns. It would pick the smallest k that keeps each burn under a set Δv (say 5 m/s), at most about 10 orbits.
  2. **Matching burn:** k orbits later at the same point, back to the formation's exact period and a circular orbit.
- **Flying it:** each correction goes in as a background trip that ends in an orbit (`StartOrbitRoute`), with the slot as its goal. So it's shown in the Traffic Controller window, can be cancelled there, uses the controller's burn slots, and needs the usual CommNet link for each upload. The relays' own ring normally gives that.
- **Fuel:** a relay that can't make its correction is left out, and the log says why. The rest still close up.
- **Cost:** for a few degrees off, a few m/s per relay. Fixing the periods first matters most, because after that the drift stops.

## Where it runs

**In the game (add-on).** The order has to keep going with the planner closed, like any standing order. The maths is small: period from semi-major axis, a two-burn phasing manoeuvre, and KSP's own `Orbit` for the burn points. No look-ahead or search is needed, so there's no reason to move it to the app (see [OPTIMIZATIONS.md](OPTIMIZATIONS.md), *Moving work to the planner app*).

**In the planner (app)**, on top of that:
- A **Relay groups** view (Calculators, next to Resonant Orbit): each group's members, their spacing errors, drift per day, and the correction the controller would make, with its Δv.
- Linking a group to a saved constellation.

The phasing formula goes into [MATH.md](MATH.md) with its source and a worked example when it's built. It's real orbital mechanics. The tolerances, the slot rule and the order go in this doc.

## Stages

1. **Groups:** relay groups in the add-on's scenario. The Station window's *Find relays in a matching orbit* and *Pick relays*. Each group's spacing and drift shown.
2. **Correction maths:** the slot assignment, phase errors and the two-burn phasing plan. Core first, with tests (the app's Relay groups view uses it), then the same sums in the add-on.
3. **The order:** *Keep [group] in formation* on a Traffic Controller's duty. The hourly check. Corrections sent as orbit trips.
4. **App view:** Relay groups in Calculators, and linking a group to a saved constellation.

## Open questions

- **Who:** only Traffic Controllers (pilots on duty as controllers), or any pilot on duty at a station?
- **Limits:** start a correction at 2° off? Cap each burn at 5 m/s? Look for groups within 2% in size, 1° in inclination?
- **Plane errors:** inclination and LAN differences cost far more to fix and rarely matter for coverage. Leave them out (proposed), or fix them when over a limit?
- **Automatic or approved:** should the controller send corrections on their own (proposed: it's a standing order), or ask first, like departure approval?
