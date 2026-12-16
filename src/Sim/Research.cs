using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// One technology. The A.R.C. consumes <see cref="Cost"/> of the tier's research
/// item to finish it. Techs inside a tier branch through <see cref="Requires"/>;
/// a tier opens once every tech of the tier before it is researched.
/// </summary>
public sealed class TechDef
{
    public string Id;
    public string Name;
    public string Branch;
    public int Tier;
    public int Cost;
    public string Description;
    public string[] Requires = Array.Empty<string>();
    /// <summary>False for later-tier techs that are only listed so the tree can be seen (not in the prototype yet).</summary>
    public bool Implemented = true;

    public Res Item => Techs.TierItem(Tier);
}

/// <summary>Where a research item comes from (placeholder data for the tiers that aren't built yet). Each research building is one-of-a-kind.</summary>
public sealed record ResearchItemInfo(Res Item, int Tier, string Building, string Inputs, string Power, bool Built);

/// <summary>The tech tree. All numbers are placeholders.</summary>
public static class Techs
{
    public const int TierCount = 5;

    // Tier 1 ids that the rules check.
    public const string Husbandry = "t1_husbandry";
    public const string Transformers = "t1_transformers";
    public const string Smelting2 = "t1_smelting2";
    public const string Smelting3 = "t1_smelting3";
    public const string Labs2 = "t1_labs2";
    public const string Labs3 = "t1_labs3";
    public const string TurretCalibration = "t1_turrets";
    public const string WorkerMechs = "t1_workermechs";
    public const string BattleMechs = "t1_battlemechs";
    public const string MechAutonomy = "t1_mechautonomy";
    public const string MechMk3 = "t1_mechmk3";
    public const string Conveyors = "t1_conveyors";
    // Later-tier conveyor techs (stubs until those tiers exist).
    public const string FastBelts = "t2_fastbelts";
    public const string BeltTunnels = "t2_tunnels";
    public const string MagBelts = "t4_magbelts";

    /// <summary>How long the A.R.C. takes to study one research item, in seconds at 1x.</summary>
    public const float ArcSecondsPerItem = 3f;
    /// <summary>Extra damage for turrets after Turret Calibration.</summary>
    public const float CalibratedTurretDamage = 1.25f;

    public static readonly List<TechDef> All = new();
    private static readonly Dictionary<string, TechDef> ById = new();

    public static readonly ResearchItemInfo[] Items =
    {
        new(Res.Blueprints, 1, "Research Facility", "manpower + bio-resin", "low power", true),
        new(Res.Schematics, 2, "Prototype Facility", "manpower + blueprints", "moderate power", false),
        new(Res.DnaSamples, 3, "Laboratory", "alien remains + water + manpower", "moderate power", false),
        new(Res.FissionCells, 4, "Particle Accelerator", "refined xeno-crystal + blueprints + schematics + manpower", "large power", false),
        new(Res.AlienTech, 5, "Cyber Lab", "DNA samples + fission cells + manpower, water cooling", "extreme power", false),
    };

    public static Res TierItem(int tier) => ResInfo.ResearchItems[Math.Clamp(tier, 1, TierCount) - 1];

    public static string TierName(int tier) => tier switch
    {
        1 => "Tier 1: Foundations",
        2 => "Tier 2: Prototypes",
        3 => "Tier 3: Xenobiology",
        4 => "Tier 4: Fission",
        _ => "Tier 5: Alien technology",
    };

    public static TechDef Get(string id) => id != null && ById.TryGetValue(id, out var t) ? t : null;

    public static IEnumerable<TechDef> InTier(int tier)
    {
        foreach (var t in All) if (t.Tier == tier) yield return t;
    }

    static Techs()
    {
        // ------------------------------------------------ tier 1 (Blueprints): playable
        Add(Husbandry, "Animal Husbandry", "Food", 1, 15, "Unlocks the Stable: grain in, a daily batch of meat out.");
        Add(Transformers, "Power Transformers", "Power", 1, 20, "Unlocks the Transformer: a pole with twice the coverage and wire reach.");
        Add(Smelting2, "Smelting II", "Industry", 1, 15, "Smelters can be upgraded to level 2 (1.5x speed).");
        Add(Smelting3, "Smelting III", "Industry", 1, 30, "Smelters can be upgraded to level 3 (2x speed, refines xeno-crystal).", Smelting2);
        Add(Labs2, "Research Methods", "Science", 1, 15, "Research Facilities can be upgraded to level 2 (1.5x speed).");
        Add(Labs3, "Advanced Research Methods", "Science", 1, 30, "Research Facilities can be upgraded to level 3 (2x speed).", Labs2);
        Add(Conveyors, "Conveyors", "Logistics", 1, 15, "Unlocks conveyor belts (2 items/s), the Splitter, the Filter Splitter and the Unloader. Belts feed buildings directly and carry their output away.");
        Add(TurretCalibration, "Turret Calibration", "Defense", 1, 20, "Gun turrets deal 25% more damage.");
        // Mechs sit in tier 1 for now so they can be played before tiers 2-4 exist.
        Add(WorkerMechs, "Worker Mechs", "Mechs", 1, 15, "Unlocks the Worker Mech Bay: a piloted mech that runs a building like 10 colonists, or hauls 100 at a time.");
        Add(BattleMechs, "Battle Mechs", "Mechs", 1, 15, "Unlocks the Battle Mech Bay: a piloted mech with a machine gun that fights at night.");
        Add(MechAutonomy, "Mech Autonomy", "Mechs", 1, 25, "Mech bays can be upgraded to level 2: mechs no longer need pilots. Worker mechs move and work faster; battle mechs can mount rocket pods.");
        Add(MechMk3, "Mech Mk III", "Mechs", 1, 30, "Mech bays can be upgraded to level 3: worker mechs become Work Horses (half the power); battle mechs can mount a laser.", MechAutonomy);

        // ------------------------------------------------ later tiers: listed, not built yet
        Stub("t2_capacitor", "Capacitors", "Power", 2, 20, "Capacitor: 10 batteries' worth of storage in one building.");
        Stub("t2_scrubbers", "Air Scrubbers", "Environment", 2, 20, "Filters that burn raw stone to cut pollution.");
        Stub("t2_radar", "Radar Tower", "Defense", 2, 20, "Early raid warnings.");
        Stub(FastBelts, "Fast Belts", "Logistics", 2, 20, "Belts and unloaders can be upgraded to level 2: 4 items a second.");
        Stub(BeltTunnels, "Belt Tunnels", "Logistics", 2, 20, "A belt entrance and exit up to 5 tiles apart, under roads, walls and other belts.");

        Stub("t3_empoles", "Electromagnetic Poles", "Power", 3, 25, "Poles with twice a transformer's reach. Needs alien remains.");
        Stub("t3_weather", "Weather Radar", "Defense", 3, 20, "Warns of weather anomalies and solar flares.");

        Stub("t4_datacenter", "Data Center", "Power", 4, 30, "Huge storage: 4 capacitors and a fission cell.");
        Stub("t4_fission", "Fission Reactor", "Power", 4, 35, "Big, clean, steady power.");
        Stub(MagBelts, "Mag Belts", "Logistics", 4, 30, "Belts and unloaders can be upgraded to level 3: 8 items a second.");

        Stub("t5_emp", "EMP Hardening", "Mechs", 5, 40, "Mechs shrug off the EMP scream.");
        Stub("t5_xenocore", "Xeno-crystal Cores", "Power", 5, 40, "Power from refined xeno-crystal.");
        Stub("t5_lineman", "Line-Man Depot", "Expedition", 5, 50, "Lay track toward the neighbouring Biosphere.");
    }

    private static void Add(string id, string name, string branch, int tier, int cost, string desc, params string[] requires)
    {
        var t = new TechDef { Id = id, Name = name, Branch = branch, Tier = tier, Cost = cost, Description = desc, Requires = requires };
        All.Add(t);
        ById[id] = t;
    }

    private static void Stub(string id, string name, string branch, int tier, int cost, string desc)
    {
        Add(id, name, branch, tier, cost, desc);
        ById[id].Implemented = false;
    }
}
