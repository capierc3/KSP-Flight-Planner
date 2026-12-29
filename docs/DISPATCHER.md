# Dispatcher: automations

**Status (2026-12-27):** stages D-1 (Jobs), D-2 (runner), D-3 (trips) and D-4 (editor) are built on branch `dispatcher` (0.3.28). The fuel run has gone once round in the game, on rails: STOT-01 hauling fuel from Min Base to Min Station and back by itself. D-4, with the editor and *Clean up debris*, hasn't been tried in game yet.

The Dispatcher runs routine work. You build an **automation** from steps, tell it which step you're at, and press Run. It does each step, moves on when the step is done, and raises an **alert** when it can't.

## The three layers

| Layer | Question it answers | Example |
|---|---|---|
| **Dispatcher** | What's next? | "STOT-01 is full, so fly to Min Station" |
| **Job** | How is it done, and when is it finished? | *Dock*, *Unload fuel* |
| **Kerbal Resources** | Is someone here allowed to do it? | "*Unload fuel* needs an engineer on duty at Min Station" (a later rule) |

The Dispatcher doesn't know any crew rules. It asks for a Job, and Kerbal Resources (KR) says yes, or no with the reason. A new KR rule blocks an automation without the Dispatcher being changed.

**KR is asked inside the Job, not by the Dispatcher.** Pressing Fill in the Refueler by hand goes through the same check, so a rule can't be dodged by doing the work by hand.

**Words:** a **Job** is a piece of work (*Dock*). What KR calls a job today ("Traffic Controller") is a kerbal's **title**. The KR screens change to say "title" when the rules screen is built.

## Jobs

Jobs are rows in the planner's database, read by both the Dispatcher and KR (decided 2026-12-25). Automations and KR rules refer to a Job by its id.

| Table | A row is | Main columns |
|---|---|---|
| `jobs` | one Job | id, name, **action**, its settings, what it alerts on, built in or yours |
| `job_needs` | one KR rule for a Job | job, how many, trait or title, where (the place, the craft, the SOI), when (at the start, throughout), on or off |
| `automations` | one automation | name, repeats, asks before trips |
| `automation_steps` | one step | automation, order, job, craft, place, settings, conditions |

- **The action is the only part that's code.** It names the function that does the work: `refuel`, `rendezvous`, `land`, `sweep`… *Refuel STOT* and *Refuel crew bus* can be two rows with the same action and different settings and needs.
- **A new Job that uses an existing action is a new row, with no code.** Only a new kind of action needs code: one function in the add-on, registered under its name.
- **The Jobs below are built in,** added when the database is made. Your own Jobs, rules and automations belong to a KSP save, like the rest of the planner's data, and are kept when the database is rebuilt.

**The game gets a copy.** The add-on does the work and enforces the rules, but it runs inside KSP and doesn't open the planner's database. The app sends it the Jobs, rules and automations on connecting and after every change. The add-on keeps that copy in the KSP save, so the rules still hold with the planner closed. The database is the original: after a quickload brings back an older copy, the app sends the current one again. Only the **run state** (current step, trips done, alerts) belongs to the save alone.

The built-in Jobs:

| Job | You choose | Done when | Blocked when | KR rule |
|---|---|---|---|---|
| **Make fuel** (runs alongside a step) | base | never: it's watched | no drill running, no ore, converters off, too little power | none yet |
| **Refuel** | from, to: a ship on one side, a station or base on the other | *to a ship:* it's full, with the mono you set. *To a station or base:* the ship is down to what it keeps | no fuel arriving, the place is full, craft not there | none for now (later: engineer on duty at the place) |
| **Rendezvous** | craft, station or ship | docked | too little fuel, no free port | its burns and docking, as below |
| **Land at** | craft, base, a pad or any free one | standing on that pad | pad taken, too little fuel | none yet (as Lift off) |
| **Clean up debris** | craft with a klaw | one piece grabbed, its fuel taken, deorbited | too little fuel, the piece is gone | its burns, as below |
| **Lift off** | craft, orbit | in orbit | too heavy, too little fuel | none yet (surface legs skip controllers today) |
| **Make a burn** | — | burn made | nobody to upload it | Traffic Controller or pilot (*today's rule*) |
| **Dock** | craft, station | docked | no free port, too little mono | Traffic Controller or pilot (*today's rule*) |
| **Undock** | craft | clear of the station | no clearance | Traffic Controller (*today's rule*) |

*Refuel*, *Rendezvous*, *Land at* and *Clean up debris* are what an automation is built from. *Lift off*, *Make a burn*, *Dock* and *Undock* are parts of those trips, each checked by its own rule.

### KR rules

Rules are optional. A rule is a row in `job_needs`: **Job → who, where, when**. For example, once refueling has one:

```
Unload   →  1 × Engineer, on duty, at the place        through the whole Job
Dock     →  Traffic Controller at the station, or a pilot aboard        at clearance
```

- The answer is *yes, and who*, or *no, why, and what would fix it*: "Unload needs an engineer on duty at Min Station. Kabart Jetson is an engineer aboard, off duty."
- **Through the whole Job:** if the engineer goes off duty halfway, pumping pauses. It carries on when one is back.
- Today's traffic rules (`CrewRules`) stay as they are. The Dock, Undock and burn rules call them.
- **A Job with no rows in `job_needs` has no rule: anyone, or nobody, can do it.** Refuel starts that way, so the first fuel run needs no engineer. Adding the row later turns the rule on for every automation using the Job.

## The fuel run

Your seven points become four steps in a loop, since drilling and refining run alongside the fill:

| # | Step | Done when | Alerts |
|---|---|---|---|
| 1 | **Fill** STOT-01 on Min Base Pad 1. Alongside: **Make fuel** at Min Base | LF and Ox ≥ 99%, mono ≥ 70 | can't drill, no ore, no fuel flowing, short of power |
| 2 | **Fly** to Min Station and dock, *cheapest window* | docked | too little fuel, no free port, nobody to upload a burn |
| 3 | **Unload** to Min Station, keeping 400 m/s and 70 mono | down to what it keeps | Min Station full (says which fuel) |
| 4 | **Fly** back and land on Min Base Pad 1, *cheapest window* | standing on Pad 1 | pad taken, 400 m/s not enough |
| ↺ | Back to step 1 | | |

Checked against the Protogen save (2026-12-25), read only:

- **STOT-01 is a probe on Pad 1 and filling now**, so it would start at step 1. It holds 4,590 LF, 5,610 Ox and 640 mono when full.
- **400 m/s looks like enough to get back.** From Min Station's 29.5 km orbit a landing is roughly 205 m/s, and Traffic Control wants about 290 m/s with its margins. That's an estimate: step 4 is planned for real before STOT undocks.
- **A full fill takes about 5 hours** at the base's measured rate (0.28 ore/s, about 0.55 units of fuel/s). Its power runs the drills 82% of the time.
- **Min Station fills up on oxidizer first**, after about 3 trips. It has room for 16,500 Ox and 23,300 LF, and a trip brings roughly 5,000 and 4,100.
- **Neither engineer is on duty**: Stabur Gantry at Min Base, Kabart Jetson at Min Station. That doesn't matter for the first fuel run, which has no engineer rule.

## Building one

**New automation…** opens the editor. Give it a name, add Jobs, and pick each one's ship and places:

```
1  Refuel          From Min Base      To STOT-01        till full, with at least 70 mono
2  Rendezvous      Ship STOT-01       Target Min Station
3  Refuel          From STOT-01       To Min Station    the ship keeps 400 m/s and 70 mono
4  Land at         Ship STOT-01       Target Min Base Pad 1
```

The Jobs offered are the rows of the `jobs` table whose action an automation knows, so a Job added later is in the list with no change to the editor. A new step starts filled in with what most likely follows the one before it.

- **Go round again:** after the last step it goes back to the first. Off, it stops there.
- **One ship, one automation.** An automation isn't started while another running one has the same ship.
- **An unfinished one can be saved,** but not run.

### If and Otherwise

Each step is done **Always**, or by an If:

| Choice | The step is done |
|---|---|
| **If** | when it holds as its turn comes: the ship has over or under so much Δv or monopropellant, a pad is free, there's debris to clean up, the cargo tanks are over so many % full |
| **Under the same If** | when the If above it held |
| **Otherwise** | when the If above it didn't |

An If is asked once, when its turn comes, and its answer stands for the steps that hang on it, till it's asked again on the next round. That's the only branching there is. Debris clean-up that refuels itself:

```
1  If the ship has over 600 m/s    Clean up debris   Ship Street Sweeper
2  Otherwise                       Rendezvous        Ship Street Sweeper   Target Kerb Station
3  Otherwise                       Refuel            From Kerb Station     To Street Sweeper
```

**or** gives an If more than one thing to hold by: it holds when any of them does. Ifs aren't nested: each stands on its own, and in the editor the steps that hang on one are indented under it. A sweeper that goes to the station when it's low on monopropellant or full of cargo, and does everything there is to do while it's there:

```
1  Always                                       Clean up debris   Ship OST-02
2  If the ship has mono under 100               Rendezvous        Ship OST-02           Target Kerb Station
     or the cargo tanks are over 80% full
3    Under the same If                          Refuel            From Kerb Station     To OST-02         monopropellant, at least 360
4    Under the same If                          Refuel            From OST-02           To Kerb Station   cargo tanks; carry on if it's full
```

A Refuel with nothing to move is done at once.

A Refuel is done once the fuel is full and the monopropellant is at its "at least". So that has to be more than the number that sends the ship there, or it could leave with none taken on; the editor warns of it.

### What a Refuel moves

A Refuel moves every fuel, in or out of all the ship's tanks, unless the step says otherwise:

- **Move:** liquid fuel, oxidizer and monopropellant, ticked one by one.
- **Tanks:** all the ship's tanks, its **engine tanks** (all but the cargo tanks, monopropellant tanks included), or its **cargo tanks**, ticked on the ship's page ([VESSELS.md "Cargo tanks"](VESSELS.md#cargo-tanks)). The station's side is always its own tanks.
- **Till it's done:** a fill ends with each chosen fuel full, and the monopropellant at its "at least". Cargo tanks are filled and emptied whole, so they ask for no numbers.
- **Carry on if the station is full:** it hands over what there's room for and goes on. Off, it waits there and alerts.

**The cargo tanks are over X% full** goes by the fuel they have most of: once the oxidizer is full, no more comes in, however much room there is for liquid fuel.

A tug whose nuclear engines have liquid-only tanks, and that collects debris fuel in the others:

```
1  Always                          Clean up debris   Ship OST-02
2  If the ship has mono under 100  Rendezvous        Ship OST-02           Target Kerb Station
3  Under the same If               Refuel            From OST-02           To Kerb Station   cargo tanks; carry on if it's full
4  Under the same If               Refuel            From Kerb Station     To OST-02         liquid fuel and mono, engine tanks, at least 350 mono
```

With **carry on** and an If on the cargo together, a station that stays full is flown to again after every piece.

When no step's If holds, it waits and looks again. **We're here** does the step whatever its If says.

### The check

**Check it works** makes a base plan: it walks the steps twice round from where the ships are now, plans every trip as the Dispatcher would, and follows the fuel. Each step then says what it takes and leaves, or what's wrong ("STOT-01 has about 150 m/s by then and needs 287 with the margin"). **Run** does this first, and doesn't start one that can't work.

- Every way the Ifs could go is followed, with only just the fuel the If asks for. If that isn't enough for the step, it warns you to change the number.
- What depends on the time, such as a taken pad, a full station or no debris, isn't a problem: the step waits for it.
- Debris is picked afresh each round, so only the next piece can be planned.
- It goes by the save as last written, or the game while connected.

### Clean up debris

The whole sweep is one Job: go to a piece, grab it, take its fuel, push it down and climb back, as **Nearest debris** does. The piece is picked when the step begins, Δv weighed against waiting (an hour counts as 5 m/s). Only debris round the body the ship is at is looked at, so the Mun needs its own sweeper. With none there, the step waits.

### Where are we?

Each step has a **We're here** button. **Find it** looks at the craft and suggests the step. A step that can't be right shows as Blocked with the reason ("STOT-01 isn't docked at Min Station").

## Alerts

| Level | Meaning | What happens |
|---|---|---|
| **Note** | worth knowing | logged |
| **Warning** | working, but slowly or not for long | shown in the app |
| **Blocked** | it can't go on | shown in the app and in KSP, stops time warp (a setting) |

An alert says what's wrong, what would fix it, and since when. It's raised once and clears itself when the cause goes, and the automation then carries on. If retrying could be unsafe (a craft lost, a landing off the pad), it waits for you to press **Carry on**.

**Your own words.** A step's **Alert** box replaces the Job's own alert when that step stops: "Min Base not able to refuel STOT-01, please advise". What was wrong is then shown under it. Left empty, it's the Job, the automation and what's wrong: "Refuel alert: Min fuel run - Min Base has no more ore". Notes, and a trip waiting for your go-ahead, keep their own text.

**Clearing.** ✕ on an alert, or **Clear all**, hides it in the Dispatcher and the Overview. It only hides it: a blocked step stays blocked, and *We're here* on it tries again. A cleared alert shows again when it gets worse, when it goes away and comes back more than 6 h later, or when you press Run, Find it, We're here or Carry on and it still holds. A question, such as a trip waiting for your go-ahead, can't be cleared. The Overview's alerts about missions are cleared the same way, and **Show cleared** there brings back the ones that still hold.

KSP doesn't run a base nobody is near. Drill and ore alerts then go by the last visit, and say so.

## Who does what

| App | Add-on |
|---|---|
| The Jobs, rules and automations (database), and editing them | Keeps a copy to run from, and the current step, **in the KSP save**, so a quickload goes back to the right step |
| Planning trips (cheapest window) | Works out when a step is done or blocked, loaded or not |
| Showing steps, alerts and the log | Asks KR, starts and stops pumping, flies the trips |

At a trip step the add-on asks the app for a plan, as off-course trips do today (`ReplanRequests`). With the app closed, pumping still finishes. The next trip waits, with an alert to open the planner.

Each request carries the automation, the step and a run number. A plan that arrives after a quickload, or twice, is refused instead of flown.

### A step's states

`Waiting` (for its start condition) → `Needs a plan` (trips) → `Working` → `Done`. `Blocked` and `Paused` can happen at any point and go back to where they were. **Pause** never stops a craft in flight: the trip finishes, and the next step isn't started.

## What has to be fixed first

Found in the current code. The loop would go wrong without these:

1. **One pump per station.** Starting a second one silently replaces the first (`RefuelerScenario.Start`). **Fixed in D-1.** STSF-01 is filling at Min Station now, and STOT's unload would cancel it. → One per craft.
2. **How pumping ended is only a sentence.** "Done: empty or the station's tanks are full" is one message for a finished step and a blocked one. → A proper result: *full*, *kept level reached*, *station full*, *nothing left to give*, *craft gone*. **Done in D-1:** `PumpResult`, kept in the save per craft.
3. **Unloading can go past 400 m/s under time warp.** It checks Δv once per 60 s of pumping. At 5 kg/s that's 300 kg, about 80 m/s for a nearly empty STOT. That could leave it unable to land. → Work out the last slice exactly. **Done in D-1:** `PumpMath.Unload`.
4. **Trip planning lives inside the From here pane.** → Move lift-off-and-meet and landing plans to a service that both use. **Done in D-3:** `LiftOffs` (both use it) and `TripDesk`.
5. **A base only reports "works" or not.** → The reason: no drill on, no ore here, converters off, no power. **Done in D-1:** `BaseHealth`, as last seen with the base loaded.
6. **A taken pad isn't a failure today.** The craft lands 35 m beside it, where the fuel line can't reach. → Check the pad before leaving the station. *Landed* only counts on a pad. **Done in D-3:** any free pad of the base will do; one another craft is coming in to counts as taken.
7. **Docking changes a craft's id.** → Follow STOT by one of its own parts, not by name or id. **Done in D-2.**
8. **Departure approval can only be answered in KSP.** → Show and answer it in the Dispatcher. **Done in D-3.**

## Build stages

Each is tried in game before the next. Own branch `dispatcher` off `release/0.4.0`, starting at 0.3.28.

| Stage | What | You can then |
|---|---|---|
| **D-1 Jobs** | The four tables with the built-in Jobs, sending them to the game, the KR check (no rule for refueling), fixes 1, 2, 3 and 5 | Pump two craft at one station, with nobody on duty |
| **D-2 Runner** | Steps, current step and alerts in the add-on. A simple Dispatcher pane with the fuel run ready made: pick the ships, *We're here*, Run, Pause | Run the Fill and Unload steps, with alerts. Trips are started by hand, and it notices when they're done |
| **D-3 Trips** | Fixes 4, 6, 7 and 8, plans on request, and *Ask me before each trip* (a choice, off at first) | **Run the whole loop** |
| **D-4 Editor** | Build an automation from Jobs, If and Otherwise, your own alert text, the check, and *Clean up debris* | Build a different run, such as a debris clean-up, without code |
| **D-5 Log and more Jobs** | Traffic log, station shuttles as a Job, maybe *Grab*, *Deorbit* and *Release* apart | Move the rest of the daily work over |
| **D-6 Jobs and rules in the UI** | Screens over `jobs` and `job_needs`: editing rules, and making your own Jobs | Say who a Job needs, and automations follow |

**D-6 is only screens.** The tables and the checks are there from D-1, so a Job or rule made in the UI works in automations straight away. Later, a Job could also chain several actions: "Tanker turnaround" as Unload, then Fill mono.

## Decisions to confirm

- **400 m/s and 70 mono are what STOT keeps**, not what it hands over.
- **Station full:** STOT stays docked, alerts, and carries on unloading as room appears. The other way is to fly back with what's left.
- **One engineer can cover any number of pumps** at their post until KR has workloads.

## Code

| Where | What |
|---|---|
| `src/KspFlightPlanner.Data` | The four tables, the built-in rows (`JobSeeder`), `JobRepository`, `AutomationRepository`; yours added to the tables a rebuild keeps |
| `mod/…/Jobs/` (new) | The copy of the Jobs, the actions by name, requests and results |
| `mod/…/KerbinResources/JobRules.cs` (new) | Checks a Job's needs, and says yes or no |
| `mod/…/Dispatcher/` (new) | `DispatcherScenario` (state in the save), the runner, conditions, `PlannerDispatcher` for kRPC |
| `src/KspFlightPlanner.Core/Dispatch/` (new) | Automations, steps, conditions and their checks |
| `src/KspFlightPlanner.App` | `TripDesk` (planning, out of From here), `DispatchWatch` (answers plan requests), the Dispatcher pane |

### Built in D-1

- **Tables:** `jobs`, `job_needs`, `automations`, `automation_steps`. The built-in rows (`BuiltInJobs`) carry no save. Dock, Undock and Make a burn have a row marked *checked by traffic*: it's there to be read, and `CrewRules` still does the checking.
- **Sending (`JobSync`):** every 5 s while connected the app asks the game for its copy's stamp (a hash of the lines), and sends the Jobs when it differs from its own. That covers connecting, a change in the app and a quickload. Nothing is sent until the game is known to be playing the chosen save. Automations are sent from D-2, when something runs them.
- **In the game (`JobsScenario`):** the copy is kept in the save. kRPC `PlannerJobs`: `Stamp()`, `SetJobs(stamp, lines)`, `WhyNot(job, vesselId, craft)`.
- **The check (`JobDesk`, `JobRules`):** a pump asks before it starts and every 2 s while it runs. If a *throughout* rule stops being met it waits, no fuel moves for that time, and it carries on when someone is back on duty.
- **Before the planner has connected once** the game has no copy, so no Job has a rule.

The runner's step logic and the unload sums work from plain numbers, so they're also built into the test project, as `PadFill` is.

### Built in D-2 and D-3

| Where | What |
|---|---|
| `mod/…/Dispatcher/RunLogic.cs` | What a step needs next, from what's seen in the game. Free of KSP, so it's tested (`DispatcherTests`) |
| `mod/…/Dispatcher/DispatcherScenario.cs` | Looks at each running automation every second, starts and stops the pump, keeps the run in the save, tells the alerts |
| `mod/…/Dispatcher/DispatcherService.cs` | kRPC `PlannerDispatcher`: status, buttons, trip requests |
| `Core/Dispatch/TripDesk.cs`, `Core/LiftOffs.cs` | The cheapest trip that fits the fuel (`TripDeskTests`) |
| `App/Services/DispatchWatch.cs` | Reads the status every 2 s, plans the trips asked for and hands them to Traffic Control |
| `App/…/DispatcherViewModel.cs`, `DispatcherView.xaml` | The pane in Mission Control |

How it behaves:

- **A step is judged by what's there,** not by what was started. A trip or fill done by hand counts, and *We're here* on a step that can't be right shows as Blocked with where the craft is.
- **Trips.** Time warp stops when a trip step begins, so its window isn't missed. The planner starts the trip as *Fly it in the background* does, so from then on it's a Traffic Control flight like any other. With *Ask me before each trip* on (off unless ticked), the planner's trip is shown and waits for **Fly it in the background**, which plans it again from then. The planner has to be open and connected for a trip to be planned, and for the meeting after a lift-off.
- **Cheapest.** A lift-off up to 10 m/s dearer is taken if it's sooner. Trips must fit the fuel with the margins From here uses; a climb counts 15% over the map's figure.
- **Retries.** A pump that ended short (station full, base empty) is tried again every 10 minutes of game time. A trip that couldn't be planned or started is tried again every minute of real time. A pump stopped by hand, a stopped trip and a landing off the pad wait for you.
- **An alert that comes and goes** within a day (6 h) is told once.
- **No fuel for an hour** of game time while filling is Blocked, whatever the base says.
- **Same body only:** the base and the station have to be round the same body for now.

### How long it takes

Each step shows how long it has left or will take, and when it should be over. The runner reckons it every second (`RunLogic.Times`), one step after another from the one under way.

| Step | Goes by |
|---|---|
| **Fill, with nobody at the base** | what the drills, converters and power make on average, till 99% and the monopropellant needed (`PadFill.Seconds`) |
| **Fill, while you're at the base** | the base's own tanks first, then the rate fuel has really been coming in over the last half hour of game time (`FlowMeter`), which counts the batteries running out. For the first minute, as with nobody there. When leaving would be over 10% quicker, it says how long it would take |
| **Unload** | the pump's rate, down to exactly what it keeps |
| **A trip under way** | its meeting, or its braking plus 3 minutes. From the lift-off till the meeting is planned, the planner's own plan |
| **A trip to come** | the planner works out the cheapest from the time it should begin (`ForecastRequests`, `Forecast`), again when that moves by 15 minutes. It takes the fuel as enough |
| **A pump to come** | craft full before it unloads, empty before it fills |

A blocked step has no time, and nor do the trips after it.

### In the game

- **Refueler window:** **Station:** at the top picks any station, base with a pad, or place where fuel is being pumped. It starts on where you are, and goes back there when you fly something else. An automation filling or unloading there is shown above the tanks. **Warp to when it's done** goes by the time above.
- **Traffic Controller window:** the trip is in the list like any other flight, with its warps to the lift-off, the next burn and the descent. The automation is only shown above the list while its trip is being planned or something blocks it, or with **Fly it in the background** when you've asked to be asked.

### Built in D-4

| Where | What |
|---|---|
| `Core/Dispatch/DispatchJob.cs` | `StepIf` (a step's If), `JobActions` (what an automation can do) |
| `Core/Dispatch/AutomationCheck.cs`, `App/Services/AutomationChecker.cs` | The check (`AutomationCheckTests`), and the save as it sees it |
| `Core/Dispatch/TripDesk.cs` (`Sweep`) | The best piece of debris the fuel allows |
| `mod/…/Dispatcher/RunLogic.cs` (`Enter`, `Holds`, `Sweep`, `OwnWords`) | Ifs, clean-ups and alert text in the runner |
| `Core/Dispatch/FuelPick.cs`, `mod/…/Refueler/FuelPick.cs` | What a Refuel moves, on both sides (`FuelPickTests`) |
| `App/ViewModels/StepEdit.cs`, `DispatcherViewModel.cs` | The editor |

*Fill* and *Unload* became one *Refuel*, and *Dock* as a step became *Rendezvous*. Rebuilding the database rewrites saved automations and rules to match.

Left for later: a setting for stopping time warp.
