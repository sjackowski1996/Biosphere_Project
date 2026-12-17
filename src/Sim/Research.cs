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

/// <summary>
/// What a whole run carries from one Biosphere to the next: research done and
/// part-done. Buildings never carry over (each Biosphere builds its own Radar
/// Tower, A.R.C. and so on). <see cref="Simulation.NextBiosphere"/> hands it on.
/// </summary>
public sealed class RunProgress
{
    /// <summary>1 for the first Biosphere of the run, 2 for the next one the train reaches, and so on.</summary>
    public int Biosphere = 1;
    public readonly HashSet<string> Researched = new();
    public readonly Dictionary<string, int> TechProgress = new();

    public RunProgress Clone()
    {
        var c = new RunProgress { Biosphere = Biosphere };
        c.Researched.UnionWith(Researched);
        foreach (var kv in TechProgress) c.TechProgress[kv.Key] = kv.Value;
        return c;
    }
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
    public const string Conveyors = "t1_conveyors";
    public const string Drills = "t1_drills";
    // Tier 2 (Schematics).
    public const string Prototyping2 = "t2_proto2";
    public const string Prototyping3 = "t2_proto3";
    public const string Radar = "t2_radar";
    public const string Geothermal = "t2_geothermal";
    public const string Armory = "t2_armory";
    public const string Landmines = "t2_landmines";
    public const string Infirmary = "t2_infirmary";
    public const string Irrigation = "t2_irrigation";
    public const string CargoHarnesses = "t2_harnesses";
    public const string EarthUplink = "t2_uplink";
    // Mech upgrades. The ids keep their old "t1_" names so older saves still find them.
    public const string MechAutonomy = "t1_mechautonomy"; // tier 3: now "Upgraded Hull"
    public const string MechMk3 = "t1_mechmk3";           // tier 4
    // Later-tier conveyor techs (stubs until those tiers exist).
    public const string FastBelts = "t3_fastbelts";
    public const string MagBelts = "t4_magbelts";

    /// <summary>How long a level 1 A.R.C. takes to study one research item, in seconds at 1x (level 2: 1.5x faster, level 3: 2x).</summary>
    public const float ArcSecondsPerItem = 4f;
    /// <summary>Research items a level 1 A.R.C. keeps on its shelf.</summary>
    public const int ArcShelf = 10;
    /// <summary>Techs the A.R.C. can have lined up, counting the one in progress.</summary>
    public const int QueueLength = 5;
    /// <summary>Extra damage for turrets after Turret Calibration.</summary>
    public const float CalibratedTurretDamage = 1.25f;

    public static readonly List<TechDef> All = new();
    private static readonly Dictionary<string, TechDef> ById = new();

    public static readonly ResearchItemInfo[] Items =
    {
        new(Res.Blueprints, 1, "Research Facility", "manpower + bio-resin", "low power", true),
        new(Res.Schematics, 2, "Prototype Facility", "manpower + blueprints", "moderate power", true),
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
        // ------------------------------------------------ tier 1 (Blueprints)
        Add(Husbandry, "Animal Husbandry", "Food", 1, 15, "Unlocks the Stable: grain in, a daily batch of meat out.");
        Add(Transformers, "Power Transformers", "Power", 1, 20, "Unlocks the Transformer: a pole with twice the coverage and wire reach.");
        Add(Smelting2, "Smelting II", "Industry", 1, 15, "Smelters can be upgraded to level 2 (1.5x speed).");
        Add(Smelting3, "Smelting III", "Industry", 1, 30, "Smelters can be upgraded to level 3 (2x speed, refines xeno-crystal).", Smelting2);
        Add(Labs2, "Research Methods", "Science", 1, 15, "Research Facilities and the A.R.C. can be upgraded to level 2 (1.5x speed).");
        Add(Labs3, "Advanced Research Methods", "Science", 1, 30, "Research Facilities and the A.R.C. can be upgraded to level 3 (2x speed).", Labs2);
        Add(Drills, "Drills", "Industry", 1, 10, "Unlocks the Drill: an automatic, powered miner for stone, iron, copper, xeno-crystal and bio-resin. 1 item a second, no workers. The end of mining by hand.");
        Add(Conveyors, "Conveyors", "Logistics", 1, 15, "Unlocks conveyor belts (2 items/s), Loaders that connect belts to any building edge, the Splitter, the Merger, the Smart Splitter and Underground Belts for crossing lines.");
        Add(TurretCalibration, "Turret Calibration", "Defense", 1, 20, "Gun turrets deal 25% more damage.");
        Add(WorkerMechs, "Worker Mechs", "Mechs", 1, 15, "Unlocks the Worker Mech Bay: a self-running mech that runs a building like 10 colonists, or hauls 100 at a time.");
        Add(BattleMechs, "Battle Mechs", "Mechs", 1, 15, "Unlocks the Battle Mech Bay: a self-running mech with a machine gun that fights at night.");

        // ------------------------------------------------ tier 2 (Schematics)
        // The Prototype Facility itself needs no tech: it can be built as soon as tier 2 opens.
        Add(Prototyping2, "Prototyping Methods", "Science", 2, 15, "The Prototype Facility can be upgraded to level 2 (1.5x speed).");
        Add(Prototyping3, "Advanced Prototyping", "Science", 2, 30, "The Prototype Facility can be upgraded to level 3 (2x speed).", Prototyping2);
        Add(Radar, "Radar Tower", "Defense", 2, 15, "Unlocks the Radar Tower: tells you at dusk how many aliens tonight's raid will bring. Each Biosphere needs its own tower.");
        Add(Landmines, "Landmines", "Defense", 2, 20, "Unlocks the Landmine: buried in the path of a raid, it blows up under the first alien that steps on it. Builders re-arm it afterwards with refined iron and bio-resin.");
        Add(Armory, "Armory", "Defense", 2, 25, "Unlocks the Armory: workers make rifles from refined iron and copper. Colonists pick one up from storage; armed soldiers hit harder and from farther away.");
        Add(Geothermal, "Geothermal Power", "Power", 2, 25, "Unlocks the Geothermal Plant: built over a geothermal vent, it gives steady power day and night with no fuel.");
        Add(Infirmary, "Infirmary", "Colony", 2, 20, "Unlocks the Infirmary: hurt colonists rest there and heal several times faster. Needs power and piped water.");
        Add(Irrigation, "Irrigation", "Food", 2, 20, "Farms with a pipe under them draw water and yield up to 50% more.");
        Add(CargoHarnesses, "Cargo Harnesses", "Logistics", 2, 15, "Colonists carry twice as much when hauling and harvesting by hand.");
        Add(EarthUplink, "Earth Uplink", "Earth", 2, 15, "Earth can hold one more special offer open at a time, and offers last half again as long.");

        // ------------------------------------------------ tier 3 (DNA samples)
        Add(MechAutonomy, "Upgraded Hull", "Mechs", 3, 25, "Every mech's health doubles, and mech bays can be upgraded to level 2: worker mechs move and work 1.5x faster and carry 150; battle mechs move 25% faster and can mount rocket pods.");
        Stub("t3_walls", "Reinforced Walls", "Defense", 3, 20, "Stone walls can be upgraded to level 2 with refined stone: twice the health.");
        Stub("t3_shield", "Shield Hardening", "Defense", 3, 30, "The Shield Generator can be upgraded to level 2: fewer, smaller weak spots at night.");
        Stub("t3_scrubbers", "Air Scrubbers", "Environment", 3, 20, "Filters that burn raw stone to cut pollution.");
        Stub("t3_capacitor", "Capacitors", "Power", 3, 20, "Capacitor: 10 batteries' worth of storage in one building.");
        Stub(FastBelts, "Fast Belts", "Logistics", 3, 20, "Belts and loaders can be upgraded to level 2: 4 items a second.");
        Stub("t3_deepdrills", "Deep Drills", "Industry", 3, 20, "Drills can be upgraded to level 2 (1.5x speed).");
        Stub("t3_empoles", "Electromagnetic Poles", "Power", 3, 25, "Poles with twice a transformer's reach. Needs alien remains.");
        Stub("t3_weather", "Weather Radar", "Defense", 3, 20, "Warns of weather anomalies and solar flares.");

        // ------------------------------------------------ tier 4 (Fission cells)
        Add(MechMk3, "Mech Mk III", "Mechs", 4, 30, "Mech bays can be upgraded to level 3: worker mechs become Work Horses (half the power); battle mechs can mount a laser.", MechAutonomy);
        Stub("t4_fission", "Fission Reactor", "Power", 4, 35, "Big, clean, steady power.");
        Stub("t4_datacenter", "Data Center", "Power", 4, 30, "Huge storage: 4 capacitors and a fission cell.");
        Stub(MagBelts, "Mag Belts", "Logistics", 4, 30, "Belts and loaders can be upgraded to level 3: 8 items a second.");

        // ------------------------------------------------ tier 5 (Alien technology)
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
