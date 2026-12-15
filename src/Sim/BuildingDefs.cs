using System.Collections.Generic;

namespace Biosphere.Sim;

public enum BType
{
    ShieldGenerator,
    Lander,
    Habitat,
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

    public int Workers;
    public float PowerUse;
    public float PowerGen;
    public bool Solar;
    public bool BurnsFuel;
    public float SupplyRadius;
    public float WireReach;
    public float BatteryCapacity;
    public int Beds;
    public float Pollution;
    public Deposit[] NeedsDeposit;
    public Recipe[] Recipes;
    public Cost[][] UpgradeCost; // index 0 = cost to reach level 2, 1 = level 3
    public bool BlocksColonists;

    public float TurretRange, TurretDamage, TurretCooldown;
    public string Hotkey = "";

    public bool IsGenerator => PowerGen > 0;
    public bool IsPole => SupplyRadius > 0;
    public bool IsBattery => BatteryCapacity > 0;
    public bool IsTurret => TurretRange > 0;
    public int MaxLevel => UpgradeCost == null ? 1 : UpgradeCost.Length + 1;
}

public static class BuildingDefs
{
    public static readonly string[] Categories = { "Colony", "Production", "Power", "Defense" };

    private static readonly Dictionary<BType, BuildingDef> Defs = new();
    public static readonly List<BuildingDef> All = new();

    public static BuildingDef Get(BType t) => Defs[t];

    private static Cost C(Res r, int n) => new(r, n);

    static BuildingDefs()
    {
        Add(new BuildingDef
        {
            Type = BType.ShieldGenerator, Name = "Shield Generator", Short = "SHIELD", Category = "Colony",
            Description = "Projects the dome. Powered by Earth, not your grid. If it is destroyed, the colony is lost.",
            W = 3, H = 3, Buildable = false, MaxHp = 6000, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Lander, Name = "Colony Lander", Short = "LANDER", Category = "Colony",
            Description = "The ship you arrived in. Small reactor, power coverage and a few bunks.",
            W = 3, H = 3, Buildable = false, MaxHp = 1500, PowerGen = 40, SupplyRadius = 5.5f, WireReach = 9, Beds = 6,
            BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Habitat, Name = "Habitat", Short = "HAB", Category = "Colony", Hotkey = "H",
            Description = "Bunks for 10 colonists. Rested colonists work faster and fight better. Without a bed they sleep rough and recover half as fast.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 30), C(Res.Iron, 10) }, BuildWork = 20, MaxHp = 400,
            Beds = 10, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Farm, Name = "Farm", Short = "FARM", Category = "Production", Hotkey = "F",
            Description = "Grows food. Needs 4 workers for full output.",
            W = 3, H = 3, Cost = new[] { C(Res.Stone, 10), C(Res.Resin, 5) }, BuildWork = 10, MaxHp = 150,
            Workers = 4, Pollution = 0.02f,
            Recipes = new[] { new Recipe { Name = "Grow food", Out = new[] { C(Res.Food, 6) }, Time = 8 } },
        });
        Add(new BuildingDef
        {
            Type = BType.Well, Name = "Well", Short = "WELL", Category = "Production", Hotkey = "W",
            Description = "Pumps water. Needs 1 worker and a little power.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 10), C(Res.Copper, 5) }, BuildWork = 8, MaxHp = 150,
            Workers = 1, PowerUse = 5, Pollution = 0.01f,
            Recipes = new[] { new Recipe { Name = "Pump water", Out = new[] { C(Res.Water, 3) }, Time = 5 } },
        });
        Add(new BuildingDef
        {
            Type = BType.Mine, Name = "Mine", Short = "MINE", Category = "Production", Hotkey = "M",
            Description = "Digs out stone, iron, copper or xeno-crystal from the deposit underneath. Needs 3 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 20), C(Res.Stone, 10) }, BuildWork = 12, MaxHp = 250,
            Workers = 3, Pollution = 0.08f,
            NeedsDeposit = new[] { Deposit.Stone, Deposit.Iron, Deposit.Copper, Deposit.Xeno },
            Recipes = new[] { new Recipe { Name = "Extract", Time = 3 } },
        });
        Add(new BuildingDef
        {
            Type = BType.ResinHarvester, Name = "Resin Harvester", Short = "RESN", Category = "Production", Hotkey = "R",
            Description = "Taps native flora for bio-resin (fuel, power poles, farms). Place on purple flora. Needs 2 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 10), C(Res.Stone, 5) }, BuildWork = 8, MaxHp = 150,
            Workers = 2, Pollution = 0.03f,
            NeedsDeposit = new[] { Deposit.Resin },
            Recipes = new[] { new Recipe { Name = "Harvest", Time = 3 } },
        });
        Add(new BuildingDef
        {
            Type = BType.Smelter, Name = "Smelter", Short = "SMLT", Category = "Production", Hotkey = "S",
            Description = "Refines stone, iron and copper. Level 3 can refine xeno-crystal. Needs power and 2 workers.",
            W = 2, H = 2, Cost = new[] { C(Res.Stone, 40), C(Res.Iron, 10) }, BuildWork = 15, MaxHp = 300,
            Workers = 2, PowerUse = 25, Pollution = 0.12f,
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
        Add(new BuildingDef
        {
            Type = BType.BiomassBurner, Name = "Biomass Burner", Short = "BURN", Category = "Power", Hotkey = "B",
            Description = "Burns bio-resin for 120 kW. Runs day and night but pollutes heavily, which draws raids.",
            W = 2, H = 2, Cost = new[] { C(Res.Iron, 15), C(Res.Stone, 10) }, BuildWork = 10, MaxHp = 200,
            PowerGen = 120, BurnsFuel = true, Pollution = 0.35f,
        });
        Add(new BuildingDef
        {
            Type = BType.SolarPanel, Name = "Solar Panel", Short = "SUN", Category = "Power", Hotkey = "O",
            Description = "Clean 50 kW in full daylight, nothing at night. Pair with batteries.",
            W = 2, H = 2, Cost = new[] { C(Res.RefCopper, 8), C(Res.RefIron, 4) }, BuildWork = 8, MaxHp = 120,
            PowerGen = 50, Solar = true,
        });
        Add(new BuildingDef
        {
            Type = BType.Battery, Name = "Battery", Short = "BAT", Category = "Power", Hotkey = "Y",
            Description = "Stores 6 MJ (100 kW for a minute). Charges from surplus, covers shortfalls.",
            W = 1, H = 1, Cost = new[] { C(Res.Copper, 20) }, BuildWork = 4, MaxHp = 100,
            BatteryCapacity = 6000,
        });
        Add(new BuildingDef
        {
            Type = BType.PowerPole, Name = "Power Pole", Short = "", Category = "Power", Hotkey = "P",
            Description = "Powers buildings in a 5x5 area and links to poles up to 8 tiles away.",
            W = 1, H = 1, Cost = new[] { C(Res.Resin, 1), C(Res.Copper, 1) }, BuildWork = 1.5f, MaxHp = 60,
            SupplyRadius = 2.5f, WireReach = 8,
        });
        Add(new BuildingDef
        {
            Type = BType.Wall, Name = "Stone Wall", Short = "", Category = "Defense", Hotkey = "L",
            Description = "Blocks aliens and colonists. Aliens will chew through it, but it buys time. Drag to place a line.",
            W = 1, H = 1, Cost = new[] { C(Res.Stone, 3) }, BuildWork = 1.5f, MaxHp = 400, BlocksColonists = true,
        });
        Add(new BuildingDef
        {
            Type = BType.GunTurret, Name = "Gun Turret", Short = "", Category = "Defense", Hotkey = "T",
            Description = "Shoots aliens within 11 tiles. Needs power; fires slower when power runs short.",
            W = 2, H = 2, Cost = new[] { C(Res.RefIron, 15), C(Res.RefCopper, 8) }, BuildWork = 10, MaxHp = 500,
            PowerUse = 12, TurretRange = 11f, TurretDamage = 9f, TurretCooldown = 0.3f, BlocksColonists = true,
        });
    }

    private static void Add(BuildingDef d)
    {
        Defs[d.Type] = d;
        All.Add(d);
    }
}
