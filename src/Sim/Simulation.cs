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

    public readonly MapSettings Settings;
    public readonly WorldMap Map;
    public readonly DifficultyRules Rules;
    public readonly Inventory Inv = new();
    public readonly DayCycle Day;
    public readonly PowerGrid Power = new();
    public readonly FlowField Flow;
    public readonly Pathfinder Paths;
    private readonly Rng _rng;

    public readonly List<Building> Buildings = new();   // index = id; null when removed
    public readonly List<Colonist> Colonists = new();
    public readonly List<Alien> Aliens = new();
    public readonly List<GameEvent> Events = new();
    public readonly List<Shot> PendingShots = new();

    /// <summary>Building id + 1 at each tile, 0 for empty.</summary>
    public readonly int[] BuildingAt;

    public long TickCount;
    public float Time;
    public float Pollution;
    public int AliensKilled;
    public int BuildCrew = 3;
    public string GameOverReason;
    public bool IsGameOver => GameOverReason != null;
    public bool ShieldOpen { get; private set; }
    public int NextRaidSize { get; private set; }

    /// <summary>Bumped whenever buildings are added, removed or finished. The renderer watches it.</summary>
    public int BuildingsVersion;
    /// <summary>Bumped whenever a building's health or status changes enough to redraw.</summary>
    public int BuildingsVisualVersion;

    public Building ShieldGenerator { get; private set; }
    public Building Lander { get; private set; }

    private bool _powerDirty = true, _flowDirty = true;
    private float _flowTimer, _assignTimer;
    private DayPhase _lastPhase;
    private int _nextColonistId, _nextAlienId;
    private readonly List<int> _flowTargets = new();

    public Simulation(MapSettings settings)
    {
        Settings = settings.Clone();
        Rules = DifficultyRules.For(Settings.Difficulty);
        Map = MapGenerator.Generate(Settings);
        _rng = new Rng(Rng.Mix(Map.Seed, 999));
        BuildingAt = new int[Map.Count];
        Day = new DayCycle(Settings.DayLengthMinutes * 60f, 0.12f);
        _lastPhase = Day.Phase;
        Flow = new FlowField(Map);
        Paths = new Pathfinder(Map.W, Map.H, ColonistPassable);

        SetupStart();
        RebuildPower();
        RecomputeFlow();
        AddEvent(EventLevel.Info, $"Landfall. Day 1 of the contract. Night falls in {Math.Round(Day.SecondsUntilNight / 60f)} min.");
    }

    // ------------------------------------------------------------------ setup

    private void SetupStart()
    {
        int cx = (int)Map.CenterX, cy = (int)Map.CenterY;
        ShieldGenerator = AddBuilding(BType.ShieldGenerator, cx - 1, cy - 1, built: true);
        Lander = AddBuilding(BType.Lander, cx - 6, cy - 1, built: true);
        // Starter weapon kit: one turret covering the generator, powered by the lander.
        AddBuilding(BType.GunTurret, cx - 1, cy + 3, built: true);

        float rich = Settings.StartingRichness;
        Inv[Res.Food] = 120;
        Inv[Res.Water] = 120;
        Inv[Res.Stone] = (int)(250 * rich);
        Inv[Res.Iron] = (int)(150 * rich);
        Inv[Res.Copper] = (int)(100 * rich);
        Inv[Res.Resin] = (int)(60 * rich);
        Inv[Res.RefIron] = 40;
        Inv[Res.RefCopper] = 24;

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
            Food = _rng.Range(0.7f, 1f),
            Water = _rng.Range(0.7f, 1f),
            Rest = _rng.Range(0.75f, 1f),
        };
        Colonists.Add(c);
        return c;
    }

    // ------------------------------------------------------------------ tick

    public void Tick()
    {
        if (IsGameOver) return;
        TickCount++;
        Time += Dt;
        PendingShotsTrim();

        Day.Advance(Dt);
        var phase = Day.Phase;
        if (phase != _lastPhase)
        {
            OnPhaseChanged(phase);
            _lastPhase = phase;
        }

        if (_powerDirty) RebuildPower();
        _flowTimer -= Dt;
        if (_flowDirty && _flowTimer <= 0) RecomputeFlow();

        _assignTimer -= Dt;
        if (_assignTimer <= 0)
        {
            _assignTimer = 1f;
            AssignBeds();
            AssignJobs();
        }

        Power.Tick(Dt, Day.Daylight, PowerWanted, Inv);
        UpdateBuildings();
        UpdateColonists();
        UpdateTurrets();
        UpdateAliens();
        Cleanup();

        Pollution = Math.Max(0, Pollution - Pollution * 0.0015f * Dt);
        CheckGameOver();
    }

    private void PendingShotsTrim()
    {
        // The renderer drains shots every frame; this is a safety cap for headless runs.
        if (PendingShots.Count > 4000) PendingShots.RemoveRange(0, PendingShots.Count - 2000);
    }

    private void OnPhaseChanged(DayPhase phase)
    {
        switch (phase)
        {
            case DayPhase.Dusk:
                NextRaidSize = PlannedRaidSize();
                if (NextRaidSize > 0)
                    AddEvent(EventLevel.Warning, $"Dusk. Tremors outside the dome: about {NextRaidSize} aliens are gathering. Draft colonists (R) and man the weak spots.");
                else
                    AddEvent(EventLevel.Info, "Dusk. The swarm is quiet tonight. Colonists are heading to bed.");
                break;
            case DayPhase.Night:
                ShieldOpen = true;
                RecomputeFlow();
                if (NextRaidSize > 0) SpawnRaid(NextRaidSize);
                break;
            case DayPhase.Dawn:
                ShieldOpen = false;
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
        for (int i = Aliens.Count - 1; i >= 0; i--)
            if (!Aliens[i].Alive) { Aliens[i] = Aliens[^1]; Aliens.RemoveAt(Aliens.Count - 1); }

        for (int i = Colonists.Count - 1; i >= 0; i--)
        {
            var c = Colonists[i];
            if (c.Alive) continue;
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

    public Building GetBuilding(int id) => id >= 0 && id < Buildings.Count ? Buildings[id] : null;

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
