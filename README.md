# The Biosphere Project (prototype)

A colony sim on a hostile alien world. You run one sealed Biosphere: build by day, defend the shield generator by night.
This is the first playable prototype: one Biosphere, generated from a seed, with placeholder art.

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

- **New Biosphere screen:** seed (any text or number), difficulty preset, and Factorio-style sliders for map size, dome size, terrain roughness, water, frequency, patch size and richness of each resource (stone, iron, copper, xeno-crystal, bio-resin), starting area richness, hive density and distance, starting crew and day length. A live preview redraws as you move sliders. The **map string** packs the seed and every slider into one line you can share.
- **The Biosphere:** a circular dome with the shield generator in the middle, 2 to 5 weak spots in the shield (by difficulty), alien hives outside, richer deposits outside the dome.
- **Building:** habitat, farm, well, mine, resin harvester, smelter (recipes, upgrades to level 3, xeno-crystal at level 3), biomass burner, solar panel, battery, power pole, stone wall, gun turret. Colonists build everything. Walls and poles drag out in lines.
- **Power:** Factorio-style poles with coverage areas and wires, separate networks, batteries, solar that follows daylight, burners that only burn fuel when needed.
- **Colonists:** names and one-line backstories, food, water, rest and health, beds, automatic job assignment by priority, a "builders" reserve, per-building worker counts.
- **Day and night:** dawn, day, dusk, night (10/50/10/30%). Dusk warns how big tonight's raid is. At night the weak spots open.
- **Night raids:** the swarm paths through the weak spots toward the shield generator, chewing through anything in its way. Raids grow each day and with pollution. Turrets fire on their own. Draft colonists (R), box-select them and right-click to position them; they shoot on their own. At dawn, aliens outside the dome retreat.
- **Game over:** the shield generator is destroyed, or every colonist dies.

![Colony with info panel and power overlay](docs/colony.png)

## Controls

| Input | Action |
| --- | --- |
| WASD / arrows | Pan (hold Shift for fast) |
| Mouse wheel / middle drag | Zoom / pan |
| Left click | Select a building or colonist, or place a building |
| Left drag | Box-select colonists (or drag a line of walls or poles) |
| Right click | Send selected colonists there (drafts them), or cancel building |
| R | Draft or release selected colonists (everyone if none selected) |
| B | Show or hide the build menu |
| P | Power overlay |
| Space, 1, 2, 3 | Pause, 1x, 2x, 3x |
| Del or X | Deconstruct the selected building |
| H | Jump back to the shield generator |
| Esc | Cancel, deselect, or open the pause menu |
| F1 | How to play |

![Night raid coming through a weak spot](docs/raid.png)

## How the code is laid out

```
src/Sim/      Pure C# simulation. No Godot types, so it can be tested on its own.
  MapSettings.cs     Every slider, presets, map string. Add a slider here and the menu picks it up.
  MapGenerator.cs    Seeded terrain, dome, weak spots, deposits, hives.
  BuildingDefs.cs    Every building's cost, size, workers, power, recipes. Balance lives here.
  Simulation*.cs     Fixed 20 ticks per second. 2x and 3x run more ticks, never bigger steps.
  PowerGrid.cs       Poles, wires, networks, batteries.
  FlowField.cs       One Dijkstra pass toward the shield generator steers every alien.
  Pathfinder.cs      A* for colonists.
src/View/     Godot rendering. Reads the simulation, never changes it.
  WorldLayers.cs     Terrain (one texture + shader), buildings, night, dome, units (MultiMesh).
  OverlayLayers.cs   Power overlay, tracers, selection, build cursor.
  GameScreen.cs      Runs the tick loop and handles input.
src/UI/       Menus and HUD, built in code from one shared theme (Ui.cs).
tools/SimCheck/  Headless test: map determinism, a 3-day run, and a 200 colonist / 600 alien stress test.
```

Performance choices, since the game is headed for 200 colonists and big swarms:

- The simulation is plain data on a fixed tick, separate from rendering.
- Colonists and aliens are drawn with one `MultiMesh` each, filled from a float buffer every frame (no node per unit).
- The whole map is a single texture drawn through one shader.
- Buildings redraw only when something changed; tracers are one batched draw call.
- The HUD refreshes 5 times a second and only touches labels whose text changed.
- Current numbers (headless): 200 colonists and 600 aliens at night take about 0.15 ms per tick.

Run the headless check with `dotnet run --project tools/SimCheck -c Release`.

## Defaults I picked (easy to change)

These weren't decided yet, so they're best guesses:

- **Map:** 256 x 256 tiles, dome radius about 30% of the map. Slider range 128 to 512.
- **Day length:** 12 minutes at 1x (slider 2 to 30).
- **Raids:** first raid on night 2 (Standard), 3 weak spots, size grows about 2 aliens a day plus pollution. Brutes join 3 days after the first raid. See `DifficultyRules.cs`.
- **Starting kit:** the lander (40 kW reactor, power coverage, 6 bunks), one gun turret by the generator, and a small stockpile.
- **Stockpile:** one shared colony pool for now. Hauling, conveyors and storage come later.
- **Needs:** a colonist eats about 3 food and drinks about 4 water per 12-minute day.
- **Speed:** the game drops to 1x when a raid starts.

## Dev flags

Pass these after `--` on the Godot command line (or in Project Settings > Run > Main Run Args) to skip straight into a game for testing:
`--autostart --seed=TEXT --demo --speed=3 --skip-to=0.69 --day=4 --zoom=0.5 --select=Smelter --overlay --screenshot=out.png --shot-delay=5`.
See `src/DevFlags.cs`.

## Not in this prototype yet

Earth quotas and reputation, research and The A.R.C., mechs, conveyors, Line-Man depot and the train, saves, sound, and real art.
