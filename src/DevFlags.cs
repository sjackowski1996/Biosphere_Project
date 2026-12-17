using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere;

/// <summary>
/// Optional command-line switches for testing, passed after "--":
///   --autostart            skip the menu with default settings
///   --seed=TEXT            seed for --autostart
///   --overlay              turn on the power overlay
///   --select=TYPE          select the first building of a type (e.g. Smelter)
///   --zoom=F               camera zoom (1 = 16 px per tile)
///   --speed=N              start at speed N (0-3)
///   --skip-to=FRACTION     jump the clock to a time of day (0.69 = just before night)
///   --day=N                set the day counter (raids start on day 2 on Standard)
///   --screenshot=PATH      save a PNG after --shot-delay seconds, then quit
///   --shot-delay=SECONDS   default 3
///   --menu-shot            take the screenshot on the menu instead
///   --run=SECONDS          fast-forward the simulation before showing it
///   --tool=gather|priority select a map tool (priority also paints a demo patch)
///   --focus=TYPE           centre the camera on the first building of a type
///   --harvest              order a hand-harvest zone on the nearest deposit (before --run)
///   --staffing             turn on the staffing overlay (F4)
///   --pipes                turn on the pipe overlay
///   --inspect              show the hold-right-click tile info on the first harvest zone
///   --rules                open the colony rules panel
///   --fish                 order a fishing zone on the nearest shore water (before --run)
///   --food                 add a powered kitchen and a stable near the lander (before --run)
///   --research             add the A.R.C. and a Research Facility, pick a tech (before --run); --research-panel opens the panel
///   --radar                add a Radar Tower by the lander (before --run)
///   --hud=colonists|mechs|power|pollution|limits|res:Bread  open a HUD detail window
///   --earth                add a launch pad, issue the first quota now (its pop-up opens) and add two special offers (before --run); --earth-panel opens the panel
///   --save=NAME            after setup and --run, write a save with this name
///   --load=NAME            open the title screen's newest save of this name instead of --autostart
///   --title=load|settings|delete  open a title screen panel (delete: the first save's delete confirm)
///   --pause=save|load|settings  open the pause menu's save list, load list or settings
///   --mechs                research mechs and add a powered worker bay and battle bay (before --run)
///   --mech-work            after --run, put the worker mech on the first harvest zone (use with --harvest)
///   --mech-guard           after --run, give the battle mech a guard post a few tiles out from its bay
///   --select-mech=worker|battle  after --run, select that mech
///   --belts                research Conveyors and lay a demo line: loaders, a merger, a smart splitter, a smelter fed and emptied by belts (before --run)
///   --belt-overlay         turn on the belt overlay (F3)
///   --build=TYPE           start placing a building (e.g. Belt); --dir=0-3 sets a conveyor part's facing
///   --copy                 copy the --belts demo line (Ctrl+C) and hold it beside the original, ready to paste
///   --paste                with --copy: paste it there too; --turn=N turns it N quarter turns first
///   --layout-book[=save]   open the Layout Book (L); save first keeps the --copy layout in it as "Sorting line"
///   --tier2                max out tier 1, research most of tier 2, and build its buildings by the lander (before --run):
///                          Prototype Facility, Armory, Infirmary on pipes, Radar Tower, a geothermal plant on the nearest vent, a row of landmines
///   --sandbox              editor runs only: free build on and the F12 sandbox panel open in every game this session
///   --sandbox=full         the same, and each new game starts with all research unlocked and storage filled
/// </summary>
public static class DevFlags
{
    public static void Apply(Main main)
    {
        var args = new Dictionary<string, string>();
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            string s = a.TrimStart('-');
            int eq = s.IndexOf('=');
            if (eq < 0) args[s] = "";
            else args[s[..eq]] = s[(eq + 1)..];
        }
        if (args.Count == 0) return;

        // Must be set before --autostart or --load builds the game.
        if (args.TryGetValue("sandbox", out var sandbox) && DevSandbox.Available)
        {
            DevSandbox.FreeBuild = true;
            DevSandbox.OpenPanelOnStart = true;
            DevSandbox.FullOnStart = sandbox == "full";
        }

        if (args.TryGetValue("title", out var titlePanel) && main.CurrentScreen is UI.TitleScreen title)
            title.CallDeferred(UI.TitleScreen.MethodName.DevOpen, titlePanel);

        if (args.TryGetValue("load", out var loadName))
        {
            var saves = GameSettings.Saves;
            var (sim, info) = saves.Load(saves.PathFor(loadName));
            var loadedGame = main.LoadGameNow(sim, info);
            DevPause(loadedGame, args);
        }
        else if (args.ContainsKey("autostart") && !args.ContainsKey("menu-shot"))
        {
            var settings = MapSettings.FromPreset(Difficulty.Standard, args.TryGetValue("seed", out var seed) ? seed : "suits");
            var game = main.StartGameNow(settings);
            if (args.TryGetValue("speed", out var sp)) game.SetSpeed(int.Parse(sp));
            if (args.ContainsKey("demo")) DemoBase(game.Sim);
            if (args.ContainsKey("harvest")) DemoHarvest(game.Sim);
            if (args.ContainsKey("fish")) DemoFish(game.Sim);
            if (args.ContainsKey("food")) DemoFood(game.Sim);
            if (args.ContainsKey("research")) DemoResearch(game.Sim);
            if (args.ContainsKey("earth")) DemoEarth(game.Sim);
            if (args.ContainsKey("mechs")) DemoMechs(game.Sim);
            if (args.ContainsKey("radar")) PlaceAround(game.Sim, BType.RadarTower, 3);
            if (args.ContainsKey("belts")) DemoBelts(game);
            if (args.ContainsKey("tier2")) DemoTier2(game.Sim);
            // Demo warehouses take the common items (a new warehouse takes nothing).
            var storable = new List<Res> { Res.Stone, Res.Iron, Res.Copper, Res.Resin, Res.RefIron, Res.RefCopper, Res.Blueprints, Res.Grain };
            foreach (var b in game.Sim.Buildings)
                if (b != null && b.Def.IsWarehouse && !b.Def.TakeOnly && game.Sim.AllocatedSpace(b) == 0) game.Sim.AllocateEvenly(b, storable);
            if (args.TryGetValue("run", out var run))
            {
                int ticks = (int)(float.Parse(run, System.Globalization.CultureInfo.InvariantCulture) * Simulation.TickRate);
                for (int i = 0; i < ticks && !game.Sim.IsGameOver; i++) { game.Sim.Tick(); game.Sim.PendingShots.Clear(); }
            }
            if (args.ContainsKey("mech-work"))
                foreach (var b in game.Sim.Buildings)
                    if (b != null && b.Alive && b.Type == BType.HarvestZone && game.Sim.Mechs.Find(m => m.Kind == MechKind.Worker) is { } wm)
                    { game.Sim.SetDesiredWorkers(b, 0); game.Sim.AssignMech(wm, b); break; }
            if (args.ContainsKey("mech-guard") && game.Sim.Mechs.Find(m => m.Kind == MechKind.Battle) is { } gm && game.Sim.GetBuilding(gm.Bay) is { } gbay)
                game.Sim.OrderMechMove(gm, gbay.CenterX + 6, gbay.CenterY + 4);
            if (args.TryGetValue("skip-to", out var t)) game.Sim.Day.TimeOfDay = float.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
            if (args.TryGetValue("day", out var day)) game.Sim.Day.Day = int.Parse(day);
            if (args.TryGetValue("tool", out var tool))
            {
                if (tool == "priority")
                {
                    game.SetTool(View.Tool.Priority);
                    int cx = (int)game.Sim.Map.CenterX, cy = (int)game.Sim.Map.CenterY;
                    game.Sim.PaintPriority(cx - 14, cy + 3, cx - 6, cy + 9, 8);
                    game.Sim.PaintPriority(cx + 6, cy - 10, cx + 12, cy - 5, 2);
                }
                else if (tool == "gather") game.SetTool(View.Tool.Gather);
                else if (tool == "farm")
                {
                    game.BeginFarmPaint();
                    game.FarmCrop = Crop.Fruit;
                    foreach (int i in FertileBlob(game.Sim, 16, 18)) game.FarmTiles.Add(i);
                }
            }
            if (args.TryGetValue("focus", out var focus) && Enum.TryParse<BType>(focus, true, out var focusType))
                foreach (var b in game.Sim.Buildings)
                    if (b != null && b.Type == focusType) { game.JumpTo(b.CenterX, b.CenterY); break; }
            if (args.ContainsKey("staffing")) game.ToggleStaffOverlay();
            if (args.ContainsKey("pipes")) game.TogglePipeOverlay();
            if (args.ContainsKey("belt-overlay")) game.ToggleBeltOverlay();
            if (args.ContainsKey("copy") && _demoBeltOrigin.x >= 0)
            {
                var (bx, by) = _demoBeltOrigin;
                game.DevCopy(bx, by, bx + 13, by + 9);
                if (args.TryGetValue("turn", out var turns)) for (int k = 0; k < int.Parse(turns); k++) game.Rotate(false);
                game.DevPasteAt(bx, by + 12);
                game.JumpTo(bx + 8, by + 11);
                if (args.ContainsKey("paste")) game.DevPlacePaste();
            }
            if (args.TryGetValue("layout-book", out var book))
            {
                if (book == "save" && View.GameScreen.Clipboard != null) GameSettings.Layouts.Add(View.GameScreen.Clipboard, "Sorting line");
                game.CallDeferred(View.GameScreen.MethodName.DevLayoutBook);
            }
            if (args.TryGetValue("build", out var buildType) && Enum.TryParse<BType>(buildType, true, out var bt))
            {
                game.BeginBuild(bt);
                if (args.TryGetValue("dir", out var dir)) for (int k = 0; k < int.Parse(dir); k++) game.Rotate(false);
            }
            if (args.ContainsKey("inspect"))
                foreach (var b in game.Sim.Buildings)
                    if (b != null && b.Alive && b.Type == BType.HarvestZone) { var (ix, iy) = b.Anchor; game.DevInspect(ix, iy); break; }
            if (args.ContainsKey("rules")) game.CallDeferred(View.GameScreen.MethodName.DevRules);
            if (args.ContainsKey("research-panel")) game.CallDeferred(View.GameScreen.MethodName.DevResearch);
            if (args.ContainsKey("earth-panel")) game.CallDeferred(View.GameScreen.MethodName.DevEarth);
            if (args.TryGetValue("hud", out var hudWindow)) game.CallDeferred(View.GameScreen.MethodName.DevHud, hudWindow);
            if (args.ContainsKey("overlay")) game.CallDeferred(View.GameScreen.MethodName.TogglePowerOverlay);
            if (args.TryGetValue("select", out var sel) && Enum.TryParse<BType>(sel, true, out var selType))
                foreach (var b in game.Sim.Buildings)
                    if (b != null && b.Type == selType) { game.SelectBuilding(b); break; }
            if (args.TryGetValue("select-mech", out var sm))
            {
                var kind = sm == "battle" ? MechKind.Battle : MechKind.Worker;
                if (game.Sim.Mechs.Find(m => m.Kind == kind) is { } pick)
                {
                    game.SelectMech(pick);
                    game.JumpTo(pick.Docked && game.Sim.GetBuilding(pick.Bay) is { } pb ? pb.CenterX : pick.X, pick.Docked && game.Sim.GetBuilding(pick.Bay) is { } pb2 ? pb2.CenterY : pick.Y);
                }
            }
            if (args.TryGetValue("zoom", out var z))
            {
                var cam = game.GetNode<Godot.Camera2D>("Camera");
                float zf = float.Parse(z, System.Globalization.CultureInfo.InvariantCulture);
                cam.Zoom = new Vector2(zf, zf);
            }
            if (args.TryGetValue("save", out var saveName))
            {
                var info = game.SaveTo(saveName);
                GD.Print($"Saved {info.Path}");
            }
            DevPause(game, args);
        }

        if (args.TryGetValue("screenshot", out var path))
        {
            float delay = args.TryGetValue("shot-delay", out var d) ? float.Parse(d, System.Globalization.CultureInfo.InvariantCulture) : 3f;
            var timer = main.GetTree().CreateTimer(delay);
            timer.Timeout += () =>
            {
                var img = main.GetViewport().GetTexture().GetImage();
                img.SavePng(path);
                if (main.GetNodeOrNull<View.GameScreen>("Game") is { } g)
                    foreach (var a in g.Sim.Aliens) GD.Print($"alien {a.Kind} at {a.X:0.0},{a.Y:0.0} hp {a.Hp:0}");
                GD.Print($"Saved screenshot to {path}");
                main.GetTree().Quit();
            };
        }
    }

    private static void DevPause(View.GameScreen game, Dictionary<string, string> args)
    {
        if (!args.TryGetValue("pause", out var which)) return;
        game.CallDeferred(View.GameScreen.MethodName.DevPauseMenu, which);
    }

    /// <summary>Places a few buildings around the start so screenshots show something.</summary>
    private static void DemoBase(Simulation sim)
    {
        void Near(BType type, float minR)
        {
            for (float r = minR; r < 40; r += 1)
            for (float a = 0; a < MathF.Tau; a += 0.2f)
            {
                int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
                if (sim.Place(type, x, y) != null) return;
            }
        }
        Building NearB(BType type, float minR)
        {
            for (float r = minR; r < 45; r += 1)
            for (float a = 0; a < MathF.Tau; a += 0.1f)
            {
                int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
                if (sim.CanPlace(type, x, y, out _)) return sim.Place(type, x, y);
            }
            return null;
        }
        NearB(BType.Well, 4);
        var warehouse = NearB(BType.Warehouse, 6);
        Near(BType.Habitat, 6);
        NearB(BType.GroceryStore, 5);
        var farm = NearB(BType.Farm, 8);
        sim.GrantTech(Techs.Drills);
        var mine = NearB(BType.Mine, 5);
        var smelter = NearB(BType.Smelter, 4);
        var resin = NearB(BType.Mine, 5);
        // A painted grain field in an irregular shape.
        var grain = sim.PlaceFarm(FertileBlob(sim, 22, 6), Crop.Grain);
        foreach (var b in new[] { farm, mine, smelter, resin, grain })
            if (b != null) sim.SetBuildingGather(b, true);
        for (int i = 0; i < 6; i++) Near(BType.Wall, 9);

        // Water: a pump on the shore, a drink station on a pipe beside it, and a tank further in.
        Building pump = null;
        for (int y = 2; y < sim.Map.H - 2 && pump == null; y++)
        for (int x = 2; x < sim.Map.W - 2 && pump == null; x++)
        {
            if (Math.Abs(x - sim.Map.CenterX) + Math.Abs(y - sim.Map.CenterY) > 40) continue;
            if (!sim.CanPlace(BType.WaterPump, x, y, out _)) continue;
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int lx = x + dx, ly = y + dy, px = lx + dx, py = ly + dy;
                int tx = lx + 2 * dx - (dx < 0 ? 1 : 0), ty = ly + 2 * dy - (dy < 0 ? 1 : 0);
                if (!sim.CanPlace(BType.Pipe, lx, ly, out _) || !sim.CanPlace(BType.DrinkStation, lx, ly, out _)) continue;
                if (!sim.CanPlace(BType.Pipe, px, py, out _) || !sim.CanPlace(BType.WaterTank, tx, ty, out _)) continue;
                pump = sim.Place(BType.WaterPump, x, y);
                sim.Place(BType.Pipe, lx, ly);
                sim.Place(BType.DrinkStation, lx, ly);
                sim.Place(BType.Pipe, px, py);
                sim.Place(BType.WaterTank, tx, ty);
                break;
            }
        }
        // A short pier out over the water next to the pump.
        if (pump != null)
            foreach (var (dx, dy) in new[] { (0, 1), (0, -1), (1, 0), (-1, 0) })
            {
                int i = sim.Map.Idx(pump.X + dx, pump.Y + dy);
                if (sim.Map.IsWater(i) && sim.CanPlace(BType.Road, pump.X + dx, pump.Y + dy, out _)) { sim.Place(BType.Road, pump.X + dx, pump.Y + dy); break; }
            }
        ConnectPower(sim, smelter);
        ConnectPower(sim, pump);
        sim.DamageBuilding(sim.ShieldGenerator, 2500);
        sim.SetRepairOrder(sim.ShieldGenerator, true);
        // A planned expansion: outlines only until Start Job.
        for (int k = 0; k < 2; k++)
            for (float r = 13; r < 40; r += 1)
            {
                int x = (int)sim.Map.CenterX - (int)r, y = (int)sim.Map.CenterY + 4 + k * 4;
                if (sim.Place(BType.Habitat, x, y, plan: true) != null) break;
            }
    }

    /// <summary>Fertile free tiles spreading out from the first one found past a radius.</summary>
    private static List<int> FertileBlob(Simulation sim, int count, float minR)
    {
        var result = new List<int>();
        int seed = -1;
        for (float r = minR; r < 45 && seed < 0; r += 1)
        for (float a = 0; a < MathF.Tau && seed < 0; a += 0.05f)
        {
            int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
            if (sim.CanFarmTile(x, y, out _)) seed = sim.Map.Idx(x, y);
        }
        if (seed < 0) return result;
        var queue = new Queue<int>();
        queue.Enqueue(seed);
        var seen = new HashSet<int> { seed };
        while (queue.Count > 0 && result.Count < count)
        {
            int i = queue.Dequeue();
            int x = i % sim.Map.W, y = i / sim.Map.W;
            if (!sim.CanFarmTile(x, y, out _)) continue;
            result.Add(i);
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
            {
                int n = sim.Map.Idx(x + dx, y + dy);
                if (seen.Add(n)) queue.Enqueue(n);
            }
        }
        return result;
    }

    private static void ConnectPower(Simulation sim, Building b)
    {
        if (b == null) return;
        float x0 = sim.Lander.CenterX, y0 = sim.Lander.CenterY, x1 = b.CenterX, y1 = b.CenterY;
        float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int steps = (int)MathF.Ceiling(len / 5f);
        for (int k = 1; k <= steps; k++)
        {
            float f = k / (float)steps;
            int px = (int)(x0 + (x1 - x0) * f), py = (int)(y0 + (y1 - y0) * f);
            bool placed = false;
            for (int r = 0; r < 4 && !placed; r++)
            for (int dy = -r; dy <= r && !placed; dy++)
            for (int dx = -r; dx <= r && !placed; dx++)
                placed = sim.Place(BType.PowerPole, px + dx, py + dy) != null;
        }
    }

    private static void DemoHarvest(Simulation sim)
    {
        int cx = (int)sim.Map.CenterX, cy = (int)sim.Map.CenterY;
        for (int r = 4; r < 40; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || !sim.CanHarvestTile(cx + dx, cy + dy)) continue;
            sim.OrderHarvest(cx + dx - 2, cy + dy - 1, cx + dx + 2, cy + dy + 1);
            return;
        }
    }

    private static void DemoFish(Simulation sim)
    {
        for (float r = 3; r < 60; r += 1)
        for (float a = 0; a < MathF.Tau; a += 0.05f)
        {
            int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
            if (!sim.Map.InBounds(x, y) || !sim.Map.IsWater(sim.Map.Idx(x, y)) || !sim.CanHarvestTile(x, y)) continue;
            sim.OrderHarvest(x - 2, y - 2, x + 2, y + 2);
            return;
        }
    }

    private static Building PlaceAround(Simulation sim, BType type, float minR)
    {
        var l = sim.Lander;
        for (float r = minR; r < 30; r += 0.5f)
        for (float a = 0; a < MathF.Tau; a += 0.15f)
        {
            int x = (int)(l.CenterX + MathF.Cos(a) * r), y = (int)(l.CenterY + MathF.Sin(a) * r);
            if (sim.CanPlace(type, x, y, out _)) return sim.Place(type, x, y);
        }
        return null;
    }

    private static void DemoResearch(Simulation sim)
    {
        var arc = PlaceAround(sim, BType.Arc, 4);
        var lab = PlaceAround(sim, BType.ResearchFacility, 4);
        if (lab != null) sim.SetBuildingGather(lab, true);
        // The lander takes nothing new: blueprints need a warehouse.
        PlaceAround(sim, BType.Warehouse, 5);
        foreach (var b in new[] { arc, lab })
        {
            if (b == null) continue;
            // A pole next to each so they're on the lander's grid.
            for (int d = 0; d < 16; d++)
                if (sim.Place(BType.PowerPole, b.X - 1 + d % 4 * (b.W + 1) / 3, b.Y - 1 + d / 4 * (b.H + 1) / 3) != null) break;
        }
        sim.Lander.Store.Add(Res.Resin, 80);
        sim.GrantTech(Techs.Smelting2);
        sim.SetResearch(Techs.Husbandry);
        sim.QueueResearch(Techs.Drills);
        sim.QueueResearch(Techs.Smelting2);
        sim.QueueResearch(Techs.Smelting3);
    }

    /// <summary>A tier 2 colony: every tier 1 tech, most of tier 2, and its buildings up and powered.</summary>
    private static void DemoTier2(Simulation sim)
    {
        foreach (var t in Techs.InTier(1)) sim.GrantTech(t.Id);
        foreach (var t in Techs.InTier(2))
            if (t.Id is not (Techs.EarthUplink or Techs.Prototyping3)) sim.GrantTech(t.Id);
        bool free = sim.FreeBuild;
        sim.FreeBuild = true;
        var arc = PlaceAround(sim, BType.Arc, 4);
        var proto = PlaceAround(sim, BType.PrototypeFacility, 4);
        var armory = PlaceAround(sim, BType.Armory, 5);
        var radar = PlaceAround(sim, BType.RadarTower, 6);
        // The infirmary sits on a pipe that runs to a water tank beside it.
        Building inf = null;
        var l = sim.Lander;
        for (float r = 7; r < 30 && inf == null; r += 0.5f)
        for (float a = 0; a < MathF.Tau && inf == null; a += 0.15f)
        {
            int x = (int)(l.CenterX + MathF.Cos(a) * r), y = (int)(l.CenterY + MathF.Sin(a) * r);
            if (!sim.CanPlace(BType.Infirmary, x, y, out _) || !sim.CanPlace(BType.WaterTank, x - 3, y, out _) || !sim.CanPlace(BType.Pipe, x - 1, y, out _)) continue;
            inf = sim.Place(BType.Infirmary, x, y);
            sim.Place(BType.Pipe, x, y);
            sim.Place(BType.Pipe, x - 1, y);
            var tank = sim.Place(BType.WaterTank, x - 3, y);
            tank?.Store.Add(Res.Water, 400);
        }
        foreach (var b in new[] { arc, proto, armory, radar, inf }) ConnectPower(sim, b);
        // A geothermal plant on the vent nearest the lander.
        Building geo = null;
        float best = float.MaxValue;
        (int x, int y) spot = (-1, -1);
        for (int i = 0; i < sim.Map.Count; i++)
        {
            if (sim.Map.Deposit[i] != Deposit.Vent) continue;
            int vx = i % sim.Map.W, vy = i / sim.Map.W;
            float d = (vx - l.CenterX) * (vx - l.CenterX) + (vy - l.CenterY) * (vy - l.CenterY);
            if (d < best && sim.CanPlace(BType.GeothermalPlant, vx, vy, out _)) { best = d; spot = (vx, vy); }
        }
        if (spot.x >= 0) { geo = sim.Place(BType.GeothermalPlant, spot.x, spot.y); ConnectPower(sim, geo); }
        // A row of landmines out toward the shield.
        int mines = 0;
        for (float r = 16; r < 30 && mines == 0; r += 1)
        {
            int mx = (int)(l.CenterX + r), my = (int)l.CenterY;
            for (int k = -3; k <= 3; k++) if (sim.Place(BType.Landmine, mx, my + k) != null) mines++;
        }
        sim.SandboxFinishSites();
        sim.FreeBuild = free;
        if (proto != null) sim.SetBuildingGather(proto, true);
        if (armory != null) sim.SetBuildingGather(armory, true);
        l.Store.Add(Res.Blueprints, 40);
        l.Store.Add(Res.Schematics, 6);
        l.Store.Add(Res.Rifles, 4);
        l.Store.Add(Res.RefIron, 40);
        l.Store.Add(Res.RefCopper, 20);
        // Two colonists got hurt last night.
        for (int i = 0; i < 2 && i < sim.Colonists.Count; i++) sim.Colonists[i].Hp = 35 + 10 * i;
        sim.SetResearch(Techs.EarthUplink);
    }

    private static (int x, int y) _demoBeltOrigin = (-1, -1);

    /// <summary>The SimCheck conveyor layout, built instantly beside the lander, with the camera on it.</summary>
    private static void DemoBelts(View.GameScreen game)
    {
        var sim = game.Sim;
        sim.GrantTech(Techs.Conveyors);
        int ox = -1, oy = -1;
        for (float rad = 8; rad < 50 && ox < 0; rad += 1f)
        for (float a = 0; a < MathF.Tau && ox < 0; a += 0.2f)
        {
            int x0 = (int)(sim.Map.CenterX + MathF.Cos(a) * rad), y0 = (int)(sim.Map.CenterY + MathF.Sin(a) * rad);
            bool clear = true;
            for (int y = y0 - 1; y < y0 + 11 && clear; y++)
            for (int x = x0 - 1; x < x0 + 15 && clear; x++)
                clear = sim.CanPlace(BType.Belt, x, y, out _);
            if (clear) { ox = x0; oy = y0; }
        }
        if (ox < 0) return;
        _demoBeltOrigin = (ox, oy);
        Building Put(BType t, int x, int y, int dir = 0)
        {
            var b = sim.Place(t, ox + x, oy + y, false, dir);
            if (b == null) return null;
            b.UnderConstruction = false; b.Hp = b.Def.MaxHp; b.Status = BuildingStatus.Ok;
            sim.BuildingsVersion++;
            return b;
        }
        const int E = 0, S = 1, N = 3;
        var src = Put(BType.Warehouse, 0, 0);
        src.Store.Add(Res.Iron, 300);
        src.Store.Add(Res.Copper, 300);
        sim.SetFilter(Put(BType.Loader, 3, 0, E), Res.Iron);       // unload iron
        sim.SetFilter(Put(BType.Loader, 3, 2, E), Res.Copper);     // unload copper
        Put(BType.Belt, 4, 0, E); Put(BType.Belt, 5, 0, E);
        Put(BType.Belt, 4, 2, E); Put(BType.Belt, 5, 2, E); Put(BType.Belt, 6, 2, N); Put(BType.Belt, 6, 1, N);
        Put(BType.Merger, 6, 0, E);                                  // iron from the back, copper from the right
        var smart = Put(BType.SmartSplitter, 7, 0, E);
        sim.SetRule(smart, 0, SplitRules.None); sim.SetRule(smart, 1, (int)Res.Copper); sim.SetRule(smart, 2, SplitRules.Rest);
        Put(BType.Belt, 8, 0, E); Put(BType.Loader, 9, 0, E);       // copper loads warehouse A
        Put(BType.Warehouse, 10, 0);
        Put(BType.Belt, 7, 1, S); Put(BType.Belt, 7, 2, S); Put(BType.Loader, 7, 3, S); // iron loads warehouse B
        Put(BType.Warehouse, 6, 4);
        Put(BType.PowerPole, 3, 3); Put(BType.SolarPanel, 3, 4); Put(BType.PowerPole, 3, 6);
        sim.SetFilter(Put(BType.Loader, 1, 3, S), Res.Iron);
        Put(BType.Belt, 1, 4, S); Put(BType.Belt, 1, 5, S); Put(BType.Loader, 1, 6, S);
        Put(BType.Smelter, 1, 7);
        Put(BType.Loader, 3, 8, E);                                  // smelter output
        Put(BType.Belt, 4, 8, E); Put(BType.Belt, 5, 8, E); Put(BType.Belt, 6, 8, N); Put(BType.Loader, 6, 7, N);
        // Resin dives under the copper and iron lines on an underground belt and loads warehouse A.
        src.Store.Add(Res.Resin, 200);
        sim.SetFilter(Put(BType.Loader, 3, 1, E), Res.Resin);
        Put(BType.Belt, 4, 1, E);
        Put(BType.Tunnel, 5, 1, E); Put(BType.Tunnel, 8, 1, E);
        Put(BType.Loader, 9, 1, E);
        sim.Day.TimeOfDay = sim.Day.DayStart + 0.05f;
        game.JumpTo(ox + 6.5f, oy + 4.5f);
    }

    private static void DemoMechs(Simulation sim)
    {
        sim.GrantTech(Techs.WorkerMechs);
        sim.GrantTech(Techs.BattleMechs);
        sim.GrantTech(Techs.MechAutonomy);
        var s = sim.Lander.Store;
        s.Add(Res.RefIron, 150); s.Add(Res.RefCopper, 80); s.Add(Res.Resin, 80);
        var store = PlaceAround(sim, BType.Warehouse, 5);
        var wbay = PlaceAround(sim, BType.WorkerBay, 7);
        var bbay = PlaceAround(sim, BType.BattleBay, 7);
        var burner = PlaceAround(sim, BType.BiomassBurner, 6);
        ConnectPower(sim, wbay);
        ConnectPower(sim, bbay);
        ConnectPower(sim, burner);
        _ = store;
    }

    private static void DemoEarth(Simulation sim)
    {
        // A finished launch pad by the lander. The first quota comes early so the pop-up shows.
        PlaceAround(sim, BType.LaunchPad, 5);
        sim.SandboxFinishSites();
        sim.DebugIssueQuota();
        var o = sim.MakeOffer(0);
        o.Accepted = true;
        sim.Offers.Add(o);
        sim.Offers.Add(sim.MakeOffer(3));
    }

    private static void DemoFood(Simulation sim)
    {
        var l = sim.Lander;
        sim.GrantTech(Techs.Husbandry);
        bool kitchen = false;
        for (float r = 3; r < 12 && !kitchen; r += 1)
        for (float a = 0; a < MathF.Tau && !kitchen; a += 0.2f)
        {
            int x = (int)(l.CenterX + MathF.Cos(a) * r), y = (int)(l.CenterY + MathF.Sin(a) * r);
            if (sim.CanPlace(BType.Kitchen, x, y, out _)) kitchen = sim.Place(BType.Kitchen, x, y) != null;
        }
        for (float r = 8; r < 30; r += 1)
        {
            int x = (int)(l.CenterX - r), y = (int)l.CenterY + 4;
            if (sim.CanPlace(BType.Stable, x, y, out _)) { sim.Place(BType.Stable, x, y); break; }
        }
        l.Store.Add(Res.Grain, 80);
        l.Store.Add(Res.Meat, 20);
    }
}
