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

    /// <summary>Techs waiting after <see cref="CurrentResearch"/>, in order.</summary>
    private readonly List<string> _researchQueue = new();
    /// <summary>The current tech followed by the queued ones.</summary>
    public IEnumerable<string> ResearchQueue
    {
        get
        {
            if (CurrentResearch != null) yield return CurrentResearch;
            foreach (var id in _researchQueue) yield return id;
        }
    }
    public int ResearchQueueCount => (CurrentResearch != null ? 1 : 0) + _researchQueue.Count;
    /// <summary>Place in the queue (1 = being researched now), or 0 when not queued.</summary>
    public int QueuePosition(string id)
    {
        if (id == null) return 0;
        if (CurrentResearch == id) return 1;
        int i = _researchQueue.IndexOf(id);
        return i < 0 ? 0 : i + (CurrentResearch != null ? 2 : 1);
    }

    /// <summary>Done, being researched or queued.</summary>
    private bool WillBeResearched(string id) => _researched.Contains(id) || QueuePosition(id) > 0;

    /// <summary>Whether a tech can go on the end of the queue: everything it needs is done or queued ahead of it.</summary>
    public bool CanQueue(TechDef t, out string reason)
    {
        reason = null;
        if (t == null) { reason = "Unknown"; return false; }
        if (_researched.Contains(t.Id)) { reason = "Done"; return false; }
        if (QueuePosition(t.Id) > 0) { reason = "Queued"; return false; }
        if (!t.Implemented) { reason = "Not in the prototype yet"; return false; }
        for (int tier = 1; tier < t.Tier; tier++)
            foreach (var p in Techs.InTier(tier))
                if (!WillBeResearched(p.Id)) { reason = $"Max out tier {t.Tier - 1} first"; return false; }
        foreach (var r in t.Requires)
            if (!WillBeResearched(r)) { reason = $"after {Techs.Get(r)?.Name}"; return false; }
        if (ResearchQueueCount >= Techs.QueueLength) { reason = $"Queue full ({Techs.QueueLength})"; return false; }
        return true;
    }

    /// <summary>Adds a tech to the end of the research queue. With nothing being researched it starts right away.</summary>
    public bool QueueResearch(string id)
    {
        var t = Techs.Get(id);
        if (!CanQueue(t, out _)) return false;
        if (CurrentResearch == null) SetResearch(id);
        else _researchQueue.Add(id);
        _boardTimer = 0;
        return true;
    }

    /// <summary>Takes a tech out of the queue (and anything queued that needed it). Progress already made is kept.</summary>
    public void UnqueueResearch(string id)
    {
        if (id == null) return;
        if (CurrentResearch == id) StopCurrent();
        else _researchQueue.Remove(id);
        PruneQueue();
        if (CurrentResearch == null) StartNextQueued();
    }

    /// <summary>Moves a queued (or new) tech to the front so the A.R.C. switches to it now. The one it was on keeps its progress and moves to second.</summary>
    public bool ResearchNow(string id)
    {
        var t = Techs.Get(id);
        if (!CanResearch(t, out _) || CurrentResearch == id) return false;
        bool queued = _researchQueue.Remove(id);
        if (!queued && ResearchQueueCount >= Techs.QueueLength && _researchQueue.Count > 0) _researchQueue.RemoveAt(_researchQueue.Count - 1);
        if (CurrentResearch != null)
        {
            string old = CurrentResearch;
            StopCurrent();
            _researchQueue.Insert(0, old);
        }
        CurrentResearch = id;
        PruneQueue();
        _boardTimer = 0;
        return true;
    }

    /// <summary>
    /// Picks what the A.R.C. works on now; the rest of the queue stays behind it.
    /// Null stops research and clears the queue. Items already delivered stay in the A.R.C.
    /// </summary>
    public void SetResearch(string id)
    {
        if (id == null) { StopCurrent(); _researchQueue.Clear(); return; }
        if (!CanResearch(Techs.Get(id), out _)) return;
        if (CurrentResearch == id) return;
        StopCurrent();
        _researchQueue.Remove(id);
        CurrentResearch = id;
        _boardTimer = 0;
    }

    private void StopCurrent()
    {
        // The item being studied goes back on the A.R.C.'s shelf; studied items stay counted.
        if (_arcTimer > 0 && Arc is { } arc && Techs.Get(CurrentResearch) is { } old) arc.Input.Add(old.Item, 1);
        CurrentResearch = null;
        _arcTimer = 0;
        _boardTimer = 0;
    }

    /// <summary>Drops queued techs that can no longer follow (something they needed was taken out).</summary>
    private void PruneQueue()
    {
        var keep = new List<string>(_researchQueue);
        _researchQueue.Clear();
        string cur = CurrentResearch;
        CurrentResearch = null;
        if (cur != null && Techs.Get(cur) is { } ct && CanResearch(ct, out _)) CurrentResearch = cur;
        foreach (var id in keep)
            if (CanQueue(Techs.Get(id), out _)) _researchQueue.Add(id);
    }

    /// <summary>Starts the first queued tech that can be researched now.</summary>
    private void StartNextQueued()
    {
        while (CurrentResearch == null && _researchQueue.Count > 0)
        {
            string id = _researchQueue[0];
            _researchQueue.RemoveAt(0);
            if (CanResearch(Techs.Get(id), out _)) CurrentResearch = id;
        }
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
        StartNextQueued();
        int tier = t.Tier + 1;
        if (tier <= Techs.TierCount && TierUnlocked(tier) && t.Tier == HighestOpenTier - 1)
        {
            var info = Techs.Items[tier - 1];
            AddEvent(EventLevel.Good, $"{Techs.TierName(t.Tier)} is maxed out. {Techs.TierName(tier)} is open: it runs on {ResInfo.Name(info.Item).ToLowerInvariant()} from the {info.Building}" +
                (info.Built ? "." : " (coming in a later build)."));
        }
        if (CurrentResearch != null) AddEvent(EventLevel.Info, $"The A.R.C. moves on to the next tech in the queue: {Techs.Get(CurrentResearch)?.Name}.");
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
        // Queued techs that use the same item get stocked ahead too, so the A.R.C. never waits between them.
        foreach (var id in _researchQueue)
            if (Techs.Get(id) is { } q && q.Item == t.Item) left += q.Cost - TechProgress(q.Id);
        int want = Math.Min(ArcShelf(b), Math.Max(0, left));
        if (want > 0) yield return new Cost(t.Item, want);
    }

    /// <summary>How many research items the A.R.C. keeps on its shelf (more after upgrades).</summary>
    public static int ArcShelf(Building b) => (int)(Techs.ArcShelf * (b?.SpeedMultiplier ?? 1f));

    /// <summary>Seconds per research item at 1x for this A.R.C. (upgrades study faster).</summary>
    public static float ArcSecondsPerItem(Building b) => Techs.ArcSecondsPerItem / (b?.SpeedMultiplier ?? 1f);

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
        _arcTimer += Dt * power / ArcSecondsPerItem(b);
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
