using System;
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
    /// <summary>Colonists working here this tick and the sum of their work speeds (morale, hunger, exhaustion).</summary>
    public int CrewCount;
    /// <summary>Stable: grain eaten so far this cycle (the meat batch is 3x this).</summary>
    public float FedGrain;
    public float CrewSum;
    public int RecipeIndex;
    public float Progress; // 0..1 of the current cycle (farms: of the current stage)
    public FarmStage FarmStage;
    public float StaffSum, StaffTime;  // farms and stables: average staffing over the growing period
    /// <summary>Irrigated farms: seconds of the growing period that had water (scaled by how much).</summary>
    public float WaterSum;
    /// <summary>Water users (not saved, worked out each tick): water asked for this tick, and the share of it the pipes delivered (0..1).</summary>
    public float WaterWant, WaterSat;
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
    /// <summary>Launch pads: Earth's drop pod cargo, waiting for the pad's workers to unload it into storage.</summary>
    public readonly Inventory Unload = new();
    public float UnloadCarry;
    /// <summary>Warehouse filter: which items it accepts (kept in step with <see cref="Limit"/>: true when space is allocated).</summary>
    public readonly bool[] Accepts = NewAccepts();
    /// <summary>
    /// Warehouse space allocated to each item (Song of Syx style). A new warehouse takes nothing:
    /// the player adds items and shares out its space; the shares never add up to more than its capacity.
    /// </summary>
    public readonly int[] Limit = NewLimits();
    /// <summary>Power drawn and made last tick (kW), for the power window.</summary>
    public float PowerDraw, PowerMade;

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

    // ---- Mech bays
    /// <summary>Workshop job in progress: a refit (new weapon or module) or building a replacement mech.</summary>
    public BayTask BayTask;
    public float BayTaskProgress;
    /// <summary>Loadout the refit (or the replacement mech) will get.</summary>
    public MechWeapon RefitWeapon;
    public MechModule RefitModule;
    /// <summary>Loadout the battle mech switches to, free, when the bay is upgraded.</summary>
    public MechWeapon UpgradeWeapon;
    public MechModule UpgradeModule;
    /// <summary>Worker mechs running this building this tick, and the speed bonus they give.</summary>
    public int MechsPresent;
    public float MechBoost = 1f;

    // ---- Conveyors (belts, splitters, filter splitters, unloaders)
    /// <summary>Facing: 0 = east, 1 = south, 2 = west, 3 = north. Only conveyor parts rotate.</summary>
    public int Dir;
    /// <summary>Loader: the only item it passes (Res.Count = any).</summary>
    public Res Filter = Res.Count;
    /// <summary>Smart splitter: a rule per output, left / front / right (see <see cref="SplitRules"/>).</summary>
    public readonly int[] Rules = { SplitRules.Any, SplitRules.Any, SplitRules.Any };
    /// <summary>Items riding this belt tile (or waiting inside a splitter), front first.</summary>
    public readonly List<BeltItem> BeltItems = new();
    /// <summary>Splitters and output ports take turns between outputs (or items) with this.</summary>
    public int RoundRobin;
    /// <summary>Belts only, worked out from the neighbours (not saved): the side items come in from when this belt is a corner, else -1.</summary>
    public int CurveFrom = -1;

    private static int[] NewLimits()
    {
        return new int[(int)Res.Count];
    }

    private static bool[] NewAccepts()
    {
        return new bool[(int)Res.Count];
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
    public bool IsFloor => Planned || Type is BType.Road or BType.Farm or BType.HarvestZone or BType.Pile or BType.Belt or BType.Landmine;
    /// <summary>Order markers that are not real structures (harvest zones, piles on the ground).</summary>
    public bool IsFloorOrder => Type is BType.HarvestZone or BType.Pile;
}

/// <summary>One item on a belt. Pos runs from 0 (where it came on) to 1 (the front edge of the tile).</summary>
public struct BeltItem
{
    public Res Res;
    public float Pos;
    public BeltItem(Res res, float pos) { Res = res; Pos = pos; }
}

/// <summary>Smart splitter output rules. Values 0 and up are a specific item (a Res).</summary>
public static class SplitRules
{
    public const int Any = -1, Rest = -2, Overflow = -3, None = -4;

    public static string Name(int rule) => rule switch
    {
        Any => "Any item",
        Rest => "Everything else",
        Overflow => "Overflow",
        None => "Nothing",
        _ => ResInfo.Name((Res)rule),
    };
}

public enum BayTask
{
    None,
    Refit,
    Rebuild,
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
    Equip,        // fetch a rifle from storage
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

/// <summary>
/// Anything that walks the map and does jobs: colonists and mechs. Hauling,
/// construction, repair and hand harvesting work on this, so a worker mech
/// runs the same errands as a colonist.
/// </summary>
public abstract class Unit
{
    public int Id;
    public string Name;
    public bool Alive = true;

    public float X, Y, PrevX, PrevY;
    public float Hp = 100f;

    public ColonistState State;
    public string Activity = "Idle";
    public Job Job;
    public Res CarryRes;
    public int CarryAmount;
    public float JobSearchTimer;
    /// <summary>Manual harvest: the deposit tile being worked (-1 = none) and progress on the next item.</summary>
    public int HarvestTile = -1;
    public float HarvestProgress;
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

public sealed class Colonist : Unit
{
    public string Backstory;
    /// <summary>
    /// 0..1 meters for bars and charts. They are derived each tick from the day-based
    /// needs below (meal eaten, drinks had, Hungry/Starving, Exhausted) and are not
    /// drained over time any more.
    /// </summary>
    public float Food = 1f, Water = 1f, Rest = 1f;
    /// <summary>Morale as 0..1 (= <see cref="MoraleScore"/> / 100), kept for the charts.</summary>
    public float Morale = 0.5f;

    // ---- day-based needs (see Simulation.Needs.cs)
    /// <summary>0..100, worked out once each morning from yesterday. Reasons are in <see cref="MoraleReasons"/>.</summary>
    public int MoraleScore = 50;
    public readonly List<MoraleReason> MoraleReasons = new();
    /// <summary>Had today's one meal (breakfast, or later in the day if they couldn't).</summary>
    public bool AteToday;
    public Res MealToday = Res.Count;
    public bool MealAtShop;
    /// <summary>Drinks had today: one with breakfast, one after the shift.</summary>
    public int DrinksToday;
    /// <summary>Whole days in a row without a meal: 1 = Hungry, 2+ = Starving.</summary>
    public int DaysHungry;
    /// <summary>Drinks missed in a row: 2+ = Dehydrated.</summary>
    public int MissedDrinks;
    /// <summary>Today's missed drinks already added to <see cref="MissedDrinks"/> (the breakfast one counts at dusk).</summary>
    public int DrinksCharged;
    /// <summary>Seconds slept since dusk, in a bed and on the ground.</summary>
    public float SleepBed, SleepGround;
    /// <summary>Didn't get the minimum sleep last night: slower all day.</summary>
    public bool Exhausted;
    /// <summary>Day number each edible item was last eaten (index = Res), for the variety bonus.</summary>
    public readonly int[] LastAte = NewLastAte();

    public static int[] NewLastAte()
    {
        var a = new int[(int)Res.Count];
        Array.Fill(a, -100);
        return a;
    }

    public int Workplace = -1;   // building id
    public int Bed = -1;         // building id
    public bool Drafted;
    public float NeedRetryTimer;
    /// <summary>Asleep inside a habitat (or the lander), or riding in a mech: hidden, and aliens can't reach them.</summary>
    public bool Indoors;
    /// <summary>Carries a rifle from the Armory: hits harder and farther when drafted.</summary>
    public bool Armed;
    /// <summary>The infirmary (building id) holding a cot for this colonist while they heal, or -1.</summary>
    public int Patient = -1;
}

/// <summary>One line of a colonist's morale breakdown, e.g. ("Prepared meal", +10).</summary>
public readonly record struct MoraleReason(string Text, int Value);

public enum MechKind
{
    Worker,
    Battle,
}

public enum MechWeapon
{
    MachineGun,
    Rockets,
    Laser,
}

public enum MechModule
{
    None,
    HeavyArmor,
    Hotshot,
    GreasedAndTuned,
}

/// <summary>
/// A worker or battle mech. Each lives in its own bay, which powers it,
/// stores its spare parts and repairs it between shifts. Level 1 mechs need
/// a colonist pilot; levels 2 and 3 run on their own.
/// </summary>
public sealed class Mech : Unit
{
    public MechKind Kind;
    /// <summary>The bay (building id) this mech belongs to.</summary>
    public int Bay = -1;
    public int Level = 1;
    public float MaxHp;
    /// <summary>Parked inside its bay: hidden, safe, charging and being repaired.</summary>
    public bool Docked = true;
    /// <summary>The colonist riding inside (-1 = none).</summary>
    public int PilotId = -1;
    /// <summary>Player order: stay in the bay even on shift.</summary>
    public bool StandDown;
    /// <summary>Worker mechs: the building it runs (-1 = logistics: hauling, building, repairs).</summary>
    public int Assigned = -1;
    /// <summary>Battle mechs: where it stands guard each night (set with a move order).</summary>
    public bool HasGuard;
    public float GuardX, GuardY;
    public MechWeapon Weapon;
    public MechModule Module;
    /// <summary>Why it is not working (null = fine), shown in its panel.</summary>
    public string Down;
    public float RepairProgress;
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
