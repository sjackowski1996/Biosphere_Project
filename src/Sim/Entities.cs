using System.Collections.Generic;

namespace Biosphere.Sim;

public enum BuildingStatus
{
    Ok,
    UnderConstruction,
    NoPower,
    LowPower,
    NoWorkers,
    MissingInput,
    Depleted,
    NoFuel,
    Idle,
}

public sealed class Building
{
    public int Id;
    public BType Type;
    public BuildingDef Def;
    public int X, Y; // top-left tile
    public float Hp;
    public bool Alive = true;

    public bool UnderConstruction;
    public float BuildProgress; // work-seconds done

    public int Level = 1;
    public int DesiredWorkers;
    public int WorkersPresent;
    public int RecipeIndex;
    public float Progress; // 0..1 of the current cycle
    public BuildingStatus Status;
    public bool Paused;

    public int Network = -1;
    public float PowerSatisfaction = 1f;
    public float FuelSeconds;
    public float Stored; // battery charge in kJ
    public float TurretCooldown;
    public float LastDamagedTime = -999f;

    public float CenterX => X + Def.W * 0.5f;
    public float CenterY => Y + Def.H * 0.5f;

    public bool Contains(int tx, int ty) => tx >= X && ty >= Y && tx < X + Def.W && ty < Y + Def.H;

    public Recipe CurrentRecipe => Def.Recipes == null ? null : Def.Recipes[System.Math.Clamp(RecipeIndex, 0, Def.Recipes.Length - 1)];

    public float SpeedMultiplier => Level switch { 2 => 1.5f, 3 => 2f, _ => 1f };

    public bool Operational => Alive && !UnderConstruction;
}

public enum ColonistState
{
    Idle,
    Working,
    Building,
    Sleeping,
    Drafted,
}

public sealed class Colonist
{
    public int Id;
    public string Name;
    public string Backstory;
    public bool Alive = true;

    public float X, Y, PrevX, PrevY;
    public float Hp = 100f;
    public float Food = 1f, Water = 1f, Rest = 1f;

    public ColonistState State;
    public string Activity = "Idle";
    public int Workplace = -1;   // building id
    public int Bed = -1;         // building id
    public int BuildTarget = -1; // building id
    public bool Drafted;
    public bool HasOrder;
    public float OrderX, OrderY;
    public float AttackCooldown;
    public int TargetAlien = -1;

    // Path following
    public readonly List<int> Path = new();
    public int PathIndex;
    public int PathGoal = -1;
    public float RepathTimer;

    public bool Moving => PathIndex < Path.Count;
}

public enum AlienKind
{
    Skitter,
    Brute,
}

public sealed class Alien
{
    public int Id;
    public AlienKind Kind;
    public bool Alive = true;
    public float X, Y, PrevX, PrevY;
    public float Hp, MaxHp;
    public float Speed, Damage, AttackInterval;
    public float AttackCooldown;
}

public enum EventLevel
{
    Info,
    Good,
    Warning,
    Danger,
}

public sealed record GameEvent(float Time, EventLevel Level, string Text, float X = -1, float Y = -1);

public readonly record struct Shot(float X1, float Y1, float X2, float Y2, bool FromAlien);
