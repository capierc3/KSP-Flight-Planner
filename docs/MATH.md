# KSP Flight Planner — Math Guide

The real-world orbital mechanics behind the planner: each formula, where it comes from, where it lives in the code, and a worked example you can do yourself with a calculator. How the planner reads the game (save files, part data, CommNet, drag cubes, the in-game add-ons' rules) is in each feature's own doc, under "How the numbers are worked out". Examples use stock Kerbin unless noted.

> Tip: work in metres, seconds and m/s. Altitudes in KSP are measured from the surface, but almost every formula wants the radius r measured from the body's centre: r = R + altitude.

Each section has the formulas, a worked example, the code that implements them and a source. References like §2.1 point to sections of this guide; book references are written without § (Curtis 6.2 is section 6.2 of Curtis).

## Contents

- **1. Foundations** — 1.1 Constants and body data; 1.2 Circular orbits: speed and period; 1.3 Vis-viva: speed anywhere on an orbit; 1.4 Where things are at a given time: Kepler's equation; 1.5 Orbital elements from position and velocity; 1.6 Sphere of influence; 1.7 Atmosphere; 1.8 Maneuver-node axes; 1.9 Surface positions: latitude, longitude and distance
- **2. Changing your orbit around one body** — 2.1 Hohmann transfer: changing circular orbit altitude; 2.2 Elliptical orbits; 2.3 Plane changes; 2.4 Synchronous (stationary) orbit; 2.5 Deorbiting; 2.6 Landing at a chosen spot; 2.7 Launching into an inclined orbit; 2.8 Quick burns from where you are; 2.9 Landing at a spot from where you are; 2.10 Changing the inclination from where you are
- **3. Going to another planet** — 3.1 Escaping a body and arriving at another (hyperbolic burns); 3.2 Interplanetary Hohmann: phase angle, timing, v∞; 3.3 Ejection angle: where in your parking orbit to burn; 3.4 Real launch windows: Lambert's problem and porkchop plots; 3.5 Orbits around the Sun (Kerbol); 3.6 Transfers to custom locations; 3.7 Between a planet and its moons: transfer, course correction and capture; 3.8 Trips anywhere: routes, launch windows and options; 3.9 Arriving in a chosen inclination (a polar orbit at the Mun); 3.10 The next window to every planet; 3.11 Leave soon, arrive as soon as the Δv allows; 3.12 Long escape burns: periapsis kicks
- **4. Meeting a craft in orbit (rendezvous)** — 4.1 How a rendezvous is planned; 4.2 Matching planes; 4.3 Phase angle, waiting, and phasing orbits; 4.4 The intercept: Lambert's problem again; 4.5 When and where to launch; 4.6 Starting from a craft around another body; 4.7 Meeting from an orbit still on its way in; 4.8 Sweeping debris: the cheapest a meeting can be, deorbit and climb back
- **5. Deploying a satellite constellation** — 5.1 Resonant orbits for satellite constellations; 5.2 Burn times and node values; 5.3 Respacing satellites in one orbit
- **6. Budgeting a mission** — 6.1 The Δv map and mission budgets; 6.2 Transfer legs: a chosen launch window; 6.3 Deploy steps: a constellation released at a stop; 6.4 Rendezvous legs: meeting a placed craft
- **7. Your rocket: Δv and TWR** — 7.1 A vessel's remaining Δv (rocket equation); 7.2 TWR at every landing and lift-off; 7.3 Which engine for a stage? (engine chart); 7.4 Δv as fuel: what each phase burns, and refuelling a craft; 7.5 A design carrying other vessels (stacks)
- **8. Flights: following a plan and looking back** — 8.1 Flying a plan: how far off it you are; 8.2 Re-planning a rendezvous; 8.3 The flight log: Δv a flight used; 8.4 The flight report: ascent losses, burns and touchdowns; 8.5 Filling a warp from the orbit; 8.6 The flight map; 8.7 Ascent coach: what the climb did; 8.8 Ascent coach: the best climb for this rocket; 8.9 Re-planning a trip: keep, cheapest or soonest
- **9. Aerobraking** — 9.1 Air density and temperature with height; 9.2 Pass by pass; 9.3 Choosing the periapsis; 9.4 Flying it: following a pass and measuring the drag; 9.5 Aerobraking at the end of a trip
- **10. Background trips** — 10.1 Flying a burn without flying the craft; 10.2 The fuel a background burn uses; 10.3 Staying on course, and planning again; 10.4 Trips that end in an orbit
- **11. Day and night** — 11.1 Night on the surface, and the next sunset; 11.2 Night in orbit
- **12. Relay groups** — 12.1 How far apart relays in one orbit are; 12.2 How fast a relay drifts
- **13. Asteroids** — 13.1 When an asteroid passes a planet or moon; 13.2 How close gravity brings it; 13.3 The burn that catches it; 13.4 Getting there, and catching it with the rock attached

**Where to look for…**

- Raising, lowering or reshaping an orbit: §2.1, §2.2
- A single burn from where your craft is now (circularize, change Ap/Pe): §2.8
- A plane change or an inclined target: §2.3, §4.2
- A polar or other inclined orbit straight from the launch pad: §2.7
- A polar (or any inclined) orbit around another body, set on the way there: §3.9; turning the orbit you're in: §2.10
- A trip to another planet, and its launch window: §3.2, §3.4
- Which planet has the next launch window: §3.10
- Leaving now (not waiting for a window) and getting there fast: how much Δv it takes: §3.11
- A long ejection burn split over several orbits (periapsis kicks): §3.12
- Burns from your orbit to a moon (Mun, Minmus) and into orbit there, or back to the planet: §3.7
- Burns from where you are to anywhere else (Duna, Mun → Minmus, Mun → Duna), with a choice of windows: §3.8
- Landing at a crater, flag or waypoint: §2.6, §1.9; flying it from your real orbit: §2.9
- A rendezvous or docking: §4.1
- A relay network / constellation: §5.1, §5.2
- Why a mission's legs show a given Δv: §6.1–6.4
- Whether your rocket is good enough: §7.1, §7.2
- How long a base's or station's nights are, landed or in orbit: §11
- When an asteroid passes Kerbin (or any planet or moon), how close, and what catching it costs: §13
- How far a flight is off its plan, and planning a rendezvous again on the way: §8.1, §8.2
- Slowing down in a planet's air instead of with the engines, and where each pass leaves you: §9.2; which periapsis to aim for: §9.3; following a pass live and measuring the drag: §9.4

## 1. Foundations

The building blocks every other chapter uses: body constants, orbital speed, where a craft is at a given time, and the axes of a maneuver node.

### 1.1 Constants and body data

| Symbol | Meaning | Value / source |
|---|---|---|
| G | Gravitational constant | 6.67408 × 10⁻¹¹ m³ kg⁻¹ s⁻² (value KSP uses) |
| g₀ | Standard gravity (used by Isp) | 9.80665 m/s² |
| μ | Gravitational parameter, μ = G·M | Kerbin 3.5316 × 10¹² m³/s², Kerbol 1.1723328 × 10¹⁸ |
| R | Equatorial radius | Kerbin 600,000 m |

KSP defines each body by its surface gravity and radius, so μ is derived from those:

```
μ = g · R²            (g in m/s², i.e. surface gravity in g × 9.80665)
M = μ / G
```

Worked example — Kerbin: g = 1.00034160493135 × 9.80665 = 9.81 m/s², so μ = 9.81 × 600,000² = 3.5316 × 10¹² m³/s².

- Code: `BodySeeder` (μ from the wiki data), `CelestialBody.SurfaceGravity` (g = μ/R²)
- Source: KSP wiki `<Body>/Param` pages; Eric Meyer's Resonant Orbit Calculator data (`systems.js`)

**Your game's values over the wiki's.** The values above ship with the app (the wiki is the baseline). Once a body has been through KSP › Bake Surface Data, the stock body's values are compared with what your game reported, using the relative difference

```
difference = |game − wiki| / |wiki|
```

and the game's value is used when the difference is within a threshold: **5%** for constants the game defines exactly (sidereal day, radius, μ) and **15%** for sampled values (highest point, pressure at 0 m), since a 1° grid alone can be that far off. Beyond the threshold, the wiki value is kept and the Locations pane flags the difference (⚠). Two refinements:
- **Highest point:** the grid steps over sharp summits, so it only ever reads low. Within the threshold the *higher* of the two is used, the safe side for parking orbits and terrain warnings.
- **Pressure:** the wiki's baseline is its pressure table where there is one. When the game's value is used, its table (a row every km) replaces the wiki's.

Worked examples (a real 1° bake): Tylo's grid peak is 12,695 m against the wiki's 11,290 m: |12,695 − 11,290| / 11,290 = **12.4%**, within 15%, so the higher 12,695 m is used. The Mun's 6,852 m vs 7,061 m is 3.0%, within, and the wiki's higher 7,061 m stays. Eeloo's 1,245 m vs 3,874 m is **67.9%**, beyond, so 3,874 m is kept and flagged. Jool's pressure at 0 m is 5,066.25 kPa in both the game and the wiki's table (0%), so the game's table is used.

- Code: `BakeMerge.Apply` (applied to the stock system in `BodyRepository`); tested in `SurfaceBakeTests`

### 1.2 Circular orbits: speed and period

```
v = √(μ / r)
T = 2π · √(r³ / μ)
```

Worked example — 80 km Kerbin orbit, r = 680,000 m:

- v = √(3.5316e12 / 680,000) = √5,193,529 = **2,278.9 m/s**
- T = 2π · √(680,000³ / 3.5316e12) = 2π · 298.4 = **1,874.8 s (31 min 15 s)**

- Code: `OrbitMath.CircularVelocity`, `OrbitMath.Period`
- Source: Curtis, *Orbital Mechanics for Engineering Students*, ch. 2; [Circular orbit (Wikipedia)](https://en.wikipedia.org/wiki/Circular_orbit)

### 1.3 Vis-viva: speed anywhere on an orbit

```
v = √( μ · (2/r − 1/a) )        a = semi-major axis = (rₚ + rₐ) / 2
```

This is the workhorse: it gives your speed at radius r on any orbit with semi-major axis a. A circular orbit is the special case a = r.

Worked example — speed at periapsis of an 80 km × 500 km orbit: rₚ = 680,000, rₐ = 1,100,000, a = 890,000.
v = √(3.5316e12 × (2/680,000 − 1/890,000)) = **2,533.6 m/s**

- Code: `OrbitMath.VisViva`
- Source: [Vis-viva equation (Wikipedia)](https://en.wikipedia.org/wiki/Vis-viva_equation); Curtis ch. 2

### 1.4 Where things are at a given time: Kepler's equation

Each planet has orbital elements (semi-major axis a, eccentricity e, inclination i, longitude of ascending node Ω, argument of periapsis ω, mean anomaly M₀ at time 0). To find it at time t:

```
n = √(μ / a³)                       mean motion
M = M₀ + n·t                        mean anomaly
M = E − e·sin E                     solve for E (Newton's method)
ν = 2·atan2( √(1+e)·sin(E/2), √(1−e)·cos(E/2) )     true anomaly
r = a·(1 − e·cos E)
```

Then rotate the in-plane position by ω, i and Ω to get 3D coordinates.

**Hyperbolas.** A craft faster than escape speed (leaving a body, or flying past a moon it has just reached) is on a hyperbola: a < 0 and e > 1. The same steps work with the hyperbolic anomaly H, and M no longer wraps round:

```
n = √(μ / |a|³)
M = e·sinh H − H                    solve for H (Newton's method, starting at asinh(M/e))
ν = 2·atan( √((e+1)/(e−1)) · tanh(H/2) )
r = a·(1 − e·cosh H)                (positive, since a < 0)
```

M < 0 is on the way in, M = 0 is the periapsis, and there's only one periapsis: at t = epoch − M₀/n.

- Code: `Kepler.StateAt`, `Kepler.SolveEccentricAnomaly`, `Kepler.SolveHyperbolicAnomaly`, `Kepler.NextPeriapsisUt`
- Source: Curtis 3.4 and 4.6; [Kepler's equation (Wikipedia)](https://en.wikipedia.org/wiki/Kepler%27s_equation); orbital elements from the KSP wiki

### 1.5 Orbital elements from position and velocity

The inverse of §1.4: given a craft's position r and velocity v at some moment, find its orbital elements. The rendezvous planner uses it to chain legs and to read a burn back as an orbit.

```
h = r × v                               angular momentum (plane normal)
a = 1 / (2/|r| − |v|²/μ)                vis-viva solved for a
e = ((|v|² − μ/|r|)·r − (r·v)·v) / μ    eccentricity vector (points at periapsis)
i = acos(h_z / |h|)
Ω = atan2(n_y, n_x),  n = ẑ × h         (Ω = 0 for an equatorial orbit)
ω, ν from the angles of e and r in the plane, measured from the node line
M = E − e·sin E,  E from ν              mean anomaly at this moment = the new epoch
                                        (hyperbola: H = 2·atanh(√((e−1)/(e+1))·tan(ν/2)), M = e·sinh H − H)
```

- Code: `Kepler.ElementsFrom` (round-trips with `Kepler.StateAt`); tested in `RendezvousTests`
- Source: Curtis, Algorithm 4.2 (orbital elements from the state vector)

### 1.6 Sphere of influence

Inside a body's SOI, KSP only simulates that body's gravity (patched conics). The radius is the Laplace sphere:

```
r_SOI = a · (m / M)^(2/5)         a = body's orbit radius, m/M = mass ratio (μ/μ_parent works too)
```

Worked example — Mun: a = 12,000,000 m, μ ratio = 6.5138e10 / 3.5316e12 = 0.018444 → r_SOI = **2,429,559 m**.

- Code: values seeded from the Resonant Orbit Calculator data (they match this formula exactly)
- Source: [Sphere of influence (Wikipedia)](https://en.wikipedia.org/wiki/Sphere_of_influence_(astrodynamics)); KSP wiki `Template:Body data/SOI`

### 1.7 Atmosphere

KSP's pressure curves are custom: the scale height changes with altitude. For the stock bodies with air (Kerbin, Eve, Duna, Jool, Laythe), the app stores the KSP wiki's pressure-vs-altitude table and reads between its rows. Pressure falls roughly exponentially between two rows, so the app interpolates the *logarithm* of pressure. The last row (top of the atmosphere) is 0 Pa, where a logarithm doesn't work, so that last step is a straight line:

```
between rows (h₁, p₁) and (h₂, p₂):
f = (h − h₁) / (h₂ − h₁)
p(h) = p₁ · (p₂ / p₁)^f          when both pressures are above 0
p(h) = p₁ + f · (p₂ − p₁)        when one of them is 0 (the top of the atmosphere)
```

Without a table (non-stock systems), the classic exponential model with the published scale height H is used:

```
p(h) = p₀ · e^(−h / H)
```

Worked examples —
- Duna at 6,250 m, halfway between the 5,000 m row (3,774 Pa) and the 7,500 m row (2,663 Pa): f = 0.5, p = 3,774 × (2,663 / 3,774)^0.5 = √(3,774 × 2,663) = **3,170.2 Pa = 0.03129 atm**. The scale-height model gives 0.0667 × e^(−6,250 / 5,700) = 0.0223 atm, almost 30% low.
- Duna at 45 km, between 40 km (4.918 Pa) and 50 km (0 Pa): p = 4.918 + 0.5 × (0 − 4.918) = **2.459 Pa**.
- Kerbin at 10 km: the table row says **0.177 atm**; the scale-height model gives 1 × e^(−10,000 / 5,600) = 0.168 atm.

The tables also give each air's molar mass M and adiabatic index γ (Kerbin: 28.9644 g/mol, 1.40). These are kept for the future descent simulation: density ρ = p·M / (R·T) with R = 8.314 J/(mol·K), and the speed of sound a = √(γ·R·T / M).

- Code: `Atmosphere.PressureAtmAt`; tested in `DatabaseTests.Pressure_comes_from_the_wiki_table_when_present`
- Data: `tools/wiki/scrape_wiki.py` pulls the tables; `docs/WIKI-COMPARISON.md` lists them
- Source: KSP wiki body pages (pressure tables, molar mass, γ) and `<Body>/Param` (sea-level pressure, scale height); [Scale height (Wikipedia)](https://en.wikipedia.org/wiki/Scale_height)

> **Known conflict:** Jool's wiki table says 50 atm at 0 m, but its `/Param` page says 15 atm. Both are kept until a reading from the live game (kRPC) settles it.

### 1.8 Maneuver-node axes

KSP's maneuver node has three handles. For a craft at position r with velocity v:

```
prograde = v / |v|
normal   = (r × v) / |r × v|          "up" out of the orbit plane (purple triangle)
radial   = prograde × normal          in the plane, at right angles to prograde, pointing away from the body (cyan)
```

Each burn's Δv vector is split as (Δv·prograde, Δv·normal, Δv·radial). These are the numbers to type into the node editor in **Exact nodes** mode. On the Flight pane, **Send to KSP** puts the same three numbers and the node time on the craft you're flying (kRPC `Control.AddNode(ut, prograde, normal, radial)`, which uses the same axes). Later nodes chain off the earlier ones in KSP just as they do in the plan.

- Code: `NodeBurn.From`; tested in `RendezvousTests`
- Source: the velocity–normal–co-normal frame (VNC, also called NTW), Vallado, *Fundamentals of Astrodynamics and Applications*; Curtis 6.2 (burns along the velocity)

### 1.9 Surface positions: latitude, longitude and distance

KSP gives surface positions as latitude φ (north positive) and longitude λ (east positive), in degrees. Landmarks from the wiki, flags in your save and KerbNet waypoints all use this form. Kerbin's launch pad, for example, is at φ = −0.1027°, λ = −74.5754°.

As a direction from the body's centre, in the body's own (rotating) frame:

```
x = cos φ · cos λ
y = cos φ · sin λ
z = sin φ                (z = the north pole; multiply by R + altitude for the position)
```

Distance along the surface between two points (the great-circle or "haversine" formula), with Δφ = φ₂ − φ₁ and Δλ = λ₂ − λ₁:

```
h = sin²(Δφ / 2) + cos φ₁ · cos φ₂ · sin²(Δλ / 2)
d = 2R · asin(√h)
```

Worked example — on the Mun (R = 200,000 m), from the Armstrong memorial (0.7017° N, 22.7460° E) to the Kerbol arch (12.4508° N, 39.1959° E): Δφ = 11.7491°, Δλ = 16.4499°. h = sin²(5.8746°) + cos 0.7017° × cos 12.4508° × sin²(8.2250°) = 0.010476 + 0.019983 = 0.030459, so d = 400,000 × asin(0.174525) = **70.17 km**. The same formula measures how far a landing ended up from its target.

- Code: `Landing.SurfaceDistance`; tested in `LandingTests`
- Source: [Haversine formula (Wikipedia)](https://en.wikipedia.org/wiki/Haversine_formula)

**Heights from the surface bake.** KSP › Bake Surface Data asks the running game (kRPC `SurfaceHeight`, `BiomeAt`) for the terrain height and biome at every grid point: one row per step from 90° S to 90° N, columns from 180° W eastward, wrapping round at 180°. A spot between grid points takes its height from the four around it (bilinear interpolation). With the spot a fraction f_lon of the way east and f_lat of the way north inside its grid cell:

```
south = h_SW + f_lon · (h_SE − h_SW)
north = h_NW + f_lon · (h_NE − h_NW)
h     = south + f_lat · (north − south)
```

Worked example — grid points 1° apart: 1,000 m (SW, 10° N 20° E), 1,200 m (SE, 10° N 21° E), 1,100 m (NW, 11° N 20° E) and 1,500 m (NE). The spot 10.6° N 20.25° E has f_lon = 0.25 and f_lat = 0.6: south = 1,000 + 0.25 × 200 = 1,050, north = 1,100 + 0.25 × 400 = 1,200, h = 1,050 + 0.6 × 150 = **1,140 m**. A biome is taken from the nearest grid point instead, since biomes can't be averaged.

To walk along the ground from a spot, the great-circle destination formula gives the point a distance d away on bearing θ (from north):

```
φ₂ = asin(sin φ₁ · cos(d/R) + cos φ₁ · sin(d/R) · cos θ)
λ₂ = λ₁ + atan2(sin θ · sin(d/R) · cos φ₁, cos(d/R) − sin φ₁ · sin φ₂)
```

- Code: `SurfaceBake.HeightAt`, `SurfaceBake.BiomeAt`, `Landing.Destination`; tested in `SurfaceBakeTests`
- Source: [Bilinear interpolation (Wikipedia)](https://en.wikipedia.org/wiki/Bilinear_interpolation); destination point: [Movable Type, "Calculate distance, bearing and more between latitude/longitude points"](https://www.movable-type.co.uk/scripts/latlong.html)

## 2. Changing your orbit around one body

Raising, lowering, reshaping and tilting an orbit without leaving the body you're around — and coming back down.

### 2.1 Hohmann transfer: changing circular orbit altitude

The cheapest two-burn way between circular orbits of radius r₁ and r₂. Burn 1 raises (or lowers) the far side of your orbit to r₂; half an orbit later, burn 2 circularizes.

```
Δv₁ = √(μ/r₁) · ( √(2·r₂ / (r₁ + r₂)) − 1 )
Δv₂ = √(μ/r₂) · ( 1 − √(2·r₁ / (r₁ + r₂)) )
t   = π · √(a³ / μ)              a = (r₁ + r₂) / 2
```

Use absolute values when going down. Going down costs the same total as going up.

Worked example — space station at 150 km, starting from an 80 km orbit: r₁ = 680,000, r₂ = 750,000.

1. √(μ/r₁) = 2,278.9;  2r₂/(r₁+r₂) = 1,500,000 / 1,430,000 = 1.04895;  √ = 1.02418
2. Δv₁ = 2,278.9 × (1.02418 − 1) = **55.1 m/s**
3. √(μ/r₂) = 2,170.0;  2r₁/(r₁+r₂) = 0.95105;  √ = 0.97522
4. Δv₂ = 2,170.0 × (1 − 0.97522) = **53.8 m/s**
5. Total **108.9 m/s**, transfer time π·√(715,000³/μ) ≈ **17 min**

Same steps for a 500 km station: Δv₁ = 254.6, Δv₂ = 225.6, total **480.2 m/s** (≈ 23 min).

The Δv map's 80 km → keostationary (2,863 km) edge is this Hohmann transfer, ≈ 1,099 m/s, rounded to 1,100 (§6.1).

**Coming back down with aerobraking.** If you're heading for the surface of a body with an atmosphere, you only need the first burn of the downward transfer (the deorbit burn, which drops your periapsis); the atmosphere replaces the circularization. From 500 km that's the 225.6 m/s burn. The app charges this "deorbit burn" on aerobraked legs from custom orbits. Real deorbits usually aim periapsis at 30–45 km, a few m/s more than aiming at 80 km.

- Code: `OrbitMath.Hohmann`, `CustomLocations.CreateNode` (custom orbits = Hohmann from the body's map low orbit)
- Source: [Hohmann transfer orbit (Wikipedia)](https://en.wikipedia.org/wiki/Hohmann_transfer_orbit); Curtis 6.2

### 2.2 Elliptical orbits

A custom location stores only its **independent** values — periapsis altitude, apoapsis altitude and inclination. Everything else is derived, so the data can't contradict itself:

```
rₚ = R + periapsis altitude,  rₐ = R + apoapsis altitude
a  = (rₚ + rₐ) / 2                     semi-major axis
e  = (rₐ − rₚ) / (rₐ + rₚ)              eccentricity
T  = 2π · √(a³ / μ)                     period
vₚ = √(μ · (2/rₚ − 1/a)),  vₐ = √(μ · (2/rₐ − 1/a))     speeds at periapsis / apoapsis
```

Getting there from a circular orbit r₀ takes two burns. Burn 1 at r₀ puts the far side of your orbit at one apsis of the target (a transfer orbit with a₁ = (r₀ + r_meet)/2); burn 2 there sets the target's other apsis:

```
burn 1 = | √(μ·(2/r₀ − 1/a₁)) − √(μ/r₀) |
burn 2 = | √(μ·(2/r_meet − 1/a)) − √(μ·(2/r_meet − 1/a₁)) |
```

The app tries both orders (r_meet = rₐ, or r_meet = rₚ) and keeps the cheaper. When rₚ = rₐ this is exactly the Hohmann transfer of §2.1.

Worked example — a 100 km × 2,000 km orbit of Kerbin, from the 80 km low orbit (r₀ = 680,000, rₚ = 700,000, rₐ = 2,600,000):

1. a = 1,650,000 m, e = 0.5758, T = 7,086 s (1 h 58 m), vₚ = 2,819.6 m/s, vₐ = 759.1 m/s
2. Apoapsis first: a₁ = 1,640,000 → burn 1 = **590.5 m/s**, burn 2 (raise periapsis from 80 to 100 km at apoapsis) = **8.6 m/s** → **599 m/s**
3. Periapsis first: 16.5 + 589.8 = 606 m/s — so the app uses the apoapsis-first order

**Inclination** is charged as a plane change (§2.3) at the target's apoapsis, where you are slowest. For the orbit above at 10°: 2 × 759.1 × sin 5° = **132 m/s** — doing the same 10° in the 80 km orbit would cost 397 m/s. A mission adds this when "Include worst-case plane changes" is on (Mission pane, Options).

**Validation** checks only the independent values: periapsis above the atmosphere (or the highest terrain on airless bodies), apoapsis inside the sphere of influence, apoapsis ≥ periapsis, inclination 0–180°.

- Code: `OrbitShape`, `OrbitMath.TransferToEllipse`, `OrbitMath.PlaneChangeDv`, `CustomLocations.Analyze`, `CustomLocations.Validate`
- Source: Curtis 6.2–6.4 (Hohmann and general coplanar transfers) and 6.10 (plane changes)

### 2.3 Plane changes

Changing inclination by Δi at speed v costs:

```
Δv = 2 · v · sin(Δi / 2)
```

It's cheapest where you're slowest (high up, or at apoapsis). Worked example — matching Minmus's 6° inclination while still in 80 km Kerbin orbit: 2 × 2,278.9 × sin 3° = **238.5 m/s**. The Δv map charges the worst case instead: the whole 6° at the fastest point of the transfer to Minmus, its 3,199.8 m/s periapsis speed, so 2 × 3,199.8 × sin 3° = 334.9, shown as **330 m/s** (§6.1). The Mission pane's "Include worst-case plane changes" adds those map values.

- Code: `OrbitMath.PlaneChangeDv`; map values from `DeltaVMapGenerator` (`DvMapNode.PlaneChangeDv`)
- Source: Curtis 6.10; [Orbital inclination change (Wikipedia)](https://en.wikipedia.org/wiki/Orbital_inclination_change)

### 2.4 Synchronous (stationary) orbit

Choose a = r so the period equals the body's sidereal day T_day:

```
r = ∛( μ · T_day² / (4π²) )        altitude = r − R
```

Worked example — Kerbin, T_day = 21,549.425 s: r = ∛(3.5316e12 × 21,549.425² / 39.478) = 3,463,334 m → altitude **2,863,334 m**.

- Code: `OrbitMath.SemiMajorAxisFromPeriod`, `CelestialBody.SynchronousAltitudeM`
- Source: Eric Meyer's Resonant Orbit Calculator; [Geosynchronous orbit (Wikipedia)](https://en.wikipedia.org/wiki/Geosynchronous_orbit)

### 2.5 Deorbiting

To bring a target down (docked to your craft), burn retrograde at apoapsis r_a so the new periapsis r_p is inside the atmosphere (about 30 km on Kerbin; the default is 43% of the atmosphere's height, or the ground on airless bodies):

```
Δv = v_a − √(2μ·r_p / (r_a·(r_a + r_p)))       (v_a = speed at apoapsis now; the second term is vis-viva at r_a for the new orbit)
```

Worked examples — from 80 km circular to a 30 km periapsis: √(3.5316×10¹² / 680,000) − √(2 × 3.5316×10¹² × 630,000 / (680,000 × 1,310,000)) = **43.91 m/s**. From a 2,870 km relay orbit: **449.6 m/s**. The Δv is per m/s of the docked stack, which is heavier than your craft alone, so it burns more fuel than the same Δv would solo.

- Code: `Rendezvous.Deorbit`; tested in `RendezvousTests`
- Source: vis-viva (§1.3)

### 2.6 Landing at a chosen spot

On the Mission pane, a surface stop reached from an orbit offers **Land at a spot**: a wiki landmark, a flag or landed craft from your save, a KerbNet waypoint, or a typed latitude/longitude. This section is how that landing is worked out. It is exact enough for **airless bodies**, where its deorbit and braking burns replace the Δv map's landing value. On bodies with air, drag shortens the descent by an amount that depends on the craft, so the map's value is kept and the spot is marked as a **rough estimate** until the app models drag.

Inputs: the site's latitude φ, longitude λ and ground height h_s (§1.9); the craft's circular orbit radius r₀, inclination i and longitude of ascending node Ω; the body's μ, radius R, sidereal rotation period T_rot and its rotation angle θ₀ at UT 0. θ₀ is not on the wiki; it will come from the live game (kRPC `CelestialBody.InitialRotation`), so the app doesn't time the burn yet (step 3 below gives the method).

The app's choices, where the method leaves one open:
- The orbit's inclination is planned **1° above** the site's latitude, so the ground track crosses the latitude instead of just grazing it. Turning an equatorial orbit to it costs 2·v₀·sin(i/2) (§2.3). That goes in the leg's plane-change column, counted when plane changes are on.
- The descent's low point is **1,000 m** above the site's ground. The ground height comes from the spot itself when it has one (flags and landed craft record it as `alt` in the save), otherwise from the surface bake (§1.9). Without either, the datum (0 m) is assumed and the plan says so.
- **The approach.** With a surface bake, the app walks back from the site along the ground track over the braking distance d (step 5), every 500 m, and reads the terrain (§1.9). The northbound pass arrives on heading az = asin(cos H) east of north (cos H from step 5), the southbound one on 180° − az. The lower of the two is suggested, and the plan warns if that terrain reaches within 100 m of the descent's low point. Without a bake it can only compare the low point with the body's highest peak.
- The lander's thrust is entered as its **TWR at the body's surface** (default 2), so a_T = TWR × μ/R².
- r₀ is the low orbit the leg comes down from (the Δv map's, e.g. 10 km on the Mun).

**Step 1 — Can the orbit pass over the site?** A ground track never goes further north or south than the inclination, so the orbit must satisfy

```
|φ| ≤ i ≤ 180° − |φ|
```

If not, plane-change first (§2.3). An equatorial orbit only reaches sites near the equator. A site at 80° N needs a nearly polar orbit.

**Step 2 — Where on the orbit is the site's latitude?** Measured from the ascending node (the "argument of latitude" u):

```
sin u = sin φ / sin i          u on the northbound pass, 180° − u on the southbound pass
Δα = atan2(cos i · sin u, cos u)       how far east of the ascending node that point lies, in space
```

**Step 3 — When is the site under that point?** The body turns at ω = 360° / T_rot, so a surface longitude λ sits under the space direction α at time t when

```
λ = α − (θ₀ + ω · t)      (mod 360°), with α = Ω + Δα
```

The craft is at u once per orbit, every period P. Between passes the body turns ω·P, so **the ground track moves west by 360° · P / T_rot each orbit**. Pick the pass where the site is closest. It is never more than half a shift off, and a small normal burn on the way down removes the rest.

**Step 4 — The deorbit burn.** Burn retrograde half an orbit before the site, so the new periapsis r_p = R + h_s + clearance is reached right over it (Hohmann, §2.1):

```
a      = (r₀ + r_p) / 2
Δv₁    = √(μ / r₀) − √(μ · (2/r₀ − 1/a))
t_desc = π · √(a³ / μ)                     time from the burn to periapsis
```

The site keeps moving east during the descent, by ω · t_desc. So aim at where the site will be when you arrive, not where it is when you burn. Keep the periapsis above the highest terrain along the last part of the path; the Mun's highest point is 7,061 m.

**Step 5 — The braking burn.** At periapsis the craft moves at v_p = √(μ · (2/r_p − 1/a)). The ground under it moves east at v_s = ω · r_p · cos φ. The craft's velocity points cos H = cos i / cos φ of the way east, so the speed relative to the ground is

```
v_rel = √(v_p² − 2 · v_p · v_s · cos H + v_s²)
```

To brake without falling, part of the engine's acceleration a_T has to hold the craft up against gravity g = μ / r_p². That leaves a_h = √(a_T² − g²) to slow it down. (This is conservative: while still fast, the craft is partly "in orbit", so it needs less than g.) Braking takes

```
t_b = v_rel / a_h
d   = v_rel² / (2 · a_h)        ground distance covered while braking: start this far before the site
Δv₂ = a_T · t_b                 includes the gravity loss
```

Worked example — the Mun, from a 30 km circular orbit inclined 15°, down to the Kerbol arch (12.4508° N, 39.1959° E), with periapsis 3 km above the datum and a lander accelerating at a_T = 5 m/s²:
- Mun: μ = 6.5138 × 10¹⁰ m³/s², R = 200,000 m, T_rot = 138,984.4 s.
- Step 1: 12.45° ≤ 15° ≤ 167.55°. The orbit reaches the site.
- Step 2: sin u = sin 12.4508° / sin 15° = 0.8330, so u = **56.41°** (northbound) or 123.59° (southbound). Δα = atan2(cos 15° × sin 56.41°, cos 56.41°) = **55.49°** east of the ascending node.
- Step 3: P = 2π √(230,000³ / μ) = 2,715.5 s. The track moves west **7.03° per orbit**, which is 24.6 km at the equator.
- Step 4: r₀ = 230,000 m, r_p = 203,000 m, a = 216,500 m. Δv₁ = 532.18 − 515.32 = **16.86 m/s**. t_desc = **1,240 s**, during which the Mun turns 3.21°: about 10.9 km at this latitude.
- Step 5: v_p = 583.86 m/s, v_s = 8.96 m/s, cos H = cos 15° / cos 12.4508° = 0.9892, so v_rel = **574.99 m/s**. g = 1.581 m/s², a_h = √(5² − 1.581²) = 4.744 m/s². Braking takes t_b = **121.2 s** over d = **34.8 km**, costing Δv₂ = **606.1 m/s**. That is 31.1 m/s (5.4%) more than v_rel, because of the gravity loss.
- Total from orbit: 16.9 + 606.1 = **623 m/s**. Compare the Δv map's 580 m/s from its 10 km low orbit, which assumes no particular spot.

Fly mode times the deorbit burn from the craft's real orbit (step 3): see §2.9. Still to come: a drag model for bodies with air.

- Code: `Landing.Plan` (steps 1–5, plus the approach with `Landing.ApproachPeak`), `Landing.Targets` (landed craft, flags, waypoints, survey spots, landmarks), `LegTools.ApplyLanding` (replaces the map value); tested in `LandingTests` (this worked example is `Mun_landing_matches_the_worked_example`)
- Source: argument of latitude and ground tracks: Curtis chapter 4 (orbits in three dimensions); Hohmann and vis-viva: §2.1, §1.3; braking with gravity loss: the constant-altitude braking approximation

### 2.7 Launching into an inclined orbit

On the Mission pane, a stop that a launch from KSC arrives at (Kerbin's low orbit, or an orbit above it reached straight from the pad) has an **Inclination** box under its altitude: type an inclination, or pick Equatorial (0°), Polar (90°) or Retrograde (180°) from the list next to it (it shows Custom for any other value). Equatorial is the default and keeps the Δv map's launch value as it is. The Δv map's launch value assumes you fly **due east**, so Kerbin's spin gives you a free 175 m/s. Any other heading gets less of that help, and this section works out how much more the launch costs. It also gives the heading to fly. Choosing the plane at launch is far cheaper than turning in orbit (§2.3): a polar orbit costs **+182 m/s** at launch, against **3,223 m/s** to turn an equatorial 80 km orbit to polar.

**Inclination vs. heading.** The inclination i (0° to 180°) is the angle between the orbit's plane and the equator, with the direction of travel included. Below 90° the orbit goes east like Kerbin turns (prograde). 90° goes over the poles. Above 90° it goes west (retrograde), and 180° is the equator flown westward. The navball **heading** is a compass direction from the pad: 0° (= 360°) is north, 90° east, 180° south, 270° west. A polar orbit is flown at a heading near **0° or 180°**: heading north and heading south give the same orbit plane, just crossing the pad's latitude the other way. The two numbers are different scales: inclination 90° is heading 0° or 180°, and heading 90° (east) is inclination 0°.

Inputs: the launch site's latitude φ (the wiki's **KSC Launch Pad** landmark, −0.1027°); Kerbin's μ, radius R and sidereal rotation period T_rot; the circular orbit radius r = R + altitude the launch goes into (the map's low orbit, 80 km); and the inclination i.

**Step 1 — Can a launch reach it?** A launch from latitude φ goes straight into any inclination with

```
|φ| ≤ i ≤ 180° − |φ|
```

Lower or higher, launch as close as you can (due east or due west) and turn the rest in orbit at the orbit's speed: 2·v·sin(Δi/2) (§2.3). The app adds that turn to the launch too. From the KSC this only matters within 0.1027° of the equator and costs about 4 m/s.

**Step 2 — Which way does the orbit point at the pad?** The launch azimuth az (from north, toward east) comes from spherical trigonometry:

```
sin(az) = cos i / cos φ        az on the northbound pass, 180° − az on the southbound pass
```

The orbit's velocity makes the angle β = 90° − az with east, so cos β = cos i / cos φ. For a retrograde orbit (i > 90°) cos i is negative, so az is negative: the orbit heads west of north (or west of south).

**Step 3 — How much speed the rocket has to add.** The orbit needs speed v = √(μ / r) in the fixed (inertial) frame. Sitting on the pad, the rocket already moves east at the ground's speed v_rot = 2π·R·cos φ / T_rot. What the engines have to supply is the difference of the two velocities (law of cosines):

```
v_rel = √(v² + v_rot² − 2 · v · v_rot · cos β)
```

Due east (β = 0) this is v − v_rot, which is what the Δv map assumes. So the launch costs

```
extra Δv = v_rel − (v − v_rot)
```

on top of the map's value. Gravity and drag losses don't depend much on the heading, so they stay in the map's number.

**Step 4 — The heading to fly.** Point the rocket along that difference, not along az. Split the orbit's velocity into east and north parts and take the spin off the east part:

```
heading = atan2(v · sin(az) − v_rot, v · cos(az))        (navball degrees, 0°–360°)
```

The spin pulls the heading a little west of the azimuth. That's why the polar heading is 355.6°, not 0°. At the lowest inclination the site reaches (|φ|, due east) and the highest (180° − |φ|, due west), the orbit only touches the pad's latitude, so northbound and southbound are the same launch: one heading, 90° or 270°.

Worked example — a polar 80 km Kerbin orbit from the KSC Launch Pad:
- Kerbin: μ = 3.5316 × 10¹² m³/s², R = 600,000 m, T_rot = 21,549.425 s; φ = −0.1027°.
- Step 1: 0.1027° ≤ 90° ≤ 179.8973°. The launch reaches it directly.
- Step 2: sin(az) = cos 90° / cos 0.1027° = 0, so az = **0°** (north) or 180° (south), and cos β = 0.
- Step 3: v = √(3.5316 × 10¹² / 680,000) = **2,278.93 m/s**. v_rot = 2π × 600,000 × cos 0.1027° / 21,549.425 = **174.94 m/s**. v_rel = √(2,278.93² + 174.94²) = **2,285.64 m/s**. Due east needs 2,278.93 − 174.94 = 2,103.99 m/s, so the extra is 2,285.64 − 2,103.99 = **+181.6 m/s**.
- Step 4: heading = atan2(−174.94, 2,278.93) = −4.39°, so fly **355.6°** going north, or **184.4°** going south.

The same 80 km orbit at other inclinations, against turning an equatorial orbit in place (§2.3):

| Inclination | Launch extra | Heading north / south | Turning in orbit instead |
|---|---|---|---|
| 28.5° | +22.8 m/s | 59.3° / 120.7° | 1,121.9 m/s |
| 45° | +54.8 m/s | 41.7° / 138.3° | 1,744.2 m/s |
| 90° (polar) | +181.6 m/s | 355.6° / 184.4° | 3,222.9 m/s |
| 135° | +301.8 m/s | 312.1° / 227.9° | 4,210.9 m/s |
| 180° (retrograde) | +349.9 m/s + 4.1 m/s turn | 270° (due west, one heading) | 4,557.9 m/s |

**Later orbits around Kerbin.** A custom location's plane change (§2.3) is the worst case from the equator, 2·v_a·sin(i/2) at its apoapsis speed v_a. After an inclined launch the craft is already in an inclined plane, so the app measures each later custom orbit's plane change **from the orbit the craft is in**: 2·v_a·sin(|i_location − i_now|/2). A launch to 90° and then a stop at a 90° station charges no plane change. A relay at 100° next is a 10° turn. Arriving at a location puts the craft in its plane for the next one. This stops when the mission lands or leaves Kerbin. It assumes the planes also line up around the planet (same longitude of ascending node), which you get by timing the launch (§4.5). A rendezvous leg (§6.4) plans its own launch into the target's plane, so it doesn't use this tool.

- Code: `LaunchInclination.Plan` (steps 1–4), `LegTools.FindLaunch`, `LegTools.ApplyLaunch` (adds the extra to the launch step), `LegTools.MeasurePlaneChanges` (later custom orbits); tested in `LaunchInclinationTests` (this worked example is `Polar_launch_matches_the_worked_example`, the table `Launching_into_the_plane_is_far_cheaper_than_turning_in_orbit`)
- Source: launch azimuth sin(az) = cos i / cos φ and the rotating-launch-site velocity ([Braeunig, Orbital Mechanics](http://www.braeunig.us/space/orbmech.htm)); Curtis chapter 4 (orbits in three dimensions); KSC Launch Pad coordinates from the KSP wiki

### 2.8 Quick burns from where you are

The **From here** pane in Fly mode plans one burn from the live orbit of the craft you're flying, with no mission. Each burn is at an apsis, where the velocity is horizontal, so it's purely prograde or retrograde. The new speed comes straight from vis-viva (§1.3):

```
circularize at r:                v_new = √(μ / r)
move the far apsis to r₁,
burning at the near one r₀:      v_new = √(2μ·r₁ / (r₀·(r₀ + r₁)))        (r₀ stays put)
Δv (prograde) = v_new − v_now
```

To change the apoapsis it burns at the periapsis, and to change the periapsis it burns at the apoapsis. Each uses the **next** apsis, however soon it is, and the pane warns when that's under two minutes away. Skipping a close apsis would put the burn a whole orbit later, which a craft just off the pad never reaches (its periapsis is underground) and which puts a released relay in the wrong slot (§5.2). An orbit with e < 0.002 has no apsis worth waiting for, so the burn is two minutes from now.

If the periapsis is in the atmosphere (or below the ground on an airless body), the craft can't wait for a periapsis:

- *Circularize at periapsis* and *Change the apoapsis* (which burns there) are refused.
- If the next periapsis comes before the apoapsis you asked for, the craft is falling: it's just past the apoapsis after a launch. *Circularize* then burns 30 s from now (`FallingLeadS`) and turns the velocity horizontal at the circular speed for that height: Δv = √(μ/r)·ĥ − v, where ĥ is the horizontal direction in the orbit's plane. The radial part cancels the fall. *Change the periapsis* is refused, with a note to circularize instead.

Worked example: the craft is 40 s past an 80 km apoapsis with a periapsis 300 km underground. The burn 30 s later is at 77.6 km: **+484.6 m/s prograde and +150.9 m/s radial** (507.5 m/s in all), which leaves a 77.6 km circular orbit (`Just_past_the_apoapsis_and_falling_it_circularizes_now`). An apoapsis below the periapsis, or the reverse, is refused with a note to set the other one. *Change the inclination* is §2.10, *Match planes* is §4.2, *Rendezvous* is the whole §4.1 plan against the craft you've targeted in KSP, and *Deorbit* is §2.5.

**Capturing at a moon.** Once a craft enters a moon's sphere of influence (§1.6), its path around the moon is a hyperbola (§1.4). *Circularize at periapsis* is then the capture burn, at the pass's only periapsis: v_new = √(μ/r_p) as above, with v_now from vis-viva, where a < 0. *Change the apoapsis* burns there too and captures into an ellipse, which is cheaper. A path with no apoapsis can't do the rest (circularize at apoapsis, change the periapsis, match planes, rendezvous or deorbit), and the pane says to capture first. Once the periapsis has passed, the craft is on its way out and there's nothing to burn at.

Worked example — Kerbin (μ = 3.5316×10¹² m³/s², R = 600 km), from an 80 km circular orbit:

1. Raise the apoapsis to 250 km: r₀ = 680,000, r₁ = 850,000. v_now = √(μ/r₀) = 2,278.93 m/s and v_new = 2,402.20 m/s, so the burn is **+123.27 m/s** prograde. That's the first Hohmann burn of §2.1, as it should be.
2. Circularize at the new 250 km apoapsis: v_a = √(2μ·680,000 / (850,000 × 1,530,000)) = 1,921.76 m/s and √(μ/850,000) = 2,038.34 m/s, so **+116.57 m/s**.

- Code: `QuickBurns.Circularize`, `QuickBurns.SetApsis`, `QuickBurns.ApsisUt`, `QuickBurns.ClearOfAtmosphere`; the pane is `FromHereViewModel`; tested in `QuickBurnsTests` (step 1 is `Raising_the_apoapsis_from_low_orbit_is_the_first_hohmann_burn`) and, for capture, `HopsTests.Inside_the_moons_sphere_circularize_at_periapsis_captures`
- Source: vis-viva (§1.3); Curtis 6.2–6.3 (coplanar maneuvers at an apsis)

### 2.9 Landing at a spot from where you are

§2.6 prices a landing from an idealised circular orbit. Fly mode flies it from the craft's **real** orbit at a real time: **Land at a spot** in the From here pane, a kept "Land at …" flight in the Flight pane, or **Fly this landing** on a mission's landing spot. It is §2.6 with step 3 (timing) done, plus a small burn on the way down to put the track exactly over the spot.

Inputs: the craft's orbit (any closed orbit clear of the ground and air), the spot and lander as in §2.6, and the body's rotation angle at UT 0, θ₀. θ₀ comes from the surface bake when the body has one (§1.9), else from the live game (kRPC `CelestialBody.InitialRotation`), else, for Kerbin only, the stock 90°. Without any of these the landing can't be timed.

**Where the spot is, in the frame orbits are measured in.** The body turns at ω = 2π / T_rot, so at time t the spot's direction is

```
λ_I(t) = λ + θ₀ + ω·t                      (the same convention as the launch site in §4.5)
Ŝ(t)   = (cos φ · cos λ_I, cos φ · sin λ_I, sin φ)
```

**Step 1 — Reach the latitude.** The track reaches latitude i (or 180° − i for a retrograde orbit). If that's less than |φ| + 0.5°, the first burn turns the orbit to i' = |φ| + 1° (§2.6's margin) at the next equator crossing, where turning the velocity about the radius changes the inclination and nothing else: Δv = 2·v·sin(|i' − i| / 2) (§2.3).

**Step 2 — One landing per pass.** For each orbit k over one turn of the body (so the spot passes under both sides of the orbit), the landing time T is found by repeating, until it moves less than half a second:

```
u_S    = angle of Ŝ(T) in the orbit's plane, from the ascending node
u_low  = u_S − d / (R + h_s)              the low point, a braking distance d short of the spot
burn at the craft's next pass of u_low − 180°, at radius r_b:
  v_new = √(μ · (2/r_b − 1/a)) horizontal,  a = (r_b + r_p) / 2      (§2.6 step 4, for any orbit)
t_low  = t_burn + π · √(a³ / μ)
v_rel  = |v_low − ω ẑ × r_low|            speed over the ground at the low point
t_b, d, Δv₂ from v_rel as in §2.6 step 5
T      = t_low + t_b
```

Passes whose deorbit burn would come before the lead time are dropped.

**Step 3 — How far to the side.** The spot is off the orbit's plane (normal n̂) by the angle χ = asin(n̂ · Ŝ(T)), a sideways miss of |χ|·(R + h_s). Successive passes move it by the track shift of §2.6 step 3, so somewhere in a turn of the body there is a pass with almost none.

**Step 4 — Swing the track over the spot.** A plane change moves the points 90° away from it the most and the point 180° away not at all, so the fix is a quarter orbit before the spot, at u_S − 90° on the descent orbit. There the new plane must hold both the craft and the spot: n̂' = (r_c × Ŝ(T)) / |r_c × Ŝ(T)|, on the same side as n̂. The craft keeps its radial speed v_r and its horizontal speed v_h, turned into the new plane:

```
v' = v_r · r̂_c + v_h · (n̂' × r̂_c)          Δv₃ = |v' − v_c|  (normal, ≈ v_h · |χ|)
```

It's left out when the miss is under 200 m.

**Step 5 — Brake.** As §2.6 step 5, from the low point. The node is placed half the burn time after the low point, so a pilot starting half the burn early (KSP's usual habit) starts at the low point. Its Δv is Δv₂, gravity loss included. Hold surface retrograde and keep the vertical speed near zero. On a body with air there's no braking burn (§2.6: the air and parachutes do it, and the spot is a rough estimate).

**Choosing a pass.** *Least Δv* is the pass with the smallest Δv₁ + Δv₃ + Δv₂. *Sooner* is the earliest pass costing no more than max(50 m/s, 10%) on top of it. When that costs under 5 m/s more, it's simply the one offered.

Worked example — the Mun from a 30 km circular orbit inclined 15° (Ω = 20°), to the Kerbol arch (12.4508° N, 39.1959° E, ground 2,000 m), lander a_T = 5 m/s², θ₀ = 37°, planned at UT 5,000,000 s with a 120 s lead (`LandingFlightsTests`):
- No tilt: 15° reaches 12.45° + 0.5°.
- The first pass comes in northbound and lands 2,628 s after planning. Deorbit at +1,266 s: **16.86 m/s** retrograde, as §2.6's step 4 (the same orbit and periapsis).
- The track passes **714 m** to the side, so at +2,003 s a **1.96 m/s** normal burn swings it over (≈ v_h·|χ|).
- Brake node at +2,567 s: **606.08 m/s**, as §2.6's step 5. In all **624.9 m/s**. A later pass with a 661 m miss costs 0.1 m/s less but lands 8 hours later, so only this one is offered.
- From an *equatorial* 30 km orbit instead: **Tilt the orbit to 13.5°** first (2 × 532.18 × sin 6.73° = **124.65 m/s**). *Least Δv* (748.1 m/s) then waits for a pass 228 m off (a 0.63 m/s fix) and lands about 19 hours later; *Sooner* lands 3.8 hours earlier with an 18.9 km miss and a **51.89 m/s** fix (799.4 m/s).

**High ground on the way in.** The low point is 1 km over the *spot's* ground, but the way down crosses other ground first: the coast from the deorbit burn is only a few hundred metres above the low point for tens of km before it, and the braking holds that height for the braking distance. With a surface bake (§1.9), each pass is checked: the descent orbit is sampled every 10 s from the deorbit burn to the low point, and each point's ground read where the body will have turned to by then, the inverse of Ŝ(t) above:

```
φ = asin(z / |r|),   λ = atan2(y, x) − θ₀ − 360° · t / T_rot
shortfall = max( h_ground(φ, λ) + 300 m − (|r| − R) )   over the coast,  and  peak + 300 m − h_low  over the braking stretch (§2.6 "the approach")
```

When the shortfall is positive, the low point is raised by it plus 100 m and the pass planned again (steps 2–5), up to four times, never above the orbit. The plan says so; if it still can't clear (the orbit is too low), it warns instead.

Worked example (`Low_point_is_raised_over_high_ground_on_the_way_in`): §2.9's Mun landing from 30 km at 15°, over a bake flat at 2,000 m with a 5,000 m ridge between 9° and 11° N, 20° and 39° E (across the northbound way in). Flat, the low point is **3,000 m** and the landing costs 624.9 m/s. With the ridge it's raised to **5,395 m** (5,000 + 300 + a step), the deorbit burn drops from 16.86 to 15.26 m/s, and the whole landing costs **616.3 m/s**: coming in higher, it's moving a little slower at the low point, which saves more braking than the extra height costs.

- Code: `LandingFlights.Options` (steps 1–5), `LandingFlights.Plan` (a Landing flight), `LandingFlights.SiteDirection`, `LandingFlights.ClearTerrain`/`Shortfall`/`GroundUnder` (high ground on the way in); the panes are `FromHereViewModel` (Land at a spot), `FlightViewModel` (re-plan) and `MissionBuilderViewModel.FlyLanding`; θ₀ from `BodyRotation`. Tested in `LandingFlightsTests` (`Mun_landing_comes_down_on_the_spot` checks that the descent's plane holds the spot and its low point is a braking distance short of it)
- Source: §2.6 and its sources; plane change at a point 90° away: Curtis 6.10 (plane change maneuvers)

### 2.10 Changing the inclination from where you are

*Change the inclination* in the **From here** pane turns the orbit you're in to a new inclination to the body's equator, keeping its shape and its ascending node. It's §4.2's plane match with the new plane as the "target": one burn where the orbit crosses the equator (the line of nodes), turning the velocity into the new plane while keeping its speed and climb angle,

```
Δv = 2 · v_h · sin(Δi / 2)          v_h = the horizontal part of the speed there
```

Of the two crossings it takes the cheaper, which on an eccentric orbit is the one farther out (slower). An orbit lying in the equator crosses it everywhere, so the burn goes at the next apoapsis (two minutes from now on a round orbit), and that point becomes the ascending node.

Turning a low orbit a long way is expensive (§2.3), so a turn of more than 30° carries a note: raising the apoapsis first, turning there and lowering it again can cost less, and on the way to another body the inclination is better set in *Go to* (§3.9). A path that's passing the body (a hyperbola) is refused for the same reason.

Worked examples — Kerbin (μ = 3.5316×10¹² m³/s², R = 600 km):

1. A round 100 km equatorial orbit to polar: v = √(μ / 700,000) = 2,246.1 m/s, so Δv = 2 × 2,246.1 × sin 45° = **3,176.5 m/s**, two minutes from now (`Turning_a_round_equatorial_orbit_polar_costs_two_v_sin_45`). That's more than it took to get into orbit, which is why polar orbits are launched into (§2.7) or arrived in (§3.9).
2. A 100 × 2,000 km orbit inclined 30°, to 10°: the burn is at the crossing beyond the semi-major axis, where it's slower, and leaves the same periapsis, apoapsis and ascending node (`Changing_an_inclined_orbit_burns_at_the_higher_equator_crossing_and_keeps_its_shape`).

- Code: `QuickBurns.ChangeInclination` (using `Rendezvous.MatchPlane`); the pane is `FromHereViewModel`; tested in `QuickBurnsTests`
- Source: Curtis 6.10; [Orbital inclination change (Wikipedia)](https://en.wikipedia.org/wiki/Orbital_inclination_change)

## 3. Going to another planet

Leaving one body's sphere of influence and arriving at another: the burns, when to make them, and where to point.

### 3.1 Escaping a body and arriving at another (hyperbolic burns)

Far from a planet you have a leftover speed v∞ (hyperbolic excess speed). Burning at periapsis of a low parking orbit (radius r) to reach it costs:

```
Δv = √( v∞² + 2μ/r ) − √( μ/r )
```

The same formula gives the capture burn at the destination (circularizing at radius r). Escape speed is the special case v∞ = 0 measured from rest: v_esc = √(2μ/r).

Worked example — leaving 80 km Kerbin orbit for Duna (v∞ = 918.3 m/s, see §3.2):
Δv = √(918.3² + 2 × 3.5316e12 / 680,000) − 2,278.9 = **1,072 m/s** (the Δv map says 930 + 140 = 1,070: the same burn, split at the SOI edge and rounded; §6.1).

- Code: `TransferPlanner.HyperbolicBurnDv`
- Source: Curtis 8.6–8.7 (patched conics); [Hyperbolic trajectory (Wikipedia)](https://en.wikipedia.org/wiki/Hyperbolic_trajectory)

### 3.2 Interplanetary Hohmann: phase angle, timing, v∞

Treat both planets as circular orbits around the Sun (Kerbol), radii r₁ (origin) and r₂ (target):

```
a_t         = (r₁ + r₂) / 2
t_transfer  = π · √(a_t³ / μ_sun)
phase angle = 180° − 360° · t_transfer / T_target     (target ahead of you by this much at launch)
v∞ (depart) = | √(μ_sun·(2/r₁ − 1/a_t)) − √(μ_sun/r₁) |
synodic period (how often windows repeat) = 1 / |1/T₁ − 1/T₂|
```

Worked example — Kerbin → Duna: r₁ = 13,599,840,256 m, r₂ = 20,726,155,264 m.

1. a_t = 17,162,997,760 m → t_transfer = **6,524,003 s (302 Kerbin days)**
2. T_Duna = 17,315,400 s → phase angle = 180 − 360 × 6,524,003 / 17,315,400 = **44.36°**
3. Kerbin's speed 9,284.5 m/s, transfer speed 10,202.8 m/s → v∞ = **918.3 m/s**
4. T_Kerbin = 9,203,545 s → windows repeat every **19,645,697 s (2 years 57 days)**

- Code: `TransferPlanner.Hohmann`
- Source: Curtis 8.2–8.3; [Synodic period (Wikipedia)](https://en.wikipedia.org/wiki/Orbital_period#Synodic_period)

### 3.3 Ejection angle: where in your parking orbit to burn

Your escape hyperbola bends by θ∞ between the burn (periapsis) and the direction you leave in:

```
e  = 1 + r · v∞² / μ             (eccentricity of the escape hyperbola)
θ∞ = arccos(−1/e)
```

Burn θ∞ before the direction you want to leave in: before **prograde** (planet's direction of travel) for outer planets, before **retrograde** for inner planets.

Worked example — Kerbin → Duna from 80 km: e = 1 + 680,000 × 918.3² / 3.5316e12 = 1.1624 → θ∞ = **149.4°**, so burn about 149° before Kerbin's prograde direction. (The porkchop optimum in the app uses the real, slightly-off-direction v∞, so it reports ~153°.)

- Code: `TransferPlanner.EjectionBurnFor`
- Source: Curtis 8.7; [Hyperbolic trajectory (Wikipedia)](https://en.wikipedia.org/wiki/Hyperbolic_trajectory)

### 3.4 Real launch windows: Lambert's problem and porkchop plots

The Hohmann numbers assume circular, flat orbits. For the real best window the app asks: *for this departure date and this flight time, what orbit connects where Kerbin is now to where Duna will be?* That is Lambert's problem. Solving it for thousands of (departure, flight time) pairs and colouring by total Δv gives a **porkchop plot**; the darkest spot is the best window.

- Method: universal-variable formulation with Stumpff functions C(z), S(z) (Curtis Algorithm 5.2), solved by bisection on z for robustness; single revolution, prograde
- Code: `Lambert.Solve`, `TransferPlanner.Plan`
- Sources: Curtis 5.3; [Lambert's problem (Wikipedia)](https://en.wikipedia.org/wiki/Lambert%27s_problem); [alexmoon's KSP Launch Window Planner](https://alexmoon.github.io/ksp/) for the approach in KSP
- Verified against Curtis Example 5.2 in the test suite

### 3.5 Orbits around the Sun (Kerbol)

An orbit around the Sun is an interplanetary destination, so the planner attaches it where every other interplanetary trip starts: Kerbin's escape node (next to the Duna, Eve and Moho intercepts), not Kerbol's 610 km low orbit. A solar orbit only "belongs" to Duna if it is inside Duna's sphere of influence — then it's a Duna orbit (§2.1).

Steps — combine §2.1 (around the Sun), §3.1 (leaving Kerbin) and the map's 930 m/s low-Kerbin-orbit → escape edge:

```
r₁ = Kerbin's orbit radius,  r₂ = R_Kerbol + altitude,  a = (r₁ + r₂)/2      (around Kerbol, μ_sun)
v∞          = | √(μ_sun·(2/r₁ − 1/a)) − √(μ_sun/r₁) |       departure excess speed
ejection    = √(v∞² + 2μ_Kerbin/r_park) − √(μ_Kerbin/r_park)   from 80 km Kerbin orbit
circularize = | √(μ_sun/r₂) − √(μ_sun·(2/r₂ − 1/a)) |        no planet there, so no Oberth bonus
edge from Kerbin escape = (ejection − 930) + circularize
```

Worked example — "Eye of Kerbol", 10,000,000 km above Kerbol: r₁ = 13,599,840,256 m, r₂ = 261,600,000 + 10,000,000,000 = 10,261,600,000 m.

1. a = 11,930,720,128 m; Kerbin's speed √(μ_sun/r₁) = 9,284.5 m/s; transfer speed at r₁ = 8,610.6 m/s → v∞ = **673.9 m/s** (an inward transfer: you slow down relative to Kerbin)
2. Ejection from 80 km = √(673.9² + 2 × 3.5316e12/680,000) − 2,278.9 = **1,013.7 m/s** → beyond the map's 930: **84 m/s**
3. Circularize at r₂: √(μ_sun/r₂) − speed on the transfer at r₂ = **723.2 m/s**
4. Edge = 84 + 723 = **807 m/s**; flight time π√(a³/μ_sun) ≈ **175 Kerbin days**. Total from Kerbin's surface: 3,400 + 930 + 807 = 5,137 m/s.

Check: put the orbit at Duna's distance and step 2 gives 142 m/s — the map's own Duna intercept edge is 140 m/s.

Coming home, Kerbin's atmosphere can capture you (the map marks every interplanetary return as aerobrakeable), so only the 723 m/s burn to leave the custom orbit is charged when aerobraking.

- Code: `CustomLocations.Analyze` (star case), `OrbitMath.TransferToEllipse`, `OrbitMath.HyperbolicBurnDv`
- Source: Curtis 8.2–8.7 (patched conics); same method as the Transfer Planner's Hohmann estimate (§3.2)

### 3.6 Transfers to custom locations

A custom location can be an origin or destination in the Transfer Planner. It's treated like a tiny planet with **no gravity** (μ = 0), which changes two things:

```
arrival burn   = v∞ at arrival               (rendezvous: match its speed directly; √(v∞² + 2·0/r) − 0 = v∞)
departure burn = v∞ at departure             (no Oberth effect when leaving it either)
```

**Planned or placed.** A *planned* location doesn't exist yet, so wherever you arrive becomes its position — every departure date is equally good and the planner uses the ideal Hohmann transfer (§3.2) from your earliest date. A *placed* location exists in your save; once its position is known it moves on its orbit like a planet, so the planner searches launch windows with the porkchop method (§3.4).

**Entering a position.** Two ways:

- **Orbital elements** at a date — longitude of ascending node Ω, argument of periapsis ω and mean anomaly M (Kerbal Engineer and MechJeb display all three for a vessel). The app stores M at that date and propagates with Kepler's equation (§1.4).
- **Phase angle** at a date — "θ degrees ahead of Kerbin". For a circular orbit in Kerbin's plane (i = 0, Ω = 0, ω = 0) the mean anomaly equals the longitude, so `M(date) = λ_Kerbin(date) + θ`, where λ_Kerbin is Kerbin's longitude from its own orbital elements.

The gap to Kerbin then changes by `(n_location − n_Kerbin)` per second, where `n = 2π / T`.

Worked example — the 10,000,000 km "Eye of Kerbol" (r = 10,261,600,000 m), planned:

1. Hohmann from Kerbin: 175 Kerbin days; ejection from 80 km **1,013.7 m/s**, arrival (rendezvous) **723.2 m/s** — the same numbers as the Δv map edge in §3.5
2. Its period is 6,032,218 s (279 days) against Kerbin's 9,203,545 s, so it pulls ahead of Kerbin by **0.444° per day**
3. If it were placed, the ideal phase angle at launch would be 180° − 360° × 175.1 / 279.3 = **−45.7°** (45.7° *behind* Kerbin — it's an inner orbit, so it catches up during the trip), and windows would repeat every **810 days**

- Code: `CustomLocationOrbits.ToElements`, `CustomLocationOrbits.ToBody`, `CustomLocationOrbits.PhaseAngleFromHome`, `TransferPlanner.PlanAnyTime`
- Source: Curtis 3.4 (mean anomaly), 8.2 (phase angles), 8.3 (synodic period)

### 3.7 Between a planet and its moons: transfer, course correction and capture

The **From here** pane's *Go to a moon or planet* plans the burns from the craft's live orbit to a round orbit at a height you choose. That's around one of the moons of the body you're orbiting, or, from a moon, back around its planet. It uses patched conics, as KSP flies it: only the planet pulls on the craft until it enters the moon's sphere of influence (§1.6), and only the moon pulls on it after that.

**Going out to a moon:**

1. **First guess: the cheapest intercept of the moon's centre.** As in a rendezvous (§4.4), Lambert's problem is solved over a grid of departure times (one synodic period of your orbit against the moon's) and flight times (0.6–1.4 × the Hohmann time), and the cheapest transfer plus arrival speed wins. This ignores the moon's gravity, so it would hit the moon dead centre.
2. **Fly it into the sphere of influence.** The path after the burn is followed until its distance to the moon drops below r_SOI. Each step is half the time the gap would take to close at the current closing speed, so the crossing can't be skipped, then it's halved back to within 0.01 s. At the crossing, the craft's position and velocity *relative to the moon* give its path there (§1.5): a hyperbola with periapsis r_p = a·(1 − e).
3. **Aim for the height.** The prograde part of the burn is tuned until the pass is at the asked height *and goes round the way the moon spins*. Seen from the north, the pass is prograde when (r × v)_z > 0. The quantity solved is the signed periapsis ±r_p − r_target. The sign flips with the direction of the pass, so the function runs smoothly through zero as the aim point sweeps across the moon. The search steps 0.25 m/s outward from the Lambert burn until the sign changes, then halves the step.
4. **Capture.** At the pass's periapsis, burn retrograde to the round orbit's speed (§2.8): Δv = √(μ_moon / r_p) − √(μ_moon·(2/r_p − 1/a)).

**A moon on a tilted orbit** (Minmus, 6°) is cheapest to reach when it's near the plane of your orbit. Then the transfer needs no plane change. When the two planes are more than 0.5° apart, twelve more departure windows are searched across half the moon's orbit (each half orbit has one crossing of the planes), and the cheapest wins. The pane says how long that waits and what leaving at the first chance would cost. *Leave at the first chance* skips the wait.

**Already on the way.** If the craft's path already reaches the moon's sphere, the first burn is a **course correction** two minutes from now. It's tried two ways, and the cheaper wins: tuning a plain prograde/retrograde burn (for a pass that's too close or too far), and tuning a re-aim at the moon's centre (for a miss out of the plane). A pass within 2 km of the asked height needs no correction, so only the capture is shown.

The capture burn is planned before the craft gets there. Once it's inside the moon's sphere, *Circularize at periapsis* plans it again from the real path. The burn's note says so.

Worked example — Mun (R = 200 km, μ = 6.5138×10¹⁰), from a 100 km circular equatorial orbit around Kerbin, asking for 30 km:

1. Hohmann check: r₁ = 700,000 m, r₂ = 12,000,000 m (the Mun's distance). √(μ/r₁) = 2,246.1 m/s and √(μ·(2/r₁ − 2/(r₁+r₂))) = 3,087.7 m/s, so about **842 m/s**.
2. The planner's transfer is **+837.7 m/s** prograde, with radial −0.1. It's a little less than the Hohmann figure because it only has to reach the moon's sphere. The pass is at **30.000 km**, prograde and equatorial.
3. Capture at 30 km: **−260.5 m/s** retrograde leaves a round 30 km orbit.
4. Burn the transfer 3 m/s too hard, and the pass would hit the Mun (periapsis −193 km). Planned again an hour later, it's a **10.4 m/s retrograde** correction, and the pass is back at 30 km.

Minmus (6° tilt) from 80 km at 20 km: the first chance costs **1,049.9 m/s**, with 440 m/s of it normal. Waiting **6 days 1 hour** (Kerbin days) for Minmus to come near Kerbin's equatorial plane costs **921.0 m/s**, all prograde, which is the Hohmann figure from 80 km. That saves 129 m/s.

**Coming back to the planet.** There's nothing to aim at, so there's no Lambert first guess. Where you burn decides which way you leave the moon, and how hard decides how fast. To fall to the planet you must leave the moon *backwards along its orbit*. From an orbit flat to the moon's path a prograde burn does that, at the right place. From a tilted orbit (a lander's polar orbit, say) no prograde burn points that way, so the burn has to be aimed in 3D. So:

1. **Try 36 places round the orbit, two ways at each.** The cheaper wins.
   - **Prograde.** Search the prograde Δv upward from just under escape speed, √(2μ/r) − v, in 2 m/s steps. Follow the path out to the edge of the moon's sphere. There, add the moon's own position and velocity around the planet to get the path around the planet (§1.5). Then halve the step down to the Δv whose planet periapsis is at the asked height, going round the way the planet spins (the same signed periapsis as above).
   - **Aimed in 3D.** First the excess speed to leave with, as if the moon's sphere were infinite. The moon's distance r_a becomes the apoapsis of an ellipse down to r_p, whose speed there is v_a = √(2μ_planet·r_p / (r_a·(r_a + r_p))), along the moon's way round. So **v∞ = v_a·t̂ − v_moon**, with t̂ the moon's sideways direction, which points mostly backwards along its orbit. Then the velocity at the craft's position that leaves along v∞, from Lambert's problem with the far end sent to infinity along ŝ = v∞/|v∞|. With θ the angle swept from the position r̂ to ŝ (either way round) and k = √(μ/p):
     **v = (μ / (k·r·sin θ))·ŝ + k·tan(θ/2)·r̂**, where k² solves the energy equation |v|² = v∞² + 2μ/r:
     tan²(θ/2)·k⁴ + (2μ·cos θ / (r·(1 + cos θ)) − v∞² − 2μ/r)·k² + μ²/(r²·sin²θ) = 0.
     That gives up to four answers. An answer only counts if the path *leaves* along ŝ. Some arrive from that direction instead: going out, a hyperbola heads along −sin ν∞·ê + (e − 1/e)·p̂, where cos ν∞ = −1/e, ê is along the eccentricity vector and p̂ = ĥ × ê. Each surviving Δv = v − v_craft is then solved onto the height with the real sphere of influence by Newton's method in 3D: Δv ← Δv − J·miss / |J|², with J the signed miss's change per m/s along x, y and z (found by nudging 0.01 m/s), halved until the miss shrinks, to within 10 m.
2. **A path that doesn't come down doesn't count.** Leaving the moon's sphere heading outward, a hyperbola around the planet has already passed its periapsis: KSP would fly it out of the planet's sphere. The same goes for an ellipse whose apoapsis is outside the planet's sphere. Such a burn counts as no answer. (Before this rule, a hard enough burn from a tilted orbit "arrived" at a periapsis behind it, as soon as it left the moon's sphere.) A badly placed burn throws you forward along the moon's orbit and never comes down, so that place is skipped.
3. **Narrow down** around the place that needed the least Δv: 9 places across a quarter of the step each side, three times.
4. **Polish** the winner. Step against the burn's own direction with the part that would change the arrival taken out (d = Δv̂ − (Δv̂·Ĵ)·Ĵ), solve back onto the height, and keep it if it's cheaper. The step starts at 5 m/s, grows ×1.5 on a success and halves otherwise, down to 0.01 m/s. This is where the real, finite sphere pays off: the burn is placed so the craft leaves on the planet's side.
5. **Capture** at the planet's periapsis as above. A height inside the planet's atmosphere plans no capture burn: the air does the braking (a reentry, or an aerobraking pass).
6. **Already leaving** the moon's sphere? The first burn is a course correction, either along the path or sideways to it (sideways swings where you leave), whichever is cheaper. That includes a path that's leaving the planet altogether.

Worked example — from a 30 km round equatorial orbit around the Mun, back to 80 km over Kerbin:

1. Estimate with an infinitely large sphere: to fall from the Mun's distance (12,000 km) to a 680 km periapsis, the speed there must be √(2μ·r_p / (r_a·(r_a + r_p))) = 177.7 m/s, against the Mun's 542.5 m/s. So v∞ = 364.8 m/s. At 230 km from the Mun's centre, √(v_esc² + v∞²) − v_circ = √(752.6² + 364.8²) − 532.2 = **304.2 m/s**. (From the map's 10 km low orbit this gives 311.1 m/s, its Mun → Kerbin edge of 310.)
2. The planner's burn is **+260.8 m/s** prograde. It's less because the real sphere is only 2,430 km across: the burn is placed so the craft leaves it about 970 km on Kerbin's side of the Mun, already falling inward at 135 m/s, where 193 m/s of sideways speed is all the periapsis allows.
3. Capture at 80 km: **−851.9 m/s**. Asking for 35 km instead (inside Kerbin's 70 km atmosphere) needs a 263.5 m/s burn, with no capture.
4. Burn 5 m/s too hard, and the periapsis is at the surface. Half an hour later, an **8.6 m/s retrograde** correction puts it back at 80 km.

From Minmus (20 km) to 80 km over Kerbin: **158.7 m/s**, which matches the Δv map's Minmus → Kerbin edge of 160 m/s.

Worked example — a tilted orbit round Minmus (R = 60 km, μ = 1.7658×10⁹): 11.2 km up, tilted 45° with its node at 45°, back to 150 km over Kerbin:

1. v∞ estimate: Minmus is at r_a = 47,000 km, and r_p = 750 km. v_a = √(2·3.5316×10¹²·750,000 / (47,000,000·47,750,000)) = 48.6 m/s, against Minmus's 274 m/s, so |v∞| ≈ 225 m/s, backwards along its orbit. At r = 71.2 km, escape speed is √(2μ/r) = 222.7 m/s. On the hyperbola the speed is √(222.7² + 225²) = 316.6 m/s, against a round-orbit speed of 157.5 m/s.
2. Prograde only, no prograde burn on this orbit points that way. Before the fix, the cheapest prograde root was an **829 m/s** burn that escaped Kerbin, "arriving" 36 minutes later at a 150 km periapsis it had already passed.
3. Aimed in 3D, the burn is **208.0 m/s** (prograde 113.7, normal 173.3, radial 17.0). The craft leaves Minmus's sphere 2.6 hours later and reaches 150 km over Kerbin **58.6 hours** (9.8 Kerbin days) after the burn, where the capture is **−874.7 m/s**.
4. Across tilts of 30–150° and every node, the burn is 157–287 m/s. The worst is a polar orbit side-on to Minmus's path.

**Other moons in the way.** Going out to Minmus (47,000 km) crosses the Mun's orbit (12,000 km). If the Mun's sphere is where the path crosses, KSP switches to the Mun there and the rest of the path is wrong. So every path is also checked against the planet's other moons, with the same crossing search as step 2, from the burn up to where it enters the destination's sphere. A moon is only checked when the path's height range, r_p to r_a, overlaps its orbit's, widened by its r_SOI. A path that enters another moon's sphere first counts as no arrival, and a first-guess transfer that does is skipped: the soonest window after it is looked for in steps of 1/48 of that moon's orbit (about 3.2 hours for the Mun), and the pane says how long that waits and why. The way back down (Minmus → Kerbin) and hops across get the same check, from leaving the origin's sphere to the arrival. Planning without the list of bodies (Plan mode's arrival-tilt estimate) skips it.

Worked example — Kerbin → Minmus, the Mun's sphere is 2,430 km across at 12,000 km, so it covers about 2·asin(2,430/12,000) ≈ 23° of the crossing circle. The Mun moves round that in 23/360 of its 6.4-day (Kerbin-day) orbit, about 0.4 days. The transfer reaches the Mun's distance well before Minmus, so when the soonest transfer is blocked, a clear one leaves within half a day or so.

Moon to moon (Mun → Minmus) and planet to planet are hops *across*: §3.8.

**Already on the way, and missing.** A path that crosses the moon's orbit and passes within five of its spheres (or a tenth of its distance), without entering, also counts as on the way: a correction is planned rather than a new transfer. The correction is tried now, a quarter of the way to the meeting and halfway (a plane fix is cheaper later), and the cheapest wins.

- Code: `Hops.Down`, `Hops.Up`, `Hops.EnterSoi`, `Hops.LeaveSoi`, `Hops.ComesDown`, `Hops.Blocker`, `Hops.EscapeVelocities`, `Hops.FallingVInfinity`, `Aim.Solve`, `Aim.Polish`; uses `Rendezvous.CheapestIntercept` and `Rendezvous.Intercept` (§4.4); the pane is `FromHereViewModel`; tested in `HopsTests`
- Source: Curtis 8.9–8.10 (patched conics and the sphere of influence); Curtis 5.3 (Lambert's problem); vis-viva (§1.3)

### 3.8 Trips anywhere: routes, launch windows and options

*Go to…* plans a trip from the craft's orbit to any body in the system. Every trip is a chain of three kinds of hop through the tree of bodies (star → planets → moons):

| Hop | Example | How it's planned |
|---|---|---|
| **Down** | Kerbin → Mun, the Sun → Duna | §3.7: the cheapest intercept of the body's centre, tuned to the height |
| **Up** | Mun → Kerbin | §3.7: a prograde escape burn, placed where the least Δv reaches the height |
| **Across** | Kerbin → Duna, Mun → Minmus | a launch window from the Transfer Planner (§3.4), flown from the real orbit (below) |

**The route.** List each body's chain of parents and find the first they share. Then go up from where you are to just below it, across to the destination's branch, and down to the destination. Mun → Duna is *up* (Mun → Kerbin), then *across* (Kerbin → Duna). Mun → Ike adds *down* (Duna → Ike). Each hop is planned from where the one before leaves the craft. A stop on the way is a round orbit at that body's usual parking height. Only the first hop is planned from where the craft really is, so each later burn says to plan again from there.

**A hop across** is flown in three burns:

1. **Ejection.** The window gives the departure velocity relative to the origin body, v∞ (Lambert's problem, §3.4). With patched conics the origin stops pulling at the edge of its sphere, so that's where the speed must be |v∞|. Vis-viva gives the burn from a round orbit at r:
   ```
   v_burn = √(|v∞|² + 2μ/r − 2μ/r_SOI)          Δv = v_burn − v
   ```
   (§3.1's √(v∞² + 2μ/r) is the same with an infinitely large sphere. For Kerbin's 84,159 km sphere the difference is about 45 m/s at the edge, which would make you arrive at Duna ten days early.) The burn is prograde, placed where the path's direction *at the sphere's edge* is nearest v∞'s. From r = p / (1 + e·cos ν) at r_SOI, that direction is (−sin ν, e + cos ν) in the orbit's plane. 72 places round the orbit are tried, then it's narrowed down by golden-section search.
2. **Tuned through both spheres.** The burn is then tuned like §3.7's, with the path followed out of the origin's sphere and into the destination's. First a normal (out-of-plane) part takes out the miss across the path's plane where it comes closest, using a few secant steps since the miss is close to linear in it. Then the prograde part is tuned for the height. Near a 180° transfer Lambert's plane is ill-defined, and v∞ can carry a tilt that isn't really needed. So the burn is also tried with v∞ laid flat in the origin's own orbital plane. Of the four ways (as given or flat, with or without the plane fix), the one costing least in all, ejection plus correction, wins.
3. **Course correction**, a tenth of the way along the coast (§3.7's correction), for whatever the tuning couldn't reach. Then the **capture** at the destination's periapsis.

**Options.** The windows come from the porkchop plot (80 × 60, searched from when the trip can leave):

- the **cheapest** window;
- the **fastest** flight among cells costing at most 1.25 × the cheapest;
- the cheapest flight **leaving at the first chance**. It's left out when the cheapest window is already near (within 5 % of a synodic period);
- **leave soon, arrive soonest** (§3.11): leaving within two Kerbin days, the soonest arrival for 90 % of the craft's Δv (less the legs before the hop across), or 1.5 × the cheapest leaving soon when the save doesn't know the craft's Δv. It keeps its name whatever else it's best at. When the craft's Δv doesn't stretch to leaving that soon, it's planned at the 1.5 × budget anyway, and the fuel note says how short the craft is.

Each is planned in full. Then each is named for what it's best at, by its planned burns: *cheapest*, *arrives soonest*, *shortest flight* (time in space) or *leaves soonest*. One that's best at nothing is dropped. A trip down to a tilted moon (§3.7) offers its cheapest window and leaving at once in the same way. Each option shows its total split three ways, summed over the trip's legs: **to leave** (each leg's first burn, or its course correction when already on the way), **on the way** (aim and mid-course burns, §3.9) and **to capture** (none where the air brakes). From a round 80 km Kerbin orbit to a 30 km Mun orbit that's 1,114 m/s: **853 to leave + 262 to capture**. The total people quote for "a Mun transfer" (about 860) is only the first part.

Worked example — Kerbin (100 km round equatorial orbit) to a 100 km orbit around Duna, from UT 1,000,120 s:

| | Leaves in | Flight | Ejection | Correction | Capture | In all |
|---|---|---|---|---|---|---|
| Cheapest | 46 days | 66.1 days | 1,030.5 m/s | 16.7 m/s | 643.4 m/s | **1,691 m/s** |
| Shortest flight | 54 days | 45.3 days | 1,153.2 m/s | — | 919.7 m/s | **2,073 m/s** |
| Leaves soonest, arrives soonest | now | 81.1 days | 1,843.8 m/s | — | 984.8 m/s | **2,829 m/s** |

(Days of 24 h here, as the tests print them.) The cheapest matches the Δv map: 930 + 140 m/s to leave from low Kerbin orbit, and 250 + 360 to get into low Duna orbit. The other two tune straight onto Duna, so they need no correction.

From the Mun (30 km) it's the Mun → Kerbin hop first: 260.8 m/s, and 851.9 m/s into an 80 km orbit. Then the same Kerbin → Duna choices: 2,815 m/s in all for the cheapest. Mun → Minmus (30 km to 20 km) costs **450 m/s**.

**Flying a Transfer Planner window.** *Fly this window* hands the window you picked (the best one, or a point clicked on the porkchop plot) to the Flight pane as a transfer flight. If you're flying a craft around the origin, it's planned from that craft's orbit. Otherwise it's planned from a round equatorial orbit at the planner's parking height, to plan again from the real orbit once you're up ("Use the craft I'm flying"). *Re-plan* works from wherever the craft is: around the origin it's this hop across in that window, and around the parent it's a course correction (§3.7). A window whose departure is more than 2 % of its flight time in the past is gone. The return leg's window has its own *Fly this window*: the same, from the destination back. The arrival mode carries over too. *Flyby* drops the capture burn. *Aerobrake* drops it and, when the arrival height is above the atmosphere, aims the periapsis 0.43 of the way up it (as a deorbit, §2.5): **30.1 km** at Kerbin, 21.5 km at Duna. Worked example (`A_return_window_flies_home_and_aerobraking_aims_into_the_atmosphere`): from a 60 km Duna orbit, the cheapest return leaves with **643.9 m/s** and aerobrakes at Kerbin, with no correction needed.

**Planned again on the way.** Once out of Kerbin's sphere the craft is around the Sun, and Go to Duna is a hop *down* (§3.7). It's on the way, so it's a correction. In the test, a 2 m/s overburn at Kerbin is fixed with **28.7 m/s**, a quarter of the way to Duna.

- Code: `TripPlanner.Route`, `TripPlanner.Options`, `TripPlanner.Windows`, `Hops.Across` (with `Eject`, `Level`, `DirectionAt`), `TransferFlights.Plan`, `TripOption.LeaveDv`/`OnTheWayDv`/`CaptureDv`; the panes are `FromHereViewModel`, `TransferPlannerViewModel` (Fly this window) and `FlightViewModel` (Re-plan); tested in `TripPlannerTests`
- Source: Curtis 8.2–8.10 (patched conics, the sphere of influence, departure and arrival hyperbolas); Lambert's problem (§3.4)

### 3.9 Arriving in a chosen inclination (a polar orbit at the Mun)

A trip from an equatorial orbit arrives in about the destination's equator, because the path comes in roughly in the plane the bodies orbit in. A polar orbit there could be had by turning the orbit after the capture (§2.10), but that's dear: a 30 km Mun orbit costs 2 × 532.2 × sin 45° = **752.6 m/s** to turn polar.

It's far cheaper to turn the approach on the way. Seen from the destination, the craft comes in along a line (its velocity far away, v∞) and passes at a distance b from a parallel line through the body's centre: the aim point. Which side the aim point is on decides the plane of the pass. To the side in the equator, the pass is equatorial; swung a quarter-turn round the line of approach (above or below the body), it's polar. Gravity bends the path in, so the aim point for a periapsis r_p is wider than r_p:

```
b = r_p · √(1 + 2μ / (r_p · v∞²))
```

A small sideways burn a long way out moves the aim point a long way. So *Go to* with an inclination adds a burn on the way: **Aim for a 90° orbit**.

**How it's planned (From here, Fly mode).** After the transfer (§3.7, §3.8), a burn is tried 5 %, 15 %, 30 % and 50 % of the way along the coast, and the least Δv wins. Each is solved for two things at once: the pass at the asked height, and the arrival path's inclination to the destination's equator (stock KSP bodies have no axial tilt, so that's the inclination in the planner's frame). There are two things to hit and three parts to the burn (prograde, normal, radial), so Newton's method takes the least-Δv step each time:

```
miss = (height miss in km, inclination miss in degrees)
J    = how the miss changes per m/s along each axis (nudged 0.02 m/s)
Δv  ← Δv − Jᵀ (J Jᵀ)⁻¹ · miss          halved until the miss shrinks
```

It's done when the height is within 0.5 km and the inclination within 0.05°. The inclination is walked there 10° at a time from where the path arrives now, so each solve starts close. Then the capture is as before: retrograde at the periapsis, which keeps the plane. Above 90° the orbit is retrograde.

- *Already on the way* (§3.7), the course correction does the tilt as well, starting from the plain correction.
- *Across* (Kerbin → Duna, §3.8), the course correction a tenth of the way along does it. The coast is so long that it costs almost nothing.
- *Up* (Mun → Kerbin), the burn comes once the craft is out of the moon's sphere, falling toward the planet.
- *Keep as a flight* keeps the inclination, so *Re-plan* on the way aims for it too.

Worked example — Kerbin (100 km round equatorial orbit) to a 30 km orbit at the Mun (`Kerbin_to_the_mun_arrives_in_the_asked_inclination_for_a_small_burn_on_the_way`):

| Inclination at the Mun | Transfer | Aim on the way | Capture | In all | Extra |
|---|---|---|---|---|---|
| however it comes (0°) | 837.7 | — | 260.5 | **1,098 m/s** | |
| 45° | 837.7 | 22.7, 1.7 h after the transfer | 260.9 | **1,121 m/s** | +23 |
| 90° (polar) | 837.7 | 35.3 (16.6 prograde, 31.0 normal, 3.1 radial), 1.7 h after | 262.2 | **1,135 m/s** | +37 |
| 135° | 837.7 | 30.4, 0.9 h after | 264.6 | **1,133 m/s** | +34 |

So polar costs **37 m/s** on the way against 753 m/s turning in Mun orbit. Flying the burns exactly arrives at 90.0° and 30 km. Already coasting (planned again 10 minutes after the transfer), the course correction does it for **36.4 m/s**.

To Duna (100 km, the cheapest window), the course correction for 90° is **16.2 m/s**, against 16.7 m/s for the plain one: the polar orbit is free. From the Mun (30 km) to a polar 100 km Kerbin orbit, the aim burn is **280.6 m/s** (turning a round 100 km Kerbin orbit polar would be 3,176.5 m/s, §2.10).

**In Plan mode** a stop in orbit of another body (the leg arrives from its planet, its moon or another planet) shows an **Inclination** box, as a launch stop does (§2.7). The extra goes on the leg that crosses into the body's sphere, on top of its map value (an arrival tool, ROCKETS-AND-MISSIONS.md (“Leg tools: replacing map values with a planned leg”)). There are no real orbits or dates there, so:

- **Down or Up** (planet ↔ moon): both trips are planned as above, from a round equatorial orbit at the map's low orbit, with and without the inclination; the extra is the difference. Kerbin's 80 km low orbit → Mun's 10 km low orbit at 90°: **+35 m/s**. Mun → Kerbin at 90°: **+276 m/s**.
- **Across** (planet → planet): a rule of thumb. A sideways burn a time t before arriving moves the aim point about Δv · t, and swinging it round the line of approach by Δi moves it 2·b·sin(Δi/2):
  ```
  Δv ≈ 2 · b · sin(Δi / 2) / t
  ```
  with v∞ from the Hohmann transfer (§3.2) and t the coast after the course correction, 0.9 of the transfer. Kerbin → Duna's 60 km low orbit at 90°: v∞ = 826.1 m/s, r_p = 380 km and μ = 3.0136×10¹¹ give b = 692.9 km; t = 5.87×10⁶ s, so Δv ≈ 2 × 692,857 × sin 45° / 5,871,602 = **0.17 m/s**. It ignores the Sun's pull on the way, so it's shown as an estimate.

**Arriving in a target's plane** (§4.6). To meet a craft there, the goal is its orbit's plane, not just its inclination: the tilt *and* where it crosses the equator. But the burn on the way only swings the arrival's plane round the line of approach (the incoming velocity v̂ as it enters the sphere of influence). Planes through that line are all it can reach for little. So the goal each step is the reachable plane nearest the target's, with normal

```
n* = (n − (n·v̂) v̂) / |n − (n·v̂) v̂|      n: the target's orbit normal
miss = (height miss in km, the angle in degrees round v̂ from the arrival's normal h to n*)
```

and the same Newton step solves it. What's left over, the angle between v̂ and the target's plane, is a plane change at the destination. It depends on where the line of approach points, which turns with the moon round its planet, so the trip to a target tries several departures (§4.6).

- Code: `Hops.TiltOnTheWay`, `Hops.CorrectTilted`, `Hops.Tilt`, `ArrivalAim` (the `inclinationDeg` or `aim` of `Hops.Down`, `Hops.Up`, `Hops.Across` and `TripPlanner.Options`); Plan mode: `ArrivalTilt.Plan`, `ArrivalTilt.RuleOfThumb`, `LegTools.FindArrival`, `LegTools.EvaluateArrival`, `LegTools.ApplyArrival`; tested in `TripPlannerTests` and `LegToolsTests`
- Source: Curtis 8.9–8.10 (the hyperbolic approach, its aiming radius and the B-plane idea of where it passes); Newton's method for an underdetermined system (the minimum-norm step, Jᵀ(JJᵀ)⁻¹)

### 3.10 The next window to every planet

The **Transfer windows** pane (Tools › Transfer windows; on the right in Plan and Fly) lists the next window from a body (Kerbin to start with) to each body that orbits the same parent, soonest first. It counts down on the game clock: the live game's while connected (SAVE-AND-LIVE-GAME.md (“Following the live game (kRPC)”)), else the save's date. Double-click a row to open it in the Transfer Planner, searched from today.

Each row is a porkchop search (§3.4) with the default orbits: leave a round parking orbit at the origin's low orbit height and capture into one at the destination's, Δv for both included. The search covers 1.1 synodic periods, which always holds a window. But the cheapest point in it isn't always the *next* window: if the one open now is a little dearer than the one a synodic period on, the cheapest would skip it. So the pane takes the first dip instead:

```
cheapest(d) = min over flight times of total Δv, for each departure column d
a dip      = a d with cheapest(d) ≤ both neighbours and ≤ 1.5 × the cheapest overall
the window = the cheapest dip within S/2 of the first dip       S: the synodic period
```

One window can dip more than once: Moho's orbit is eccentric (0.2) and tilted (7°), so on Year 1, Day 223 its porkchop dips at once (~5,450 m/s) and again 46 days on (4,980 m/s). Both belong to the same window (the next is a whole synodic period away), so the pane shows the cheaper. It then zooms in around it (as `TransferPlanner.Plan` does) keeping the departure within a column either side. The search starts 3 % of a synodic period in the past (never before UT 0), so a window whose best day was yesterday is a dip, not the edge of the plot, and shows as **Now**. A row says *Now* from a game day before its best day; once the clock is 3 % of a synodic period past it, that body is searched again from today and the row moves down the list. The rest are kept, so time passing only costs a search when a window goes. A quickload back before the search started searches again too.

Worked example — from Kerbin at UT 0 (`TransferWindowsTests.Lists_every_planet_from_kerbin_soonest_first`):

| To | Best day | Δv (eject + capture) | Flight |
|---|---|---|---|
| Moho | Year 1, Day 35 | 4,940.8 m/s | 95 d |
| Jool | Year 1, Day 204 | 5,036.9 m/s | 1,480 d |
| Duna | Year 1, Day 231 | 1,707.5 m/s | 270 d |
| Eeloo | Year 1, Day 240 | 3,588.6 m/s | 2,180 d |
| Dres | Year 1, Day 362 | 3,505.6 m/s | 594 d |
| Eve | Year 2, Day 105 | 2,582.4 m/s | 205 d |

Duna's matches the Transfer Planner's best window from UT 0. Once it has gone, the next Duna window is one synodic period (about 2.1 Kerbin years) later. Two days after its best day it still shows as *Now*, not the one two years on.

- Code: `TransferWindows.All`, `TransferWindows.Next`; the pane: `TransferWindowsViewModel`; tested in `TransferWindowsTests`
- Source: as §3.4 (porkchop plots); the synodic period from §3.2

### 3.11 Leave soon, arrive as soon as the Δv allows

A launch window is the cheapest time to go, but it can be a year off. Leaving *now* (within a day or two) works too, only it costs more: the planets aren't lined up, so the transfer has to cut across. And with Δv to spare, any trip can be faster by flying a hotter orbit than the cheapest one. Both are the same search: over departures in the next few days, which transfer arrives first for a given Δv?

It uses the same Lambert solutions as the porkchop plot (§3.4), on a different grid: departures from the earliest date to the leave-by date (13 steps), flight times from 10 % to 200 % of Hohmann's (§3.2, 240 steps). Each cell's cost is the ejection plus capture Δv from the parking orbits (§3.1).

```
soonest(B) = the (t_dep, T) with t_dep in [t0, t0 + slack] and Δv_eject + Δv_capture ≤ B   that has the least t_dep + T
```

The grid gives a first answer. Then, for nine departures around it (four rounds, each four times finer), the shortest flight time within budget is found by stepping down from the last answer until it no longer fits, then bisecting between the two (30 halvings). Near the shortest flight that fits, cost falls as flight time grows, so that edge is clean.

**How much Δv do I need?** The Transfer Planner (Plan) lists the trade: the cheapest transfer leaving soon (the grid's cheapest, narrowed as `TransferPlanner.Plan` does, keeping the departure in the leave-by span), then `soonest(B)` for B = 1.1, 1.25, 1.5, 1.75, 2, 2.5 and 3 × that. A row that gains less than 3 % of the last one's flight time is dropped. Pick a row and it becomes the outbound window, so the mission Δv budget (launch, transfer, landing) shows the whole craft's need. Type the Δv you'll have and the soonest trip it affords is added. In Fly, Go to adds the same search as one more trip option (§3.8).

The Δv is the ideal Oberth burn from a round parking orbit, like every porkchop figure. Aerobraking or flying by needs no capture Δv, but a fast trip arrives fast, so those rows show the arrival speed (v∞): an aerobrake that's fine at 3 km/s may not be at 9.

Worked example — Kerbin (80 km) to a 200 km orbit around Jool, from UT 0, leaving within 2 days (`TransferPlannerTests.Leave_soon_options_trade_dv_for_time_and_leave_in_time`). Jool's best window is about 200 days off (§3.10), so leaving now already costs over twice as much:

| Leaves after | Flight | Leave + capture | Total |
|---|---|---|---|
| 12.0 h | 709 d | 8,364 + 3,308 | **11,672 m/s** (cheapest leaving soon) |
| 7.3 h | 495 d | 8,866 + 3,973 | 12,839 m/s |
| 1.3 h | 406 d | 9,805 + 4,785 | 14,590 m/s |
| 2.7 h | 327 d | 11,338 + 6,170 | 17,508 m/s |
| 0 | 279 d | 12,860 + 7,566 | 20,426 m/s |
| 0 | 246 d | 14,358 + 8,985 | 23,343 m/s |
| 0 | 201 d | 17,321 + 11,858 | 29,179 m/s |

Each extra 1,000 m/s buys less time: the capture grows along with the ejection, since arriving faster costs as much as leaving faster. For a satellite to Jool *now* that means 11.7 km/s past low Kerbin orbit the slow way, and about 14.6 km/s to get there in about 400 days. (A probe that aerobrakes or flies by drops the capture column but arrives at Jool much faster.)

- Code: `TransferPlanner.Soonest`, `TransferPlanner.LeaveSoonOptions`; in Fly: `TripPlanner.Windows` (option *Leave soon, arrive soonest*); in Plan: the Transfer Planner's *Leave soon* list (`TransferPlannerViewModel.RecalculateSoon`); tested in `TransferPlannerTests` and `TripPlannerTests.Going_to_another_planet_offers_leaving_soon_within_the_craft_dv`
- Source: as §3.4 (Lambert's problem; Curtis, *Orbital Mechanics for Engineering Students*, ch. 5 and 8); the soonest arrival for a budget is a constrained search over the same solutions

### 3.12 Long escape burns: periapsis kicks

*Code: `LongBurns.Split` in `src/KspFlightPlanner.Core/LongBurns.cs`, used by the Flight pane (`FlightViewModel.WithKicks`).*

The planner treats every burn as instant. A long one isn't: a low-thrust engine (a NERV) burning 11 minutes in a
32-minute low Kerbin orbit sweeps over 120° of it. Held on the node's fixed direction, the second half of the burn points
partly down at the planet. The usual cure is **periapsis kicks**: burn prograde at the ejection's spot for a few minutes,
coast one (now longer) orbit back to the same spot, burn again, and only on the last pass do the rest of the ejection.

**Why the spot repeats.** An instant burn happens at a point of the orbit, so the new orbit still goes through that point,
and a closed orbit comes back to every point once a period. A prograde kick leaves the velocity's direction unchanged there,
so after kicks totalling *K* the craft passes the spot with the same direction and speed *v + K*. The last burn is then

&nbsp;&nbsp;&nbsp;&nbsp;Δv_last = (v + Δv_planned) − v̂·(v + K)

which leaves the spot at the planned time with exactly the planned velocity: the window, the course correction and the
capture after it don't change.

**How much the kicks can take.** Kicks raise the apoapsis, which must stay clear of moons: at most the lowest moon's
periapsis less 1.5 of its spheres of influence (and 90 % of the planet's own sphere). The prograde speed at the spot whose
orbit reaches that cap, from vis-viva (§1.3), is found by bisection; *K_max* is that less *v*. Each kick is as long as the
longest burn allowed: 3 minutes, and no more than 30° of the orbit (±15° about the node) where the craft is fastest, on
the last kick at the spot, t ≤ 30° · r / v_cap. Held on the node's fixed direction, a burn 15° from it pushes
1 − cos 15° ≈ 3½ % sideways at its ends (about 1 % over the burn); a burn sweeping much more throws the orbit off the
plan. From the rocket equation (§7.1) a burn of *t* seconds gives Δv = vₑ·ln(m₀ / (m₀ − F·t/vₑ)). The number of kicks is
*n* = ⌈K_max / Δv_kick⌉. The thrust and mass are the live craft's (kRPC: its mass, and the thrust of the engines running
now, with their limiters) when it's the one being flown; otherwise the save's, which counts every engine on the craft.

**Timing.** The first kick must be on a pass over the spot in the starting orbit, so the orbits after the *n* kicks must add
up to a whole number of starting orbits. Equal kicks of *K/n* give periods P₁ … Pₙ (each from vis-viva and Kepler's third
law, §1.2); the sum grows with *K*, so *K* is fine-tuned by bisection until ΣPⱼ = laps · P₀, with laps the largest whole
number that ΣPⱼ(K_max) reaches and that still starts after now plus the lead time. The kicks are then at
T − laps·P₀, plus P₁, plus P₂, …, and the final burn at the planned time T.

**What it can't do.** The kicks can only take the craft up to (just under) escape speed at the spot: everything beyond —
the hyperbolic excess v∞ — has to be in the last burn, which may still be long. The Flight pane says so, with the advice to
start it half early, hold the node, and re-plan after it so the course correction takes up what the long burn left over.

**Worked example (Kerbin → Jool, leaving soon).** Low Kerbin orbit at 80 km: r = 680 km, μ = 3.5316 × 10¹² m³/s²,
v = √(μ/r) = 2,279 m/s, escape speed √(2μ/r) = 3,223 m/s. The Mun's periapsis is 12,000 km and its sphere 2,430 km, so
the cap is 12,000 − 1.5 × 2,430 = 8,356 km from Kerbin's centre (7,756 km up). An orbit from 680 km to 8,356 km has
a = 4,518 km and speed at the spot √(μ(2/r − 1/a)) = 3,099 m/s, so K_max = 820 m/s. A 30 t craft with one NERV
(60 kN, 800 s, vₑ = 7,845 m/s) gains 272 m/s in about 2¼ minutes, so the 2,700 m/s ejection (19 minutes) becomes three
kicks. At the cap the speed at the spot is 3,099 m/s, so 30° is 0.524 × 680,000 / 3,099 = 115 s: kicks of at most
about 205 m/s, so four of 204 m/s (1¾ min each), and a last burn of 1,884 m/s (about 13 minutes from the lighter craft) —
the kicks took the first 30 % of the burn, and everything past escape stays in the last one.

**After a burn that went off.** Re-planning on the way out corrects the course (§3.7). The correction is tried for
arriving at the planned time, at the closest approach, and 5, 10 and 20 % of the time left sooner or later; the one with
the least correction *plus capture* wins (the capture from vis-viva at the arrival's periapsis, as in §3.1). Held to the
planned time, an ejection that went off can need a fast arrival and a capture twice the plan's.
- Source: [Gravity loss (Wikipedia)](https://en.wikipedia.org/wiki/Gravity_loss) on long burns; perigee kicks as flown by ESA's SMART-1 and NASA's lunar probes ([SMART-1 (Wikipedia)](https://en.wikipedia.org/wiki/SMART-1)); vis-viva and Kepler's third law as in §1.2–1.3; rocket equation as in §7.1

## 4. Meeting a craft in orbit (rendezvous)

Getting from a launch, or from a craft already in orbit, to a standstill next to another craft. Used by the Rendezvous pane and by rendezvous legs (§6.4).

### 4.1 How a rendezvous is planned

The Rendezvous pane takes you from a launch (or a craft already in orbit) to a standstill next to each target in turn: a relay to repair, debris to deorbit. Every leg is the same four steps, and every burn is given both ways: **by feel** (which way to point, what to look for) and as **exact maneuver-node values** (time, prograde / normal / radial).

1. **Match planes** at the cheaper of the next two crossings of the orbits' planes (§4.2)
2. **Get into position**: wait for the window, or fly a phasing orbit to bring it sooner (§4.3)
3. **Transfer**: a Lambert intercept, searched around the Hohmann window (§4.4)
4. **Match velocity** at the meeting point

Each burn is planned at least **5 minutes** (`Rendezvous.BurnGapS`, node time to node time) after the one before, and after reaching orbit. That's time to finish one burn, turn to the next node and set it up. Node times are burn midpoints, so a 2-minute burn uses up 1 minute on each side and leaves 3 minutes to turn.

The positions come straight from the save: KSP stores each vessel's orbit as Keplerian elements (SMA, ECC, INC, LAN, LPE, MNA at epoch EPH), and §1.4 turns them into positions at any time. That is why the page asks you to plan from the save's current time — quicksave right before you plan.

- Code: `Rendezvous.Plan`, `Rendezvous.PlanLeg`; tested in `RendezvousTests`
- Source: Curtis 6.6–6.10 (phasing and plane-change maneuvers) and 5.3 (Lambert's problem); the steps themselves are §4.2–4.4

### 4.2 Matching planes

Two orbits' planes cross along a line through the body's centre; you cross it twice per orbit, at the ascending node (AN, going "up" through the target's plane) and the descending node (DN). At the crossing your position lies in both planes, so you keep your speed and climb angle and just turn the horizontal part of your velocity into the target's plane:

```
v_new = v_r·r̂ + |v_h|·(n̂_target × r̂)        v_r = radial speed, v_h = horizontal velocity
Δv    = |v_new − v| = 2·|v_h|·sin(Δi/2)       Δi = angle between the planes (between the two h vectors)
```

That's §2.3 again, using the horizontal speed. Burn **anti-normal at the AN, normal at the DN**. The planner takes the cheaper of the next two crossings (the higher, slower one if your orbit is eccentric).

A plane change under **5 m/s** (`Rendezvous.SmallPlaneChangeDv`) isn't flown on its own. The transfer is a Lambert intercept between the real 3D orbits (§4.4), so its normal part and the match-velocity burn take up the small tilt for about the same Δv, with one burn fewer. At 100 km around Kerbin (v ≈ 2,246 m/s) that's tilts under 2·asin(5 / (2 × 2,246)) ≈ **0.13°**.

**When the lead time hides a crossing.** The plan starts the lead time after now (§8.2). If the next crossing comes before then, the planner waits for a later one, which can be half an orbit or a whole orbit later. The Rendezvous pane and Re-plan then say so: `NextPlaneCrossingUt` finds the first crossing after now, and when it is before the start and earlier than the planned burn, the note gives its countdown.

Worked example: a 31m 27s orbit, the crossing in 4m 36s, a 5-minute lead. The planner skips that crossing. The other node, ~15m 43s later, costs a little more, so it plans the same node one lap on, 31m 27s after the skipped one. A 4-minute lead would catch it.

Worked example — circular 200 km orbit, target tilted 10°: v = √(3.5316×10¹² / 800,000) = 2,101.07 m/s → Δv = 2 × 2,101.07 × sin 5° = **366.24 m/s**.

- Code: `Rendezvous.MatchPlane`, `Rendezvous.NextPlaneCrossingUt`, `Rendezvous.RelativeInclinationDeg`, `RendezvousViewModel.SkippedCrossingNote`; tested in `RendezvousTests`
- Source: Curtis 6.10

### 4.3 Phase angle, waiting, and phasing orbits

With both craft in the same plane, the Hohmann rule of thumb (§2.1) tells you when to burn. From your orbit's size a₁ to the target's a₂:

```
t_H = π·√(((a₁ + a₂)/2)³ / μ)            transfer time (half the transfer ellipse)
φ   = 180° − n₂·t_H                       lead angle: how far ahead the target must be when you burn
n   = √(μ / a³) = 360° / T                mean motion of each orbit
θ̇   = n₂ − n₁                             how fast the angle to the target changes
wait = (θ₀ − φ) / (n₁ − n₂)  (mod 360°)   time until the target is φ ahead (θ₀ = how far ahead it is now)
T_syn = 1 / |1/T₁ − 1/T₂|                  windows repeat every synodic period
```

Worked example — 100 km orbit to a 1,000 km relay: a₁ = 700 km, a₂ = 1,600 km → t_H = **2,061.6 s** (34 min), T₂ = 6,766.7 s so φ = 180° − 360° × 2,061.6 / 6,766.7 = **70.32°**; T₁ = 1,958.1 s → a window every **2,755.5 s** (46 min). Burns: **403.26 m/s** prograde, then **326.57 m/s** to match (§2.1).

When the window is far away (orbits of nearly the same size, like two relays in one constellation, never come into step), a **phasing orbit** brings it sooner: burn prograde or retrograde to change your orbital period to T_p, fly k whole laps back to the burn point, and arrive when the target is at the lead angle:

```
target ahead after k laps:  θ₀ + n₂·k·T_p ≡ φ  (mod 360°)
T_p = (Δ + 360°·m) / (n₂·k),   Δ = (φ − θ₀) mod 360°,   m = whole number
```

For each k = 1…6 the planner offers the m giving a period just below yours (**lower**: faster, you catch up) and just above (**higher**: slower, the target catches up), and skips any that dip into the atmosphere or leave the SOI. The burn changes your speed at the burn point to √(μ·(2/r − 1/a_p)) with a_p = ∛(μ·T_p² / 4π²) (§2.4). More laps means a smaller change, so it's cheaper but slower. The planner waits if the window is within 3 of your orbits; otherwise it picks the cheapest phasing orbit that still beats waiting. When the orbits are the same size (within 0.5%) the lead angle is 0°: the phasing lap brings you back next to the target, and a short hop of ¼ to under ½ an orbit (§4.4) closes what's left.

**Phasing with the plane change.** When the leg starts with a plane change (§4.2), the phasing orbit is planned from that burn's point and time, and the two are one burn: it turns the velocity into the target's plane *and* sets the phasing speed. Δv is |v_phasing − v_before|, the vector difference, which is never more than the two burns apart (the triangle inequality). The burn is titled *Match planes and phase*.

Worked example — both in 200 km circular orbits (T = 2,392.37 s), target 40° ahead, so Δ = 320°. With k = 6: m = 5, T_p = (320° + 5 × 360°) / (6 × 360° / 2,392.37 s) = **2,348.07 s** → a_p = 790,092.7 m, far side at **180.2 km** (lower), burn √(μ(2/800,000 − 1/790,092.7)) − 2,101.07 = **−13.21 m/s** (retrograde), and the same again to stop: about 26 m/s in total over 6 laps (3.9 h). With k = 1 it would be −87.64 m/s with the far side at 79.2 km, but only one lap.

- Code: `Rendezvous.Guide`, `Rendezvous.PhasingOptions`; tested in `RendezvousTests`
- Source: Curtis ch. 6 (Hohmann transfers and phasing maneuvers)

### 4.4 The intercept: Lambert's problem again

The rule of thumb assumes circular orbits. The real transfer is found like the Transfer Planner's (§3.4): for each burn time near the predicted window and each flight time (½ to 1½ × t_H), solve Lambert's problem from your position to where the target will be, and add up the two burns:

```
cost = |v_depart − v_you| + |v_target − v_arrive|
```

The cheapest cell is refined by zooming in, and drawn as a small porkchop plot you can click to fly a different transfer (later legs move with it). Two details matter here:

- **Prograde about your orbit**, not about the planet's north pole, so polar and retrograde orbits work (`Lambert.Solve` takes the reference direction)
- **180° transfers are unsolvable**: the transfer plane is undefined and the formulas divide by nearly zero, which can give a confidently wrong answer that looks cheaper than Hohmann. Every solution is therefore flown (propagated, §1.4) and thrown away if it ends more than 10 m from the target. That leaves dark gaps on the plot. Between coplanar circular orbits the best transfer sits right next to one, and is found to within a few cm/s of the Hohmann numbers (test: 403.26 / 326.57 m/s, arriving within 10 m)

**Staying out of the air.** A Lambert path between two orbits can swing well below both (a short hop to a craft ahead in the same orbit dives inward to catch up). Low over Kerbin that means the atmosphere, whose drag slows the craft and throws the intercept off. So every solution is checked against a floor, and dropped (a gap on the plot) if it passes under it:

```
floor = R + max(atmosphere height, highest peak) + 1 km          Kerbin: 71 km; the Mun: 8.06 km (peaks 7.06 km)
dips  = r_p < floor  and  the periapsis comes between the burn and the meeting
```

Between its ends a path only goes lower than both by passing its periapsis, so that is the one point to check. When the start or end is itself under the floor (a craft already that low), the floor drops to it. The same floor keeps phasing orbits (§4.3) out of the air, and the trip planner's intercepts of a moon (§3.7) clear of its planet's.

Worked example (`TripToTargetTests`): a craft at 80 km with Kerb Station (80 km) 30° ahead. The short hop would have to dive under 70 km; it is ruled out, and the planner flies a phasing lap instead, all above 71 km.

- Code: `Rendezvous.PlanLeg`, `Rendezvous.Intercept`, `Rendezvous.LowestPassRadiusM`, `Rendezvous.DipsBelow`; tested in `RendezvousTests` and `TripToTargetTests`
- Source: Curtis 5.3; the propagation and floor checks are this app's safeguards

### 4.5 When and where to launch

Kerbin turns under the fixed (inertial) frame the orbits are measured in. KSP stores each body's starting rotation; Kerbin starts at **90°**. That's the value the app assumes; once Kerbin has been through KSP › Bake Surface Data it uses the game's own (kRPC `CelestialBody.InitialRotation`). The launch site's longitude in the inertial frame, comparable with a target's LAN (Ω), is:

```
λ(t) = longitude + initial rotation + 360° · t / T_sidereal        KSC: longitude −74.5575°, latitude −0.0972°
```

The pad is (nearly) on the equator, so it passes under the target's plane when λ = Ω (northbound: the ascending pass) or Ω + 180° (southbound). Lifting off then puts you straight into the plane, with no plane change. The compass heading uses the launch azimuth for inclination i (sin β = cos i / cos(latitude)), less the speed Kerbin's spin already gives you eastward:

```
β = 90° − i (northbound pass) or 90° + i (southbound)
v_orbit = √(μ / r_parking),  v_spin = 2π·R·cos(latitude) / T_sidereal
heading = atan2(v_orbit·sin β − v_spin, v_orbit·cos β)
```

You arrive in the parking orbit at the climb time you enter, at the downrange angle you enter (degrees around Kerbin from the pad). Fly a normal launch once and note both, so the plan matches your ascents. The planner lists the next two passes each way, plus a **due-east** launch at the moment that gives the shortest wait once in orbit (plane fixed later, §4.2). It picks the cheapest, or the earliest arrival among those within 10 m/s of it.

Worked example — KSC at UT 0: λ = −74.5575° + 90° = **15.4425°**; a quarter of a sidereal day (21,549.4 s) later, **105.4425°**. Target at i = 45° from an 80 km parking orbit: v_orbit = 2,278.93 m/s, v_spin = 174.94 m/s, β = 45° → heading = atan2(1,611.47 − 174.94, 1,611.47) = **41.7°**.

**Launching from anywhere.** The same works from any body with a surface: a lander on the Mun lifting off to meet Mun Station. The Rendezvous pane's *Launch from the ground* lists the KSC, then every landed craft, flag and KerbNet waypoint in the save, on any body; *Use the craft I'm flying* on a landed craft picks where it stands. The targets must orbit that body. Its starting rotation comes from its surface bake, else the live game (kRPC, asked once), and only Kerbin has a stock value to fall back on. The spot's latitude enters the azimuth as above. A spot far from the equator can't reach a target tilted less than its latitude straight off the ground; the due-east launch then fixes the plane in orbit.

The climb's defaults follow the body, as a starting point to tune:

```
Kerbin:     80 km, 6 minutes, 30° downrange (a typical ascent)
elsewhere:  h = the body's safe parking height (10 km above the atmosphere, or 2 km above its highest peak)
            v = √(μ / (R + h))
            t = clamp(v / 6.33 m/s², 2 min, 15 min)          6.33: Kerbin's 2,279 m/s gained in 6 minutes
            downrange = 0.38 · v · t / (R + h)                 0.38: Kerbin's 314 km over the ground in 6 minutes, as a share of v
```

Worked example (`LaunchFromAnywhereTests`): the Mun (μ = 6.5138×10¹⁰, R = 200 km, peaks 7.06 km) gives h = **10 km**, v = 557 m/s, t = max(88 s, 120 s) = **2 minutes** and downrange 0.38 × 557 × 120 / 210,000 = 0.121 rad = **6.9°**. From a lander at 3.2° N to a station at 53 km tilted 3°, the cheapest is the northbound pass 9.7 h ahead, heading 87.0°, into a 3.0° parking orbit; meeting it from there is a 25.3 m/s transfer and a 24.1 m/s match, **49 m/s**.

- Code: `LaunchSite.InertialLongitudeDeg`, `Rendezvous.LaunchOptions`, `AscentProfile.Typical`; `RendezvousViewModel.LaunchSpots`/`SelectedSpot`; tested in `RendezvousTests` and `LaunchFromAnywhereTests`
- Source: launch azimuth from spherical trigonometry, sin β = cos i / cos φ ([Braeunig, Orbital Mechanics](http://www.braeunig.us/space/orbmech.htm)); KSP's body `initialRotation` (Kerbin 90°) and `rotationAngle` = initial rotation + 360°·UT / rotation period, the same convention kOS exposes as `BODY:ROTATIONANGLE`. Check it in game the first time: at the planned lift-off, the target's AN or DN marker should be right over the KSC

### 4.6 Starting from a craft around another body

The Rendezvous pane, and Fly mode's *Rendezvous with the target*, can start from a craft that orbits another body than the target: the shuttle docked at Kerb Station (Kerbin) meeting Mun Station, or a relay round the Mun that needs a repair. The trip there and the meeting are planned as one, from the craft's real orbit.

Going to the Mun first and meeting the target after (two plans) arrives in whatever orbit the trip happens to give, so the meeting pays for a plane change at the Mun, which is dear. Planning them together does three things:

1. **Arrive near the target's height.** The capture is into a round orbit just under the target, 5 % of its height lower (3 to 30 km): a lower orbit catches up (§4.3), so the meeting is a small Hohmann. When that would be under the body's safe parking height, it's just over the target instead.
   ```
   gap = clamp(0.05 · h_target, 3 km, 30 km)
   h   = h_target − gap   if that's ≥ the safe parking height, else h_target + gap
   ```
2. **Arrive near the target's plane.** The trip's burn on the way swings the arrival into the reachable plane nearest the target's (§3.9).
3. **Leave when that plane is nearest.** The line the trip comes in along turns with the moon, so the trip is planned leaving at 8 times spread over half the moon's orbit, then at a quarter and an eighth of that spacing either side of the cheapest. Each is planned with the meeting after it (§4.1 from the capture orbit). The pane offers:
   - **Cheapest**: the least Δv for trip and meeting together.
   - **Balanced**: the soonest meeting costing at most 10 % more than the cheapest.
   - **Meets soonest**: the soonest meeting (of meetings within ten minutes, the cheaper).

   Ways that coincide are shown once ("Balanced · meets soonest").

4. **Capture straight onto the phasing orbit.** A plain capture slows the craft to a round orbit; if the meeting then wants a phasing orbit (§4.3), the craft would burn again to get onto it. Instead the meeting is planned from the round orbit at the capture's own time and place, and when it starts with a phasing burn there, the capture slows the craft straight from its arriving path onto the phasing orbit: one burn of |v_phasing − v_arriving|. Prograde-only, that's the plain capture less the phasing burn for a higher phasing orbit (the saving), or plus it for a lower one (no saving, one burn fewer). When the window is close enough to wait for, the capture is plain and the meeting starts 5 minutes after. When the arrival can't reach the target's plane, the phasing goes with the plane change instead (§4.3).

   Worked example (`TripToTargetTests`): the Mun shuttle (40 km) to Kerb Station (80 km), captured 84 km up. The cheapest way would capture with 848.8 m/s and then burn 7.5 m/s onto a phasing orbit; instead it captures with **841.3 m/s** onto an 84 × 93.1 km phasing orbit, then a 10.9 m/s transfer and 3.3 m/s to match.

A trip across, between planets, keeps to its launch windows (§3.8) instead of trying departures. If the trip can't be planned from the craft's orbit, the Δv map's way stands in: its steps to the targets' body's low orbit, and the rendezvous from anywhere on that orbit, started after the map's trip time (a Hohmann half-orbit round the planet per moon ↔ planet step, t = π·√(a³/μ)). On the Flight pane, *Re-plan* plans the trip again from wherever the craft is until it's around the target's body, then the meeting from its real orbit.

Worked example (`TripToTargetTests`): from a 100 km Kerbin orbit tilted 1.5° (the shuttle):

| Target | Two plans (Go to the Mun, then meet) | One plan, cheapest | Balanced · meets soonest |
|---|---|---|---|
| Mun Station: 45 km, tilted 6° | 1,106 + 105 = **1,211 m/s** | 1,109 + 20 = **1,130 m/s**, meets after 27.2 h | 1,124 + 37 = **1,161 m/s**, after 12.1 h |
| A relay: 200 km, polar (88°) | 1,106 + 912 = **2,018 m/s** | 1,108 + 102 = **1,210 m/s**, after 35.0 h | 1,138 + 132 = **1,270 m/s**, after 18.6 h |

For Mun Station the capture is at 45 − 3 = **42 km**. The trip is an 843.7 m/s transfer, a 3.6 m/s aim on the way and a 262.1 m/s capture, then 16.3 m/s to finish the plane, with the phasing orbit in the same burn (§4.3), and 4.0 m/s to meet. For the polar relay, two plans would turn a low Mun orbit 88° (most of the 912 m/s); one plan aims on the way for 48.3 m/s and is left 76.4 m/s of plane change, **808 m/s less**.

- Code: `Rendezvous.TripsToTarget`, `Rendezvous.MeetAfterCapture`, `TripToTarget.CapturesIntoPhasing`, `Rendezvous.MeetingAltitudeM`, `RendezvousRequest.From`, `RendezvousPlan.TripOptions`; `RendezvousViewModel.BuildRequest` (with the map's way as a fallback: `LegTools.FindApproach`, `LegTools.TripTimeS`); `FromHereViewModel.PlanMeetFarAsync`; `FlightViewModel.ReplanAsync` (`Flight.TripFromBody`); tested in `TripToTargetTests` and `LegToolsTests`
- Source: the trip planner (§3.7–9), the rendezvous planner (§4.1–4)

### 4.7 Meeting from an orbit still on its way in

A craft on a stretched orbit round the target's body (back from a moon, apoapsis more than 1.5 × the target's) or on an escape path through it (in from another planet) isn't met straight from that orbit: the cheapest meeting from there is an intercept with almost all its Δv in the match at the target, hundreds of m/s, which can't be flown safely. Nor is it captured to a round orbit first and met from there: that leaves a plane change and a phasing burn to do separately. Instead the capture at periapsis puts it straight into the target's plane:

```
r, v  = the craft at periapsis (the quick burn's choice of time, §2.8: never in the air or below the ground)
n     = (r_t × v_t) / |r_t × v_t|                   the target's orbit normal
v'    = √(μ / |r|) · (n × r) / |n × r|              horizontal, round-orbit speed, along the target's direction of travel
capture Δv = v' − v                                 in the node axes there
```

The meeting is then planned from that round orbit (§4.1) starting at the capture. With the planes already matched, it usually starts with its phasing burn right there; at the same point and moment the two burns share their node axes, so their Δv adds into one: "Capture onto the phasing orbit". From here uses this for Go to a craft from such an orbit (so you get these as nodes), and background trips use it when they're planned again.

Example (`RouteReplanTests`): back from the Mun, periapsis 95 km, apoapsis 11,400 km, 3° tilted against Kerb Station's 1°. Captured round in its own plane and met from there: **1,021 m/s** in four burns (the capture, then match planes and phase, transfer, match). Captured into the station's plane straight onto the phasing orbit: 779 + 64 + 9 = **852 m/s** in three.

- Code: `ArrivalMeet.Plan`, `.Needed` (Core); `FromHereViewModel.PlanRendezvous` (App); `RouteReplan.Plan`
- Source: §2.3 (a plane change costs least done with another burn at the same point), §2.8, §4.1, §4.6

### 4.8 Sweeping debris: the cheapest a meeting can be, deorbit and climb back

Three bits of maths behind the debris sweep (the rules of the tool are in [DEBRIS-SWEEP.md](DEBRIS-SWEEP.md)).

**The cheapest a meeting can possibly be.** Meeting a craft in another plane means turning your velocity through the angle Δi between the two planes. Turning a velocity of size v through Δi costs at least 2·v·sin(Δi/2) (§2.3), and it's cheapest where you fly slowest. Neither orbit is slower anywhere than at its apoapsis (vis-viva, §1.2):

```
cos Δi = n̂_chaser · n̂_target                       (the angle between the orbit normals)
v_a    = √( μ·(1 − e) / (a·(1 + e)) )              (speed at apoapsis)
floor  = 2 · min(v_a,chaser, v_a,target) · sin(Δi / 2)
```

No meeting can cost less than this. A planned meeting can only cost more: it changes height and timing on top of the plane change.

Worked example (`DebrisSweepTests`): from a 90 km equatorial orbit to debris at 120 km tilted 3°. Both orbits are round, so v_a is the circular speed, slowest at 120 km: √(3.5316 × 10¹² / 720,000) = 2,214.7 m/s. The floor is 2 · 2,214.7 · sin(1.5°) = **115.9 m/s**. The planned meeting costs **166.1 m/s**.

**Deorbit.** The deorbit burn is §2.5's: retrograde at apoapsis, to put the periapsis deep in the air. The craft and the debris are joined, so it pushes both. The Δv is the same; the fuel isn't (below).

**Climbing back after letting go.** 30 s after the deorbit burn, the craft burns alone until its periapsis is back at a safe height. The periapsis follows the angular momentum, h = r·v_horizontal (r_p = h² / (μ·(1 + e))), so the burn is made along the horizon: in the orbit plane, square to the radius. A prograde burn would spend part of itself on the rate it's falling at. Its size is found by bisection: try a Δv, work out the new orbit from the state (§1.3), keep the half where the periapsis crosses the height wanted. Below escape, the periapsis rises steadily with it.

Soon matters. The deorbit leaves both craft heading down from the burn point, and in low orbit the craft is soon both falling and barely above the periapsis it wants. A probe from 80 km (debris on a round 80 km orbit, deorbited to 22 km with 51.6 m/s), climbing back to 75 km:

| Climb after | 0 s | 15 s | 30 s | 60 s | 120 s |
|---|---|---|---|---|---|
| Δv | 47.1 m/s | 47.4 m/s | **48.4 m/s** | 53.0 m/s | 85.6 m/s |

Worked example (`DebrisSweepTests`): debris at 110 km tilted 1°. Deorbit to 22 km: **74.9 m/s** retrograde. Climb back to a 75 km periapsis 30 s later: **46.8 m/s**. That's less than the deorbit, because the craft only climbs to 75 km, not back to 110 km.

**Fuel, with the klaw on.** Every burn takes m_fuel = m₀·(1 − e^(−Δv/(Isp·g₀))) (§7.1, §7.4), where m₀ is whatever is being pushed. Moving fuel between the two craft through the klaw doesn't change their total mass, so the deorbit burn's m₀ is both craft together, whichever engine makes it. The climb back pushes the craft alone, with the fuel it took and less what the deorbit burned.

Worked example (`DebrisSweepTests`): an Ant on a half-full FL-T50 (the sweeper) grabs a spent FL-T50 with 6 LF and 8 Ox and no engine. All of it fits, so it all comes across. The deorbit burn of 25 m/s then pushes both craft (0.275 t) at 315 s: 0.275 · (1 − e^(−25/3,089)) = **2.2 kg**.

- Code: `DebrisSweep.PlaneChangeFloor`, `.ClimbBack`, `.Fuel`, `Rendezvous.Deorbit` (Core); `SweepFlyer.DvToPeriapsis`, `.FuelFor`, `.OnRails` (mod); tested in `DebrisSweepTests`
- Source: §2.3 (plane change), §1.2 (vis-viva), §2.5 (deorbit), §7.1 (Tsiolkovsky rocket equation); Curtis 6.12 (plane change manoeuvres) and 2.6 (vis-viva)

## 5. Deploying a satellite constellation

Dropping several satellites evenly around one orbit from a single carrier.

### 5.1 Resonant orbits for satellite constellations

To drop n satellites evenly into one circular orbit from a single carrier, the carrier's orbit must drift by 1/n of a revolution each pass:

```
Resonant (apoapsis raised):  T_carrier = T_sat · (n + 1) / n
Dive (periapsis lowered):    T_carrier = T_sat · (n − 1) / n
a_carrier = ∛( μ · T_carrier² / (4π²) )
other apsis radius = 2·a_carrier − r_sat
Injection Δv = | √(μ/r_sat) − √(μ · (2/r_sat − 1/a_carrier)) |
```

Minimum altitude where neighbours can see each other over the body (k = occlusion factor, 1 by default):

```
altitude_min = R·k / cos(π/n) − R
```

Worked example — 3 satellites at synchronous altitude above Kerbin: T_carrier = 21,549.4 × 4/3 = 28,732.6 s, apoapsis **4,327,727 m**, injection **84.57 m/s**. For 3 satellites, cos(60°) = ½, so altitude_min = R = **600 km**.

- Code: `ResonantOrbitCalculator.Calculate`, `OrbitMath.MinimumLineOfSightAltitude`
- Source: [Eric Meyer, Resonant Orbit Calculator](https://meyerweb.com/eric/ksp/resonant-orbits/) (MIT)

### 5.2 Burn times and node values

Resonant deployment (§5.1) needs the carrier to pass the shared apsis once per satellite. The *shared apsis* is the point at the deployment radius r: the carrier's periapsis for a resonant orbit, its apoapsis for a dive orbit. The Flight pane times every burn from the carrier's real orbit:

```
1. Enter the carrier orbit: if the craft isn't on it yet (period and shared-apsis radius both within 0.5%), burn at the
   craft's apsis nearest r (any time, if its orbit is circular):
       a′ = (|r_burn| + r_far) / 2      r_far = 2·a_carrier − r, the carrier's other apsis
       v′ = √(μ·(2/|r_burn| − 1/a′))    horizontal, in the orbit's plane
       Δv = v′·ĥ − v                      split into node axes (§1.8)
2. Release k (k = 1…n) at the k-th pass of the shared apsis after that:
       t_k = t_first + (k − 1)·T_carrier
       v_circ = √(μ / |r(t_k)|)          horizontal
       Δv_k = v_circ·ĥ − v(t_k)          the satellite's node (it's flown by the satellite, not the carrier)
```

Here ĥ is the horizontal direction (the velocity with its radial part removed). At an apsis the velocity is already horizontal, so these Δv are pure prograde (positive) or retrograde (negative).

If that apsis misses r by more than 1 km (say the craft is still in low orbit), the plan starts with one more burn that brings it to r, half a Hohmann transfer (§2.1). It burns at the *other* apsis (any time, if the orbit is circular), so the far side of the orbit lands on r:

```
0. Bring the apsis to r:   a₀ = (|r_burn| + r) / 2,   v₀ = √(μ·(2/|r_burn| − 1/a₀)) horizontal,   Δv₀ = v₀·ĥ − v
   then step 1 happens half an orbit later, at the new apsis (|r_burn| = r)
```

Re-planning after this burn (the Flight pane does it on its own once a burn is flown) drops it, and a small miss just gives a small fix-up burn.

Re-planning partway through (at least one satellite already out) keeps the very next pass of the shared apsis, even if it's inside the flight's lead time. Waiting a lap would put the next satellite 2/n of an orbit behind the one before instead of 1/n, so the spacing would be lost (`Partway_through_the_next_release_is_the_next_pass_however_soon`). The same goes for a released satellite circularized from the From here pane (§2.8).

Worked example: 3 satellites at Kerbin's synchronous altitude, 2,863,334.1 m (r = 3,463,334.1 m, μ = 3.5317×10¹² m³/s²), from a circular orbit at that altitude:

1. Satellite period 21,549.1 s; carrier period × 4/3 = **28,732.1 s**, so a = 4,195,530.5 m and the far apsis is at **4,327.7 km**
2. Enter: v = √(μ/r) = 1,009.82 m/s → v′ = √(μ·(2/r − 1/a)) = 1,094.40 m/s, so **+84.57 m/s prograde**
3. Satellite k circularizes at the periapsis one, two and three carrier laps later (+28,732.1 s each): 1,009.82 − 1,094.40 = **−84.57 m/s (retrograde)**

The same deployment from an 80 km circular orbit (r₀ = 680,000 m) adds step 0 and moves step 1:

0. v = √(μ/r₀) = 2,278.93 m/s; a₀ = (680,000 + 3,463,334.1) / 2 = 2,071,667 m, v₀ = 2,946.58 m/s, so **+667.65 m/s prograde**, raising the apoapsis to 2,863.3 km
1. Half that orbit later (**4,984.8 s**), at the apoapsis: v = √(μ·(2/r − 1/a₀)) = 578.54 m/s → 1,094.38 m/s, so **+515.84 m/s prograde**

- Code: `ResonantDeployment.Plan`; tested in `FlightTests`
- Source: vis-viva (§1.3); §5.1 for the carrier orbit

### 5.3 Respacing satellites in one orbit

Satellites meant to share one circular orbit (radius a*, period T*) drift apart only when their periods differ: each orbit, a satellite with period T gains on the ring by 360° × (T* − T) / T. To space them again, each one is sent to a **slot**: a point that moves round the orbit at the ring's rate, slot(t) = s₀ + 360° × (t − t₀) / T*. Angles round the ring are the argument of latitude u = ω + ν (true longitude Ω + ω + ν on an equatorial ring).

**Fixing a period alone** changes the speed at radius r from vis-viva on the old semi-major axis to vis-viva on a* (§1.3). For a small period error ΔT on a circular orbit, T ∝ a^(3/2) and v ∝ a^(−1/2) give:

```
Δv = √(μ·(2/r − 1/a*)) − √(μ·(2/r − 1/a))  ≈  v·ΔT / (3T)
```

**Phasing to a slot, then transferring.** From a point at radius r₁ (an apsis of the satellite's orbit), it burns into a phasing orbit of period T_ph through r₁, flies k whole laps back to r₁, burns into the Hohmann transfer to a* (a_tr = (r₁ + a*)/2, half a transfer t_tr = π·√(a_tr³/μ)) and circularises 180° on. It must arrive in its slot:

```
D    = (u₁ + 180° − s₀ − 360°·(t₁ + t_tr − t₀)/T*)  mod 360°      where it would land against the slot with no phasing
T_ph = T*·(m + D/360°) / k                                         m = whole number
a_ph = ∛(μ·T_ph² / 4π²)                                             (§2.4)
burns: √(μ(2/r₁ − 1/a_ph)) − v₁,   then √(μ(2/r₁ − 1/a_tr)) − √(μ(2/r₁ − 1/a_ph)),   then √(μ/a*) − √(μ(2/a* − 1/a_tr))
```

The phasing orbit's far side 2·a_ph − r₁ must stay above the air and inside the SOI. When T_ph lies between the satellite's own period and the transfer's, the phasing burn is just part of the transfer burn, so respacing on the way to a new altitude costs nothing extra. When r₁ = a* there's no transfer: the second burn simply returns it to the circular orbit, and this is the classic phasing manoeuvre. The other way is to **wait** in its own orbit until the transfer from where it is lands it in its slot, as for a rendezvous (§4.3); with two periods close together that wait is long.

Worked example — Kerbin's synchronous ring, r = a* = 3,463,334.06 m (μ = 3.5316×10¹² m³/s², T* = 21,549.43 s, v = 1,009.81 m/s):

1. **Period fix:** a relay 2 s short of T* has a = 3,463,119.77 m; Δv = 1,009.81 − 1,009.78 = **0.0312 m/s** (the approximation gives 1,009.81 × 2 / (3 × 21,549.43) = 0.0312 m/s too)
2. **Phasing:** a relay 30° behind its slot, so D = −30° → 330°. Over k = 10 laps with m = 9: T_ph = 21,549.43 × (9 + 330/360) / 10 = **21,369.85 s**, a_ph = 3,444,066.5 m, far side at 2,824.8 km. Burn √(μ(2/r − 1/a_ph)) − v = 1,006.98 − 1,009.81 = **−2.83 m/s** (retrograde: a shorter period gains), and +2.83 m/s ten laps (9.9 Kerbin days) later: **5.66 m/s** in all

- Code: `RelayPlanner.Plan` (and `RelayRing.AngleRound`); tested in `RelayPlannerTests`, which flies each plan's burns on Kepler orbits and checks every satellite ends circular, at a*, in its slot
- Source: Curtis ch. 6 (Hohmann transfers and phasing maneuvers); [Orbit phasing (Wikipedia)](https://en.wikipedia.org/wiki/Orbit_phasing); vis-viva (§1.3) and Kepler's third law (§2.4) for the period fix

## 6. Budgeting a mission

How the planner adds up a mission's Δv: map values first, then leg tools that replace them with properly planned burns.

### 6.1 The Δv map and mission budgets

A mission adds up its legs from the Δv map. The app works the map out from the bodies' data (below), and you can edit any value in the Δv map pane. Aerobraking replaces a burn where the map allows it, and plane changes are optional worst-case extras. A phase's budget is:

```
phase Δv = Σ(legs in the phase) × (1 + margin%/100) + extra
```

**How the map is built.** The map is a tree rooted at Kerbin's surface: Kerbin's low orbit, keostationary orbit and moons hang off its low orbit. The Sun and the other planets hang off an "escape" node at the edge of Kerbin's SOI, and each planet's moons hang off that planet. Every edge is worked out with the formulas earlier in this guide, treating every orbit as circular at its semi-major axis, and rounded to 10 m/s:

```
low orbit altitude          10 km above the atmosphere, or 2 km above the highest peak (at least 10 km), rounded up to a km
surface ↔ low orbit         ideal climb + loss allowance (below)
low orbit → keostationary   Hohmann (§2.1)
low orbit → moon intercept  Hohmann Δv₁ out to the moon's orbit
intercept → low orbit       capture from v∞ (§3.1); v∞ = moon's orbital speed − transfer's apoapsis speed
low orbit → escape          ellipse from low orbit to the SOI edge: v_p − v_circ
escape → planet intercept   ejection for the Hohmann v∞ (§3.1, §3.2), less the escape edge already paid
intercept → elliptical      planets with moons: capture into an ellipse from low orbit to the SOI edge
elliptical → low orbit      v_p − v_circ at the ellipse's periapsis
elliptical → moon intercept at that periapsis, lower the apoapsis to the moon's orbit
escape → Sun intercept      ejection that drops the solar periapsis to the Sun's low orbit
plane change (worst case)   the whole inclination difference at the transfer's faster end: 2·v·sin(Δi/2) (§2.3)
flight time                 half the transfer orbit's period
aerobraking                 toward Kerbin wherever Kerbin's air can do the braking; away from Kerbin into any body with air
```

The climb from a surface is the only part that isn't pure orbital mechanics. The ideal climb is a Hohmann transfer from a point resting on the equator up to low orbit, minus the equator's own speed (launching east). On a body with air, a **loss allowance** for gravity and drag is added:

```
ideal = v_p − v_rot + (v_circ − v_a)      climb ellipse from r = R to r = R + low orbit altitude
loss  = 1,000 m/s × (g / 9.80665) × max(1, 0.4 + 0.6 · p)      g = surface gravity, p = sea-level pressure (atm); 0 if airless
```

The loss allowance is a rule of thumb, not a simulation. The 1,000 m/s per g is the usual figure for Kerbin. The pressure factor grows it for air thicker than Kerbin's, where drag dominates. It comes within about 10% of the figures players usually quote, and the real number depends on your rocket and how you fly it.

Worked example — Kerbin surface → 80 km:

1. Climb ellipse a = (600,000 + 680,000) / 2 = 640,000 m: v_p = 2,500.8, v_a = 2,206.6, v_circ = 2,278.9. From rest: 2,500.8 + (2,278.9 − 2,206.6) = 2,573.1 m/s
2. Kerbin's equator moves at 2π × 600,000 / 21,549.4 = 174.9 m/s, so ideal = **2,398.2 m/s**
3. Loss: g = 1.000, p = 1 → **1,000.3 m/s**. Total 3,398.5, shown as **3,400 m/s**

The same rule gives Duna 1,320, Laythe 2,830, Eve 9,360 and Jool 13,450. Airless bodies get the ideal climb only, e.g. the Mun from its 10 km low orbit: 584.4 − 9.0 = **575 m/s**, shown as 580.

Worked example — low Kerbin orbit → the Mun:

1. Transfer from 680 km to 12,000 km: a = 6,340,000 m, v_p = 3,135.3, so the intercept edge is 3,135.3 − 2,278.9 = **856.4 → 860 m/s**; flight time 7.4 h
2. Arriving: v_a = 177.7 against the Mun's 542.5, so v∞ = 364.8 m/s. Capture at 10 km (r = 210,000 m): √(364.8² + 2μ/r) − √(μ/r) = **311.1 → 310 m/s**

And to Duna: Kerbin's escape edge is 3,209.9 − 2,278.9 = **931 → 930 m/s**. The Hohmann v∞ of 918.3 m/s (§3.2) needs a 1,072.2 m/s ejection (§3.1), so the Duna intercept edge is 1,072.2 − 931.0 = **141 → 140 m/s**. Arriving with v∞ = 826.1 m/s, capture into a 60 km × SOI ellipse costs **250** and lowering the apoapsis to low orbit **360**.

**Launching straight to a higher orbit.** A stop in a planet's or moon's orbit above its low orbit (picked as "Orbit" with an altitude) hangs off the low orbit on the map. When the leg starts on that body's surface and the low orbit isn't a stop, the two steps are shown as one leg (and the same coming down):

```
surface → orbit Δv = (surface → low orbit, from the map) + Hohmann low orbit → orbit (§2.1)
```

Skipping the stop in low orbit doesn't skip a burn. Circularizing at 80 km and then burning Hohmann's Δv₁ are both prograde burns at the same point, so a direct ascent simply makes them one longer burn: it ends at about 80 km flying horizontally at the transfer orbit's periapsis speed, then circularizes at apoapsis.

Worked example — Kerbin surface → 150 km:

1. Low orbit at 80 km: circular speed √(μ/680,000) = 2,278.9 m/s; the transfer to 150 km needs 2,334.0 m/s there (vis-viva, §1.3), so Δv₁ = **55.1 m/s** whether it's a separate burn or the end of the ascent
2. Circularize at 150 km: Δv₂ = **53.8 m/s** (§2.1)
3. Leg: 3,400 + 108.9 ≈ **3,509 m/s**

Check that leaves out the 80 km orbit: an ideal launch (no atmosphere or rotation, instant burns, surface Hohmann to the orbit) costs 2,573.1 m/s to 80 km and 2,681.4 m/s to 150 km. That's 108.3 m/s more, against the 108.9 charged, so going straight up saves about 0.5 m/s. That's far inside the uncertainty of the 3,400 ascent figure (±100–200 m/s with the rocket and how it's flown). A real ascent ends near 70–80 km either way, because of the atmosphere.

- Code: `MissionPlanner.CombineClimbs` (joins the steps; only orbits the stop picker shows as "Orbit", and only where no leg tool supplies either step), `RouteLeg.Parts`

Known simplifications:

- The map is a tree, so moon-to-moon trips go through low Kerbin orbit and are overstated.
- Custom orbits around a planet hang off its low orbit, so arriving from another planet charges "capture to low orbit, then climb". Capturing straight into a high orbit would be cheaper.
- Custom orbit inclination is charged as a worst-case plane change at apoapsis (§2.2); the real cost depends on where your ascending node is.
- Planet and moon orbits are taken as circular at their semi-major axis, so trips to eccentric orbits (Moho, Eeloo, Dres) vary from the map with the date. A transfer leg (§6.2) works out the real window.
- Atmospheric ascent values (3,400 for Kerbin) come from the loss allowance above. They're typical, not exact: they depend on your rocket.
- Airless surface ↔ low orbit values are ideal (instant burns); many players budget more (e.g. 700 instead of 580 for the Mun). Edit them in the Δv map pane.

- Code: `DeltaVMapGenerator` (builds the map; stored at first start by `DvMapSeeder`), `CelestialBody.SurfaceToLowOrbitDv`, `DeltaVMap.Route`, `MissionPlanner.Summarize`; tested in `DeltaVMapGeneratorTests`
- Source: Curtis 6.2 (Hohmann), 8.6–8.7 (escape and capture with patched conics)

### 6.2 Transfer legs: a chosen launch window

A leg is a transfer leg when one of its steps goes between two bodies that orbit the same parent (Kerbin → Duna, Duna → Kerbin). The window comes from the Transfer Planner (§3.4), set up from the leg:

```
origin, destination  = the two bodies of that step (for Duna → Eve via Kerbin: the first and last body)
parking orbit        = the origin's low orbit on the map, where the leg's climb out starts
arrival orbit        = the destination's low orbit on the map, if the leg goes down to it (else a flyby)

ejection steps  = from the parking orbit up to the crossing      first step = ejection Δv (§3.1), the rest 0
capture steps   = from the crossing down to the arrival orbit    first step = capture Δv (§3.1), the rest 0
```

The Lambert solution already points the ejection out of the plane where it needs to (§3.4), so these steps get no plane-change extra. Capture steps keep their aerobrake option: aerobraking replaces the capture burn just as it replaces the map's. Steps after the arrival orbit (for example, Duna's low orbit up to a 1,000 km relay orbit) keep their map values. The mission saves only the earliest date, the departure time and the flight time, and works out the window again (one Lambert solve) when the mission opens.

Worked example: Kerbin low orbit (80 km) to Duna low orbit (60 km), best window from Year 1, Day 1:

1. The planner picks departure Year 1, Day 231 (UT 4,987,091.8 s) and a 269-day flight. The Lambert solution gives v∞ = **854.38 m/s** leaving Kerbin and **890.99 m/s** arriving at Duna.
2. Ejection (§3.1, μ = 3.5316×10¹², r = 680,000 m): √(854.38² + 2μ/r) − √(μ/r) = 3,334.22 − 2,278.93 = **1,055.3 m/s**. This replaces the map's 930 + 140 = 1,070 for LKO → escape → Duna intercept.
3. Capture (μ = 3.0136×10¹¹, r = 380,000 m): √(890.99² + 2μ/r) − √(μ/r) = 1,542.72 − 890.54 = **652.2 m/s**. This replaces the map's 250 + 360 = 610 for intercept → elliptical → low orbit (or 0 when aerobraking).

- Code: `LegTools.FindTransfer`, `LegTools.ApplyTransfer`, `MissionBuilderViewModel.ApplyTools`; tested in `LegToolsTests`
- Source: §3.1 and §3.4 (Curtis 8.6–8.7, 5.3)

### 6.3 Deploy steps: a constellation released at a stop

A stop that is a circular orbit (a low orbit, the synchronous orbit or a circular custom location) can release *n* evenly spaced satellites from a resonant or dive carrier orbit (§5.1, §5.2). All of the burns happen at the shared apsis, where the circular speed and the carrier's speed differ by the same amount, so every burn is the same size:

```
burn  = | √(μ/r) − √(μ·(2/r − 1/a_carrier)) |
carrier Δv    = burn (into the carrier orbit) + burn (back to circular, only if more stops follow)
each satellite = burn (circularizes with its own engine; not counted in the rocket's phases)
```

The carrier Δv is added to the phase picked for the deployment in Legs & phases (by default, the phase of the leg arriving at the stop).

Worked example: 3 relays at Duna 1,000 km, the last stop of the mission (μ = 3.0136×10¹¹, r = 1,320,000 m):

1. Satellite period T = 2π·√(r³/μ) = **17,357.8 s**. The carrier period is T × 4/3 = **23,143.8 s**, so a = 1,599,066 m and its apoapsis is at **1,558.1 km**.
2. √(μ/r) = 477.81 m/s and √(μ·(2/r − 1/a)) = 517.83 m/s, so the burn is **40.0 m/s**.
3. Carrier: **40.0 m/s** (it doesn't return to circular, because this is the last stop). Each relay circularizes with **40.0 m/s** of its own.

- Code: `LegTools.CanDeploy`, `LegTools.EvaluateDeploy`, `MissionPlanner.Summarize` (its `steps`); tested in `LegToolsTests`
- Source: §5.1 (resonant carrier orbit), vis-viva (§1.3)

### 6.4 Rendezvous legs: meeting a placed craft

A leg is a rendezvous leg when it arrives at a *placed* craft: a custom location, an imported vessel, or a craft from the save that the mission keeps itself (added with *＋ Rendezvous*, so it isn't in the Locations pane). There is then a real craft whose position is known. Where the leg starts decides how much of it the rendezvous covers. The Rendezvous pane plans that part (§4.1): the launch time, a plane match, phasing, the Lambert intercept and the match-velocity burn.

```
from another placed craft around the same body   the whole leg is the rendezvous, starting from that craft's orbit
from Kerbin's surface                            surface → low orbit keeps the map's values (the climb); the rest is the rendezvous
from anywhere else                               the map's steps reach the target body's low orbit; the last step
  (that body's low orbit or another orbit,       (low orbit → craft) is the rendezvous, starting anywhere on the
   its surface, or another body)                  low orbit (the map's 80 km at Kerbin)
rendezvous steps                                 first step = Σ planned burns, the rest 0
```

Starting from a low orbit the mission arrives in, *where* on that orbit isn't known. The plan starts at longitude 0 when the leg begins. That changes how long you wait for the phasing window, but hardly the Δv: phasing costs almost nothing, and the transfer and match burns depend on the two orbits, not on where you are on yours.

The plan's burns already include any plane change, so these steps get no plane-change extra. Where craft are depends on the date and on the save, so the mission keeps the plan's result (its orbital Δv and arrival time) as well as the start time and picks (launch, phasing orbit, porkchop point). Opening the leg again plans from those, so it shows the same plan while the craft haven't moved. A new leg tool on the next leg starts when this one arrives.

**Back-to-back rendezvous.** The map reaches a craft only through its body's low orbit, so craft A → craft B is two map steps (A → low orbit → B). You never stop in that low orbit, so the mission shows the two as one leg, A → B, whose map value is the two steps added; the rendezvous then replaces it. The second leg starts from A's orbit when the first one arrives (you're alongside A then), which is what the Rendezvous pane does when one plan meets both craft: planned leg by leg or in one go, the legs come out the same. If the first leg is planned again and now arrives later than the second leg's saved start, the second plan is out of date (A and B have moved on since): the mission flags it, and opening the leg plans it again from the new arrival.

Worked example: launch to a placed station in a 150 km circular orbit inclined 5° (μ = 3.5316×10¹², LKO r₁ = 680,000 m, station r₂ = 750,000 m):

1. The map's step LKO → Station is a Hohmann transfer (§2.1): a = 715,000 m, so 2,334.04 − 2,278.93 = 55.11 m/s, then 2,169.98 − 2,116.20 = 53.78 m/s, **108.9 m/s** in all. Its worst-case plane change for 5° at the station is 2 × 2,169.98 × sin 2.5° = **189.3 m/s** (§2.3).
2. The Rendezvous pane lifts off as KSC passes under the station's orbit, so the rocket climbs straight into its plane. The plan needs only **109 m/s** of orbital burns and no plane change, and that replaces the step.
3. Going on from the station to a relay at 400 km in Kerbin's equatorial plane starts from the station's 5° orbit, so that plan has a 189 m/s plane match among its burns (479 m/s in total).
4. Coming home from the Mun to meet a relay at about 2,870 km: Mun surface → Mun low orbit (580) → Mun intercept (310) → Kerbin low orbit (860, or aerobrake) are the map's steps. The last step, Kerbin low orbit → relay, is the rendezvous. From 80 km, that is a small plane match (22 m/s for 0.56°), a 668 m/s transfer burn and a 433 m/s match, **1,122 m/s** in place of the map's Hohmann value.

- Code: `LegTools.FindRendezvous`, `LegTools.ApplyRendezvous`, `RendezvousLeg.StartsBefore`, `MissionPlanner.CombineCraftHops`, `MissionBuilderViewModel.RendezvousStartFor`, `RendezvousViewModel.EditLeg`; tested in `LegToolsTests`
- Source: §4.1 (Curtis 6.6–6.9, 5.3), Hohmann transfer (§2.1)

## 7. Your rocket: Δv and TWR

What a vessel or a saved design can actually do, and whether that's enough for the mission.

### 7.1 A vessel's remaining Δv (rocket equation)

The Vessels pane works out what a vessel in your save can still do from **its parts and what's left in its tanks**. The save gives each part's dry mass, the resources in it and each engine's thrust limiter; the part data read from your KSP folder (ModuleManager's cache, so mod patches are included) gives each engine's thrust, Isp and propellant mix, and each resource's density.

```
m_dry = Σ part masses                       m_wet = m_dry + Σ units × density
ṁ_i   = F_i / (Isp_i · g₀)                  (mass flow of engine i; F with its thrust limiter applied)
Isp   = Σ F_i / (g₀ · Σ ṁ_i)                (all engines firing together)
Δv    = Isp · g₀ · ln(m_wet / m_burnout)    (Tsiolkovsky rocket equation, vacuum Isp)
t     = m_burned / Σ ṁ_i                    (burn time)
TWR   = F / (m · g)
```

**Propellant mix.** An engine burns its propellants in a fixed volume ratio — liquid-fuel engines use LiquidFuel 0.9 : Oxidizer 1.1. Each engine's mass flow is split across its propellants by `ratio × density`, giving units per second of each; the burn ends when the **first** propellant runs out, so leftover oxidizer (or fuel) doesn't count. Electric charge never limits a burn (solar panels recharge it), and jet engines are left out (no air in a vacuum).

**Assumptions.** Every tank feeds every engine at once — no staging, no fuel lines — which matches most vessels already in orbit. The thrust limiter changes the burn time, not the Δv (unless engines with different Isp are mixed, where it changes the blend). The Vessels pane shows the burn time both ways; a planned burn (From here) is timed at full thrust, since whoever flies it, the player or the craft autopilot, sets the limiters for it (a route craft leaves them where its last small burn put them: 2.5 % on the Skipper showed a 23-minute transfer burn in the test of 2026-11-06, about 34 s at full thrust).

Worked example — the relay "KerbLink Mk2 A" (14 parts: HECS probe core, RA-2 relay antenna, 2 × Oscar-B tanks, 3 × Ant engines at 6 % thrust, …):

1. Dry mass = 0.1 + 0.15 + 0.01 + 2 × 0.025 + 3 × 0.02 + 3 × 0.0175 + 3 × 0.001 = **0.4255 t**
2. Left in the tanks: 6.4427 LiquidFuel + 7.8745 Oxidizer = 14.3172 units × 0.005 t = **0.07159 t** → wet mass **0.49709 t**
3. The Ants burn 0.9 : 1.1, and 6.4427 : 7.8745 is exactly that ratio, so both run out together
4. Δv = 315 × 9.80665 × ln(0.49709 / 0.4255) = 3,089.1 × 0.15550 = **480.3 m/s**
5. Thrust = 3 × 2 kN × 6 % = 0.36 kN → ṁ = 0.36 / (315 × 9.80665) = 0.0001165 t/s → burn time = 0.07159 / 0.0001165 = **614 s** (37 s at full thrust)

**How long one burn takes.** The **From here** pane shows each planned burn's length for the craft you're flying (as the save last recorded it). A burn of Δv uses up `m₀·(1 − e^(−Δv / (Isp·g₀)))` of propellant, from the rocket equation turned round, at the mass flow `F / (Isp·g₀)`. The next burn starts that much lighter. A burn the fuel doesn't stretch to gets no time. Example: 10 t, 100 kN, Isp 300 s (g₀·Isp = 2,942 m/s), 1,000 m/s → 10 × (1 − e^(−0.3399)) = 2.881 t at 0.03399 t/s = **84.8 s**. A second 1,000 m/s burn then starts at 7.119 t: **60.4 s**. Start a long burn about half its length before the node.

- Code: `VesselAnalysis.Analyze`, `VesselAnalysis.BurnTimes`, `PartCatalogReader.Parse`; tested in `VesselAnalysisTests`
- Source: [Tsiolkovsky rocket equation (Wikipedia)](https://en.wikipedia.org/wiki/Tsiolkovsky_rocket_equation); part and resource values from the game's own configs (ModuleManager.ConfigCache)

### 7.2 TWR at every landing and lift-off

Enough Δv isn't enough if the stage firing at a landing or lift-off can't hold the rocket up against that body's gravity. For every leg of the route that touches down on or leaves a surface (and costs Δv — parachute and aerobrake landings are skipped), the planner finds where it falls in the stages (the same pour as ROCKETS-AND-MISSIONS.md (“Does a design have enough Δv for the mission?”), a phase's margin at its end), which stage is firing then, and how heavy the rocket is:

```
mass x m/s into a stage = m_start · (m_end / m_start)^(x / Δv_stage)     (constant Isp: mass falls exponentially with Δv)
thrust at pressure p    = F_vac + (F_ASL − F_vac) · p                     (p in atm; 0 for airless bodies; never below 0)
TWR                     = thrust / (mass · g_surface),   g_surface = μ / R²
```

| TWR | Rating |
|---|---|
| below 1 | ✗ can't lift off / can't slow the descent |
| 1 – 1.3 | ✓ amber — works, but slowly and with little room to correct |
| 1.3 and up | ✓ |

A TWR below 1 anywhere turns the design verdict red; a low one turns it amber.

Worked example (the numbers in `DesignCheckTests`): a lower stage giving 1,000 m/s (10 → 6 t, 200 kN vacuum / 150 kN at sea level) under a lander stage giving 2,000 m/s (4 → 2 t, 30 kN vacuum / 10 kN at sea level). Phases: Launch 1,000, Lander 1,500 m/s.

1. Lift-off from Kerbin (g = 9.81, 1 atm): first stage, full, sea-level thrust → 150 / (10 × 9.81) = **1.53**
2. Landing on the Mun (g = 1.63, airless) at the start of the Lander phase: the lower stage is just used up, so the lander fires at 4 t → 30 / (4 × 1.63) = **4.60**
3. Lift-off from the Mun 580 m/s into the lander: mass = 4 × (2 / 4)^(580 / 2000) = **3.272 t** → 30 / (3.272 × 1.63) = **5.63**
4. On Duna (0.067 atm) the lander would make 30 + (10 − 30) × 0.067 = **28.66 kN**; on Eve (5 atm) it would make none

- Code: `DesignCheck.Check` (surface events), `DesignCheck.ThrustAt`, `SurfaceTwr.Rating`; tested in `DesignCheckTests`
- Source: KSP engine thrust vs. pressure (thrust ∝ Isp at fixed fuel flow, Isp interpolated along `atmosphereCurve`); a linear curve between 0 and 1 atm is a simplification

The Engineering document's stage table uses the same TWR for any body you pick, with each stage's tanks full: `TWR = thrust at the body's surface pressure / (m_start · g_surface)`. Picking a stage lists it for every body with a surface in the Rocket pane. Code: `CraftBreakdown.TwrAt`.

### 7.3 Which engine for a stage? (engine chart)

The **Engine chart** sizes one stage around each engine and picks the one that comes out lightest (or cheapest). The stage pushes a payload P (everything above it) through a vacuum Δv. A liquid-fuel stage gets exactly the propellant and tankage that takes. Tank dry mass is a fixed share k of the propellant, taken from the lightest tank that holds the engine's exact mix (stock liquid fuel + oxidizer tanks: k = 1/8).

```
r   = e^(Δv / (Isp_vac · g₀)) − 1                         (propellant ÷ mass at burnout)
m_p = r · (P + n·m_engine) / (1 − r·k)                    (propellant for n engines)
m₀  = P + n·m_engine + k·m_p + m_p                        (the stage with payload, full)
TWR = n · F(p) / (m₀ · g)                                 (F at the air pressure p where it fires, §7.2)
```

From m_p = r · (P + n·m_e + k·m_p): the burnout mass is everything but the propellant, and the rocket equation (§7.1) needs m₀ / m_burnout = r + 1.

- Liquid engines can't give more than **Isp · g₀ · ln(1 + 1/k)**, however big the tanks: at k = 1/8 that's ln 9. Past it, each tank adds more dry mass than the Δv it brings (r·k ≥ 1).
- An engine with its own tank (the Twin-Boar) uses that fuel first and only adds tanks for the rest.
- **Solid boosters** carry their own fuel and burn all of it, so only their number n can change: Δv = Isp · g₀ · ln((P + n·m_full) / (P + n·m_dry)).
- Each engine is tried at 1 up to the most engines allowed. A count only counts if its TWR (full tanks, at the place picked) is at least the least TWR asked for. Each engine shows at its best count, and the best engine wins the chart's cell.
- Cost is the engines plus full tanks, at the tank's cost per tonne of propellant. "Lightest" compares m₀ and "cheapest" compares cost.
- Δv uses vacuum Isp, as the Δv map's figures already include losses. On a body with air, only the thrust (and so the TWR) drops, which rules out vacuum engines like the Terrier for lift-off.

Worked example (the numbers in `EngineChartTests`): a Terrier (0.5 t, 60 kN, Isp 345 s vacuum / 85 s sea level, √390) under a 2 t payload, 1,000 m/s in space, with FL-T400 tanks (0.25 t dry for 2 t of propellant, √500 full).

1. k = 0.25 / 2 = **0.125**, at √500 / 2 = **√250 per tonne** of propellant
2. r = e^(1,000 / (345 × 9.80665)) − 1 = **0.34389**
3. m_p = 0.34389 × (2 + 0.5) / (1 − 0.34389 / 8) = **0.8983 t**, in **0.1123 t** of tanks
4. m₀ = 2 + 0.5 + 0.1123 + 0.8983 = **3.5106 t**. Check: 345 × 9.80665 × ln(3.5106 / 2.6123) = 1,000 m/s
5. TWR in space = 60 / (3.5106 × 9.81) = **1.74**. Cost √390 + 0.8983 × √250 = **√614.59**
6. The most the Terrier can give: 345 × 9.80665 × ln 9 = **7,434 m/s**

Off the pad it's another story. With 10 t on Kerbin (1 atm) and a least TWR of 1.3, one Reliant (240 kN vacuum, Isp 310 / 265 s, so 205.2 kN at sea level) gives 1.27 at 16.43 t. That's too low, so the stage takes **2 Reliants**: 18.26 t, TWR 2.29. A Hammer booster (0.75 t + 2.8125 t of solid fuel, Isp 195 s) under 1 t gives 195 × 9.80665 × ln(4.5625 / 1.75) = **1,832 m/s**.

- Code: `EngineChart` (`Options`, `Best`, `TankFor`, `ThrustAt`); tested in `EngineChartTests`
- Source: Tsiolkovsky rocket equation solved for propellant with a fixed tank fraction (the method behind community "best engine" charts such as Cuky's); KSP 1.12 stock tank masses (dry = 1/8 of the propellant)

### 7.4 Δv as fuel: what each phase burns, and refuelling a craft

The Rocket pane checks a saved design **or a craft in flight** (one docked at a station too) against the mission, and says what the Δv means in fuel, in KSP's units (what its tank windows show; a unit of liquid fuel or oxidizer is 5 L and 5 kg).

**A craft in flight as a design.** Its Δv with what's in its tanks now (§7.1) becomes one stage: start mass m₀ = its wet mass, end mass m₀·e^(−Δv / vₑ) with vₑ = Isp·g₀, so the design check (ROCKETS-AND-MISSIONS.md (“Does a design have enough Δv for the mission?”)) and TWR check (§7.2) run on it as on a design.

**How propellant splits.** Each engine draws mass at ṁ = F / (Isp·g₀), shared across its propellants by mass (ratio × density). Summed over the engines, that's each propellant's share of whatever mass burns. A design's stages record what they actually burn of each resource (the staging simulation, ROCKETS-AND-MISSIONS.md (“A saved design's stage-by-stage Δv”)).

**What a phase burns.** The design check pours stages into phases in order (ROCKETS-AND-MISSIONS.md (“Does a design have enough Δv for the mission?”)). Within a stage with exhaust speed vₑ = Δv_stage / ln(m_start / m_end), each phase's share Δvᵢ burns mᵢ·(1 − e^(−Δvᵢ / vₑ)) from the mass mᵢ the phase before leaves, and takes the stage's mix.

**Refuelling.** Everything that isn't propellant (the craft, monopropellant, ore…) stays aboard, so for a trip of Δv (the legs plus your margins) the craft must leave with m_empty·(e^(Δv / vₑ) − 1) of propellant, split as above. Pump in whatever's short of that; if it's more than the tanks hold full, no refuel is enough.

Worked example (the tests): an Ant (Isp 315 s, so vₑ = 3,089.1 m/s; liquid fuel : oxidizer 0.9 : 1.1 by units, the same by mass since both are 5 kg) on an FL-T50 that's half full: 45 kg empty, 9 liquid fuel and 11 oxidizer aboard.

1. A 2,000 m/s trip burns 0.045 × (e^(2,000 / 3,089.1) − 1) = **41.0 kg**: 3.69 liquid fuel and 4.51 oxidizer. It has that: nothing to add.
2. A 5,000 m/s trip burns 182.1 kg: 16.39 liquid fuel and 20.03 oxidizer. **Pump in 7.39 and 9.03**; the tank holds 18 and 22, so it fits.
3. Full (245 kg), a 500 m/s transfer then a 1,000 m/s capture: the transfer burns 245 × (1 − e^(−500 / 3,089.1)) = 36.6 kg (3.30 liquid fuel), the capture 57.6 kg from the 208.4 kg left.

- Code: `FuelPlan.AsDesign`, `PerPhase`, `ForTrip` (`Core/Ksp/FuelPlan.cs`), `StageResult.Burned` (`StagingSimulation`); the Rocket pane (`MissionBuilderViewModel.RefuelText`); tested in `FuelPlanTests`
- Source: the rocket equation (Tsiolkovsky); KSP's resource densities and engine `PROPELLANT` ratios from the part data

### 7.5 A design carrying other vessels (stacks)

A mission step can be flown by a vessel with others aboard: a carrier with a relay on top, or a tug docked to a lander. The pushing vessel's design is checked with the others' mass added as payload. Each stage keeps its own effective exhaust speed, taken back out of the design's numbers, and the payload is added to both ends of the burn:

```
vₑ  = Δv_stage / ln(m_start / m_end)              (Isp·g₀ of the stage, from the design check)
Δv' = vₑ · ln((m_start + m_p) / (m_end + m_p))     (same stage, m_p tonnes aboard)
```

Worked example: a stage going from 10 t to 4 t at vₑ = 3,000 m/s gives 3,000 × ln 2.5 = **2,748.9 m/s** alone. With a 2 t relay aboard it gives 3,000 × ln(12 / 6) = **2,079.4 m/s**.

- Code: `StackDeltaV.WithPayload`; tested in `StackDeltaVTests`
- Source: [Tsiolkovsky rocket equation (Wikipedia)](https://en.wikipedia.org/wiki/Tsiolkovsky_rocket_equation), as in §7.1

## 8. Flights: following a plan and looking back

How far a flight has drifted from its plan, re-planning on the way, and reading back what a flight did. How the planner reads orbits from the save and the live game is in docs/SAVE-AND-LIVE-GAME.md.

### 8.1 Flying a plan: how far off it you are

The Flight pane keeps the orbit a plan starts from and its burns. Where the plan has the craft at time *t* is that start orbit with each of the craft's own burns before *t* applied in turn (§1.8, the same step the planner uses). Satellites' burns are left out, because they don't move the carrier. The drift is the straight-line distance between where the plan has the craft and where its real orbit (live from the game, SAVE-AND-LIVE-GAME.md (“Following the live game (kRPC)”)) has it:

```
planned(t) = start orbit, then each own burn with time ≤ t applied (Rendezvous.OrbitAfter)
drift(t)   = | r_real(t) − r_planned(t) |          (positions from Kepler's equation, §1.4)
Re-plan lights up when drift > 1 km
```

A burn flown a little early, late, long or short shows up as a drift that grows with time. Being late along the same orbit shows up straight away, as distance along the track.

Worked example: a craft on a 100 km circular Kerbin orbit (r = 700,000 m) that is 1 s behind where the plan has it:

1. v = √(3.5317×10¹² / 700,000) = **2,246.2 m/s**, so n = v / r = 0.0032088 rad/s
2. drift = 2r·sin(n·1 s / 2) = 2 × 700,000 × sin(0.0016044) = **2,246.2 m**: over 1 km, so Re-plan lights up

- Code: `Flight.PlannedOrbitAt`, `Flight.DriftM`, `FlightViewModel.DriftThresholdM`; tested in `FlightTests`
- Source: Curtis 4.6 (position from orbital elements), Kepler's equation (§1.4); burns applied as in §1.8

### 8.2 Re-planning a rendezvous

**Partway through a leg** (at least one of its burns flown, and the plane match behind you), Re-plan keeps the leg's steps and fixes only the rest. It doesn't start the leg over, because a fresh plan would throw away the phasing you've already flown and cost far more. The same re-plan runs **by itself after each burn**: 90 s after the burn's node time (about half a long burn comes after the node), once per burn, while connected. It only updates the flight. Nothing goes to KSP until you click send, and the status line says when the craft's old nodes need replacing (Send all burns).

1. Burns already flown stay. Burns still to come before the last one (a phasing orbit before the transfer) stay as planned, applied to the craft's **real** orbit.
2. **Before the transfer**, the transfer burn and the match-velocity burn are solved again (Lambert, §4.4) from where those burns leave the craft.
3. **On the coast after the transfer**, the miss is measured first: the craft's real path and the target's at the meeting time. Under 500 m, no correction is planned and only the match-velocity burn is updated for the real path (Δv = target's velocity − yours there). Otherwise a **course correction** is solved from the coast to the target, searched over the first half of what's left, at least two minutes from now. A speed error is cheapest to fix early, and a tilt late.
4. The burn time and the meeting may each move by up to 15% of the time left. **Pinning them would be a mistake.** A transfer is close to half an orbit, and at 180° Lambert's transfer plane is undefined: a 0.07° tilt left by a plane match turned the re-solved transfer into 608 m/s instead of 55 m/s. Searching the window (the porkchop refinement of §3.4) finds a slightly shorter or longer transfer that costs about what the original did. The meeting can't move past the next leg's first burn.
5. Within 2 minutes of the meeting there's nothing left to re-plan: fly the last part by eye (the Rendezvous pane's "Closing the last few kilometres").

A tilt alone barely matters on the coast. A sideways error at a half-orbit transfer moves the meeting by metres, because the two paths cross again exactly half an orbit on. That's why a pure normal error needs no correction.

Worked example — Kerbin, from an 80 km orbit to a craft at 150 km 60° ahead (transfer 55.1 m/s, match velocity 53.8 m/s):

| Flown badly | Without a fix | Re-plan |
|---|---|---|
| Transfer +1.5 prograde, +0.5 normal | passes 5 km from it | correction **3.0 m/s**, match 54.3 m/s, meeting 34 s sooner |
| Transfer +1.5 prograde, +4 normal, +0.5 radial | passes 5.5 km from it | correction **2.8 m/s**, match 54.3 m/s |
| Transfer flown exactly | passes 9 m from it | none, match 53.8 m/s |
| 3° plane match off by 3 m/s normal, 1 m/s radial | — | transfer **57.8 m/s** (was 55.1), match 56.2 m/s, meeting 27 s sooner |

- Code: `FlightReplan.RendezvousRest`, `Rendezvous.CheapestIntercept`, `FlightViewModel.ReplanAfterBurn`/`ReplanRest`; tested in `FlightReplanTests` (the table, row by row)
- Source: Lambert's problem (§4.4); midcourse corrections as a re-solved Lambert arc, Curtis 5.3

**When the leg hasn't started** (nothing flown yet, or the plane match still to come), Re-plan runs the whole Rendezvous planner (§4.1) again with the craft's real orbit as the start, from a few minutes after now (the lead time). If a plane crossing falls inside the lead, the flight's note says so (§4.2). On the Rendezvous pane, a plan that starts from the game's time counts its "in …" times from the game's time, not from the start after the lead. It plans for the targets whose arrival is still to come, on their current orbits. The planner picks the phasing and intercept again (the cheapest), so a choice made in the Rendezvous pane can change. That's intended: the old choice was for an orbit you're no longer on.

- Code: `FlightViewModel.ReplanRendezvousAsync`

### 8.3 The flight log: Δv a flight used

While connected and flying, the flight log reads the flown vessel twice a second over kRPC streams. The game pushes the values as they change, so reading them costs no calls. Each sample holds game time, MET, situation, stage, altitude, speeds, Ap/Pe, position, attitude, throttle, mass, thrust, the active engines' combined Isp, dynamic pressure, g-force and the warp rate. A flight is told apart from others of the same rocket by its launch time, game time − MET (two within 2 s are the same launch).

**Δv between two samples a and b** (masses in kg, thrust in N, Isp in s, g₀ = 9.80665 m/s²):

```
Engines off in both                         Δv = 0
Same stage, no mass gone                    Δv = 0                                  (engines only just lit or cut)
Same stage, mass drop ≤ 1.5 × burnable      Δv = g₀ · Isp · ln(m_a / m_b)          Isp = (Isp_a + Isp_b) / 2
Otherwise (staged, parts dropped)           Δv = (F_a/m_a + F_b/m_b) / 2 · (t_b − t_a)
burnable = (F_a + F_b) / 2 / (g₀ · Isp) · (t_b − t_a)       what the engines could have burned in the time
```

The rocket equation on the mass drop is exact however far apart the samples are, because fuel burned is the mass gone. That holds through physics warp and through a coast that recording thinned out. When parts come off, the mass drop isn't fuel, so the thrust ÷ mass average over the gap is used instead. That's rough over a long gap, but staging gaps are half a second.

**Thinning.** Burning, in the air (q > 1 Pa; standing still on the ground still reads a trace, about 10⁻⁷ Pa), or a change of stage, situation, body or mass: every sample is kept, and so is the one before. Coasting outside the air: one every 10 s of game time. On-rails warp (faster than ×4) skips physics and moves the craft along its orbit. kRPC doesn't refresh every reading in the same frame there, so a sample's time, MET and orbit can be from moments far apart (at ×1,000, one frame is 20 s). Samples on rails aren't kept: the last one before the warp is, and the stretch is worked out from the orbit (§8.5). A warp of a minute or more is noted with its length. The same skew is why the recorder tells the flown vessel by kRPC's object id, not by game time − MET, and only matches a flight by its launch time out of warp. A disconnect, a vessel switch or leaving the flight is noted with the time not recorded once the flight is picked up again. The flight is picked up by launch time, not name, since the player may have renamed the vessel meanwhile; of flights launched together, the one last recorded with that kRPC vessel wins, then the one of that name. The first two readings after a switch are skipped: the game is still putting the vessel together, and its mass can read wrong. Readings whose game time hasn't moved on (the game paused) are dropped.

**Stale orbit readings.** Streams opened while the game is putting a vessel back together (just after a quickload) can get the orbit it had for a moment then. That orbit is around Kerbin whatever the craft is really around, and it never moves again. Altitude, which kRPC always reads against the body the craft is really around, keeps going. So each reading out of on-rails warp and off the pad is checked. If either test fails, the reading is dropped and the streams are opened again (the flight carries on in the same log):

```
r_orbit    = a · (1 − e · cos E)     ellipse, E from M = E − e · sin E
           = a · (1 − e · cosh H)    hyperbola (a < 0), H from M = e · sinh H − H
r_altitude = R_body + altitude
stale if   |r_orbit − r_altitude| > 1 % × r_altitude
      or   game time moved on since the last reading and M didn't
```

Readings that follow the craft agree to within 0.02 % (checked against every recorded flight up to 2026-10-20). Physics moves M on every frame, so an M that hasn't changed while time has means the orbit is frozen. The first test alone would miss a frozen near-circular orbit around the right body.

Worked example (the Duna test flight, leaving Duna just after a quickload): the streams reopened against Kerbin (R = 600 km) with a = −17,712,187.5 m, e = 1.034836, M = 0.198958. Kepler gives H = 0.970324, so r_orbit = −17,712,187.5 × (1 − 1.034836 × cosh 0.970324) = **9,944.39 km**. The altitude, really against Duna, read 1,631.87 km, so r_altitude = 600 + 1,631.87 = **2,231.87 km**. That's 346 % off: stale. Ten seconds earlier, the right orbit around Duna (R = 320 km, a = −392,796.0 m, e = 2.055163, M = 3.853524) gave r_orbit = **1,941.97 km** against 320 + 1,621.97 = 1,941.97 km from the altitude.

**Separations.** KSP starts a vessel's MET again when it splits off another, so a satellite released in orbit has MET ≈ 0 and its own launch time. A log whose first sample has MET under 2 s is a launch only if it isn't in space (orbiting, sub-orbital or escaping). In space and under 60 s, it's noted as separated from another vessel.

**How a flight ends.** It ends when the save KSP last wrote, if written after the log's last sample, has no vessel launched when the flight was (the save's `lct`, within 2 s). One launched then counts if it has the log's name, or isn't debris (renamed), or is the only one launched then. The save's `met` can't be used for this: KSP only moves it on while the vessel is loaded, so for a vessel left behind while the player flew another and warped, Ut − met is days off. A gone flight is *Recovered* if it was last seen landed or splashed, and *Lost* otherwise. The flight being flown is never ended this way (recovering or losing it ends the recording first). If the game's time goes back before the launch, it's *Reverted*. If it goes back within the flight (a quickload), the samples after that point are dropped.

Worked example: a 10 t craft burns to 8 t on a 300 s engine making 200 kN:

1. Mass flow = 200,000 / (9.80665 × 300) = **67.98 kg/s**, so 2 t takes **29.4 s**
2. Δv = 9.80665 × 300 × ln(10 / 8) = **656.48 m/s**, the same from two samples 29.4 s apart as from sixty
3. Staging in the next half second (10 t → 4 t, thrust 200 → 50 kN): the mass drop would claim 2,696 m/s. Thrust ÷ mass gives (20 + 12.5) / 2 × 0.5 = **8.1 m/s**

- Code: `FlightLogMath.DeltaVBetween`, `FlightLogRecorder`, `FlightLogs.EndedIn` and `FlightLogs.OrbitStale` (`Core/Ksp/FlightLog.cs`), streamed by `LiveTelemetry`, run by `FlightRecorder`; tested in `FlightLogTests`
- Source: Tsiolkovsky rocket equation (§7.1); kRPC SpaceCenter API (`Vessel.Mass`, `Thrust`, `SpecificImpulse`, streams)

### 8.4 The flight report: ascent losses, burns and touchdowns

The Flight report works through a log's samples (§8.3). Each step's Δv is added to running totals: by burn, by stage (the stage firing at the step's start), and by the body the craft was around.

**Burns.** A burn is a run of samples with thrust. Two runs less than 3 s apart, around the same body, are one burn (a staging pause or a throttle blip). It counts the step into its first sample (throttling up) and the step out of its last (the engines seen off).

**Ascent losses.** The ascent runs from the launch to the first sample in orbit around the launch body. That's KSP's ORBITING, with periapsis above the air, so the circularization burn is included. Along the path, speed changes by thrust less drag less gravity's pull along it:

```
dv/dt = (F/m)·cos α − D/m − g·sin γ          α: thrust off the path, γ: climb angle
sin γ = vertical speed / orbital speed        g = μ / (R + h)²
gravity loss        = ∫ g·sin γ dt            (trapezoids between samples)
drag & steering     = Δv spent − (v_end − v_start) − gravity loss
```

Speeds are orbital, so the planet's spin that the pad already gives counts as speed you had, not speed gained. Drag isn't read from the game, so drag and steering (cos α < 1) come out together as what's left over. Max Q is the highest dynamic pressure on the way up.

**Touchdowns.** A touchdown is the first sample landed or splashed after flying. It shows the vertical and surface speeds from the sample before (the moment before contact). Its descent Δv is spent from the last sample in orbit around that body, or entering its sphere of influence, to touchdown.

**Ascent profile.** Altitude against distance along the ground from the pad, from latitude and longitude (haversine):

```
a = sin²(Δφ/2) + cos φ₁ · cos φ₂ · sin²(Δλ/2)
downrange = 2R · asin √a
```

Worked example: straight up from Kerbin's pad at 100 m/s for 2 s, then reaching 110 m/s:

1. g = 3.5316×10¹² / 600,000² = **9.81 m/s²**, sin γ = 1 throughout, so gravity loss = 9.81 × 2 = **19.62 m/s**
2. 10 t → 9.864 t on a 300 s engine: spent = 9.80665 × 300 × ln(10 / 9.864) = **40.29 m/s**
3. Gained 110 − 100 = 10 m/s, so drag & steering = 40.29 − 10 − 19.62 = **10.67 m/s**
4. 10° of longitude along Kerbin's equator: 2 × 600 km × asin(sin 5°) = **104.7 km** downrange

- Code: `FlightAnalysis.Analyze`, `FlightAnalysis.GravityAlongPath`, `FlightAnalysis.Downrange` (`Core/Ksp/FlightAnalysis.cs`), shown by `FlightReportViewModel`; tested in `FlightAnalysisTests`
- Source: equations of motion along the flight path, Curtis 11.2 (gravity and drag losses); haversine formula

### 8.5 Filling a warp from the orbit

On-rails warp moves the craft along its orbit with Kepler's equation. Nothing else acts on it: no thrust, no drag (KSP won't rails-warp in the air). So where the log has a gap, the path can be worked out exactly from the orbit recorded with the sample before it. Each sample keeps the orbit's semi-major axis a, eccentricity e and the mean anomaly M₀ at that moment. A gap over 30 s is filled with up to 200 points:

```
n = √(μ / |a|³)                       mean motion
M(t) = M₀ + n·(t − t₀)
ellipse:   M = E − e·sin E,    r = a·(1 − e·cos E)
hyperbola: M = e·sinh H − H,   r = a·(1 − e·cosh H)     (a < 0)
v = √(μ·(2/r − 1/a))                  vis-viva
altitude = r − R
```

A gap that crosses into another body's sphere of influence is filled forward from the sample before it, until r passes the old body's sphere. It's also filled back from the sample after it, on its orbit around the new body, until r passes that sphere. A gap where the mass changed (a burn while not recorded), or that starts or ends in the air or on the ground, is left empty. The charts draw the worked-out path dashed. A change of sphere of influence isn't a gap in the log: the recorder keeps the same flight and reads against the new body.

Worked example: a 100 km circular Kerbin orbit (a = 700,000 m, e = 0) warped through for 1,000 s is filled every 10 s at 100 km and √(3.5316×10¹² / 700,000) = **2,246.1 m/s**. On an ellipse with a = 1,000 km and e = 0.5, half an orbit (π·√(a³/μ) = **1,671.7 s**) after periapsis it's at a·(1 + e) = 1,500 km from the centre (900 km up), going √(μ·(2/1.5×10⁶ − 1/10⁶)) = **1,085.0 m/s**.

- Code: `FlightAnalysis.FillGaps`, `FlightAnalysis.Along` (`Core/Ksp/FlightAnalysis.cs`), `Kepler.SolveEccentricAnomaly`/`SolveHyperbolicAnomaly`; orbit read by `LiveTelemetry`; tested in `FlightAnalysisTests`
- Source: Kepler's equation and vis-viva, Curtis 3.4 and 3.5 (hyperbolic); KSP patched conics (on-rails orbits)

### 8.6 The flight map

Each sample also keeps which way its orbit faces (inclination i, ascending node Ω, argument of periapsis ω, as kRPC gives them, in the same frame as the save and the bodies' orbits). With a, e and the mean anomaly (§8.5), that's the whole orbit with the sample's time as its epoch. So the craft's position is Kepler's position on it (§1.4), relative to the body it's around. The map looks down on a body's equator: it draws x and y and drops z.

```
craft around B, map of B:      p = StateAt(sample's orbit, μ_B, t)
craft around moon M of B:      p = StateAt(M's orbit, μ_B, t) + StateAt(sample's orbit, μ_M, t)
```

A planet's map shows its moons' orbits, and each moon where it was when the craft entered and left its sphere of influence (with that sphere drawn round it). Stretches filled from the orbit (§8.5) are placed the same way and drawn dashed. Burning is orange, coasting blue. A moon's own map shows only the part of the flight around it.

Worked example: a sample on a circular equatorial 100 km Kerbin orbit (a = 700,000 m, e = 0, i = Ω = ω = 0) with mean anomaly 0 at t₀ is at (700 km, 0). 20 s later it has gone n·20 = √(3.5316×10¹² / 700,000³)·20 = **0.0642 rad** round, to (698.6 km, 44.9 km), still 700 km from the centre.

- Code: `FlightMap.Build`, `FlightMap.Views`, `FlightAnalysis.PositionAt` (`Core/Ksp/`), drawn by `FlightMapCanvas`; tested in `FlightMapTests` (a simulated Mun flyby with patched conics)
- Source: Curtis 4.6 (orbital elements to position); patched conics, Curtis 8.6

### 8.7 Ascent coach: what the climb did

The Flight report reads the climb to orbit (§8.4) sample by sample. Pitch is read against the local horizon (kRPC's surface frame). Logs from before 2026-10-15 read it against the planet's axes, which isn't a pitch, so for those the pitch figures are left out.

```
climb angle   γ = asin(vertical speed / surface speed)        (prograde, over the ground; from 50 m/s up)
off prograde  δ = pitch − γ                                   (+ above prograde: turning slower than the path)
steering loss = ∫ (F/m)·(1 − cos δ) dt                         (thrust not along the path)
drag loss     = drag & steering (§8.4) − steering loss         (never below 0)
launch TWR    = F / (m · g₀),  g₀ = μ / R²                     (first sample with thrust)
```

Rules of thumb for Kerbin-like climbs, with the figure each one is judged on:

| Advice | Judged on | Good | Called out |
|---|---|---|---|
| Launch TWR | F/(m·g₀) on the pad | 1.25–2.2 | below 1.25 (gravity loss), above 2.2 (drag) |
| Turn start | surface speed when pitch first < 85° | 20–120 m/s | over 120 m/s late, under 20 m/s early |
| 45° | altitude when pitch first ≤ 45° | 5–15 km | over 15 km late, under 5 km early |
| Prograde | mean δ while q ≥ 1 kPa | within ±3° | above (+) or below (−) prograde |
| Max Q | highest q on the way up | ≤ 25 kPa | over 25 kPa: too fast low down |

Worked example: 10° off prograde at a thrust acceleration of 20 m/s² for 10 s costs 20 × (1 − cos 10°) × 10 = **3.04 m/s**.

- Code: `AscentCoach.Diagnose`, `AscentCoach.ProgradePitch` (`Core/Ksp/AscentCoach.cs`); tested in `AscentCoachTests`
- Source: flight path angle and the gravity, drag and steering losses of an ascent, Curtis 11.2 (as §8.4)

### 8.8 Ascent coach: the best climb for this rocket

The climb is flown again in a model fitted to the flight, with other steering. The model is 2D, over the equator, eastward, on a turning planet, in the frame that doesn't turn, stepped every 0.1 s:

```
a = −μ/r² r̂  +  (F/m) n̂  −  (q · A(v_air) / m) v̂_air          q = ½ ρ v_air²,  v_air = v − ω × r
```

- **Fuel.** The engines burn fuel at the rate they did (KSP engines burn at a fixed rate; only thrust changes with Isp). So the model follows the flight's mass and fuel flow against **burn time**, staging where the flight did: ṁ = F/(Isp·g₀) from each sample.
- **Thrust** = ṁ · g₀ · Isp(p). Isp against pressure is a straight line fitted per stage to what the flight saw (constant if a stage only flew in vacuum).
- **Air density** per atm of pressure, from the flight: ρ = 2q/v², in 5 km bands.
- **Drag area** A, from the flight, in the frame that doesn't turn, where only thrust, drag and gravity act. Along the orbital velocity:
  ```
  dv/dt = (F cos τ − D cos β)/m − g · v_vertical/v      ⇒   D = (F cos τ − m (dv/dt + g · v_vertical/v)) / cos β
  A = Σ D / Σ q   per 100 m/s band of air speed (q ≥ 1 kPa; bands with too little air take the nearest)
  ```
  β is between the airflow and the orbital velocity (they differ by the planet's spin, eastward). τ is between the nose and the orbital velocity. Without a usable pitch the nose is taken as along the path, so steering is counted with drag. Fast bands are flown high, where q is small, so their fit is mostly noise. KSP's drag falls past Mach 1 but not to nothing, so no band is taken below 40 % of the largest subsonic one (100–400 m/s).
- **Fuel past the recording.** The recording only shows fuel burned up to orbit. A climb flown differently may need a little more, so past it the last stage keeps burning at its last rate, for up to 50 % more burn time.
- **Pitch programs.** Straight up to a speed v₀, then pitch = 90° · (1 − f^k), with f the share of the climb from there to an altitude H, level after it. In thick air (q ≥ 1 kPa) the nose is kept within 5° of prograde, since a real rocket flips further off. Each program burns until the apoapsis is the flown one, coasts to it, then burns level until the periapsis is the flown one. A grid of v₀ (30–140 m/s), H (20–80 km) and k (0.3–1.2) is tried, then a finer one round the best.
- **Calibration.** The flown pitch, against burn time, is flown through the same model too. Gain = replay − best, so the model's own error (drag, Isp) mostly cancels. Best for this rocket ≈ flown − gain. The replay's difference from the real flight is shown as the model check. Without a usable pitch there's no replay, and the gain is the real flight − best, marked rough.

Checked against a rocket whose drag area (1.5 m²) and engines are known: the fit finds 1.50 m², and the replay comes within 0.8 % of the flown Δv (3,310 against 3,286 m/s).

- Code: `AscentSimulator.For`, `AscentSimulator.Fly`, `AscentSimulator.Optimize` (`Core/Ksp/AscentSimulator.cs`), shown by `FlightReportViewModel`; tested in `AscentCoachTests` (a known rocket flown with plain physics)
- Source: equations of motion along the flight path, Curtis 11.2; KSP engines (fixed fuel flow, Isp against pressure), KSP wiki *Specific impulse*

### 8.9 Re-planning a trip: keep, cheapest or soonest

*Code: `CorrectionGoal` and `ReplanLimits` in `src/KspFlightPlanner.Core/`, `Hops.Correct`, `Hops.Down` and
`MissionFlights` (`MissionPlanContext.TripGoal`); the Flight pane's `ReplanTransferAsync`, `ReplanTripAsync`,
`ReplanMissionAsync` and `Offer`.*

Re-planning a transfer, a Go to trip, or a mission's trip step (from the craft's real orbit) plans three versions from
the craft's real orbit or path. For a mission, the versions differ only in the step being flown; the steps after it follow
on from where each leaves the craft, and the window picked becomes the leg's window for the next re-plan:

- **Keep the plan.** Before leaving: the same launch window (§3.4). On the way: the course correction (§3.7) whose
  arrival is nearest the planned one, taking the cheapest of those within an hour of the nearest.
- **Cheapest.** Before leaving: the cheapest window from now. On the way: the correction with the least correction
  **plus capture** Δv, wherever it arrives.
- **Soonest.** Before leaving: the window arriving first that the craft's Δv allows. On the way: the earliest arrival whose
  correction plus capture is within 90 % of the craft's Δv (or 1.5 × the cheapest when that isn't known).

**The arrivals tried.** For each correction time (now, a quarter and half way there), Lambert's problem (§3.4) is solved
from the craft's path to where the destination will be at a set of arrival times: the natural closest approach, the
planned arrival, and that ±5, 10 and 20 % of the time left (for Soonest, down to −50 %). Each is fine-tuned to pass at
the right height (§3.7), and its capture at that periapsis is circular speed less the hyperbola's speed, from vis-viva
(§1.3). The goal then picks one, as above.

**When to ask.** The kept version is compared with the plan it replaces, counting only the burns still to fly: it's used
straight away when its Δv moves by no more than 100 m/s, its next burn by no more than an hour, and its arrival by no more
than an hour or 1 % of the time left to it, whichever is more (both limits can be changed in the Flight pane). Otherwise
the three versions are shown, with their differences, to pick from; two within 10 m/s and an hour of each other show as
one.

*Worked example (from the tests).* A Kerbin → Moho ejection flown 40 m/s hot. Planned again on the way out: keeping the
plan and the cheapest are the same, 3,855 m/s (correction 8.8 h on, arriving after 43.6 days); the soonest is 4,934 m/s
and arrives after 20.5 days. The Δv moved by over 100 m/s from the plan, so the pane shows "Keep the plan · cheapest" and
"Soonest arrival" to pick from.

- Source: Lambert's problem as in §3.4 (Curtis ch. 5); vis-viva as in §1.3

## 9. Aerobraking

Dip the periapsis into a planet's air and drag slows the craft at the bottom of each orbit. Each pass takes speed off where the craft is fastest, so the apoapsis comes down while the periapsis stays put (it drops a little). Speed taken off for free is Δv not burned. The **Aerobraking** pane (inputs on its left) shows what each pass does, and can pick the periapsis (§9.3).

### 9.1 Air density and temperature with height

Pressure P(h) comes from the body's table (§1.7): the wiki's, or your bake's every 1 km where it agrees with the wiki. Density needs a temperature too. Wherever the table also gives a density, the ideal gas law gives the temperature there:

  T = P·M / (ρ·R)

with M the air's molar mass (kg/mol) and R = 8.314462618 J/(mol·K). Between those heights T is a straight line; above and below the last one it stays flat. With no densities at all, the air is taken as one temperature that fits the scale height H: T = H·g·M / R. Then everywhere:

  ρ(h) = P(h)·M / (R·T(h)),  speed of sound a = √(γ·R·T / M)

Why not just read the density off the table? The wiki rounds it to three decimals, so above about 45 km on Kerbin it reads 0.000. Pressure keeps its digits, so ρ from P and T stays good all the way up.

Worked example, Kerbin at 45 km from a bake: P = 36.07 Pa, ρ = 4.802×10⁻⁴ kg/m³, M = 0.0289644 kg/mol:

1. T = 36.07 × 0.0289644 / (4.802×10⁻⁴ × 8.3145) = **262 K**
2. a = √(1.4 × 8.3145 × 262 / 0.0289644) = **324 m/s**, so a craft at 3,250 m/s is doing Mach 10

The bake's density is the game's air at its standard temperature. KSP warms the air by day and towards the equator, which changes density by a few percent; that isn't modelled.

- Code: `AirModel` (`Aerobraking.cs`); tested in `AerobrakingTests.Air_density_comes_from_pressure_and_temperature`
- Source: ideal gas law; values from your KSP bake or the KSP wiki

### 9.2 Pass by pass

Each pass is stepped through, not estimated:

1. **Into the air.** On the orbit coming in (periapsis r_p, energy ε = v²/2 − μ/r), find where r = R + the top of the air on the way down: v_p = √(2(ε + μ/r_p)), h = r_p·v_p, p = h²/μ, e = p/r_p − 1, cos ν = (p/r − 1)/e (§1.3, §1.5). Energy covers both a closed orbit (ε = −μ/(r_a + r_p)) and arriving from far away (ε = v∞²/2).
2. **Through the air.** Fourth-order Runge–Kutta in the orbit's plane, 0.5 s steps, with gravity −μr/|r|³ and drag F/m against the velocity through the air. The air turns with the planet: its velocity is ω × r with ω = 2π/(rotation period) × cos(inclination). Going round with the spin (0°), the air meets the craft about 175 m/s slower at Kerbin's surface speed than going against it (180°).
3. **Out.** When r reaches the top of the air going up, the orbit is read off the position and velocity (§1.5). If it's still escaping, that's the end. If it never climbs back out, it **comes down**.
4. **Again.** The next pass starts from the new periapsis and apoapsis, one orbital period later.

The table shows each pass: speed lost (drag × time step, summed), the peak drag in g, the lowest point, and the orbit after. The heights table runs the same arrival dipping to 45%–93% of the air's height (30–65 km on Kerbin).

**Check: one light pass.** With little drag, ln(v_in/v_out) ≈ (drag area / 2m) × ∫ρ ds. For air thinning by e every H, the column of air along the path near periapsis is ∫ρ ds ≈ ρ_p √(2π r_p H (1+e)/e). For a 100 t craft with 10 m² of drag at 50 km, coming from the Mun's distance with no spin, H = 5,699 m and the column is 43.28 kg/m²: the estimate is 6.94 m/s. Stepped through it's **6.72 m/s**, 3% under; the estimate treats the air as exactly exponential and the path as a parabola.

Worked example: back from the Mun to Kerbin (apoapsis 11,400 km), periapsis 35 km, 79 t, a drag area of 32 m² (about the MunLink shuttle's), wiki air, going round with the spin (μ = 3.5316×10¹² m³/s², R = 600 km):

1. Speed at periapsis: r_p = 635,000 m, r_a = 12,000,000 m: v_p = √(μ(2/r_p − 2/(r_p + r_a))) = **3,250 m/s**
2. Pass 1 takes off **334 m/s**. By hand, 2,916 m/s at 635 km gives a = 1/(2/r − v²/μ) = 1,348 km and an apoapsis of 2a − r_p − R = 1,461 km. Stepped through (the periapsis drops to 34.1 km) it's **1,466 km**, with the next pass 1.46 h later. Peak drag 0.45 g
3. Pass 2 takes off **521 m/s**: apoapsis **95 km**, periapsis 17.5 km
4. Pass 3 **comes down**

So you'd stop after pass 1 at 1,466 km, or after pass 2 burn at apoapsis to lift the periapsis out of the air. Each pass bites harder than the one before: the orbit gets rounder, so more of it is spent in the air.

What it leaves out: lift (a winged craft that pitches up can change a pass a lot), the day and night swing in the air (§9.1), heating, and the periapsis not being over the equator (the pass is flat in the orbit's plane, so the air moves at the equator's speed).

- Code: `Aerobraking.Plan`, `Aerobraking.Sweep`, `AerobrakingViewModel`; tested in `AerobrakingTests` (`Without_drag_the_orbit_comes_out_unchanged`, `Light_pass_matches_the_exponential_air_estimate`, `Passes_lower_the_apoapsis_until_it_comes_down`, `Worked_example_mun_return_at_35_km`)
- Source: the light-pass estimate is the standard exponential-atmosphere result (e.g. Vinh, Busemann & Culp, *Hypersonic and Planetary Entry Flight Mechanics*); orbit formulas from Curtis (§1)

### 9.3 Choosing the periapsis

The Aerobraking pane can pick the periapsis for you. Every pick allows for the drag being **30% more** than worked out (`AerobrakeAims.DragMargin`): each pass, flown from the orbit the passes before it leave, must still come back out of the air with 30% more drag. It's checked pass by pass, not all at once, because you see each pass's real result and can nudge the periapsis at apoapsis before the next. Searches are by bisection to 50 m, then rounded to 0.1 km on the safe side.

- **Fewest passes:** the lowest periapsis whose first pass still comes back out with 30% more drag. The most speed off each pass. It stops after the last pass that's still safe, and a burn at apoapsis lifts the periapsis just out of the air (1 km above it).
- **Gentlest:** the highest periapsis that still brings the apoapsis down to a height you give (7× the air's height to start with: 490 km at Kerbin), within a number of passes you give (10), every pass safe. The least drag each pass. After the last pass, a burn at apoapsis lifts the periapsis just out of the air.
- **Target orbit:** for each number of passes n up to the most you allow, the periapsis whose pass n leaves the target's apoapsis, or, if that isn't safe, the lowest periapsis that is (stopping higher). Then the burns, by vis-viva (§1.3):
  - at apoapsis r_a after pass n, lift the periapsis from r_p to the target's r_p′: Δv = √(μ(2/r_a − 2/(r_a + r_p′))) − √(μ(2/r_a − 2/(r_a + r_p)))
  - if the passes stopped above the target's apoapsis r_a′, at the new periapsis bring it down: Δv = √(μ(2/r_p′ − 2/(r_p′ + r_a))) − √(μ(2/r_p′ − 2/(r_p′ + r_a′)))

  More passes save less and less, so the pick is the fewest passes whose burns come within 20 m/s (or 10%) of the least. A stop within 2% of the target's apoapsis radius counts as there. For comparison, **engines alone**: the same arrival with its periapsis at the target's, slowed there to the target's apoapsis: Δv = √(2(ε + μ/r_p′)) − √(μ(2/r_p′ − 2/(r_p′ + r_a′))).

Why stop short of a low target? Near the end the apoapsis falls off a cliff: in §9.2's example, pass 2 at 35 km leaves 95 km, and 30% more drag on that pass brings the craft down. Stopping a little higher and burning the rest is the safe trade.

Worked example: §9.2's craft (79 t, 32 m²) back from the Mun (apoapsis 11,400 km), into an 80 × 100 km orbit, at most 10 passes:

1. **Fewest passes:** periapsis **32.1 km**, stopping after the last pass that's safe
2. **Target orbit:** periapsis **42.8 km**, 7 passes down to an apoapsis of 202.3 km (periapsis then 38.0 km). Lower isn't safe on the last pass
3. At apoapsis, r_a = 802.3 km, r_p = 638.0 km → r_p′ = 680 km: √(μ(2/r_a − 2/1,482.3 km)) − √(μ(2/r_a − 2/1,440.3 km)) = 2,009.6 − 1,974.8 = **34.9 m/s**
4. At the new periapsis, r_a 802.3 km → r_a′ 700 km: 2,371.1 − 2,295.4 = **75.7 m/s**
5. 110.6 m/s in all. Engines alone: √(μ(2/680 km − 2/12,680 km)) − 2,295.4 = 3,135.3 − 2,295.4 = **839.9 m/s**, so aerobraking saves **729 m/s**
6. **Gentlest** down to 1,000 km within 10 passes: periapsis **47.2 km**, 10 passes

- Code: `AerobrakeAims.FewestPasses`, `Gentlest`, `TargetOrbit`, `SafeThrough`, `RaiseBurn`, `LowerBurn`, `EnginesOnly` (`AerobrakeAims.cs`); tested in `AerobrakingTests` (`Fewest_passes_is_the_lowest_that_survives_more_drag`, `Gentlest_is_the_highest_that_gets_down_in_time`, `Target_orbit_stops_where_it_is_safe_and_burns_the_rest`, `Target_orbit_high_enough_is_reached_by_the_passes`, `Burns_by_vis_viva`)
- Source: vis-viva (§1.3); the 30% margin is the planner's own allowance for the drag model not yet being checked against the game (ROCKETS-AND-MISSIONS.md (“A craft's drag from its parts”))

### 9.4 Flying it: following a pass and measuring the drag

Fly mode's **From here › Aerobrake** does §9.3 from the craft's live orbit, follows each pass from the game's readings (about twice a second), and measures the drag against the model.

**The next step.** From the orbit the craft is on (its periapsis, energy ε = −μ/2a and inclination), the aim picks the periapsis for the next pass, as in §9.3. With the passes still to fly, gentlest and target orbit stop once the apoapsis is within 2% of the goal's radius; every aim stops when no pass from here is safe with 30% more drag. Stopping means lifting the periapsis out of the air (the target's periapsis, or 1 km above the air), and for a target orbit not yet reached, a second burn at the new periapsis brings the apoapsis down (§9.3's two burns). A periapsis already within 300 m of the one wanted needs no burn.

**The burn that sets the periapsis.** At the next apoapsis when that comes before the next periapsis: the vis-viva burn of §1.3, which leaves the apoapsis where it is. On the way in (the apoapsis comes after the pass), a burn along the horizon two minutes from now. With flight-path angle γ (sin γ = r·v / |r||v|), the horizon is cos γ along prograde and −sin γ along radial-out, so the burn is (k cos γ, 0, −k sin γ) in node axes. k = −v cos γ stops all sideways motion (periapsis 0); more k raises the periapsis. The periapsis grows with k, so k is found by bisection, each try put through `Rendezvous.OrbitAfter`.

**The rest of a pass under way.** From the height h, orbital speed v and climb rate v_r the game shows: r = R + h, v_t = √(v² − v_r²), and the pass is stepped on from (r, 0, v_r, v_t) exactly as in §9.2. Re-run on every reading, this says where the craft leaves the air, on what orbit, or that it won't climb back out.

**Measuring the drag.** With the engines off only drag changes the orbital energy ε = v²/2 − μ/r. Between two readings the game's energy fell by Δε; the model says it should fall by the drag's pull times the speed along it:

  dε/dt = −a_d · (v·u)/|u|,  a_d = ½ρ|u|²·C_dA(Mach)/m,  u = v − ω×r (the speed through the air)

averaged over the two readings (trapezoid). Summed over the pass, the game's loss over the model's is the **drag factor**: 1 means the model is right, 1.25 means a quarter more drag. Readings more than 3 s apart, or with the engines on, are skipped (both sums skip the same ones). The factor counts once the model's loss passes 200 J/kg. The next step and the forecasts then use the model's drag times this factor, so after the first pass the predictions follow what the craft really does, while the 30% allowance stays on top. A new attitude starts the measuring again, since the drag is different.

Worked example: a 20 t craft with 16 m² of drag back from the Mun (apoapsis 11,400 km) into Kerbin's air at 45 km, where the "game" flies the pass with 25% more drag than the model:

1. Going in, the model says the pass leaves an apoapsis of **4,248 km**
2. Over the pass the game's readings lose **454,779 J/kg** of orbital energy; the model, over the same readings, **363,822 J/kg**
3. Drag factor 454,779 / 363,822 = **1.25**: the next pass is planned with 25% more drag
4. Speed off: the energy lost, as speed at the height it entered: **147 m/s** (the model alone: 117 m/s)
5. Moving the periapsis on the way in: from 300 km to 47.3 km, a third of the way down from the Mun's distance (true anomaly −120°), is **130 m/s** two minutes from now. It's cheaper the further out it's done.

- Code: `AerobrakeLive.Next`, `AerobrakeLive.SetPeriapsis`, `AerobrakeTracker` (`AerobrakeLive.cs`); `Aerobraking.Continue`, `Aerobraking.DragNow` (`Aerobraking.cs`); tested in `AerobrakingTests` (`A_pass_continued_from_partway_ends_where_the_whole_pass_does`, `Tracker_measures_how_strong_the_drag_really_was`, `Tracker_ignores_readings_with_the_engines_on`, `Periapsis_set_on_the_way_in_with_a_burn_along_the_horizon`, `Next_step_finishes_once_the_apoapsis_is_down_to_the_target`)
- Source: energy and vis-viva (§1.3); drag power from the drag equation (ROCKETS-AND-MISSIONS.md (“A craft's drag from its parts”))

### 9.5 Aerobraking at the end of a trip

**From here › Go to** with **Aerobrake there** ticked (shown for a destination with air) aims the trip's arrival at the periapsis for the first pass, instead of at a capture orbit. The orbit it arrives on depends a little on that periapsis, and the periapsis depends on the orbit, so it's done in two goes:

1. Plan the trip (§3.8) to a first guess in the air: 0.43 of the way up it, as the Transfer Planner's aerobrake arrival
2. Take the path it arrives on, as the destination sees it: its periapsis, energy ε = −μ/2a (positive arriving from far away) and inclination
3. Pick the first pass's periapsis from that path for the aim, attitude and craft (§9.3, as §9.4's next step). No safe first pass stops here
4. Plan the trip again to that periapsis (skipped when the guess was within 300 m). A periapsis in the air has no capture burn (§3.8)

Moving the periapsis by a few km changes the arrival energy very little, so one more go is enough. From there, inside the destination's sphere of influence, the Aerobrake action (§9.4) plans each pass after.

Worked example: a craft in a 50 km orbit of the Mun going to Kerbin, 8 t with a constant 4 m² of drag, aiming for fewest passes:

1. First guess: 0.43 × 70 km = **30.1 km**. It arrives on a path falling from about the Mun's height (apoapsis 9,000–12,500 km)
2. Fewest passes from that path, safe with 30% more drag: **33.3 km**
3. Planned again to 33.3 km: it arrives at **33.3 km** with no capture burn

The mass is the craft's now: the burns on the way use some fuel, so it arrives a little lighter and slows a little more each pass than planned, which the 30% allowance covers.

- Code: `FromHereViewModel.PlanTripAsync`, `AerobrakeFlyViewModel.StepFromAsync`; `AerobrakeOrbit.FromPath` (`Aerobraking.cs`); tested in `AerobrakingTests.Go_to_Kerbin_from_the_Mun_aims_the_arrival_at_the_first_pass`
- Source: §3.8, §9.3, §9.4

## 10. Background trips

A craft can fly a planned meeting on its own (From here › **Fly it in the background**): the planner's add-on in KSP changes the craft's orbit at each burn's time and burns its fuel, while the player flies something else or watches from the tracking station. The planner plans; the add-on only follows the plan, inside the game every frame. How the add-on flies a craft in physics, and the rules of station traffic, ports and crews, are in TRAFFIC-CONTROLLER.md (“How the numbers are worked out”).

### 10.1 Flying a burn without flying the craft

At a burn's time t_b the add-on reads the craft's position and velocity on its current orbit at t_b (in KSP's orbit frame, z to the body's north pole), adds the burn along the node axes of §1.8 and gives the craft the orbit through that point:

```
r, v       = the craft's orbit at t_b
prograde   = v / |v|
normal     = (r × v) / |r × v|
radial     = prograde × normal                         (outward)
v'         = v + Δv_pro · prograde + Δv_nrm · normal + Δv_rad · radial
new orbit  = the orbit through (r, v') around the same body, pinned to t_b (§1.5)
```

Pinning the new orbit to t_b, not to the moment it's applied, is what makes time warp harmless. At 100,000× one frame is about half an hour of game time, so the burn is usually applied after t_b, but KSP places the craft where the new orbit has it *now*: exactly where it would be had it burnt on time. Overdue burns are applied in order. Between burns KSP carries the craft along its orbit itself, through every change of sphere of influence.

Example: a burn planned for UT 4,240,000 that time warp first reaches at UT 4,241,800 is applied 1,800 s late; the craft's new orbit still starts from its position at 4,240,000, so it appears 1,800 s along the new orbit, not the old one.

At the meeting time t_m the craft is put on the target's own orbit, a safe distance d behind it: the same elements, with only the mean anomaly moved back by the time the target takes to cover d.

```
d   = clamp(2·(size_target + size_craft) + 50 m, 100 m, 180 m)    size = furthest part from the ship's origin
Δt  = d / |v_target(t_m)|
M₀' = M₀ − n·Δt                                                    n = the target's mean motion; every other element copied
```

Same size, shape and tilt mean the same period, so the gap holds for as long as both are on rails. (The first test instead gave the craft the target's velocity at a point d behind it: a slightly different orbit, whose gap swung by up to about 2·a·Δe ≈ 220 m every orbit and drifted about 47 m a Kerbin day.) The 180 m cap keeps the craft inside the 200 m at which KSP turns physics on for a ship near the one being flown, which docking needs.

The navball still shows a little target speed on the same orbit, about |v|·d / a: the two velocities point in slightly different directions while the distance stays the same.

First the add-on records how close the craft really came, |r_craft(t_m) − r_target(t_m)|, and the speed still to match, |v_craft(t_m) − v_target(t_m)|: the test's measure of how well KSP followed the plan. That speed is paid for in fuel (SURVEY.md (“What a pass maps”)) as the final approach.

Example: Kerb Station (a = 700,611 m, |v| = 2,245 m/s, T = 1,960.7 s, so n = 0.0032046 rad/s) and d = 109 m: Δt = 0.0486 s, M₀ moves back 0.000156 rad (0.0089°); the navball shows 2,245 × 109 / 700,611 = **0.35 m/s** while the gap stays 109 m. In the first test (2026-11-04) the craft came within **0 km at 0 m/s** of the planned meeting after a Mun-to-Kerbin trip of 5 burns: KSP flew the planner's patched conics as planned.

**Docking.** Once the player is near (both ships loaded, physics on, no time warp, for 2 s) the add-on picks the target's free port nearest the craft that one of the craft's free ports fits (same port size), turns the craft so its port faces that port (forward against forward, up along up), and moves it so the two port faces are half the ports' magnet reach apart (acquire range, about 0.5 m, so 0.25 m), at the target's velocity and with no spin. The ports' own magnets pull it in. If the craft's port hasn't docked within 10 s it's left there, to dock by hand. This is how Routine Mission Manager places its arrivals.

- Code: `RailsFlyer.DoBurn`, `.Arrive`, `.Dock`, `Ships.Axes`, `.SetOrbit`, `.FollowOrbit`, `.PickPorts`, `.PlaceForDocking` (mod/KspFlightPlanner.AddOns)
- Source: §1.5, §1.8; setting a ship's orbit by copying elements into its own orbit object follows HyperEdit; applying Δv at a time through `Orbit.UpdateFromStateVectors` follows Background Thrust (Phantomical, MIT); placing a ship at a port follows Routine Mission Manager (BSD-2)

### 10.2 The fuel a background burn uses

The add-on burns with one engine kind: of the craft's engines that have fuel on board (air-breathers left out), a kind that is lit before one that isn't, then the kind with the most thrust in all, at its vacuum Isp. An engine with two modes counts in the mode it's in, or in the other when it has no fuel for that one. The rocket equation turned round (§7.1) gives the propellant mass; the engine's propellant ratio (in units, as its config gives it) times each resource's density splits it:

```
m_fuel  = m₀ · (1 − e^(−Δv / (Isp · g₀)))                  g₀ = 9.80665 m/s²
units_i = m_fuel · ratio_i / Σ_j (ratio_j · density_j)
```

Each propellant is taken from every unlocked tank holding it, in proportion to what each holds. When a propellant runs short, every propellant is cut by the same share s = have_i / units_i (the smallest), and the craft gets only `Isp·g₀·ln(m₀ / (m₀ − s·m_fuel))`; the route then stops there.

Example: 20 t craft, a Terrier (Isp 345 s vacuum, LiquidFuel 0.9 : Oxidizer 1.1, both 0.005 t/unit), 300 m/s: Isp·g₀ = 3,383.3 m/s, m_fuel = 20 × (1 − e^(−0.08867)) = **1.697 t**; Σ ratio·density = 0.9 × 0.005 + 1.1 × 0.005 = 0.01 t, so **152.7 LiquidFuel** and **186.7 Oxidizer**. With only 100 LiquidFuel on board: s = 100 / 152.7 = 0.655, 1.111 t burnt, **193 m/s** of the 300.

**Enough fuel to get there.** A trip isn't started (and an off-course trip isn't planned again) unless the ship can make its whole Δv with a margin for real burns' losses and the braking in. The Δv in the tanks is as many full sets of the engine's propellants, in its ratio, as the scarcest one allows, burnt off the whole mass; for a route craft still docked, only its own parts count (the branch of the part tree hanging off its docking port).

```
sets   = min_i (units_i / ratio_i)
m_fuel = sets · Σ_i ratio_i · density_i
Δv_left = Isp · g₀ · ln(m₀ / (m₀ − m_fuel))
start only if  Δv_left ≥ 1.05 · Σ Δv_burns + 30 m/s
```

Example: the shuttle as it sits docked in Protogen (18.17 t, 518.6 LiquidFuel, 633.8 Oxidizer, a Skipper at 320 s): sets = min(518.6 / 0.9, 633.8 / 1.1) = 576.2, m_fuel = 576.2 × 2 × 0.005 = 5.762 t, Δv_left = 3,138.1 × ln(18.17 / 12.41) = **1,197 m/s**. The trip of 2026-11-06 came to about 1,300 m/s after its replans, so 1.05 × 1,300 + 30 = 1,395 m/s: it would have been refused, not run dry at its fourth burn.

- Code: `Ships.MainEngine`, `.RunningEngines`, `EngineChoice`, `Ships.Burn`, `.Mass`, `.DeltaVLeft`, `.DockedCraftParts`, `TrafficService.StartRoute` (mod/KspFlightPlanner.AddOns)
- Source: §7.1; engine and resource values from the game's own part configs

### 10.3 Staying on course, and planning again

The burns are flown open-loop: each is added to whatever orbit the craft is on at its time. On rails nothing else moves the craft, and the burns are applied exactly as the check below assumes, so a craft left alone stays on the plan. Only physics can move it: when it or its target is loaded and off rails (the player flying it or something within about 2 km), a thrust, RCS, an undocking or a bump goes unnoticed by the next burn, which then sends it somewhere else. So the add-on checks the rest of the plan:

- once when the trip starts (a plan that already misses isn't started), and
- after the craft or its target has been off rails: KSP's "gone off rails" event marks the trip *disturbed*, and it's checked once both are back on rails (or unloaded: the player left, or time warp packed them), or just before the next burn if the player is still there;
- right after every burn the physics flyer flies, and as soon as backing off a station ends (or is cut short by warp or the player leaving), while there's the most time to put it right.

A trip that's never disturbed is never checked again.

A check doesn't plan anything. It takes the craft's real orbit now, applies the burns still to come exactly as SURVEY.md (“Ore abundance, and what the scanners show”) will (all of them, at their times), carries it between them with KSP's own patched conics (the prediction the map view draws, through every change of sphere of influence), and compares it with the target at the meeting time:

```
gap   = |r_craft(t_m) − r_target(t_m)|
speed = |v_craft(t_m) − v_target(t_m)|
off course  when  gap > tolerance (1 km + 1 km per hour to the meeting, 5 km at most),  or  speed > 5 m/s,  or  it ends up round another body
```

Each stretch of the path is given its start and its end before KSP works out where it goes (the end one period on, or none on an escape path), as KSP's own solver does: KSP only counts meeting a moon between the two. With the end left at 0, no moon was ever met: the first trip from Kerbin to a station round the Mun (2026-11-06) was refused as "ends up round Kerbin", though the plan meets Mun Station within about 3 km. Leaving a moon never looks at the end, so trips the other way worked.

**A small miss is corrected, not replanned.** When the miss is under 100 km and nothing worse is wrong, the add-on first tries a *course correction*: a burn two minutes from now (or the next burn itself, when that's sooner than four minutes away), solved so that, flown as planned from there, the ship is at the target's position at the meeting time. Three unknowns (its prograde, normal and radial Δv) for the three components of the miss, by Newton's method:

```
g(Δv)  = r_ship(t_meet) − r_target(t_meet)            through KSP's own prediction, all burns applied
J      = [∂g/∂Δv_pro  ∂g/∂Δv_nrm  ∂g/∂Δv_rad]          each by nudging that one by 0.1 m/s
Δv    ← Δv − J⁻¹ · g(Δv)                              until |g| < 100 m (at most 10 steps, each at most 60 m/s)
```

Then the match at the meeting is set to the speed difference it really arrives with, in that moment's node axes. The burns and the meeting time stay as planned, so a trip keeps its schedule. It gives up (and the trip is replanned) when it doesn't converge, the correction would be over 60 m/s, or the fuel isn't there with the margin of SURVEY.md (“What a pass maps”). Nothing is planned in the add-on: it only tunes a burn against the prediction it already checks with. The prediction starts from the ship's position and velocity at the check's time (an orbit rebuilt from them), not a copy of its orbital elements, and is rebuilt once more a minute along before it coasts on (unless a burn comes first). On an escape path the trip is very sensitive: a burn stops with under 0.05 m/s left, and on the way out of the Mun those last few hundredths of a m/s are about 25 km at Kerbin, so the check rightly saw a 25 km miss after every escape burn, and the solver rightly found it needed only about 0.04 m/s. Added as a burn of its own, a correction that small stops before it starts (it's already under 0.05 m/s), so it was never flown and was added again and again (2026-11-06). Now a correction under 0.2 m/s is folded into the next planned burn instead (big enough to fly exactly), and only left alone when there's no burn left to fold it into; and the plan is checked again the moment a route craft moves into another body's sphere of influence, from where there's nothing left to predict across.

How far off counts as off course grows with the time to the meeting: 1 km within an hour of it, a kilometre more for each hour further, 5 km at most. Predicting hours ahead through KSP's orbits isn't steady to better than about a kilometre (the same moment came out 29 m and 1,092 m apart, 2026-11-06), and braking in puts the last of it right.

Off course, the trip pauses: no more burns, no parking, and time warp stops, KSP's own Warp to included (it would otherwise carry on to its goal while the planner plans, and a new plan's first burn two minutes out doesn't survive 100,000× warp). Warp stays off until the plan arrives, for up to 30 s, unless the trip is waiting for something warp brings (leaving a moon's pull); past 30 s the game says the planner isn't answering. The planner (while it's connected) asks the add-on every 3 s for paused trips, plans each again from where the craft really is with the same planning as From here › Go to… a craft (§4.6 when the craft is round another body, the rendezvous of §4 when it's round the target's), and sends the new plan, which replaces the old one and is checked like any other. A replan keeps the way of making the trip the player picked ("Meets soonest", "Balanced", "Cheapest"; matched by its last word, so "Meets soonest" finds "Balanced · meets soonest" too) when the ship's fuel covers it with the margin of SURVEY.md (“What a pass maps”); else it takes the cheapest that does, and the game says why ("Meets soonest needs 1,395 m/s with the margin and the shuttle has 1,197: took Cheapest"). When no way fits, it isn't replanned, and the game says how much it's short. Two cases come only from a craft caught mid-trip:

- **On a path out of another body** (leaving the Mun): nothing can be planned until it's out. The add-on stops time warp again when it reaches the next body, and the planner plans it then.
- **On a path out of the target's body** (coming in from another planet), **or on a stretched orbit round it** (apoapsis more than 1.5 × the target's, as on the way back from a moon): it's captured at periapsis straight into the target's plane and onto the meeting's phasing orbit, in one burn (§4.7). Planned straight from a stretched orbit, the cheapest meeting is an intercept that puts almost all the Δv into the match at the target: in the test of 2026-11-05, 17 + 120 + **845 m/s**, the last at the station, which a real burn can't fly safely (TRAFFIC-CONTROLLER.md (“The physics flyer: coming in to the station”)).

When it can't plan one (a periapsis in the air, say), the game says why, once, and the planner tries again 30 s later.

Example (the scale of a nudge): a craft beside Kerb Station's orbit (n = 0.0032046 rad/s) nudged 2 m/s prograde 1,000 s before the meeting drifts, by the Clohessy–Wiltshire equations,

```
along  y = (4/n)·Δv·sin(nt) − 3·Δv·t = 1,248.2 × 2 × (−0.06297) − 3 × 2 × 1,000 = −6,157 m
radial x = (2/n)·Δv·(1 − cos(nt))     = 624.1 × 2 × 1.99802                       =  2,494 m
gap      = √(6,157² + 2,494²) ≈ 6.6 km                                    (nt = 3.2046 rad)
```

so the check when it's back on rails calls it off course, well past the 1 km line.

- Code: `CourseCheck.Check`, `.CheckIfResting`, `TrafficScenario.OnVesselGoOffRails`, `RailsFlyer.Step`, `Ships.PredictMeeting`, `.PathAt`, `.Coast` (mod/KspFlightPlanner.AddOns); `RouteReplan.Plan` (Core); `RouteWatch` (App)
- Source: §1.5, §2.8, §4, §4.6; KSP's `PatchedConics.CalculatePatch`; Clohessy–Wiltshire equations (Curtis 7.4)

**Starting a trip.** A plan is checked in KSP's own prediction before it starts. Only a meeting predicted more than 50 km off, or not at all, is refused. A smaller miss is started and corrected at its first check: after backing off, after undocking on rails, or the next frame for a ship already free. Over days of flying across a change of sphere of influence, the planner's maths and KSP's drift a few km apart (Kerbin to the Mun came out 8.6 km off at 15.9 m/s, test of 2026-11-07), and that's what the corrections are for. Code: `TrafficService.StartRoute` (`StartMissM`).

### 10.4 Trips that end in an orbit

From here › Go to… a body (§3.8) can be flown in the background too. There's no craft to meet, so the planned orbit itself stands in for the target. The planner works out the orbit the trip leaves the craft on: the last leg's arrival path with the capture burn applied (`OrbitAfter`, §2). It sends that orbit as KSP's own seven elements (the save's ORBIT values, the same ones the add-on sends back for replans). The add-on rebuilds it as a KSP orbit round that body. The "meeting" is then the moment of the last burn, *t_c*, and the target's position is where that orbit puts the craft then:

```
gap   = |r_craft(t_c) − r_goal(t_c)|          the craft's path with every burn applied, the capture included
speed = |v_craft(t_c) − v_goal(t_c)|
```

Everything else is §10.3 unchanged: the check when it starts (refused over 50 km), after being disturbed and after each physics burn, and course corrections aimed at r_goal(t_c). The capture burn plays the part of the match at the meeting, so a correction re-solves it as the speed difference onto the planned orbit. On rails the capture is applied like any other burn. The physics flyer flies it as a real burn, centred on its time, not as braking in to a target (TRAFFIC-CONTROLLER.md (“The physics flyer: coming in to the station”)). Once the last burn is made, the trip is finished ("arrived in orbit"): no meeting, no port booking, no docking. The log says how the orbit came out against the plan (periapsis, apoapsis, inclination), and the pilots get the trip on their log as "from → Mun orbit".

After the last burn, only the orbit's shape matters, not where along it the craft is, so the gap isn't checked again. Small errors move the place along the orbit much faster than they change the shape. Off course with burns still to come, it pauses like a meeting and the planner plans it again (§10.3): as a meeting with the point on the planned orbit where the plan reached it, so the new plan lands on the same orbit at the same place (a relay's slot), and it goes on as the same trip.

Undocking at the start, the fuel margin of SURVEY.md (“What a pass maps”) and KSP's own prediction all apply as for a meeting. Two more checks before it starts:

- the planned orbit is closed (eccentricity under 1);
- its periapsis is above the air (or above the ground on an airless body). On rails nothing slows a ship in the air, and KSP removes a packed ship that goes too low. So a way of going that lets the air do the capture (no capture burn) isn't offered for the background at all.

Example: Kerbin 80 km → a 100 km orbit round the Mun (radius 200 km, μ = 6.5138398 × 10¹⁰ m³/s²). The goal orbit is round at r = 300 km, v = √(μ/r) = √(217,128) = 466.0 m/s, period 2π√(r³/μ) = 2π × 643.8 = 4,045 s. Suppose the capture comes out 0.1 m/s fast. The shape barely changes: Δa = 2a·Δv/v = 2 × 300,000 × 0.1 / 466 = 129 m. But by Clohessy–Wiltshire (§10.3) the place along the orbit drifts 3·Δv·t = 3 × 0.1 × 4,045 ≈ 1.2 km behind in one orbit. A position check would call that off course after one orbit, though the orbit is what was asked for. That's why there's no check after the last burn.

- Code: `TrafficService.StartOrbitRoute`, `.Start`, `Route.GoalOrbit`, `.EndsInOrbit`, `CourseCheck.GoalOf`, `.Check`, `RailsFlyer.ArriveInOrbit`, `PhysicsFlyer.Pilot.Plan`, `TrafficScenario.InOrbit` (mod/KspFlightPlanner.AddOns); `TripOption.FinalOrbit` (Core); `KspLink.StartBackgroundOrbitTripAsync`, `FromHereViewModel.FlyInBackgroundAsync` (App)
- Source: §2 (`OrbitAfter`), §3.8, §10.3; Clohessy–Wiltshire equations (Curtis 7.4)

## 11. Day and night

When the Sun sets on a landed craft, and how long an orbit spends in a body's shadow. The Power & Heat window and the Station window use these for the night a base or station has to last; the charge and heat sums are in POWER-AND-HEAT.md (“How the numbers are worked out”).

### 11.1 Night on the surface, and the next sunset

KSP keeps each body's solar day (its turn measured against the Sun) as `solarDayLength`. That is the synodic period (§3.2), S = P · Y / (Y − P), where P is the body's rotation and Y the year of the planet it belongs to. In the editor the base is taken at the equator, where night is S / 2.

For a landed craft the window uses where it really is. From the craft's latitude φ and the Sun's declination δ (both measured against the body's spin axis), the Sun's height e over the horizon follows the hour angle H, which turns once per solar day:

```
sin e  = sin φ · sin δ + cos φ · cos δ · cos H          (H = 0 at noon, negative in the morning)
sunset at  H = +H₀,  sunrise at  H = −H₀,   cos H₀ = −tan φ · tan δ
night  = S · (2π − 2H₀) / 2π
next change = (H₀ − H) · S / 2π  by day,   ((−H₀ − H) mod 2π) · S / 2π  by night
```

If |tan φ · tan δ| ≥ 1, the Sun never sets (or never rises) there. The spin axis is taken from the body's angular velocity, because KSP moves the ground at ω × r, so east is ω̂ × up.

Worked example (Minmus):

1. Minmus turns in P = 40,400 s, and Kerbin's year is Y = 9,203,545 s. S = 40,400 × 9,203,545 / 9,163,145 = **40,578 s**, so night at the equator is **20,289 s** (5 h 38 min)
2. At the equator (φ = 0), H₀ = 90° for any δ. At noon the Sun sets in 40,578 / 4 = **10,145 s**
3. At φ = 60° with the Sun 5° off Minmus's equator (it orbits at 6°): cos H₀ = −tan 60° · tan 5° = −0.1515, so H₀ = 98.72°. On the summer side, night is 40,578 × (360 − 197.43) / 360 = **18,324 s**

Terrain (a crater wall) and the planet eclipsing its moon aren't counted.

- Code: `Sunlight.Landed`, `.Turning`, `.SurfaceNight` (mod/KspFlightPlanner.AddOns/PowerHeat)
- Source: the hour-angle equation for the Sun's altitude ([Wikipedia: Solar zenith angle](https://en.wikipedia.org/wiki/Solar_zenith_angle), [Sunrise equation](https://en.wikipedia.org/wiki/Sunrise_equation)); synodic period (§3.2)

### 11.2 Night in orbit

In the editor and for unloaded craft, the night is the longest one at that altitude: the Sun in the orbit's plane, so the craft crosses the full shadow, a cylinder as wide as the body: t_night = T · asin(R / a) / π.

For a loaded craft the window steps along its real orbit, 720 steps a period, and finds where it next enters and leaves the shadow. A point p (from the body's centre) is in shadow when p · ŝ < 0 and |p − (p · ŝ) ŝ| < R, where ŝ points to the Sun. The Sun's direction is held for that orbit.

Worked example: a 30 km orbit round Minmus (R = 60,000 m, μ = 1.7658 × 10⁹ m³/s²): a = 90,000 m, T = 2π √(90,000³ / 1.7658 × 10⁹) = 4,037 s, and t_night = 4,037 × asin(60 / 90) / π = **938 s**.

- Code: `Sunlight.OrbitNight`, `.Orbiting` (mod/KspFlightPlanner.AddOns/PowerHeat)
- Source: cylindrical shadow model (Vallado, *Fundamentals of Astrodynamics and Applications*, the shadow algorithm); Kepler's equation for the times (§1.4)

## 12. Relay groups

### 12.1 How far apart relays in one orbit are

The Vessels pane's relay group page (VESSELS.md, "Relay groups") shows where each relay is round the shared orbit. Each
relay's position r and velocity v at the save's time come from its own orbit by Kepler's equation (§1.4). The first
relay's orbit sets the plane and the way round: n̂ = (r₁ × v₁) / |r₁ × v₁|. Every relay's angle from the first is then
measured in that plane, the way they fly:

```
θᵢ = atan2( n̂ · (r₁ × rᵢ),  r₁ · rᵢ )        (wrapped to 0–360°)
gap to the next = θ of the next one round − θᵢ   (the last one's gap runs back to the first: 360° − θ_last + θ_first)
```

The relays are sorted by θ, so the gaps add up to 360°. A relay slightly out of the plane is measured by where it
projects onto it. An even share is 360° / count. A gap more than 5° from that is marked.

Worked example: three relays in a 1,333 km circular orbit round Minmus, with mean anomalies 0, 4π/3 and 2π/3 at the same
epoch. In a circular orbit the angle round is the mean anomaly, so θ = 0°, 240° and 120°. Sorted: A 0°, C 120°, B 240°,
and every gap is **120°**, an even share of 360° / 3.

- Code: `RelayGroups.Spacing` (Core/Ksp); tested in `RelayGroupTests.Spacing_goes_round_the_orbit_the_way_they_fly`
- Source: signed angle between two vectors about an axis (atan2 of the triple product and the dot product), on the
  orbit's angular momentum vector h = r × v (Curtis, *Orbital Mechanics for Engineering Students*, §2.3–2.4)

### 12.2 How fast a relay drifts

Relays on rails only drift apart because their periods differ (RELAY-KEEPING.md, "Why relays drift"). Each relay's
period comes from its semi-major axis, T = 2π √(a³ / μ) (§1.2). Against the group's average period T̄, a relay with
period T gains 360° · (T̄ − T) / T̄ each of its own orbits, which is 360° · (T̄ − T) / (T̄ · T) a second. Times the
length of a day gives degrees a day: positive gains, negative loses. This is the same phasing rate as §5.3, taken against
the group's average rather than a target.

Worked example: three relays round Minmus (μ = 1.7658 × 10⁹ m³/s²), two at a = 417,709 m and one 59 m higher.
T = 2π √(417,709³ / 1.7658 × 10⁹) = **40,367 s**. The high one's period is longer by 1.5 × 59 / 417,709 × 40,367 =
**8.55 s**, so the average is 2.85 s above the low ones and 5.70 s below the high one. The high one drifts
360 × (−5.70) / (40,370 × 40,376) × 21,600 = **−0.027° a Kerbin day**, over the 0.01° limit, so the group is drifting.

- Code: `RelayGroups.Drift`, `.Status` (Core/Ksp); tested in `RelayGroupStatusTests`
- Source: Kepler's third law (Curtis §2.9); the phasing rate is the difference of the two mean motions, 2π/T

## 13. Asteroids

The asteroid report (ASTEROIDS.md) lists each asteroid's passes by Kerbin over the next year. KSP's map can miss an
encounter when the two orbits nearly match, so the passes are found by stepping both orbits instead.

### 13.1 When an asteroid passes a planet or moon

The asteroid orbits the Sun. Every hour for a year, its position and each body's come from Kepler's equation (§1.4); a
moon's is its planet's plus its own round the planet. The gap between the asteroid and the body is measured. Each hour where the gap is smaller than the hours either side is a pass. Between those two neighbours the
gap has one low point, which ternary search narrows to well under a second (60 rounds, each keeping two-thirds).
At that moment:

```
miss d = |r_asteroid − r_Kerbin|          (its closest, as if Kerbin had no gravity)
v∞     = |v_asteroid − v_Kerbin|          (its speed relative to Kerbin there: what it arrives with)
```

A pass closer than the body's sphere of influence (Kerbin's is 84,159 km, §1.6) is an encounter. A planet is only
checked when its nearest and farthest from the Sun, widened by its sphere, overlap the asteroid's; a moon only when its
planet is. Every encounter in the year is
listed; with none, the single closest pass is shown. An hour is short against a pass: at 200 m/s an asteroid takes
about 10 days to cross Kerbin's sphere.

- Code: `PassFinder.Passes`, and `Asteroids.Passes` for Kerbin's single closest (Core/Ksp); tested in
  `AsteroidTests.Finds_the_pass_of_an_object_a_little_ahead_of_kerbin_on_a_slightly_bigger_orbit` and
  `.The_pass_finder_finds_passes_by_moons_and_skips_planets_too_far_away`
- Source: Kepler's equation (Curtis §3.4); ternary search for the minimum of a unimodal function

### 13.2 How close gravity brings it

The miss distance d is the aim point of §3.9: how far the asteroid's straight path passes from Kerbin's centre. Gravity
bends the path in, so the real closest r_p is lower. §3.9 gives b = r_p · √(1 + 2μ / (r_p · v∞²)); squared, it's
r_p² + k·r_p − d² = 0 with k = 2μ / v∞², so:

```
r_p = ( −k + √(k² + 4d²) ) / 2         k = 2μ / v∞²
```

Below Kerbin's radius (600 km) it hits Kerbin.

Worked example: an asteroid aimed 26,208 km from Kerbin's centre at v∞ = 200 m/s (μ = 3.5316 × 10¹² m³/s²).
k = 2 × 3.5316 × 10¹² / 200² = 176,580 km. r_p = (−176,580 + √(176,580² + 4 × 26,208²)) / 2 = **3,808 km** from the
centre, 3,208 km up. Gravity has pulled it seven times closer than its straight path. At 20 km/s, k is only 17.7 km and
r_p is barely below d.

Checked in game (save Protogen, Year 1): TFF-207, 2,693 km up here against 2,805 km in KSP's map; KKU-354, 8,484 km
against 9,750 km, both on the right day.

- Code: `Asteroids.Periapsis` (Core/Ksp); tested in `AsteroidTests.Gravity_bends_a_flyby_closer_than_its_miss_distance`
- Source: Curtis §8.9 (the hyperbolic approach: aiming radius Δ = r_p √(1 + 2μ / (r_p v∞²)), solved here for r_p)

### 13.3 The burn that catches it

At its closest, the asteroid moves at the flyby's speed, from vis-viva (§1.3) with the energy v∞²/2 it arrives with. A
burn there slows it to the speed of a closed orbit with the same periapsis. The orbit chosen reaches out to half the
body's sphere of influence, r_a = r_SOI / 2, safely inside it:

```
v_flyby = √( v∞² + 2μ / r_p )
v_orbit = √( 2μ · r_a / (r_p · (r_p + r_a)) )
catch   = v_flyby − v_orbit
```

A pass into the ground or the air isn't given one: it would have to be pushed aside first.

Worked example: TFF-207 passes Kerbin at r_p = 3,293 km from its centre, v∞ = 185 m/s; r_a = 84,159 / 2 = 42,080 km.
v_flyby = √(185² + 2 × 3.5316 × 10¹² / 3,293,000) = 1,476.2 m/s; v_orbit = √(2 × 3.5316 × 10¹² × 42,080,000 /
(3,293,000 × 45,373,000)) = 1,410.4 m/s. The catch is **66 m/s**: a slow pass close in is cheap to catch.

This is the burn on the asteroid with the craft holding it. The craft's own burns onto its path aren't included.

- Code: `Asteroids.CaptureDv` (Core/Ksp); tested in `AsteroidTests.Catching_it_takes_the_flyby_speed_down_to_an_orbit_reaching_half_the_sphere`
- Source: vis-viva (Curtis §2.6); the capture burn at periapsis of an arrival hyperbola (Curtis §8.10)

### 13.4 Getting there, and catching it with the rock attached

**Reaching it.** From a circular orbit of radius r₁ to the asteroid at its closest, r_p: a Hohmann transfer up to r_p
(§2.1), then a burn at the top from the transfer's speed there up to the flyby speed, so the craft moves with the rock:

```
a       = (r₁ + r_p) / 2
leave   = √(μ (2/r₁ − 1/a)) − √(μ / r₁)
arrive  = √(μ (2/r_p − 1/a))
reach   = leave + (v_flyby − arrive)          v_flyby from §13.3
```

It's the best case: the orbit already in the plane of the pass, and the meeting at the pass's closest point. A plane
change, or meeting it earlier on its way in, costs more.

**Catching it with the rock.** The rocket equation (§7.1) with the rock's mass M added to both ends of each stage. A
stage's exhaust speed comes from its own vacuum Δv and masses, then:

```
v_e      = Δv_stage / ln(m_start / m_end)
Δv_rock  = v_e · ln((m_start + M) / (m_end + M))
```

The stages fly in order: the launch and the reach with the craft alone, then the catch with the rock. A stage split
between the two burns what the reach needs alone (m = m_start / e^(Δv/v_e)), then the rest with the rock. The heaviest
rock a craft can catch is found by halving between a mass it catches and one it doesn't.

Worked example: TFF-207 again, from an 80 km orbit (r₁ = 680 km) to r_p = 3,293 km: a = 1,986.5 km; leave =
√(3.5316 × 10¹² × (2/680,000 − 1/1,986,500)) − √(3.5316 × 10¹²/680,000) = 2,934.2 − 2,278.9 = 655.3 m/s; arrive =
√(3.5316 × 10¹² × (2/3,293,000 − 1/1,986,500)) = 605.9 m/s; reach = 655.3 + (1,476.2 − 605.9) = **1,525.6 m/s**. For the
catch, a 20 t tug, 10 t empty, Isp 345 s (v_e = 345 × 9.80665 = 3,383.3 m/s) has v_e · ln 2 = 2,345 m/s alone, but
holding a 500 t rock only 3,383.3 × ln(520/510) = **65.7 m/s**, just short of the 66 m/s catch: the heaviest it catches
is M with ln((20 + M)/(10 + M)) = 66/3,383.3, M = 497.6 t.

- Code: `AsteroidCapture.ReachDv`, `AsteroidCapture.Check` (Core/Ksp); tested in `AsteroidCaptureTests`
- Source: Hohmann transfer and vis-viva (Curtis §6.2, §2.6); [Tsiolkovsky rocket equation (Wikipedia)](https://en.wikipedia.org/wiki/Tsiolkovsky_rocket_equation)

## Sources

- Howard D. Curtis, *Orbital Mechanics for Engineering Students* (Elsevier) — the reference for most formulas here
- Bate, Mueller & White, *Fundamentals of Astrodynamics* (Dover) — alternative derivations
- [KSP wiki](https://wiki.kerbalspaceprogram.com) — body data (`<Body>/Param` pages), pressure tables, biomes and landmark coordinates (body pages, *List of easter eggs*), part data
- [Eric Meyer — Resonant Orbit Calculator](https://meyerweb.com/eric/ksp/resonant-orbits/) — body constants, resonant-orbit method (MIT License)
- [alexmoon — KSP Launch Window Planner](https://alexmoon.github.io/ksp/) — porkchop approach for KSP
- Wikipedia articles linked in each section
