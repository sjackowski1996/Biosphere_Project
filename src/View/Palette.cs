using Biosphere.Sim;
using Godot;

namespace Biosphere.View;

/// <summary>
/// Every placeholder colour in one place. Colonists are warm, aliens are cold
/// and glowing, the shield is cyan, per the design doc's readability rules.
/// </summary>
public static class Palette
{
    public const int TileSize = 16;

    public static readonly Color Ground = new(0.30f, 0.32f, 0.26f);
    public static readonly Color Moss = new(0.23f, 0.33f, 0.28f);
    public static readonly Color Sand = new(0.52f, 0.47f, 0.36f);
    public static readonly Color Rock = new(0.17f, 0.15f, 0.18f);
    public static readonly Color Water = new(0.11f, 0.24f, 0.36f);
    public static readonly Color Fertile = new(0.29f, 0.22f, 0.13f);
    public static readonly Color Plan = new(0.55f, 0.75f, 1.00f);
    public static readonly Color Harvest = new(1.00f, 0.82f, 0.35f);

    public static readonly Color Stone = new(0.66f, 0.64f, 0.58f);
    public static readonly Color Iron = new(0.50f, 0.62f, 0.80f);
    public static readonly Color Copper = new(0.90f, 0.50f, 0.24f);
    public static readonly Color Xeno = new(0.30f, 1.00f, 0.88f);
    public static readonly Color Resin = new(0.70f, 0.32f, 0.86f);

    public static readonly Color Shield = new(0.37f, 0.83f, 1.00f);
    public static readonly Color WeakSpot = new(1.00f, 0.45f, 0.20f);
    public static readonly Color Hive = new(0.90f, 0.20f, 0.75f);

    public static readonly Color Colonist = new(1.00f, 0.72f, 0.38f);
    public static readonly Color WorkerMech = new(0.98f, 0.70f, 0.18f);
    public static readonly Color BattleMech = new(0.55f, 0.75f, 0.95f);
    public static readonly Color ColonistSleeping = new(0.62f, 0.52f, 0.42f);
    public static readonly Color Soldier = new(1.00f, 0.95f, 0.30f);
    public static readonly Color Skitter = new(0.95f, 0.25f, 0.85f);
    public static readonly Color Brute = new(0.60f, 0.30f, 1.00f);

    public static readonly Color Accent = new(1.00f, 0.72f, 0.30f);
    public static readonly Color Good = new(0.45f, 0.90f, 0.45f);
    public static readonly Color Warn = new(1.00f, 0.75f, 0.25f);
    public static readonly Color Bad = new(1.00f, 0.35f, 0.30f);
    public static readonly Color TextDim = new(0.65f, 0.68f, 0.70f);
    public static readonly Color Power = new(1.00f, 0.88f, 0.30f);

    public static Color TerrainColor(Terrain t) => t switch
    {
        Terrain.Moss => Moss,
        Terrain.Sand => Sand,
        Terrain.Rock => Rock,
        Terrain.Water => Water,
        _ => Ground,
    };

    public static Color DepositColor(Deposit d) => d switch
    {
        Deposit.Stone => Stone,
        Deposit.Iron => Iron,
        Deposit.Copper => Copper,
        Deposit.Xeno => Xeno,
        Deposit.Resin => Resin,
        Deposit.WildGrain => ResColor(Res.Grain),
        Deposit.WildFruit => new Color(0.95f, 0.35f, 0.60f), // berry pink: fruit orange reads as copper on the map
        Deposit.WildVeg => ResColor(Res.Vegetables),
        Deposit.Vent => new Color(0.62f, 0.16f, 0.12f), // dark red: geothermal vent
        _ => Ground,
    };

    public static Color CategoryColor(string category) => category switch
    {
        "Colony" => new Color(0.72f, 0.70f, 0.62f),
        "Logistics" => new Color(0.62f, 0.66f, 0.72f),
        "Production" => new Color(0.80f, 0.60f, 0.30f),
        "Research" => new Color(0.45f, 0.65f, 0.95f),
        "Water" => new Color(0.36f, 0.58f, 0.82f),
        "Power" => new Color(0.90f, 0.80f, 0.30f),
        "Defense" => new Color(0.78f, 0.32f, 0.26f),
        "Mechs" => new Color(0.95f, 0.62f, 0.20f),
        _ => new Color(0.6f, 0.6f, 0.6f),
    };

    public static Color BuildingColor(BuildingDef def) => def.Type switch
    {
        BType.ShieldGenerator => Shield,
        BType.Lander => new Color(0.82f, 0.84f, 0.88f),
        BType.Wall => new Color(0.50f, 0.46f, 0.42f),
        BType.WorkerBay => WorkerMech.Darkened(0.25f),
        BType.BattleBay => BattleMech.Darkened(0.25f),
        _ => CategoryColor(def.Category),
    };

    public static Color CropColor(Crop c) => ResColor(Crops.Output(c));

    public static Color ResColor(Res r) => r switch
    {
        Res.Food => new Color(0.55f, 0.85f, 0.35f),
        Res.Grain => new Color(0.92f, 0.80f, 0.35f),
        Res.Fruit => new Color(1.00f, 0.62f, 0.38f),
        Res.Vegetables => new Color(0.40f, 0.80f, 0.30f),
        Res.Meat => new Color(0.85f, 0.35f, 0.35f),
        Res.Bread => new Color(0.85f, 0.62f, 0.30f),
        Res.Pie => new Color(0.95f, 0.50f, 0.55f),
        Res.JarredVeg => new Color(0.30f, 0.65f, 0.45f),
        Res.Jerky => new Color(0.60f, 0.25f, 0.20f),
        Res.Water => new Color(0.35f, 0.65f, 1.00f),
        Res.Stone or Res.RefStone => Stone,
        Res.Iron or Res.RefIron => Iron,
        Res.Copper or Res.RefCopper => Copper,
        Res.Xeno or Res.RefXeno => Xeno,
        Res.Resin => Resin,
        Res.AlienRemains => Skitter,
        Res.Blueprints => new Color(0.45f, 0.70f, 1.00f),
        Res.Schematics => new Color(0.65f, 0.55f, 1.00f),
        Res.DnaSamples => new Color(0.40f, 0.95f, 0.70f),
        Res.FissionCells => new Color(0.95f, 0.90f, 0.35f),
        Res.AlienTech => new Color(0.95f, 0.40f, 0.85f),
        Res.Rifles => new Color(0.62f, 0.58f, 0.48f),
        _ => Colors.White,
    };

    public static Color StatusColor(BuildingStatus s) => s switch
    {
        BuildingStatus.Ok => Good,
        BuildingStatus.LowPower or BuildingStatus.Idle or BuildingStatus.UnderConstruction
            or BuildingStatus.OutputFull or BuildingStatus.WaitingForMaterials => Warn,
        BuildingStatus.Planned => Plan,
        _ => Bad,
    };

    public static string StatusText(Building b) => b.Status switch
    {
        BuildingStatus.Ok => "Working",
        BuildingStatus.UnderConstruction => "Under construction",
        BuildingStatus.NoPower => b.Network < 0 ? "No power: not near a power pole" : "No power: grid is out",
        BuildingStatus.LowPower => "Low power: running slow",
        BuildingStatus.NoWorkers => b.Def.IsMechBay ? "No one to carry spare parts (or feed it by belt)" : "No workers",
        BuildingStatus.MissingInput => b.Type == BType.Farm ? "No bio-resin for upkeep" : b.Def.IsMechBay ? "No spare parts: the mech is powered down" : "Missing input materials",
        BuildingStatus.Depleted => "Deposit depleted",
        BuildingStatus.NoFuel => "Out of bio-resin fuel",
        BuildingStatus.Idle => b.Paused ? "Paused" : b.Def.IsMechBay ? "Mech parked: off shift" : b.Def.PumpRate > 0 ? "Idle: nowhere to send water" : "Idle",
        BuildingStatus.Planned => "Planned: use Start Job (J) to have it built",
        BuildingStatus.OutputFull => "Output bin full: mark it for Gather (G) or add warehouse workers",
        BuildingStatus.WaitingForMaterials => b.Def.IsMechBay ? "No mech: waiting for parts to build one" : "Waiting for materials to be hauled here",
        _ => b.Status.ToString(),
    };
}
