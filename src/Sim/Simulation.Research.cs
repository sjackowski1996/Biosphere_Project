using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Research: Research Facilities make research items, haulers carry them to the
/// A.R.C., and the A.R.C. studies them one at a time toward the chosen tech.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>Research belongs to the run, not to this Biosphere: it carries over to the next one.</summary>
    public RunProgress Run { get; private set; } = new();
    private HashSet<string> _researched => Run.Researched;
    private Dictionary<string, int> _techProgress => Run.TechProgress;
    private float _arcTimer;

    /// <summary>The tech the A.R.C. is working on, or null.</summary>
    public string CurrentResearch { get; private set; }
    public int ResearchedCount => _researched.Count;

    public bool IsResearched(string id) => id == null || _researched.Contains(id);

    /// <summary>Research items already studied toward a tech (kept if the player switches away).</summary>
    public int TechProgress(string id) => _techProgress.TryGetValue(id, out int n) ? n : 0;

    /// <summary>Tier 1 is always open; every later tier opens once the tier before it is maxed out.</summary>
    public bool TierUnlocked(int tier)
    {
        if (tier <= 1) return true;
        foreach (var t in Techs.InTier(tier - 1))
            if (!_researched.Contains(t.Id)) return false;
        return TierUnlocked(tier - 1);
    }

    public int HighestOpenTier
    {
        get
        {
            int t = 1;
            while (t < Techs.TierCount && TierUnlocked(t + 1)) t++;
            return t;
        }
    }

    public bool CanResearch(TechDef t, out string reason)
    {
        reason = null;
        if (t == null) { reason = "Unknown"; return false; }
        if (_researched.Contains(t.Id)) { reason = "Done"; return false; }
        if (!TierUnlocked(t.Tier)) { reason = $"Max out tier {t.Tier - 1} first"; return false; }
        if (!t.Implemented) { reason = "Not in the prototype yet"; return false; }
        foreach (var r in t.Requires)
            if (!_researched.Contains(r)) { reason = $"after {Techs.Get(r)?.Name}"; return false; }
        return true;
    }

    /// <summary>Picks what the A.R.C. works on. Null stops research. Items already delivered stay in the A.R.C.</summary>
    public void SetResearch(string id)
    {
        if (id != null && !CanResearch(Techs.Get(id), out _)) return;
        if (CurrentResearch == id) return;
        // The item being studied goes back on the A.R.C.'s shelf.
        if (_arcTimer > 0 && Arc is { } arc && Techs.Get(CurrentResearch) is { } old) arc.Input.Add(old.Item, 1);
        CurrentResearch = id;
        _arcTimer = 0;
        _boardTimer = 0;
    }

    /// <summary>
    /// Starts the run's next Biosphere: a fresh map and colony that keeps every tech
    /// researched so far (and any research part-done). Nothing built carries over.
    /// </summary>
    public static Simulation NextBiosphere(MapSettings settings, RunProgress run)
    {
        var sim = new Simulation(settings);
        sim.Run = run.Clone();
        sim.Run.Biosphere++;
        sim.BuildingsVisualVersion++;
        return sim;
    }

    /// <summary>Marks a tech done without research (tests and dev flags).</summary>
    public void GrantTech(string id)
    {
        var t = Techs.Get(id);
        if (t == null || !_researched.Add(id)) return;
        OnTechResearched(t);
    }

    private void CompleteResearch(TechDef t)
    {
        _researched.Add(t.Id);
        _techProgress.Remove(t.Id);
        CurrentResearch = null;
        AddEvent(EventLevel.Good, $"Research complete: {t.Name}. {t.Description}");
        OnTechResearched(t);
        int tier = t.Tier + 1;
        if (tier <= Techs.TierCount && TierUnlocked(tier) && t.Tier == HighestOpenTier - 1)
        {
            var info = Techs.Items[tier - 1];
            AddEvent(EventLevel.Good, $"{Techs.TierName(t.Tier)} is maxed out. {Techs.TierName(tier)} is open: it runs on {ResInfo.Name(info.Item).ToLowerInvariant()} from the {info.Building}" +
                (info.Built ? "." : " (coming in a later build)."));
        }
        else AddEvent(EventLevel.Info, "The A.R.C. is idle. Pick the next research (T).");
    }

    private void OnTechResearched(TechDef t)
    {
        BuildingsVisualVersion++;
        _boardTimer = 0;
    }

    /// <summary>Whether a building type can be placed: its tier is open and its unlocking tech, if any, is done.</summary>
    public bool IsUnlocked(BType type)
    {
        var def = BuildingDefs.Get(type);
        return TierUnlocked(def.RequiresTier) && IsResearched(def.RequiresTech);
    }

    /// <summary>Why a building is locked ("Needs research: ..."), or null when it can be built.</summary>
    public string LockReason(BuildingDef def)
    {
        if (!TierUnlocked(def.RequiresTier)) return $"Opens with {Techs.TierName(def.RequiresTier)}";
        if (!IsResearched(def.RequiresTech)) return $"Needs research: {Techs.Get(def.RequiresTech)?.Name}";
        return null;
    }

    /// <summary>The tech a building needs for its next upgrade level, or null.</summary>
    public string UpgradeTechFor(Building b)
    {
        var techs = b?.Def.UpgradeTech;
        if (techs == null || b.Level - 1 >= techs.Length) return null;
        return techs[b.Level - 1];
    }

    public float TurretDamageMultiplier => IsResearched(Techs.TurretCalibration) ? Techs.CalibratedTurretDamage : 1f;

    /// <summary>Research items the A.R.C. wants on hand for the current tech.</summary>
    private IEnumerable<Cost> ArcInputTargets(Building b)
    {
        var t = Techs.Get(CurrentResearch);
        if (t == null) yield break;
        int left = t.Cost - TechProgress(t.Id) - (_arcTimer > 0 ? 1 : 0);
        int want = Math.Min(10, Math.Max(0, left));
        if (want > 0) yield return new Cost(t.Item, want);
    }

    /// <summary>A.R.C.: studies one research item every few seconds while powered.</summary>
    private void ArcTick(Building b)
    {
        var t = Techs.Get(CurrentResearch);
        float power = b.Network >= 0 ? b.PowerSatisfaction : 0f;
        if (b.Paused) { SetStatus(b, BuildingStatus.Idle); return; }
        if (t == null) { SetStatus(b, BuildingStatus.Idle); return; }
        if (b.Network < 0 || power <= 0.01f) { SetStatus(b, BuildingStatus.NoPower); return; }
        if (b.Input[t.Item] < 1 - 1e-6 && _arcTimer <= 0) { SetStatus(b, BuildingStatus.MissingInput); return; }
        SetStatus(b, power < 0.99f ? BuildingStatus.LowPower : BuildingStatus.Ok);

        if (_arcTimer <= 0)
        {
            b.Input[t.Item] -= 1;
            _arcTimer = 0.0001f;
        }
        _arcTimer += Dt * power / Techs.ArcSecondsPerItem;
        b.Progress = Math.Min(1f, _arcTimer);
        if (_arcTimer < 1f) return;
        _arcTimer = 0;
        b.Progress = 0;
        int done = TechProgress(t.Id) + 1;
        _techProgress[t.Id] = done;
        BuildingsVisualVersion++;
        if (done >= t.Cost) CompleteResearch(t);
    }

    public Building Arc
    {
        get
        {
            foreach (var b in Buildings) if (b != null && b.Alive && b.Type == BType.Arc) return b;
            return null;
        }
    }
}
