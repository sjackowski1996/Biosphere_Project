# The Biosphere Project (prototype)

A colony sim on a hostile alien world. You run one sealed Biosphere: build by day, defend the shield generator by night.
This is the first playable prototype: one Biosphere, generated from a seed, with placeholder art.

![Title screen](docs/title.png)

![New Biosphere screen](docs/new-biosphere.png)

## Open and run it

You need:

- **Godot 4.8 .NET** (the "Windows .NET x86_64" download, not the standard one).
- **.NET SDK.** Godot 4.8's C# tools are built for **.NET 10**. If you only have the .NET 11 SDK and Godot says it can't find .NET or the Build button is missing, also install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Both can sit side by side. The game itself is set to roll forward, so it runs on .NET 11 too.

Steps:

1. Clone the repo, or download it as a ZIP and unzip it.
2. Open Godot, click **Import**, and pick `project.godot` in this folder.
3. Wait for the first import to finish, then press **Build** (the hammer at the top right), then **Run Project** (F5).

You can also build from a terminal with `dotnet build`.

## What's in the prototype

- **Title screen:** Continue (the newest save), New Game (the New Biosphere screen; Back or Esc returns), Load Game, Settings and Quit.
- **Saving and loading:** Esc opens the pause menu with **Save game** (type a name, or overwrite an existing save) and **Load game**. Both lists can delete saves, after a confirm. **F5** quick saves to a "Quicksave" slot and **F9** loads it. The game **autosaves at every dawn** into three rotating slots (turn it off in Settings). A save holds the whole game: map, buildings, colonists and what they carry, mechs (pilots, loadouts, guard posts, refits), items on the ground, orders, zones, plans, painted priorities, colony rules, research, Earth reputation, quota and offers, the time of day and any raid in progress, plus where the camera was. A loaded game opens paused and plays out exactly as the saved one would have. Quitting or loading asks first if you have unsaved progress. Saves live in `%APPDATA%\Godot\app_userdata\The Biosphere Project\saves` on Windows.
- **Settings:** fullscreen, VSync, interface scale, autosave, edge scrolling, master volume (ready for when there's sound). They save to `settings.cfg` next to the saves folder.
- **Fine-tune round (2026-12-17):** the early game is colonist labour, and machines take over as tech grows.
  - **Workers fetch their own inputs.** Colonists (or a worker mech) assigned to a building fetch the inputs it needs from storage or another building's output bin, whichever is closer. They never haul its output away (Gather, warehouse workers and belts do that); when the output bin is full they idle. Haulers still bring fuel to burners and research items to the A.R.C. Each building's panel shows its input and output per second, now and at full speed.
  - **Drill** replaces the Mine and the Resin Harvester: automatic (power, no workers), 1 item a second of stone, iron, copper, xeno-crystal or bio-resin into a 100-item bin. Unlocks with the tier 1 **Drills** research; until then, harvest by hand (now 6 s an item, so six colonists keep up with a drill). Older saves turn their mines and harvesters into drills.
  - **The Colony Lander** holds the landing supplies and is the starter power, with no bunks (build a Habitat). It is **take-only**: colonists take from it but nothing new is stored there, except what Earth sends (quota payouts and offer rewards land in it). **Build a Warehouse first.** Quotas ship from a separate **Launch Pad** (Logistics, one only): it takes only what the quota and accepted offers still need, from its 2-person crew or from belts through a Loader, launches once the quota is loaded (or Launch now), and **Hold cargo** stops loading and launching until you're ready. Its crew says what's missing (none stored, spoken for by other jobs, or all loaded).
  - **Mechs run themselves from level 1.** Each bay's one worker only carries refined iron spare parts, and isn't needed once a Loader feeds the bay from a belt. Bay level 2: worker mechs 1.5x speed and carry 150, battle mechs 25% faster. Tier 3 **Upgraded Hull** (was Mech Autonomy) doubles mech health and opens level 2. Battle mechs have no support modules: pick a weapon (machine gun, rockets from level 2, laser from level 3).
  - **Roads:** 25% faster walking, and colonists and mechs path along them.
  - **Smelter** is heavy work: 4 workers (or one worker mech). The **Kitchen** is people-only, like research.
  - **UI:** unresearched buildings are hidden from the build menu; the stockpile column shows the stored count between icon and bar; overlays moved to F1-F4 in their own VIEW column; Copy, Layouts and Clear belt are hotkeys only. Esc and right-click close windows one at a time.
- **New Biosphere screen:** seed (any text or number), difficulty preset, and Factorio-style sliders for map size, dome size, terrain roughness, water, fertile soil, frequency, patch size and richness of each resource (stone, iron, copper, xeno-crystal, bio-resin), starting area richness, hive density and distance, and day length. Every game starts with **12 colonists** (no slider). A live preview redraws as you move sliders. The **map string** packs the seed and every slider into one line you can share.
- **The Biosphere:** a circular dome with the shield generator in the middle, 2 to 5 weak spots in the shield (by difficulty), alien hives outside, richer deposits outside the dome. About 4 small patches each of **wild grain** (yellow), **wild fruit** (pink) and **wild vegetables** (green) grow inside the shield at landfall: pick them with Harvest by hand (M). They count as normal grain, fruit and vegetables and never grow back. Unbuildable rock is about half what it was.
- **Building:** habitat, grocery store, warehouse, road, farm, drill (tier 1 research), smelter (recipes, upgrades to level 3, xeno-crystal at level 3), well, water pump, pipe, water tank, drink station, biomass burner, solar panel, battery, power pole (7x7 coverage, 9-tile wires), stone wall, gun turret, kitchen, stable. Walls, poles, roads and pipes drag out in lines.
- **Warehouses (Song of Syx style):** a new warehouse takes nothing. Open **Storage** in its panel, add the items it should hold and give each a share of its 600 space; the shares can't add up to more than it holds, and only items with a share are listed. Workers and haulers only bring an item while its share has room, and the stockpile column's room per item is the sum of the shares. Copy-paste and the Layout Book keep a warehouse's shares. Older saves: each warehouse keeps the items it holds (a share of what's stored, rounded up to 10) plus any limits you had set; everything else is refused.
- **Logistics:** every item is somewhere physical. Production buildings fill a small output bin; the stockpile column on the right counts only what is in warehouses (and water in tanks). The **Gather** tool (G) marks tiles or a building so the crew hauls its bin to the nearest warehouse with space (a standing order, like Song of Syx). Warehouses can be staffed: their workers gather from bins within 40 tiles, limited to what the warehouse accepts. **Storage limits** (in a warehouse's panel) set the most of each item it holds; 0 refuses the item. Haulers also deliver recipe inputs and burner fuel from warehouses.
- **HUD layout:** one top row (Colonists, Mechs, Free hands, Jobs, Power, Pollution, Earth, Rules, Research, night countdown, clock, speed); a two-column **stockpile column** on the right grouped Food & Water / Raw / Refined / Research, each item an icon plus a bar of stored vs. room in the warehouses that take it (hover for numbers, click for made vs. spent over the last two days and today, net per day and how long the stock lasts); the selection panel bottom left; one **bottom dock** with the build tabs and the Orders grid (Gather, Clear, Harvest, Cancel, Repair, Plan, Start, Start all, Priority brush, Staffing, Power and Pipe overlays, Draft).
- **Deep looks:** click Colonists (health, food, water, rest and morale averaged per day plus now, and the crew size setting), Mechs (fleet with loadouts and status, refined iron used per day, bay power), Power (per grid: what each building type uses and makes, batteries and charge) or Pollution (what each building type added per day vs. what the planet absorbed). Earth opens the Earth panel (K).
- **Radar Tower** (Defense tab): while powered, the night countdown and the dusk warning say how many aliens are coming. Without it you only know something is coming. Needs the tier 2 Radar Tower research, and each Biosphere needs its own tower.
- **Harvest by hand** (M): drag over bio-resin, stone, iron or copper deposits before you have drills. Each tile gets one colonist, who picks 1 item about every 6 s (a drill makes 1 a second), carries up to 10, then takes them to the nearest warehouse that accepts them and comes back. Click the zone to add or remove workers. Worker mechs will carry 100 at drill speed once they exist.
- **Cancel orders** (Z): drag over tiles to cancel everything ordered there: harvest zones, gather marks, plans and construction sites (full refund), upgrades and repairs.
- **Staffing overlay** (Tab): every building shows workers assigned / maximum (red none, amber short, green full).
- **Items on the ground:** when no warehouse has room, items are dropped as a pile on the ground with a warning. Piles rot away over time; haulers gather them when space frees up.
- **Construction:** placing a building makes a site. Haulers bring the materials from warehouses, then the crew works on a timer. Cancel refunds everything delivered; deconstruct refunds half. Upgrades work the same way. With **Planning mode** (V) on, placing only leaves a dashed outline; nothing is hauled or built until you use **Start Job** (J) on it, or Start all plans (N).
- **Repair** is an order (E, or the Repair button in a building's panel): materials are hauled in, then the crew restores 25% health per step. Nothing heals on its own, the shield generator included.
- **Farms are painted:** pick Farm (F) and drag over fertile soil (dark loam, thickest along lakeshores) to paint any shape tile by tile; Shift-drag erases. Choose **grain, fruit or vegetables**, then Build (Enter), or Plan it with Planning mode on. Build cost (1 bio-resin per tile), bio-resin upkeep (1 per tile per day while growing, so 1 resin per food), workers (1 per 6 tiles), output bin and harvest all scale with the area, and harvests slow down when the farm is short of workers. A field grows for a week and gives 7 per tile at full staff (1 food per tile per day). The crop can be switched later in the farm's panel.
- **Food and morale:** colonists eat any food: lander rations, grain, fruit or vegetables (each food has its own bar; the Food & Water header shows the total). Colonists can eat straight from a warehouse, but that lowers morale. A **Grocery Store**'s clerks stock its shelves with a mix of food from the warehouses, and colonists prefer eating there, which raises morale.
- **Construction:** colonists take 3x a building's listed build time; worker mechs build at full speed (3x a colonist before this change, so now 9x).
- **Needs (day-based, slow):** one meal a day at breakfast (any one food item) and two drinks (breakfast and after the shift). A missed day's meal makes a colonist Hungry (85% work, -10 morale); two days Starving (70% work, -25 morale, losing 50 health a day, dead around day 4). Two missed drinks in a row is Dehydrated (losing 100 health a day, dead around day 2). The top bar shows days of food and water in storage. Sleep: half the night phase in a bed, or the whole night on the ground; less than that and they are Exhausted the next day (75% work and walking speed, -15 morale).
- **Morale** is worked out each morning from yesterday, starting at 50, and the colonist's panel lists the reasons: prepared meal +10, raw meal 0, ate at a grocery store +10, ate from a warehouse -5, 3+ kinds of food this week +10, Hungry -10, Starving -25, each missed drink -10, slept in a bed +5, on the ground -5, Exhausted -15. 70+ works up to 15% faster (at 100); below 30 works slower (down to 85% at 0) and refuses to be drafted.
- **Priorities:** paint 1 to 10 on tiles with the **Priority** brush (Q, number keys pick the value), like Oxygen Not Included. One job board serves hauling, construction, upgrades and repair, and colonists take the highest priority first, then the nearest. The shield generator starts at 9.
- **Water:** colonists can't walk on water. Wells (near water, staffed) are the early source and colonists drink from them. Pumps go on the shore or next to a road built out over the water, and pipes carry the water to tanks (counted in the stockpile column), drink stations (where colonists walk to drink) and buildings.
- **Fishing:** Harvest by hand on shore water. Colonists fish from the bank, one fish (raw meat) per in-game hour each (30 s on a 12-minute day), and it never runs out.
- **Food chain:** any one item is a day's meal. A **Kitchen** (power, 2 cooks) turns 2 raw into 1 prepared meal: bread, pie, jarred vegetables or jerky, which adds +10 morale. A **Stable** (10 workers; one worker mech covers them) eats 10 grain a day and once a week gives exactly 3 meat for every grain it ate (up to 210). It only runs while staffed, and runs slower when short-staffed. It needs the Animal Husbandry research.
- **Farm cycle:** a field is tilled once, then planted, grows for one in-game day and is harvested as one batch. Field work goes at the speed of the workers present, and short staff while it grows shrinks the batch. Bio-resin upkeep runs all the time.
- **Colony rules** (U, or Rules in the top bar): click any food or drink to forbid it. It's still produced and stored, just not consumed.
- **Pipes are underground:** nobody walks around them and you can build on top. They show with the pipe overlay (F2), while placing water buildings, or with a water building selected.
- **Conveyors** (research Conveyors, tier 1): one-lane belts, 2 items a second, in a Satisfactory-like style. Belts never touch buildings directly: a **Loader** clamped to any edge tile of a building is the only link. A loader whose arrow points into a building loads it (what its recipe needs, food for a shop, or a warehouse up to its per-item limits); one pointing away unloads (a production bin, or any warehouse), optionally only one item you pick. Loaders need no power. Haulers only gather from a production building with an unloading loader once its bin is three-quarters full. Belts turn corners automatically, like Factorio: a belt fed only from one side (nothing behind it) becomes a curve. A belt pointing into the side of a straight belt merges onto it when there is a gap. **Splitter**: one belt in the back, up to three out (left, front, right), shared in turn. **Merger**: up to three belts in (left, back, right), one out the front, taken in turn so no input starves. **Smart Splitter**: each of its three outputs gets a rule: Any item, one chosen item, Everything else (items no other output asks for), Overflow (only when the others are blocked) or Nothing. **Underground Belt**: two facing the same way up to 5 tiles apart carry items under whatever sits between, so lines can cross. Jams: the **Clear belt (B)** order drags over belts and dumps what they carry on the ground for haulers to put away (anything with nowhere to go decays), and splitters, mergers and smart splitters have a Pause button that stops them passing items. Belts are floors: colonists walk over them, aliens ignore them, and they need no power. Removing a belt part stores the items on it. Items on belts show in the stockpile tooltip, not the bar. Fast Belts (tier 3) and Mag Belts (tier 4) are belt and loader upgrades listed in the tree.
- **Sleeping indoors:** colonists with a bed sleep inside their habitat at night (the lander has no bunks): hidden, and out of the aliens' reach. Draft them with F or with Draft residents in the habitat's panel.
- **Raid waves:** a raid comes out in waves across the first half of the night, each wave from a random weak spot.
- **Tile inspector:** hold right-click on a tile to see its soil, deposit, building, pipe, zone and anything on the ground. A quick right-click still sends soldiers.
- **Copy:** Ctrl+C on a selected building, Ctrl+V to start placing another (a farm keeps its crop).
- **Range rings:** a selected turret or colonist shows its weapon range. Placing a power pole shows the wires it will make.
- **Aliens ignore floors:** roads, farms, harvest zones and plans are walked over, never attacked.
- **The shield:** colonists can never cross it. Mechs will be able to once they exist.
- **Power:** Factorio-style poles with coverage areas and wires, separate networks, batteries, solar that follows daylight, burners that only burn fuel when needed.
- **Colonists:** names and one-line backstories, food, water, rest and health, beds, automatic workplace assignment, a free "crew" for hauling and building, per-building worker counts. Carriers are tinted by what they carry.
- **Day and night:** dawn, day, dusk, night (10/50/10/30%). Dusk warns how big tonight's raid is. At night the weak spots open.
- **Night raids:** the swarm paths through the weak spots toward the shield generator, chewing through anything in its way. Raids grow each day and with pollution. Turrets fire on their own. Draft colonists (R), box-select them and right-click to position them; they shoot on their own. At dawn, aliens outside the dome retreat.
- **Game over:** the shield generator is destroyed, or every colonist dies.

![Colony with gather marks, a pump, pipes and a tank](docs/colony.png)

![Warehouse panel with contents and filter](docs/warehouse.png)

![Priority brush, plans and construction sites](docs/priority.png)

![Grocery store panel](docs/grocery.png)

![Painting a fruit farm](docs/farm-paint.png)

- **Earth (K):** Director Hale sets quotas (2-3 resources and a deadline; later ones grow and move up to refined goods). **Day 1 has no quota.** Quotas arrive at **dawn** (the first on day 2) and run 3 days, dawn to dawn; after one is met or missed the next comes the following dawn. Each new quota **pops up the Earth panel and pauses the game** (it waits while aliens are inside the dome or it's night). Pick the **payout**: **colonists** (3; 4 when Favored, 2 when Strained or worse, +1 from quota 6) or a **supply crate** (about 150 items at Friendly for the first quota: food, stone, bio-resin, refined iron and copper; +25% per quota, up to ±20% for standing, plus 5 blueprints from quota 2). You can change the pick until the quota is met; with no pick Earth sends the crate. The **Launch Pad** (build one; the lander isn't a pad any more): its launch crew, or belts through a Loader, loads what the quota and any accepted special offers still need (up to 200 items) and it launches on its own once the quota is loaded, or press Launch now; Hold cargo keeps your resources back. The rocket takes 90 s to come back. Meeting a quota raises reputation (more if early) and lands the payout at the lander (colonists step off there; a crate goes straight into the lander's supplies). Missing one costs reputation, less if you shipped part of it. Earth starts **Friendly (60/100)**. Now and then at dawn Earth makes a **special offer** that lasts a day (colonists, refined copper, rations or blueprints in exchange for a shipment); accept it in the Earth panel. Below 25 reputation aid is suspended (no drops, no offers). Below 15, a missed quota gets the shield's power cut for a night: the whole dome edge opens, not just the weak spots.
- **Research (T):** build **The A.R.C.** (one only, needs power) and a **Research Facility** (one only, 3 colonists, bio-resin, low power, upgradable to level 3). Only colonists can do research. Facilities make **Blueprints**; gather them to a warehouse and haulers (or belts through a Loader) feed them into the A.R.C., which uses one up every 4 s while powered; the tech unlocks when its bar fills (e.g. Blueprints 12/15). Nothing is bought instantly. **Queue up to 5 techs** (click to add or remove, Shift+click to research one now); the A.R.C. moves on by itself and stocks items for the next queued tech. Switching keeps the progress. The A.R.C. upgrades to level 2 and 3 with Research Methods / Advanced Research Methods (1.5x and 2x faster, bigger shelf). Tier 1 techs: Animal Husbandry (Stable), Power Transformers (a pole with twice the coverage and wire reach), Smelting II and III (smelter upgrades), Research Methods and Advanced Research Methods (facility upgrades), Turret Calibration (+25% turret damage). Conveyors, Worker Mechs and Battle Mechs are tier 1 too. A tier opens once the one before it is maxed out. Research belongs to the whole run: it carries over to every Biosphere you reach, but buildings don't.
- **Tier 2: Prototypes (Schematics):** once tier 1 is maxed out you can build the **Prototype Facility** (one only, 4 colonists, 30 kW, upgradable to level 3 with Prototyping Methods and Advanced Prototyping). It turns 2 Blueprints into 1 Schematic every 20 s; haulers bring the Blueprints and gathering takes the Schematics to storage and on to the A.R.C. Tier 2 techs:
  - **Radar Tower:** unlocks the tower (see above).
  - **Landmines** (Defense tab, drag a line): aliens walk over them; the first one to step on one sets it off for up to 120 damage within 2.5 tiles (half at the edge). A spent mine turns back into a site and builders re-arm it with 3 refined iron + 2 bio-resin. Colonists walk over them safely.
  - **Armory** (Defense tab, 2 workers, 15 kW): makes a rifle from 3 refined iron + 1 refined copper every 25 s. Mark it for Gather. Colonists without a rifle pick one up from storage during the day. Drafted colonists with a rifle deal 12 damage instead of 7 and shoot from 9 tiles instead of 7.
  - **Geothermal Power:** the **Geothermal Plant** (Power tab) is one tile and goes on a geothermal vent (single dark red tiles; a few per dome, set with the Geothermal vents slider) and gives a steady 90 kW with no fuel and no pollution.
  - **Infirmary** (Colony tab, 6 cots, 12 kW): colonists below 70% health take a cot and heal about 2 health a second instead of 0.3 in a bunk. It needs power and water through a pipe under or beside it (each patient uses about 1.8 water a minute); without them it heals no faster than a bunk. Patients still leave to eat and drink.
  - **Irrigation:** a farm with a pipe under any of its tiles draws water (0.7 a minute per tile) and yields up to +50%, by how much of its growing time it was watered.
  - **Cargo Harnesses:** colonists haul 30 instead of 15 and carry 20 instead of 10 when harvesting by hand.
  - **Earth Uplink:** Earth keeps up to 3 special offers open instead of 2, and each lasts 1.5 days instead of 1.
![Tier 2 research](docs/tier2-research.png)
![Prototype Facility making Schematics](docs/tier2-prototype.png)
![Infirmary on a pipe to a water tank](docs/tier2-infirmary.png)
![Geothermal plant on a vent](docs/tier2-geothermal.png)
![A row of landmines](docs/tier2-landmines.png)
- **Later tiers** are listed so you can see the tree: tier 3 (DNA samples) has Mech Autonomy (playable now), Reinforced Walls, Shield Hardening, Air Scrubbers, Capacitors, Fast Belts, Deep Drills, Electromagnetic Poles and Weather Radar; tier 4 (Fission cells) has Mech Mk III (playable), Fission Reactor, Data Center and Mag Belts; tier 5 (Alien technology) has EMP Hardening, Xeno-crystal Cores and the Line-Man Depot. Tier 3 opens once tier 2 is maxed out, but its other techs aren't built yet, so tier 4 can't open yet outside the sandbox.
- **Mechs (Mechs tab):** research **Worker Mechs** or **Battle Mechs** to unlock their bays (refined iron + refined copper). Each bay holds one mech and is its home, charger and workshop: it draws power day and night, and the bay's one worker keeps it stocked with refined iron (or a belt through a Loader) (2 per shift for upkeep, 1 per 40 health for repairs). No power or no parts and the mech powers down. Repairs only happen in the bay after a shift. Mechs run themselves from level 1; levels 2 and 3 (Upgraded Hull, Mech Mk III) make them faster and tougher. Mechs can cross the shield; colonists still can't. No hard cap: upkeep is the limit.
  - **Worker mech** (day shift): click it, then right-click a building to have it run it by day. It counts as 10 colonists there, so colonists are freed up (not research: mechs can't research). Right-click a harvest zone and it drills it at drill speed, 100 a load. Right-click open ground and it does logistics: hauling 100 a trip, building and repairs (3x a colonist). Level 2: 1.5x work and move speed. Level 3 (Work Horse): half the power.
  - **Battle mech** (night shift): goes out at dusk and fights aliens in range on its own; right-click the map to set a guard post (inside or outside the shield) it returns to every night. Level 1 machine gun, level 2 rocket pods (blast damage), level 3 laser. No support modules: pick the weapon for the next upgrade (free) in the bay's panel, or refit any time for 10 refined iron + 10 refined copper and 20 s in the bay. A destroyed mech is rebuilt by its bay from parts.

![Worker mech selected, with its pilot on board](docs/mech-worker.png)

![Battle mech panel: loadout for the next upgrade and refits](docs/mech-bay.png)

![Battle mech at its guard post during a raid, weapon range shown](docs/mech-battle.png)

## Controls

| Input | Action |
| --- | --- |
| WASD / arrows | Pan (hold Shift for fast) |
| Mouse wheel / middle drag | Zoom / pan |
| Left click | Select a building or colonist, or place a building |
| Left drag | Box-select colonists (or drag a line of walls, poles, roads or pipes; belts follow the drag round one corner) |
| G | Gather tool: drag over tiles or click a building |
| C | Clear gather marks |
| Q | Priority brush; 1-9 and 0 (=10) pick the value, + and - nudge it |
| Y | Farm tool: drag to paint fertile tiles (Shift erases), Enter builds, Backspace clears |
| F | Draft or release the selected colonists (everyone if none selected) |
| V | Planning mode on/off (place outlines only) |
| J / N | Start Job on plans (drag or click) / start all plans |
| E | Repair order (drag or click damaged buildings) |
| M | Harvest by hand (drag over deposits, or shore water to fish) |
| U | Colony rules |
| T | Research panel |
| K | Earth panel (quota, launch pad, offers) |
| Ctrl+C / Ctrl+V | Copy the selected building / place a copy |
| Hold right-click | Inspect a tile |
| Z | Cancel orders (drag) |
| F1 / F2 / F3 / F4 | Power / pipe / belt / staffing overlay (Tab also toggles staffing) |
| Right click | Send selected colonists there (drafts them), or cancel building |
| R | Rotate the paste, or the belt part you're placing or have selected (Shift+R the other way) |
| B | Clear belt order (drag over belts to dump their items) |
| L | Layout Book |
| P | Show or hide the build menu |
| Space, 1, 2, 3 | Pause, 1x, 2x, 3x |
| Del or X | Deconstruct the selected building |
| H | Jump back to the shield generator |
| Esc | Close the newest open window (one at a time), then cancel the tool or selection; with nothing open, the pause menu |
| Right click on a window | Closes the newest open window, like Esc (right-click on the selection panel closes it) |
| F5 / F9 | Quick save / quick load |
| F10 | How to play |
| F12 | Dev sandbox panel (only when run from the Godot editor) |

![Conveyors: loaders pull iron, copper and resin from the lander, a merger joins iron and copper, a smart splitter sorts them, resin crosses both lines on an underground belt, and loaders feed and empty a smelter](docs/conveyors.png)

![Belt overlay (I) with an underground belt selected](docs/conveyor-overlay.png)

![Save game list in the pause menu](docs/save-game.png)

![Load game list on the title screen](docs/load-game.png)

![Night raid coming through a weak spot](docs/raid.png)

## How the code is laid out

```
src/Sim/      Pure C# simulation. No Godot types, so it can be tested on its own.
  MapSettings.cs     Every slider, presets, map string. Add a slider here and the menu picks it up.
  MapGenerator.cs    Seeded terrain, dome, weak spots, deposits, hives.
  BuildingDefs.cs    Every building's cost, size, workers, power, recipes. Balance lives here.
  Simulation*.cs     Fixed 20 ticks per second. 2x and 3x run more ticks, never bigger steps.
  Simulation.Logistics.cs  Items, storage and the job board (haul, build, upgrade, repair).
  Simulation.Fluids.cs     Pipe networks, pumps, tanks, drink stations.
  Simulation.Mechs.cs      Mech bays, worker and battle mechs, pilots, upkeep, refits. Units (colonists and mechs) share the job code.
  PowerGrid.cs       Poles, wires, networks, batteries.
  FlowField.cs       One Dijkstra pass toward the shield generator steers every alien.
  Pathfinder.cs      A* for colonists.
  Simulation.Save.cs Writes and reads the whole simulation (versioned binary). Add new state at the end.
  SaveGames.cs       Save slots on disk: header for the list, gzipped body, autosave rotation.
src/View/     Godot rendering. Reads the simulation, never changes it.
  WorldLayers.cs     Terrain (one texture + shader), buildings, night, dome, units (MultiMesh).
  OverlayLayers.cs   Power overlay, gather marks and priority overlay, tracers, selection, build cursor.
  GameScreen.cs      Runs the tick loop and handles input.
src/UI/       Menus and HUD, built in code from one shared theme (Ui.cs).
  TitleScreen.cs, SaveLoadPanel.cs, SettingsPanel.cs   Title, save/load lists, options.
src/GameSettings.cs  Player options (user://settings.cfg) and the saves folder.
tools/SimCheck/  Headless test: map determinism, a base built entirely by hauling (water, repair, gather),
                 a 200 colonist / 600 alien stress test,
                 and save/load round trips (a loaded game must stay identical to the original tick for tick).
```

Performance choices, since the game is headed for 200 colonists and big swarms:

- The simulation is plain data on a fixed tick, separate from rendering.
- Colonists and aliens are drawn with one `MultiMesh` each, filled from a float buffer every frame (no node per unit).
- The whole map is a single texture drawn through one shader.
- Buildings redraw only when something changed; tracers are one batched draw call.
- The HUD refreshes 5 times a second and only touches labels whose text changed.
- Jobs come from one board rebuilt twice a second, not from every colonist scanning every building.
- Current numbers (headless): 200 colonists and 600 aliens at night take about 0.3 ms per tick.

Run the headless check with `dotnet run --project tools/SimCheck -c Release`.

## Defaults I picked (easy to change)

These weren't decided yet, so they're best guesses:

- **Map:** 256 x 256 tiles, dome radius about 30% of the map. Slider range 128 to 512.
- **Day length:** 12 minutes at 1x (slider 2 to 30).
- **Raids:** first raid on night 2 (Standard), 3 weak spots, size grows about 2 aliens a day plus pollution. Brutes join 3 days after the first raid. See `DifficultyRules.cs`.
- **Starting kit:** the lander (40 kW reactor, power coverage, and the take-only landing supplies), one gun turret by the generator, and a small pond near the start.
- **Eating:** a stocked grocery store first, otherwise the nearest warehouse with food, preferring prepared food, and within that the kind the colonist has gone longest without. One item per meal, one water per drink. Drinking: wells, drink stations or the lander's water.
- **Carrying:** 15 items per trip. Default crew is 4 colonists.
- **Needs:** a colonist eats 1 food and drinks 2 water per day. Landing supplies: 40 rations and 75 water (about 3 and 6 days for 12). The Earth supply crate brings 20 food (+25% per quota); the Emergency rations offer gives 30.
- **Speed:** the game drops to 1x when a raid starts.
- **Conveyors (placeholders, in `Simulation.Belts.cs` and `BuildingDefs.cs`):** 4 items per tile, 2 / 4 / 8 items a second for conveyor / fast / mag; splitters and mergers pass 2.5 a second. Belt 1 refined iron + 1 bio-resin a tile; splitter and merger 4 refined iron + 2 resin; smart splitter adds 4 refined copper; loader 4 refined iron + 2 refined copper; underground belt 6 refined iron + 2 refined stone, 5 tiles apart at most. Conveyors research costs 15 Blueprints. Saves are version 5; a version 4 save keeps its belts, turns a filter splitter into a smart splitter (chosen item ahead, everything else out the sides), and any belt that pointed straight into a building needs a loader added.
- **Tier 2 (placeholders, in `Research.cs`, `BuildingDefs.cs` and `Simulation.Prototypes.cs`):** tier 2 techs cost 15 to 30 Schematics. Prototype Facility 20 refined stone + 25 refined iron + 15 refined copper. Geothermal Plant 25 refined iron + 15 refined copper + 15 refined stone; about 3 vents per dome at the default slider. Armory 20 stone + 20 refined iron + 10 refined copper. Infirmary 20 refined stone + 15 refined iron + 10 refined copper + 10 bio-resin. Landmine 3 refined iron + 2 bio-resin. Saves are version 6 (rifles carried, infirmary cots, irrigation progress, mines set off, which Biosphere of the run this is); older saves load fine.
- **Mechs (placeholders, all in `Simulation.Mechs.cs` and `BuildingDefs.cs`):** Worker and Battle Mechs are tier 1; Mech Autonomy (level 2 bays) is tier 3 and Mech Mk III (level 3) is tier 4. Worker bay 30 refined iron + 20 refined copper, 20 kW (10 kW at level 3). Battle bay 40 refined iron + 20 refined copper, 25 kW. Worker mech 300 health, battle mech 700 (+100 / +150 a level). Machine gun range 8, 30 damage/s; rockets range 10, 40 per shot in a 1.8-tile blast every 1.5 s; laser range 11, 80 damage/s. Worker mechs work dawn to dusk, battle mechs dusk to dawn. A mech won't go out below 30% health. Pilots come home when starving or dehydrated. Battle mech pilots sleep by day.

## Dev sandbox (editor only)

For playtesting without researching or gathering first. Press **F12** in a game to open the sandbox panel:

- **Free build:** every building and upgrade is unlocked and finishes the moment you place or order it, with no materials. Ordered repairs heal at once. Plans stay plans until you start them (J or N). It stays on when you load a save or restart, until you switch it off or close the game, and it is never written into saves.
- **Unlock all research:** marks every tech in every tier as done (this one is saved with the game).
- **Fill warehouses and tanks:** fills each warehouse's item shares (a warehouse with no shares gets every item, evenly) and fills water tanks. Build more warehouses for more stock.
- **Skip to night / End the night:** jumps to the end of dusk, or to just before dawn.
- **Raid now (N aliens):** by day it skips to nightfall and tonight's raid is that size; at night it sends that many more at once.

To start straight in sandbox, add `--sandbox` to Project Settings > Run > Main Run Args (free build on, panel open), or `--sandbox=full` to also unlock all research and fill storage in every new game. For example `--autostart --sandbox=full`.

![Dev sandbox panel (F12) with free build on: the demo base finished instantly, plans still waiting](docs/sandbox.png)

The sandbox only exists when the game runs on the editor binary (Play in the Godot editor, or the editor exe with the project). It checks Godot's `editor` feature tag, which exported builds, debug or release, never have, so F12 and `--sandbox` do nothing there. Saves you make in sandbox go in the same save folder as normal ones, autosaves included, so name them clearly.

## Dev flags

Pass these after `--` on the Godot command line (or in Project Settings > Run > Main Run Args) to skip straight into a game for testing:
`--autostart --seed=TEXT --demo --run=120 --tool=priority --focus=Farm --speed=3 --skip-to=0.69 --day=4 --zoom=0.5 --select=Smelter --overlay --screenshot=out.png --shot-delay=5`.
Mechs: `--mechs` (powered worker and battle bays), `--mech-work` (worker mech on the first harvest zone), `--mech-guard`, `--select-mech=worker|battle`.
Conveyors: `--belts` (demo line built beside the lander), `--belt-overlay`, `--build=Belt --dir=0-3`.
Tier 2: `--tier2` (tier 1 maxed, most of tier 2 researched, and the Prototype Facility, Armory, Infirmary on pipes, Radar Tower, a geothermal plant and a row of landmines built by the lander); add `--research-panel` or `--select=Infirmary --focus=Infirmary`.
Saves: `--save=NAME` (after setup), `--load=NAME`, `--title=load|settings|delete`, `--pause=menu|save|load|settings`.
See `src/DevFlags.cs`.

## Not in this prototype yet

Fast and mag belts (tiers 3 and 4 aren't playable yet), an incinerator for unwanted belt items, research tiers 3 to 5, Line-Man depot and the train, ironman mode, sound, and real art.
