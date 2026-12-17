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
    Kitchen,
    Stable,
    Arc,
    ResearchFacility,
    LaunchPad,
    Transformer,
    WorkerBay,
    BattleBay,
    RadarTower,
    Belt,
    Splitter,
    SmartSplitter,
    Loader,
    Merger,
    Tunnel,
    PrototypeFacility,
    GeothermalPlant,
    Armory,
    Landmine,
    Infirmary,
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

public enum FarmStage
{
    Tilling,
    Planting,
    Growing,
    Harvesting,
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

    /// <summary>Items per tile in one harvest batch with the field fully staffed while it grew: 1 food per tile per day, harvested weekly.</summary>
    public static float BatchPerTile(Crop c) => 7f;

    // Field work, in worker-seconds per tile: tilling (once), planting and harvesting (every cycle).
    public const float TillPerTile = 4f, PlantPerTile = 2f, HarvestPerTile = 2f;
    /// <summary>Growing takes this many in-game days once planted (one harvest a week).</summary>
    public const float GrowDays = 7f;
    /// <summary>A field that was never staffed while growing still gives this share.</summary>
    public const float MinQuality = 0.25f;

    public static float Batch(Crop c, int area) => area * BatchPerTile(c);

    public static string Name(Crop c) => c.ToString();

    public static string Blurb(Crop c) => c switch
    {
        Crop.Grain => "Feeds stables and bakes into bread.",
        Crop.Fruit => "Bakes into pie.",
        _ => "Kitchens jar it.",
    };

    // Farm scaling with area (placeholders).
    public const float ResinPerTile = 1f;           // build cost
    public const float WorkSecondsPerTile = 0.6f;   // build time
    public const int TilesPerWorker = 6;
    /// <summary>Bio-resin per tile per day of growing: 1 resin for each food the field grows.</summary>
    public const float UpkeepPerTileDay = 1f;
    public const int BinPerTile = 12;  // room for a full irrigated batch (7 x 1.5)
    public const int MaxTiles = 200;

    public static int Workers(int area) => Math.Max(1, (int)Math.Ceiling(area / (float)TilesPerWorker));
    public static int Cost(int area) => Math.Max(3, (int)Math.Ceiling(area * ResinPerTile));
    public static float UpkeepPerDay(int area) => area * UpkeepPerTileDay;
    /// <summary>Bio-resin for one whole crop: the same as the full-staff harvest.</summary>
    public static float UpkeepPerCrop(int area) => UpkeepPerDay(area) * GrowDays;
}

/// <summary>Stable numbers (placeholders).</summary>
public static class Stables
{
    public const int GrainPerDay = 10;
    /// <summary>Days between meat batches (weekly, like the farms).</summary>
    public const float CycleDays = 7f;
    /// <summary>Meat per grain eaten during the cycle.</summary>
    public const float MeatPerGrain = 3f;
    /// <summary>The biggest batch: a full week of feed.</summary>
    public const int MeatBatch = (int)(GrainPerDay * CycleDays * MeatPerGrain);
    /// <summary>Full crew (a worker mech counts as 10).</summary>
    public const int Workers = 10;
    public const float MinQuality = 0.25f;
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
    /// <summary>Tech that must be researched before this can be placed (null = always).</summary>
    public string RequiresTech;
    /// <summary>Research tier that must be open before this can be placed (1 = always). The Prototype Facility opens with tier 2.</summary>
    public int RequiresTier = 1;
    /// <summary>Water drawn from the pipes per second (per tile for farms). Buildings join the pipe network through a pipe under or beside them.</summary>
    public float WaterUse;
    /// <summary>Infirmary: patients it can hold at once.</summary>
    public int PatientBeds;
    /// <summary>Landmine: blast radius (tiles) and damage when an alien steps on it.</summary>
    public float MineRadius, MineDamage;
    /// <summary>Tech needed for each upgrade (index 0 = level 2), like <see cref="UpgradeCost"/>. Null entries = no tech.</summary>
    public string[] UpgradeTech;
    /// <summary>Only colonists may work here (research). Mechs, once they exist, can't.</summary>
    public bool ColonistsOnly;
    /// <summary>Only one may exist.</summary>
    public bool Unique;
    /// <summary>Ships cargo to Earth and takes Earth's drop pods (the Colony Lander, and the old Launch Pad).</summary>
    public bool IsPad;
    /// <summary>Storage that items can only be taken out of (the Colony Lander's landing supplies): nothing is ever added.</summary>
    public bool TakeOnly;
    /// <summary>Conveyor parts: placed facing a direction (R rotates while placing).</summary>
    public bool Rotates;
    /// <summary>Belts, splitters and filter splitters: they carry items tile to tile.</summary>
    public bool Carries;
    /// <summary>A mech bay: home, charger and workshop of one mech of this kind.</summary>
    public MechKind? MechBay;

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
    public bool IsMine => MineDamage > 0;
    public bool UsesWater => WaterUse > 0;
    public bool IsMechBay => MechBay != null;
    public bool BurnsFuel => FuelRes != Res.Count;
    public int MaxLevel => UpgradeCost == null ? 1 : UpgradeCost.Length + 1;
    /// <summary>Production buildings keep their output in a small bin until it's gathered.</summary>
    public bool HasOutputBin => !IsWarehouse && !IsFluid && !DrinkSource && !IsShop && StorageCapacity > 0;
}

public static class BuildingDefs
{
    public static readonly string[] Categories = { "Colony", "Logistics", "Production", "Research", "Water", "Power", "Defense", "Mechs" };

    private static readonly Dictionary<BType, BuildingDef> Defs = new();
    public static readonly List<BuildingDef> All = new();
    public static readonly int TypeCount = System.Enum.GetValues<BType>().Length;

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
            Description = "The ship you arrived in. Small reactor and power coverage, the landing supplies and the landing water supply (colonists drink here until you build wells). No bunks: build a Habitat. " +
                          "Only Earth can add to it (quota payouts and offer rewards land here); you can only take things out, so build a Warehouse. Quotas ship from a Launch Pad.",
            W = 3, H = 3, Buildable = false, MaxHp = 1500, PowerGen = 40, SupplyRadius = 6.5f, WireReach = 10,
            BlocksColonists = true, IsWarehouse = true, TakeOnly = true, StorageCapacity = 1200, DrinkSource = true,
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
        Add(new BuildingDef
        {
            Type = BType.Infirmary, Name = "Infirmary", Short = "MED", Category = "Colony",
            Description = "Colonists hurt below 70% health come here to rest and heal several times faster than in bed (6 cots). " +
                          "Needs power, and water through a pipe under or beside it; without them it heals no faster than a bunk.",
            W = 3, H = 2, Cost = new[] { C(Res.RefStone, 20), C(Res.RefIron, 15), C(Res.RefCopper, 10), C(Res.Resin, 10) }, BuildWork = 18, MaxHp = 350,
            PowerUse = 12, PatientBeds = 6, WaterUse = 0.03f, BlocksColonists = true, RequiresTech = Techs.Infirmary,
        });

        Add(new BuildingDef
        {
            Type = BType.Kitchen, Name = "Kitchen", Short = "KTCH", Category = "Colony",
            Description = "Cooks raw food into prepared food: 2 raw make 1 prepared meal. Either is one day's meal, but a prepared meal lifts morale (+10). The 2 cooks fetch raw food from storage themselves. Cooking stays a people job: mechs can't work here. Needs power.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 25), C(Res.Iron, 10), C(Res.Copper, 5) }, BuildWork = 14, MaxHp = 250,
            Workers = 2, PowerUse = 15, StorageCapacity = 20, BlocksColonists = true, ColonistsOnly = true,
            Recipes = new[]
            {
                new Recipe { Name = "Bread", In = new[] { C(Res.Grain, 2) }, Out = new[] { C(Res.Bread, 1) }, Time = 6 },
                new Recipe { Name = "Pie", In = new[] { C(Res.Fruit, 2) }, Out = new[] { C(Res.Pie, 1) }, Time = 6 },
                new Recipe { Name = "Jarred vegetables", In = new[] { C(Res.Vegetables, 2) }, Out = new[] { C(Res.JarredVeg, 1) }, Time = 6 },
                new Recipe { Name = "Jerky", In = new[] { C(Res.Meat, 2) }, Out = new[] { C(Res.Jerky, 1) }, Time = 6 },
            },
        });
        Add(new BuildingDef
        {
            Type = BType.Stable, Name = "Stable", Short = "STBL", Category = "Colony",
            Description = $"Livestock. Eats {Stables.GrainPerDay} grain a day (its workers fetch it) and once a week gives {Stables.MeatPerGrain:0} meat for every grain it ate: up to {Stables.MeatBatch}. " +
                          $"It only runs while staffed, slower when short of its {Stables.Workers} workers; one worker mech covers them all. Needs the Animal Husbandry research.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 30), C(Res.Resin, 20), C(Res.Iron, 10) }, BuildWork = 18, MaxHp = 300,
            Workers = Stables.Workers, StorageCapacity = Stables.MeatBatch + 10, Pollution = 0.05f, BlocksColonists = true,
            RequiresTech = Techs.Husbandry,
        });

        // ------------------------------------------------------------ logistics
        Add(new BuildingDef
        {
            Type = BType.Warehouse, Name = "Warehouse", Short = "STORE", Category = "Logistics",
            Description = "Holds 600 items. A new warehouse takes nothing: open Storage in its panel, add the items it should hold and share its space between them. Only stored items count in the stockpile column. Its 2 warehouse workers gather what it takes from nearby buildings on their own.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 10) }, BuildWork = 18, MaxHp = 400,
            IsWarehouse = true, StorageCapacity = 600, Workers = 2, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Road, Name = "Road", Short = "", Category = "Logistics",
            Description = "A walkway: colonists and mechs walk 25% faster on it and take roads when they can. Can be built out over water, starting from the shore, to reach pump spots. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Stone, 2) }, BuildWork = 1.5f, MaxHp = 100, Placement = Placement.RoadRule,
        });

        // Conveyors (tier 1 research). Belts are floors: walkable, unpowered, ignored by aliens.
        Add(new BuildingDef
        {
            Type = BType.Belt, Name = "Conveyor Belt", Short = "", Category = "Logistics",
            Description = "Carries items one way, one lane, 2 items a second. Connect it to buildings with Loaders, and split or merge lines with Splitters and Mergers. " +
                          "Drag to place a line (it follows the drag); R rotates a single piece. Colonists walk over belts and aliens ignore them. Belt overlay: F3.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 1), C(Res.Resin, 1) }, BuildWork = 0.6f, MaxHp = 60,
            Rotates = true, Carries = true, RequiresTech = Techs.Conveyors, UpgradeWork = 1f,
            UpgradeCost = new[]
            {
                new[] { C(Res.RefCopper, 1), C(Res.RefIron, 1) },
                new[] { C(Res.RefXeno, 1), C(Res.RefCopper, 1) },
            },
            UpgradeTech = new[] { Techs.FastBelts, Techs.MagBelts },
        });
        Add(new BuildingDef
        {
            Type = BType.Splitter, Name = "Splitter", Short = "", Category = "Logistics",
            Description = "One belt in at the back, up to three out: left, front and right. Items go to each output in turn; a blocked output is skipped. R rotates it.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 4), C(Res.Resin, 2) }, BuildWork = 2f, MaxHp = 120,
            Rotates = true, Carries = true, RequiresTech = Techs.Conveyors,
        });
        Add(new BuildingDef
        {
            Type = BType.Merger, Name = "Merger", Short = "", Category = "Logistics",
            Description = "Up to three belts in (left, back and right), one out the front. Takes from each input in turn so every line gets a fair share. R rotates it.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 4), C(Res.Resin, 2) }, BuildWork = 2f, MaxHp = 120,
            Rotates = true, Carries = true, RequiresTech = Techs.Conveyors,
        });
        Add(new BuildingDef
        {
            Type = BType.SmartSplitter, Name = "Smart Splitter", Short = "", Category = "Logistics",
            Description = "A splitter with a rule on each output: Any item, one chosen item, Everything else (items no other output asks for), Overflow (only when the others are blocked) or Nothing. " +
                          "Set the rules in its panel. R rotates it.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 4), C(Res.Resin, 2), C(Res.RefCopper, 4) }, BuildWork = 3f, MaxHp = 120,
            Rotates = true, Carries = true, RequiresTech = Techs.Conveyors,
        });
        Add(new BuildingDef
        {
            Type = BType.Tunnel, Name = "Underground Belt", Short = "", Category = "Logistics",
            Description = $"Place two facing the same way, up to {Simulation.TunnelReach - 1} tiles apart: the first takes items from the belt behind it, the second brings them up and onto the belt in front. " +
                          "Anything can sit on the tiles in between, other belts included, so lines can cross. R rotates it.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 6), C(Res.RefStone, 2) }, BuildWork = 3f, MaxHp = 150,
            Rotates = true, Carries = true, RequiresTech = Techs.Conveyors,
        });
        Add(new BuildingDef
        {
            Type = BType.Loader, Name = "Loader", Short = "", Category = "Logistics",
            Description = "Connects a belt to a building, anywhere along its edge. Arrow into the building: loads it from the belt behind (recipe inputs, fuel, or warehouse stock within its limits). " +
                          "Arrow away from the building: unloads it onto the belt in front (a production building's output, or a warehouse's stock). Pick an item to only pass that one. Between two buildings it hands items straight across. R rotates it.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 4), C(Res.RefCopper, 2) }, BuildWork = 2f, MaxHp = 150,
            Rotates = true, RequiresTech = Techs.Conveyors, UpgradeWork = 4f,
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 4), C(Res.RefCopper, 4) },
                new[] { C(Res.RefXeno, 2), C(Res.RefCopper, 6) },
            },
            UpgradeTech = new[] { Techs.FastBelts, Techs.MagBelts },
        });

        Add(new BuildingDef
        {
            Type = BType.LaunchPad, Name = "Launch Pad", Short = "PAD", Category = "Logistics",
            Description = "Ships cargo to Earth. It only takes what the current quota (and any special offer you accepted) still needs, up to 200 items: its workers fetch it from storage, or feed it with belts through a Loader. " +
                          "It launches once the quota is loaded, or press Launch now. Hold cargo stops loading and launching until you're ready. Only one. (Earth's payouts arrive at the lander.)",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 25), C(Res.Copper, 10) }, BuildWork = 20, MaxHp = 400,
            BlocksColonists = true, Unique = true, Workers = 2, IsPad = true,
        });

        // ------------------------------------------------------------ production
        Add(new BuildingDef
        {
            Type = BType.Farm, Name = "Farm", Short = "FARM", Category = "Production",
            Description = "Painted tile by tile on fertile soil with the Farm tool. Pick grain, fruit or vegetables. Build cost, bio-resin upkeep, workers and harvest all scale with the area. Gather the crop to a warehouse.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 9) }, BuildWork = 5, MaxHp = 150, Placement = Placement.Fertile,
            Workers = 2, Pollution = 0.02f, StorageCapacity = 30, PaintedZone = true, WaterUse = 0.012f,
        });
        Add(new BuildingDef
        {
            Type = BType.Mine, Name = "Drill", Short = "DRILL", Category = "Production",
            Description = "Automatic: no workers, just power. Drills stone, iron, copper, xeno-crystal or bio-resin from the deposit or flora underneath at 1 item a second into a 100-item bin. " +
                          "Mark it for Gather (G), staff a warehouse nearby, or unload it onto a belt with a Loader.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 20), C(Res.Stone, 10), C(Res.Copper, 5) }, BuildWork = 12, MaxHp = 250,
            Workers = 0, PowerUse = 15, Pollution = 0.08f, StorageCapacity = 100, RequiresTech = Techs.Drills,
            NeedsDeposit = new[] { Deposit.Stone, Deposit.Iron, Deposit.Copper, Deposit.Xeno, Deposit.Resin },
            Recipes = new[] { new Recipe { Name = "Drill", Time = 1 } },
        });
        Add(new BuildingDef
        {
            Type = BType.ResinHarvester, Name = "Resin Harvester", Short = "RESN", Category = "Production", Buildable = false,
            Description = "Retired: the Drill does this now. Older saves turn their harvesters into drills.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 10), C(Res.Stone, 5) }, BuildWork = 8, MaxHp = 150,
            Workers = 2, Pollution = 0.03f, StorageCapacity = 20,
            NeedsDeposit = new[] { Deposit.Resin },
            Recipes = new[] { new Recipe { Name = "Harvest", Time = 3 } },
        });
        Add(new BuildingDef
        {
            Type = BType.Smelter, Name = "Smelter", Short = "SMLT", Category = "Production",
            Description = "Refines stone, iron and copper. Heavy work: 4 workers (or one worker mech) fetch ore from storage or a nearby bin and keep the furnace going; output waits in a small bin. Level 3 can refine xeno-crystal. Needs power.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 10) }, BuildWork = 15, MaxHp = 300,
            Workers = 4, PowerUse = 25, Pollution = 0.12f, StorageCapacity = 20, UpgradeWork = 20,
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
            UpgradeTech = new[] { Techs.Smelting2, Techs.Smelting3 },
        });

        // ------------------------------------------------------------ research
        Add(new BuildingDef
        {
            Type = BType.Arc, Name = "The A.R.C.", Short = "A.R.C.", Category = "Research",
            Description = "Advanced Research Complex. Queue up to 5 techs in the Research panel (T). Haulers, or belts through a Loader, feed it the research items; it uses them up one every few seconds while powered, and the tech unlocks when its bar fills. Upgrades (Research Methods) make it study faster. Needs power. Only one.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 20), C(Res.RefCopper, 10) }, BuildWork = 25, MaxHp = 500,
            PowerUse = 20, BlocksColonists = true, Unique = true, UpgradeWork = 25,
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 20), C(Res.RefCopper, 15) },
                new[] { C(Res.RefIron, 40), C(Res.RefCopper, 30), C(Res.RefStone, 30) },
            },
            UpgradeTech = new[] { Techs.Labs2, Techs.Labs3 },
        });
        Add(new BuildingDef
        {
            Type = BType.ResearchFacility, Name = "Research Facility", Short = "LAB", Category = "Research",
            Description = "Colonists turn bio-resin into Blueprints, the tier 1 research item. Only colonists can do research, and you can only have one. Blueprints wait in a small bin: mark it for Gather (G) so they reach a warehouse, then haulers take them to the A.R.C. Low power.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 30), C(Res.Iron, 15), C(Res.Copper, 10) }, BuildWork = 15, MaxHp = 250,
            Workers = 3, PowerUse = 8, StorageCapacity = 20, BlocksColonists = true, ColonistsOnly = true, Unique = true, UpgradeWork = 20,
            Recipes = new[] { new Recipe { Name = "Blueprints", In = new[] { C(Res.Resin, 2) }, Out = new[] { C(Res.Blueprints, 1) }, Time = 15 } },
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 15), C(Res.RefCopper, 10) },
                new[] { C(Res.RefIron, 30), C(Res.RefCopper, 20), C(Res.RefStone, 20) },
            },
            UpgradeTech = new[] { Techs.Labs2, Techs.Labs3 },
        });
        Add(new BuildingDef
        {
            Type = BType.PrototypeFacility, Name = "Prototype Facility", Short = "PROTO", Category = "Research",
            Description = "Colonists turn Blueprints into Schematics, the tier 2 research item. Opens once tier 1 is maxed out. Only colonists can work here, and you can only have one. " +
                          "Its workers fetch Blueprints from storage; mark it for Gather (G) so the Schematics reach storage and then the A.R.C. Moderate power.",
            W = 3, H = 2, Cost = new[] { C(Res.RefStone, 20), C(Res.RefIron, 25), C(Res.RefCopper, 15) }, BuildWork = 22, MaxHp = 300,
            Workers = 4, PowerUse = 30, StorageCapacity = 20, BlocksColonists = true, ColonistsOnly = true, Unique = true, UpgradeWork = 25,
            RequiresTier = 2,
            Recipes = new[] { new Recipe { Name = "Schematics", In = new[] { C(Res.Blueprints, 2) }, Out = new[] { C(Res.Schematics, 1) }, Time = 20 } },
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 25), C(Res.RefCopper, 20) },
                new[] { C(Res.RefIron, 40), C(Res.RefCopper, 30), C(Res.RefStone, 30) },
            },
            UpgradeTech = new[] { Techs.Prototyping2, Techs.Prototyping3 },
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
            Description = "Carries water between pumps, tanks, drink stations and buildings that need water. Runs underground, under buildings and roads; nobody walks around it. Show it with the pipe overlay (F2). Drag to place a line.",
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
            Description = "Burns bio-resin (haulers bring it from warehouses) for 120 kW. Runs day and night but pollutes heavily, which draws raids.",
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
            Description = "Powers buildings in a 7x7 area and links to poles up to 9 tiles away. While placing, wires show which poles it will link to. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 1), C(Res.Copper, 1) }, BuildWork = 1.5f, MaxHp = 60,
            SupplyRadius = 3.5f, WireReach = 9,
        });
        Add(new BuildingDef
        {
            Type = BType.Transformer, Name = "Transformer", Short = "", Category = "Power",
            Description = "A tier 2 pole: powers a 14x14 area and links to other transformers up to 18 tiles away (to plain poles at pole range). Needs the Power Transformers research. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 1), C(Res.Copper, 1), C(Res.RefIron, 2), C(Res.RefCopper, 2) }, BuildWork = 3f, MaxHp = 120,
            SupplyRadius = 7f, WireReach = 18, RequiresTech = Techs.Transformers,
        });
        Add(new BuildingDef
        {
            Type = BType.GeothermalPlant, Name = "Geothermal Plant", Short = "GEO", Category = "Power",
            Description = "Taps a geothermal vent for a steady 90 kW, day and night, with no fuel and no pollution. One tile: place it on a vent (a single dark red tile).",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 25), C(Res.RefCopper, 15), C(Res.RefStone, 15) }, BuildWork = 16, MaxHp = 300,
            PowerGen = 90, NeedsDeposit = new[] { Deposit.Vent }, BlocksColonists = true, RequiresTech = Techs.Geothermal,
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
        Add(new BuildingDef
        {
            Type = BType.Landmine, Name = "Landmine", Short = "", Category = "Defense",
            Description = "Buried in a raid's path. Aliens walk over it without noticing; the first one to step on it sets it off, hurting every alien within 2.5 tiles. " +
                          "Afterwards builders re-arm it automatically with fresh materials. Colonists can walk over it safely. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.RefIron, 3), C(Res.Resin, 2) }, BuildWork = 2f, MaxHp = 60,
            MineRadius = 2.5f, MineDamage = 120f, RequiresTech = Techs.Landmines,
        });
        Add(new BuildingDef
        {
            Type = BType.Armory, Name = "Armory", Short = "ARMS", Category = "Defense",
            Description = "Workers make rifles from refined iron and copper. Mark it for Gather (G) so rifles reach storage; colonists without one pick one up in their spare time. " +
                          "Drafted colonists with a rifle deal 12 damage instead of 7 and shoot from 9 tiles instead of 7.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 20), C(Res.RefIron, 20), C(Res.RefCopper, 10) }, BuildWork = 14, MaxHp = 300,
            Workers = 2, PowerUse = 15, Pollution = 0.04f, StorageCapacity = 10, BlocksColonists = true, RequiresTech = Techs.Armory,
            Recipes = new[] { new Recipe { Name = "Rifle", In = new[] { C(Res.RefIron, 3), C(Res.RefCopper, 1) }, Out = new[] { C(Res.Rifles, 1) }, Time = 25 } },
        });

        Add(new BuildingDef
        {
            Type = BType.RadarTower, Name = "Radar Tower", Short = "RADAR", Category = "Defense",
            Description = "Listens past the shield. While powered, it tells you how many aliens tonight's raid will bring. Each Biosphere needs its own.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 20), C(Res.RefCopper, 15) }, BuildWork = 12, MaxHp = 350,
            PowerUse = 10, BlocksColonists = true, RequiresTech = Techs.Radar,
        });

        // ------------------------------------------------------------ mechs
        Add(new BuildingDef
        {
            Type = BType.WorkerBay, Name = "Worker Mech Bay", Short = "W-BAY", Category = "Mechs",
            Description = "Home of one worker mech: powers it all the time, keeps its spare parts (refined iron) and repairs it after each shift. " +
                          "The mech runs itself and works by day. Right-click a building with the mech selected to put it to work there (it does the work of about 10 colonists); " +
                          "otherwise it hauls, builds and repairs. One colonist keeps the bay stocked with parts until a belt feeds it through a Loader. Mechs can't do research.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 30), C(Res.RefCopper, 20) }, BuildWork = 20, MaxHp = 450,
            Workers = 1, PowerUse = 20, BlocksColonists = true, MechBay = MechKind.Worker, UpgradeWork = 20,
            RequiresTech = Techs.WorkerMechs,
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 30), C(Res.RefCopper, 20) },
                new[] { C(Res.RefIron, 50), C(Res.RefCopper, 40), C(Res.RefStone, 20) },
            },
            UpgradeTech = new[] { Techs.MechAutonomy, Techs.MechMk3 },
        });
        Add(new BuildingDef
        {
            Type = BType.BattleBay, Name = "Battle Mech Bay", Short = "B-BAY", Category = "Mechs",
            Description = "Home of one battle mech: powers it all the time, keeps its spare parts (refined iron) and repairs it after each shift. " +
                          "The mech runs itself, fights at night and can cross the shield. Right-click the map with it selected to set its guard post. " +
                          "One colonist keeps the bay stocked with parts until a belt feeds it. Each level opens a weapon to choose from: machine gun, rockets, laser.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 40), C(Res.RefCopper, 20) }, BuildWork = 24, MaxHp = 600,
            Workers = 1, PowerUse = 25, BlocksColonists = true, MechBay = MechKind.Battle, UpgradeWork = 20,
            RequiresTech = Techs.BattleMechs,
            UpgradeCost = new[]
            {
                new[] { C(Res.RefIron, 40), C(Res.RefCopper, 25) },
                new[] { C(Res.RefIron, 60), C(Res.RefCopper, 40), C(Res.RefStone, 20) },
            },
            UpgradeTech = new[] { Techs.MechAutonomy, Techs.MechMk3 },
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
