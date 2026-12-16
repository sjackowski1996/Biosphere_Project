using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public enum BType
{
    ShieldGenerator,
    Lander,
    Habitat,
    Warehouse,
    Farm,
    Well,
    Mine,
    ResinHarvester,
    Smelter,
    BiomassBurner,
    SolarPanel,
    Battery,
    PowerPole,
    Wall,
    GunTurret,
    Road,
    Pipe,
    WaterPump,
    WaterTank,
    DrinkStation,
    GroceryStore,
    HarvestZone,
    Pile,
}

/// <summary>Which occupancy grid a building uses. Pipes sit on their own layer, under other buildings and roads.</summary>
public enum BuildLayer
{
    Main,
    Pipe,
    Zone,   // harvest zones: an order painted on deposit tiles
    None,   // ground piles: no occupancy at all
}

/// <summary>Special placement rules.</summary>
public enum Placement
{
    Land,          // ordinary: inside the dome, on walkable land
    RoadRule,      // land, or water next to land or another road
    PumpRule,      // on water, touching land or a road
    NearWater,     // land within a few tiles of water
    PipeRule,      // land or a road tile, any building may sit on top
    Fertile,       // every tile on fertile soil
}

public enum Crop
{
    Grain,
    Fruit,
    Vegetables,
}

/// <summary>Placeholder crop numbers. Output is per farm tile per minute at full staff.</summary>
public static class Crops
{
    public static readonly Crop[] All = { Crop.Grain, Crop.Fruit, Crop.Vegetables };

    public static Res Output(Crop c) => c switch { Crop.Grain => Res.Grain, Crop.Fruit => Res.Fruit, _ => Res.Vegetables };

    /// <summary>Seconds per harvest.</summary>
    public static float Cycle(Crop c) => c switch { Crop.Grain => 16f, Crop.Fruit => 12f, _ => 10f };

    /// <summary>Items per tile per minute with every worker present.</summary>
    public static float YieldPerTileMinute(Crop c) => c switch { Crop.Grain => 0.6f, Crop.Fruit => 0.4f, _ => 0.5f };

    public static string Name(Crop c) => c.ToString();

    public static string Blurb(Crop c) => c switch
    {
        Crop.Grain => "Highest yield, slow harvests. Staple for later recipes.",
        Crop.Fruit => "Lower yield, but meals of fruit lift morale a little.",
        _ => "Balanced yield, quick harvests.",
    };

    // Farm scaling with area (placeholders).
    public const float ResinPerTile = 1f;           // build cost
    public const float WorkSecondsPerTile = 0.6f;   // build time
    public const int TilesPerWorker = 6;
    public const float UpkeepPerTileMinute = 0.05f; // bio-resin per tile per minute while working
    public const int BinPerTile = 3;
    public const int MaxTiles = 200;

    public static int Workers(int area) => Math.Max(1, (int)Math.Ceiling(area / (float)TilesPerWorker));
    public static int Cost(int area) => Math.Max(3, (int)Math.Ceiling(area * ResinPerTile));
    public static float UpkeepPerMinute(int area) => area * UpkeepPerTileMinute;
    public static float OutputPerMinute(Crop c, int area) => area * YieldPerTileMinute(c);
}

public sealed class Recipe
{
    public string Name;
    public Cost[] In = System.Array.Empty<Cost>();
    public Cost[] Out = System.Array.Empty<Cost>();
    public float Time = 4f;
    public int MinLevel = 1;
}

/// <summary>
/// Static description of a building type. All balance numbers live here (and in
/// <see cref="BuildingDefs"/>) so they are easy to tweak in one place.
/// Power is in kW, battery capacity in kJ, times in seconds of game time at 1x.
/// </summary>
public sealed class BuildingDef
{
    public BType Type;
    public string Name;
    public string Short;
    public string Category;
    public string Description;
    public int W = 1, H = 1;
    public Cost[] Cost = System.Array.Empty<Cost>();
    public float BuildWork = 5f;
    public bool Buildable = true;
    public float MaxHp = 200f;
    public BuildLayer Layer = BuildLayer.Main;
    public Placement Placement = Placement.Land;

    public int Workers;
    public float PowerUse;
    public float PowerGen;
    public bool Solar;
    public Res FuelRes = Res.Count; // Res.Count = no fuel
    public float SupplyRadius;
    public float WireReach;
    public float BatteryCapacity;
    public int Beds;
    public float Pollution;
    public Deposit[] NeedsDeposit;
    public Recipe[] Recipes;
    public Cost[][] UpgradeCost; // index 0 = cost to reach level 2, 1 = level 3
    public float UpgradeWork = 15f;
    public Cost[] RepairCost;    // materials for a full repair; null = 30% of the build cost
    public bool BlocksColonists;

    // Storage
    public int StorageCapacity;  // items held in Store (output bin, warehouse, water)
    public bool IsWarehouse;     // general storage; counted in the top bar
    public bool IsFluid;         // joins the pipe network
    public bool IsWaterTank;     // counted in the top bar
    public bool DrinkSource;     // colonists drink here
    public bool IsShop;          // grocery: its workers stock food from warehouses, colonists eat here
    public bool PaintedZone;     // farms: painted tile by tile with the farm tool, not placed as a block
    public bool IsPile;          // items left on the ground: always gathered, decays
    public float PumpRate;       // water per second

    public float TurretRange, TurretDamage, TurretCooldown;

    public bool IsGenerator => PowerGen > 0;
    public bool IsPole => SupplyRadius > 0;
    public bool IsBattery => BatteryCapacity > 0;
    public bool IsTurret => TurretRange > 0;
    public bool BurnsFuel => FuelRes != Res.Count;
    public int MaxLevel => UpgradeCost == null ? 1 : UpgradeCost.Length + 1;
    /// <summary>Production buildings keep their output in a small bin until it's gathered.</summary>
    public bool HasOutputBin => !IsWarehouse && !IsFluid && !DrinkSource && !IsShop && StorageCapacity > 0;
}

public static class BuildingDefs
{
    public static readonly string[] Categories = { "Colony", "Logistics", "Production", "Water", "Power", "Defense" };

    private static readonly Dictionary<BType, BuildingDef> Defs = new();
    public static readonly List<BuildingDef> All = new();

    public static BuildingDef Get(BType t) => Defs[t];

    private static Cost C(Res r, int n) => new(r, n);

    static BuildingDefs()
    {
        // ------------------------------------------------------------ colony
        Add(new BuildingDef
        {
            Type = BType.ShieldGenerator, Name = "Shield Generator", Short = "SHIELD", Category = "Colony",
            Description = "Projects the dome. Powered by Earth, not your grid. It does not heal on its own: colonists repair it with hauled materials. If it is destroyed, the colony is lost.",
            W = 3, H = 3, Buildable = false, MaxHp = 6000, BlocksColonists = true,
            RepairCost = new[] { C(Res.Iron, 40), C(Res.Stone, 40) },
        });
        Add(new BuildingDef
        {
            Type = BType.Lander, Name = "Colony Lander", Short = "LANDER", Category = "Colony",
            Description = "The ship you arrived in. Small reactor, power coverage, a few bunks, and your first warehouse. Its tanks hold the landing water supply (colonists drink here) until you build wells.",
            W = 3, H = 3, Buildable = false, MaxHp = 1500, PowerGen = 40, SupplyRadius = 5.5f, WireReach = 9, Beds = 6,
            BlocksColonists = true, IsWarehouse = true, StorageCapacity = 1200, Workers = 2, DrinkSource = true,
            RepairCost = new[] { C(Res.Iron, 30), C(Res.Copper, 10) },
        });
        Add(new BuildingDef
        {
            Type = BType.Habitat, Name = "Habitat", Short = "HAB", Category = "Colony",
            Description = "Bunks for 10 colonists. Without a bed they sleep rough and recover half as fast.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 30), C(Res.Iron, 10) }, BuildWork = 20, MaxHp = 400,
            Beds = 10, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.GroceryStore, Name = "Grocery Store", Short = "FOOD", Category = "Colony",
            Description = "Its 2 clerks fetch food from warehouses and stock the shelves (40). Colonists eat here, which is good for morale. Eating straight from a warehouse hurts morale.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 20), C(Res.Resin, 10) }, BuildWork = 12, MaxHp = 250,
            Workers = 2, IsShop = true, StorageCapacity = 40, BlocksColonists = true,
        });

        // ------------------------------------------------------------ logistics
        Add(new BuildingDef
        {
            Type = BType.Warehouse, Name = "Warehouse", Short = "STORE", Category = "Logistics",
            Description = "Holds 600 items. Only stored items count in the top bar. Choose what it accepts in its panel. Its 2 warehouse workers gather from nearby buildings on their own.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 10) }, BuildWork = 18, MaxHp = 400,
            IsWarehouse = true, StorageCapacity = 600, Workers = 2, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Road, Name = "Road", Short = "", Category = "Logistics",
            Description = "A walkway. Can be built out over water, starting from the shore, to reach pump spots. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Stone, 2) }, BuildWork = 1.5f, MaxHp = 100, Placement = Placement.RoadRule,
        });

        // ------------------------------------------------------------ production
        Add(new BuildingDef
        {
            Type = BType.Farm, Name = "Farm", Short = "FARM", Category = "Production",
            Description = "Painted tile by tile on fertile soil with the Farm tool. Pick grain, fruit or vegetables. Build cost, bio-resin upkeep, workers and harvest all scale with the area. Gather the crop to a warehouse.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 9) }, BuildWork = 5, MaxHp = 150, Placement = Placement.Fertile,
            Workers = 2, Pollution = 0.02f, StorageCapacity = 30, PaintedZone = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Mine, Name = "Mine", Short = "MINE", Category = "Production",
            Description = "Digs stone, iron, copper or xeno-crystal from the deposit underneath into a small bin (20). Needs 3 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 20), C(Res.Stone, 10) }, BuildWork = 12, MaxHp = 250,
            Workers = 3, Pollution = 0.08f, StorageCapacity = 20,
            NeedsDeposit = new[] { Deposit.Stone, Deposit.Iron, Deposit.Copper, Deposit.Xeno },
            Recipes = new[] { new Recipe { Name = "Extract", Time = 3 } },
        });
        Add(new BuildingDef
        {
            Type = BType.ResinHarvester, Name = "Resin Harvester", Short = "RESN", Category = "Production",
            Description = "Taps native flora for bio-resin (fuel, power poles, farms). Place on purple flora. Needs 2 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 10), C(Res.Stone, 5) }, BuildWork = 8, MaxHp = 150,
            Workers = 2, Pollution = 0.03f, StorageCapacity = 20,
            NeedsDeposit = new[] { Deposit.Resin },
            Recipes = new[] { new Recipe { Name = "Harvest", Time = 3 } },
        });
        Add(new BuildingDef
        {
            Type = BType.Smelter, Name = "Smelter", Short = "SMLT", Category = "Production",
            Description = "Refines stone, iron and copper. Ore is hauled in from warehouses; output waits in a small bin. Level 3 can refine xeno-crystal. Needs power and 2 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 10) }, BuildWork = 15, MaxHp = 300,
            Workers = 2, PowerUse = 25, Pollution = 0.12f, StorageCapacity = 20, UpgradeWork = 20,
            Recipes = new[]
            {
                new Recipe { Name = "Refined iron", In = new[] { C(Res.Iron, 2) }, Out = new[] { C(Res.RefIron, 1) }, Time = 4 },
                new Recipe { Name = "Refined copper", In = new[] { C(Res.Copper, 2) }, Out = new[] { C(Res.RefCopper, 1) }, Time = 4 },
                new Recipe { Name = "Refined stone", In = new[] { C(Res.Stone, 2) }, Out = new[] { C(Res.RefStone, 1) }, Time = 3 },
                new Recipe { Name = "Refined xeno-crystal", In = new[] { C(Res.Xeno, 3) }, Out = new[] { C(Res.RefXeno, 1) }, Time = 8, MinLevel = 3 },
            },
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 20), C(Res.RefCopper, 10) },
                new[] { C(Res.RefIron, 40), C(Res.RefCopper, 30), C(Res.RefStone, 40) },
            },
        });

        // ------------------------------------------------------------ water
        Add(new BuildingDef
        {
            Type = BType.Well, Name = "Well", Short = "WELL", Category = "Water",
            Description = "Early water. Must be within 4 tiles of a lake. A worker draws water into it (holds 40) and colonists drink straight from it.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 15) }, BuildWork = 8, MaxHp = 150, Placement = Placement.NearWater,
            Workers = 1, StorageCapacity = 40, DrinkSource = true,
            Recipes = new[] { new Recipe { Name = "Draw water", Out = new[] { C(Res.Water, 2) }, Time = 5 } },
        });
        Add(new BuildingDef
        {
            Type = BType.WaterPump, Name = "Water Pump", Short = "", Category = "Water",
            Description = "Pumps 2 water per second into connected pipes. Place it on water at the shore, or next to a road built out over the lake. Needs power.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 6), C(Res.Copper, 4) }, BuildWork = 8, MaxHp = 150, Placement = Placement.PumpRule,
            PowerUse = 10, IsFluid = true, PumpRate = 2f,
        });
        Add(new BuildingDef
        {
            Type = BType.Pipe, Name = "Pipe", Short = "", Category = "Water",
            Description = "Carries water between pumps, tanks, drink stations and buildings that need water. Runs under buildings and roads. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Iron, 1) }, BuildWork = 1f, MaxHp = 60, Layer = BuildLayer.Pipe, Placement = Placement.PipeRule,
            IsFluid = true,
        });
        Add(new BuildingDef
        {
            Type = BType.WaterTank, Name = "Water Tank", Short = "TANK", Category = "Water",
            Description = "Liquid storage: holds 500 water. Water in tanks counts in the top bar. Connect with pipes.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 10), C(Res.Stone, 10) }, BuildWork = 12, MaxHp = 300,
            IsFluid = true, IsWaterTank = true, StorageCapacity = 500,
        });
        Add(new BuildingDef
        {
            Type = BType.DrinkStation, Name = "Drink Station", Short = "", Category = "Water",
            Description = "Colonists walk here to drink. Holds 20 water, refilled through pipes.",
            W = 1, H = 1, Cost = new[] { C(Res.Stone, 5), C(Res.Iron, 2) }, BuildWork = 4, MaxHp = 100,
            IsFluid = true, DrinkSource = true, StorageCapacity = 20,
        });

        // ------------------------------------------------------------ power
        Add(new BuildingDef
        {
            Type = BType.BiomassBurner, Name = "Biomass Burner", Short = "BURN", Category = "Power",
            Description = "Burns bio-resin (hauled in from warehouses) for 120 kW. Runs day and night but pollutes heavily, which draws raids.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 15), C(Res.Stone, 10) }, BuildWork = 10, MaxHp = 200,
            PowerGen = 120, FuelRes = Res.Resin, Pollution = 0.35f,
        });
        Add(new BuildingDef
        {
            Type = BType.SolarPanel, Name = "Solar Panel", Short = "SUN", Category = "Power",
            Description = "Clean 50 kW in full daylight, nothing at night. Pair with batteries.",
            W = 2, H = 2, Cost = new[] { C(Res.RefCopper, 8), C(Res.RefIron, 4) }, BuildWork = 8, MaxHp = 120,
            PowerGen = 50, Solar = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Battery, Name = "Battery", Short = "BAT", Category = "Power",
            Description = "Stores 6 MJ (100 kW for a minute). Charges from surplus, covers shortfalls.",
            W = 1, H = 1, Cost = new[] { C(Res.Copper, 20) }, BuildWork = 4, MaxHp = 100,
            BatteryCapacity = 6000,
        });
        Add(new BuildingDef
        {
            Type = BType.PowerPole, Name = "Power Pole", Short = "", Category = "Power",
            Description = "Powers buildings in a 5x5 area and links to poles up to 8 tiles away. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 1), C(Res.Copper, 1) }, BuildWork = 1.5f, MaxHp = 60,
            SupplyRadius = 2.5f, WireReach = 8,
        });

        // ------------------------------------------------------------ defense
        Add(new BuildingDef
        {
            Type = BType.Wall, Name = "Stone Wall", Short = "", Category = "Defense",
            Description = "Blocks aliens and colonists. Aliens chew through it, but it buys time. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Stone, 3) }, BuildWork = 1.5f, MaxHp = 400, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.GunTurret, Name = "Gun Turret", Short = "", Category = "Defense",
            Description = "Shoots aliens within 11 tiles. Needs power; fires slower when power runs short.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 15), C(Res.RefCopper, 8) }, BuildWork = 10, MaxHp = 500,
            PowerUse = 12, TurretRange = 11f, TurretDamage = 9f, TurretCooldown = 0.3f, BlocksColonists = true,
        });
        AddOrders();
    }

    /// <summary>Order-only "buildings": they live in the building list so jobs, workers and selection work on them.</summary>
    private static void AddOrders()
    {
        Add(new BuildingDef
        {
            Type = BType.HarvestZone, Name = "Harvest zone", Short = "", Category = "Orders", Buildable = false,
            Description = "Manual harvesting: one worker per tile digs or gathers by hand, carries up to 10, then takes it to the closest warehouse that accepts it. Slower than a drill or harvester. Add or remove workers here; Cancel (Z) removes tiles.",
            W = 1, H = 1, MaxHp = 1000, Layer = BuildLayer.Zone, Workers = 1,
        });
        Add(new BuildingDef
        {
            Type = BType.Pile, Name = "Items on the ground", Short = "", Category = "Orders", Buildable = false,
            Description = "Left here because no warehouse had room. Haulers pick it up when space frees up. It decays over time.",
            W = 1, H = 1, MaxHp = 1000, Layer = BuildLayer.None, StorageCapacity = 100000, IsPile = true,
        });
    }

    private static void Add(BuildingDef d)
    {
        Defs[d.Type] = d;
        All.Add(d);
    }

    /// <summary>Materials for one repair step (restores 25% of max health).</summary>
    public static Cost[] RepairStepCost(Building b)
    {
        var full = b.Def.RepairCost;
        float frac = 0.25f;
        if (full == null)
        {
            full = b.BuildCost;
            frac = 0.25f * 0.3f;
        }
        var list = new List<Cost>();
        foreach (var c in full)
        {
            int n = (int)System.Math.Ceiling(c.Amount * frac);
            if (n > 0) list.Add(new Cost(c.Res, n));
        }
        return list.ToArray();
    }
}
