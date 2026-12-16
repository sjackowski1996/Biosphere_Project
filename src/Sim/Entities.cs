using System.Collections.Generic;

namespace Biosphere.Sim;

public enum BuildingStatus
{
    Ok,
    UnderConstruction,
    Planned,
    NoPower,
    LowPower,
    NoWorkers,
    MissingInput,
    Depleted,
    NoFuel,
    Idle,
    OutputFull,
    WaitingForMaterials,
}

public sealed class Building
{
    public int Id;
    public BType Type;
    public BuildingDef Def;
    public int X, Y; // top-left tile
    /// <summary>Footprint size (bounding box). Painted farms have a mask of the tiles they cover.</summary>
    public int W, H;
    public bool[] Mask;
    public int Area = 1;

    // Per-building numbers. Copied from the def, except for painted farms where they scale with area.
    public Cost[] BuildCost;
    public float BuildWork;
    public int Capacity;
    public int MaxWorkers;
    public Crop Crop;
    public float Hp;
    public bool Alive = true;

    public bool UnderConstruction;
    /// <summary>A plan: an outline only. Nothing is hauled or built until the player starts the job.</summary>
    public bool Planned;
    public float BuildProgress; // work-seconds done

    public int Level = 1;
    public int DesiredWorkers;
    public int WorkersPresent;
    public int RecipeIndex;
    public float Progress; // 0..1 of the current cycle (farms: of the current stage)
    public FarmStage FarmStage;
    public float StaffSum, StaffTime;  // farms and stables: average staffing over the growing period
    public BuildingStatus Status;
    public bool Paused;

    public int Network = -1;
    public float PowerSatisfaction = 1f;
    public float FuelSeconds;
    public float Stored; // battery charge in kJ
    public float TurretCooldown;
    public float LastDamagedTime = -999f;

    // ---- Items. Everything physical lives in a building or in a colonist's hands.
    /// <summary>Output bin, warehouse contents, or water (wells, tanks, drink stations).</summary>
    public readonly Inventory Store = new();
    /// <summary>Part of Store promised to a hauler or an eater.</summary>
    public readonly Inventory Reserved = new();
    /// <summary>Items on their way into Store (gathering into a warehouse).</summary>
    public readonly Inventory StoreIncoming = new();
    /// <summary>Delivered materials for construction, an upgrade or a repair step.</summary>
    public readonly Inventory Materials = new();
    public readonly Inventory MaterialsIncoming = new();
    /// <summary>Recipe inputs or fuel waiting to be used.</summary>
    public readonly Inventory Input = new();
    public readonly Inventory InputIncoming = new();
    /// <summary>Warehouse filter: which items it accepts.</summary>
    public readonly bool[] Accepts = NewAccepts();

    public bool UpgradePending;
    public float UpgradeProgress;
    /// <summary>The player ordered a repair. Cleared once the building is back to full health.</summary>
    public bool RepairOrdered;
    public bool Repairing;
    public float RepairProgress;
    public int FluidNetwork = -1;
    public float PumpedLastTick;
    /// <summary>Launch pad: seconds until it can launch again, and whether it launches on its own.</summary>
    public float Cooldown;
    public bool AutoLaunch = true;

    private static bool[] NewAccepts()
    {
        var a = new bool[(int)Res.Count];
        for (int i = 0; i < a.Length; i++) a[i] = i != (int)Res.Water;
        return a;
    }

    public float CenterX => X + W * 0.5f;
    public float CenterY => Y + H * 0.5f;

    /// <summary>Top-left tile that is actually part of the building (painted farms can have gaps).</summary>
    public (int x, int y) Anchor
    {
        get
        {
            if (Mask == null) return (X, Y);
            for (int i = 0; i < Mask.Length; i++) if (Mask[i]) return (X + i % W, Y + i / W);
            return (X, Y);
        }
    }

    public bool Contains(int tx, int ty) => tx >= X && ty >= Y && tx < X + W && ty < Y + H && (Mask == null || Mask[(ty - Y) * W + (tx - X)]);

    public Recipe CurrentRecipe => Def.Recipes == null ? null : Def.Recipes[System.Math.Clamp(RecipeIndex, 0, Def.Recipes.Length - 1)];

    public float SpeedMultiplier => Level switch { 2 => 1.5f, 3 => 2f, _ => 1f };

    public bool Operational => Alive && !UnderConstruction;

    /// <summary>Things aliens walk over instead of chewing: roads, fields, plans, orders, ground piles.</summary>
    public bool IsFloor => Planned || Type is BType.Road or BType.Farm or BType.HarvestZone or BType.Pile;
    /// <summary>Order markers that are not real structures (harvest zones, piles on the ground).</summary>
    public bool IsFloorOrder => Type is BType.HarvestZone or BType.Pile;
}

public enum ColonistState
{
    Idle,
    Working,
    Building,
    Sleeping,
    Drafted,
    Hauling,
    Eating,
}

public enum JobKind
{
    Haul,         // pick up at Source, drop at Target's slot
    Build,        // construction work at Target
    Upgrade,      // upgrade work at Target
    Repair,       // repair work at Target
    Eat,
    Drink,
}

public enum Slot
{
    Materials,
    Input,
    Store,
}

/// <summary>
/// One errand a colonist is doing. The same structure covers construction,
/// hauling and repair, and new job kinds can be added without touching the
/// rest of the colonist logic.
/// </summary>
public sealed class Job
{
    public JobKind Kind;
    public int Target = -1;
    public int Source = -1;
    public Res Res;
    public int Amount;
    public Slot Slot;
    public int Stage;     // haul: 0 = to source, 1 = to target
    public int Priority;
    public bool Gather;   // true when this haul empties an output bin

    public override string ToString() => Kind.ToString();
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
    /// <summary>0..1. Eating at a grocery store raises it, eating from a warehouse lowers it. Scales work and walking speed.</summary>
    public float Morale = 0.6f;

    public ColonistState State;
    public string Activity = "Idle";
    public int Workplace = -1;   // building id
    public int Bed = -1;         // building id
    public Job Job;
    public Res CarryRes;
    public int CarryAmount;
    public float JobSearchTimer;
    /// <summary>Manual harvest: the deposit tile being worked (-1 = none) and progress on the next item.</summary>
    public int HarvestTile = -1;
    public float HarvestProgress;
    public bool Drafted;
    public bool HasOrder;
    public float OrderX, OrderY;
    public float AttackCooldown;
    public int TargetAlien = -1;

    // Path following
    public readonly List<int> Path = new();
    public int PathIndex;
    public int PathGoal = -1;
    public float NeedRetryTimer;
    /// <summary>Asleep inside a habitat (or the lander): hidden, and aliens can't reach them.</summary>
    public bool Indoors;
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
