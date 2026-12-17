using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// The whole game state and rules for one Biosphere, with no engine code.
/// It runs on a fixed tick (20 per second of game time); 2x and 3x speed just
/// run more ticks per frame. Rendering reads the public lists and arrays.
/// </summary>
public sealed partial class Simulation
{
    public const int TickRate = 20;
    public const float Dt = 1f / TickRate;
    public const float ReferenceDaySeconds = 720f; // needs are tuned to a 12-minute day
    public const int DefaultPriority = 5;

    public readonly MapSettings Settings;
    public readonly WorldMap Map;
    public readonly DifficultyRules Rules;
    public readonly DayCycle Day;
    public readonly PowerGrid Power = new();
    public readonly FlowField Flow;
    public readonly Pathfinder Paths;
    /// <summary>Mechs path like colonists but may cross the shield.</summary>
    public readonly Pathfinder MechPaths;
    private readonly Rng _rng;

    /// <summary>
    /// What's in storage: warehouses for items, tanks (and the lander's supply) for water.
    /// This is what the top bar shows. Recomputed every tick.
    /// </summary>
    public readonly Inventory Stock = new();
    /// <summary>Items still sitting in production bins, waiting to be gathered.</summary>
    public readonly Inventory InBins = new();

    public readonly List<Building> Buildings = new();   // index = id; null when removed
    public readonly List<Colonist> Colonists = new();
    public readonly List<Alien> Aliens = new();
    public readonly List<GameEvent> Events = new();
    public readonly List<Shot> PendingShots = new();

    /// <summary>Building id + 1 at each tile on the main layer, 0 for empty.</summary>
    public readonly int[] BuildingAt;
    /// <summary>Pipe id + 1 at each tile on the pipe layer.</summary>
    public readonly int[] PipeAt;
    /// <summary>Harvest zone occupancy (id + 1).</summary>
    public readonly int[] ZoneAt;
    /// <summary>Player-painted priority per tile, 1 (lowest) to 10 (highest).</summary>
    public readonly byte[] Priority;
    /// <summary>Tiles painted with the Gather tool: bins on them get emptied into warehouses.</summary>
    public readonly bool[] GatherMark;

    public long TickCount;
    public float Time;
    public float Pollution;
    public int AliensKilled;
    public int Crew = 4;
    public string GameOverReason;
    public bool IsGameOver => GameOverReason != null;
    public bool ShieldOpen { get; private set; }
    public int NextRaidSize { get; private set; }

    /// <summary>Bumped whenever buildings are added, removed or finished. The renderer watches it.</summary>
    public int BuildingsVersion;
    /// <summary>Bumped whenever a building's health, status or contents change enough to redraw.</summary>
    public int BuildingsVisualVersion;
    /// <summary>Bumped when priorities or gather marks are painted.</summary>
    public int MarksVersion;

    public Building ShieldGenerator { get; private set; }
    public Building Lander { get; private set; }

    private bool _powerDirty = true, _flowDirty = true, _fluidDirty = true;
    private float _flowTimer, _assignTimer, _boardTimer;
    private DayPhase _lastPhase;
    private int _nextColonistId, _nextAlienId;
    private readonly List<int> _flowTargets = new();

    public Simulation(MapSettings settings) : this(settings, null) { }

    /// <summary>
    /// With a map, builds an empty shell around it for a save to fill in (see Simulation.Save.cs).
    /// Without one, generates the map and sets up a fresh landing.
    /// </summary>
    private Simulation(MapSettings settings, WorldMap loadedMap)
    {
        Settings = settings.Clone();
        Rules = DifficultyRules.For(Settings.Difficulty);
        Map = loadedMap ?? MapGenerator.Generate(Settings);
        _rng = new Rng(Rng.Mix(Map.Seed, 999));
        BuildingAt = new int[Map.Count];
        PipeAt = new int[Map.Count];
        ZoneAt = new int[Map.Count];
        Priority = new byte[Map.Count];
        Array.Fill(Priority, (byte)DefaultPriority);
        GatherMark = new bool[Map.Count];
        Day = new DayCycle(Settings.DayLengthMinutes * 60f, 0.12f);
        _lastPhase = Day.Phase;
        Flow = new FlowField(Map);
        // Roads are a quarter faster to walk, so paths prefer them.
        Paths = new Pathfinder(Map.W, Map.H, ColonistPassable, IsRoadTile);
        MechPaths = new Pathfinder(Map.W, Map.H, MechPassable, IsRoadTile);
        if (loadedMap != null) return;

        SetupStart();
        RebuildPower();
        RebuildFluids();
        RecomputeFlow();
        UpdateStock();
        HistoryDay = Day.Day;
        ResetHoldings();
        AddEvent(EventLevel.Info, $"Landfall. Day 1 of the contract. Night falls in {Math.Round(Day.SecondsUntilNight / 60f)} min.");
        AddEvent(EventLevel.Info, "Supplies are in the lander, but nothing new can be stored there: build a Warehouse first. Then a Habitat (the lander has no bunks) and a well by the pond. Harvest stone, ore and bio-resin by hand (M) until you research Drills. Build a Launch Pad before tomorrow's quota.");
        SetupEarth();
    }

    // ------------------------------------------------------------------ setup

    private void SetupStart()
    {
        int cx = (int)Map.CenterX, cy = (int)Map.CenterY;
        ShieldGenerator = AddBuilding(BType.ShieldGenerator, cx - 1, cy - 1, built: true);
        Lander = AddBuilding(BType.Lander, cx - 6, cy - 1, built: true);
        // Starter weapon kit: one turret covering the generator, powered by the lander.
        AddBuilding(BType.GunTurret, cx - 1, cy + 3, built: true);

        // The generator's tiles start at priority 9 so its repairs come first.
        PaintPriority(ShieldGenerator.X, ShieldGenerator.Y, ShieldGenerator.X + 2, ShieldGenerator.Y + 2, 9);

        // Landing supplies sit in the lander, which is the first warehouse.
        float rich = Settings.StartingRichness;
        var s = Lander.Store;
        // About 3 days of food and 5 of water for a 12-person crew (1 meal + 2 drinks a day).
        s[Res.Food] = 40;
        s[Res.Water] = 75;
        s[Res.Stone] = (int)(250 * rich);
        s[Res.Iron] = (int)(150 * rich);
        s[Res.Copper] = (int)(100 * rich);
        s[Res.Resin] = (int)(60 * rich);
        s[Res.RefIron] = 40;
        s[Res.RefCopper] = 24;

        for (int i = 0; i < Settings.StartingCrew; i++)
        {
            float a = i * 2.4f;
            float x = Lander.CenterX + MathF.Cos(a) * (2.5f + (i % 3));
            float y = Lander.CenterY + 2.5f + MathF.Sin(a) * 1.5f;
            int tx = (int)x, ty = (int)y;
            if (!Map.InBounds(tx, ty) || !ColonistPassable(Map.Idx(tx, ty))) { x = Lander.CenterX; y = Lander.Y + 3.5f; }
            SpawnColonist(x, y);
        }
    }

    public Colonist SpawnColonist(float x, float y)
    {
        var c = new Colonist
        {
            Id = _nextColonistId++,
            Name = Names.RandomName(_rng),
            Backstory = Names.RandomBackstory(_rng),
            X = x, Y = y, PrevX = x, PrevY = y,
            // These three draws used to roll starting food, water and rest. They are kept so a
            // seed still plays out the same way (Earth quotas come from the same random stream).
            HarvestProgress = 0f * (_rng.Range(0.7f, 1f) + _rng.Range(0.7f, 1f) + _rng.Range(0.75f, 1f)),
            JobSearchTimer = _rng.Range(0f, 0.5f),
        };
        InitNeeds(c);
        Colonists.Add(c);
        return c;
    }

    // ------------------------------------------------------------------ tick

    public void Tick()
    {
        if (IsGameOver) return;
        TickCount++;
        Time += Dt;
        if (PendingShots.Count > 4000) PendingShots.RemoveRange(0, PendingShots.Count - 2000);

        if (Day.Advance(Dt)) MorningNeeds();
        if (Day.Day != HistoryDay) RollHistory(Day.Day);
        var phase = Day.Phase;
        if (phase != _lastPhase)
        {
            OnPhaseChanged(phase);
            _lastPhase = phase;
        }

        if (_powerDirty) RebuildPower();
        if (_fluidDirty) RebuildFluids();
        _flowTimer -= Dt;
        if (_flowDirty && _flowTimer <= 0) RecomputeFlow();

        _assignTimer -= Dt;
        if (_assignTimer <= 0)
        {
            _assignTimer = 1f;
            AssignBeds();
            AssignWorkplaces();
        }
        _boardTimer -= Dt;
        if (_boardTimer <= 0)
        {
            _boardTimer = 0.5f;
            RebuildJobBoard();
        }

        Power.Tick(Dt, Day.Daylight, PowerWanted);
        TickFluids();
        if (FreeBuild) SandboxFinishSites();
        UpdateBuildings();
        UpdateBelts();
        UpdateColonists();
        UpdateMechs();
        UpdateTurrets();
        UpdateEarth();
        UpdateRaidWaves();
        UpdateAliens();
        UpdateMines();
        Cleanup();
        if (_pendingPiles.Count > 0) FlushPiles();
        UpdateStock();
        UpdateHistory();

        float absorbed = Pollution * 0.0015f * Dt;
        Pollution = Math.Max(0, Pollution - absorbed);
        PollutionAbsorbed[0] += absorbed;
        CheckGameOver();
    }

    private void OnPhaseChanged(DayPhase phase)
    {
        switch (phase)
        {
            case DayPhase.Dusk:
                DuskNeeds();
                EarthOnDusk();
                NextRaidSize = PlannedRaidSize();
                if (NextRaidSize > 0 && HasRadar)
                    AddEvent(EventLevel.Warning, $"Dusk. Radar picks up about {NextRaidSize} aliens gathering outside the dome. Draft colonists (F) and man the weak spots.");
                else if (NextRaidSize > 0)
                    AddEvent(EventLevel.Warning, "Dusk. Tremors outside the dome: something is gathering. Draft colonists (F) and man the weak spots. A Radar Tower would tell you how many.");
                else
                    AddEvent(EventLevel.Info, "Dusk. The swarm is quiet tonight. Colonists are heading to bed.");
                break;
            case DayPhase.Night:
                EarthOnNight();
                ShieldOpen = true;
                RecomputeFlow();
                ApplySandboxRaid();
                if (NextRaidSize > 0) SpawnRaid(NextRaidSize);
                break;
            case DayPhase.Dawn:
                ShieldOpen = false;
                EarthOnDawn();
                int retreated = 0;
                foreach (var a in Aliens)
                {
                    int i = TileOf(a.X, a.Y);
                    if (i >= 0 && !Map.InDome[i]) { a.Alive = false; retreated++; }
                }
                _flowDirty = true;
                AddEvent(EventLevel.Good, $"Dawn, day {Day.Day}. The shield's weak spots seal up." +
                    (retreated > 0 ? $" {retreated} aliens retreat to their hives." : ""));
                break;
        }
    }

    private void CheckGameOver()
    {
        if (ShieldGenerator == null || !ShieldGenerator.Alive)
            GameOverReason = "The shield generator was destroyed. The dome is gone.";
        else if (Colonists.Count == 0)
            GameOverReason = "Every colonist is dead. The Biosphere falls silent.";
        if (IsGameOver) AddEvent(EventLevel.Danger, GameOverReason);
    }

    private void Cleanup()
    {
        for (int i = Mechs.Count - 1; i >= 0; i--)
            if (!Mechs[i].Alive) Mechs.RemoveAt(i);

        for (int i = Aliens.Count - 1; i >= 0; i--)
            if (!Aliens[i].Alive) { Aliens[i] = Aliens[^1]; Aliens.RemoveAt(Aliens.Count - 1); }

        for (int i = Colonists.Count - 1; i >= 0; i--)
        {
            var c = Colonists[i];
            if (c.Alive) continue;
            AbortJob(c);
            Colonists.RemoveAt(i);
        }
    }

    // ------------------------------------------------------------------ helpers

    public int TileOf(float x, float y)
    {
        int tx = (int)MathF.Floor(x), ty = (int)MathF.Floor(y);
        return Map.InBounds(tx, ty) ? Map.Idx(tx, ty) : -1;
    }

    public Building BuildingAtTile(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return null;
        int id = BuildingAt[Map.Idx(tx, ty)] - 1;
        return id >= 0 ? Buildings[id] : null;
    }

    public Building PileAtTile(int tx, int ty)
    {
        foreach (var b in Buildings)
            if (b != null && b.Alive && b.Def.IsPile && b.X == tx && b.Y == ty) return b;
        return null;
    }

    public Building ZoneAtTile(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return null;
        int id = ZoneAt[Map.Idx(tx, ty)] - 1;
        return id >= 0 ? Buildings[id] : null;
    }

    /// <summary>The occupancy grid for a layer, or null for things that occupy nothing (ground piles).</summary>
    private int[] GridFor(BuildingDef def) => def.Layer switch
    {
        BuildLayer.Pipe => PipeAt,
        BuildLayer.Zone => ZoneAt,
        BuildLayer.None => null,
        _ => BuildingAt,
    };

    public Building PipeAtTile(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return null;
        int id = PipeAt[Map.Idx(tx, ty)] - 1;
        return id >= 0 ? Buildings[id] : null;
    }

    public Building GetBuilding(int id) => id >= 0 && id < Buildings.Count ? Buildings[id] : null;

    /// <summary>
    /// Colonists stay inside the shield, off water (unless a road bridges it) and out of solid buildings.
    /// Mechs may cross the shield (see <see cref="MechPassable"/>); colonists never can.
    /// </summary>
    public bool ColonistPassable(int i)
    {
        if (!Map.Walkable(i) || !Map.InDome[i]) return false;
        int id = BuildingAt[i] - 1;
        if (id < 0) return true;
        var b = Buildings[id];
        return !(b.Def.BlocksColonists && !b.UnderConstruction);
    }

    public void AddEvent(EventLevel level, string text, float x = -1, float y = -1)
    {
        Events.Add(new GameEvent(Time, level, text, x, y));
        if (Events.Count > 80) Events.RemoveAt(0);
    }

    private static float Dist2(float ax, float ay, float bx, float by)
    {
        float dx = ax - bx, dy = ay - by;
        return dx * dx + dy * dy;
    }

    public int Population => Colonists.Count;

    public int TotalBeds
    {
        get
        {
            int n = 0;
            foreach (var b in Buildings) if (b != null && b.Operational) n += b.Def.Beds;
            return n;
        }
    }

    public static string Compass(float dx, float dy)
    {
        float a = MathF.Atan2(dy, dx) * 180f / MathF.PI; // y down: +90 = south
        string[] dirs = { "east", "southeast", "south", "southwest", "west", "northwest", "north", "northeast" };
        int k = (int)MathF.Round(a / 45f);
        k = ((k % 8) + 8) % 8;
        return dirs[k];
    }
}
