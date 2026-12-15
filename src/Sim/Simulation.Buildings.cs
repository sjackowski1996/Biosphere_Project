using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed partial class Simulation
{
    public const int MaxBuildersPerSite = 3;
    public const float ShieldRegenPerSecond = 4f;

    // ------------------------------------------------------------------ placing

    private Building AddBuilding(BType type, int x, int y, bool built)
    {
        var def = BuildingDefs.Get(type);
        var b = new Building
        {
            Id = Buildings.Count,
            Type = type,
            Def = def,
            X = x,
            Y = y,
            UnderConstruction = !built,
            Hp = built ? def.MaxHp : def.MaxHp * 0.25f,
            DesiredWorkers = def.Workers,
            Status = built ? BuildingStatus.Ok : BuildingStatus.UnderConstruction,
        };
        Buildings.Add(b);
        for (int ty = y; ty < y + def.H; ty++)
        for (int tx = x; tx < x + def.W; tx++)
        {
            int i = Map.Idx(tx, ty);
            BuildingAt[i] = b.Id + 1;
        }
        BuildingsVersion++;
        _powerDirty = true;
        _flowDirty = true;
        return b;
    }

    /// <summary>Checks whether a building fits. The reason is shown on the build cursor.</summary>
    public bool CanPlace(BType type, int x, int y, out string reason)
    {
        var def = BuildingDefs.Get(type);
        reason = null;
        if (!def.Buildable) { reason = "Can't be built"; return false; }
        bool hasDeposit = def.NeedsDeposit == null;
        for (int ty = y; ty < y + def.H; ty++)
        for (int tx = x; tx < x + def.W; tx++)
        {
            if (!Map.InBounds(tx, ty)) { reason = "Off the map"; return false; }
            int i = Map.Idx(tx, ty);
            if (!Map.InDome[i]) { reason = "Outside the shield"; return false; }
            if (!Map.Walkable(i)) { reason = Map.Terrain[i] == Terrain.Water ? "On water" : "On rock"; return false; }
            if (BuildingAt[i] != 0) { reason = "Space is taken"; return false; }
            if (def.NeedsDeposit != null && Array.IndexOf(def.NeedsDeposit, Map.Deposit[i]) >= 0) hasDeposit = true;
        }
        if (!hasDeposit)
        {
            reason = type == BType.ResinHarvester ? "Needs bio-resin flora underneath" : "Needs an ore deposit underneath";
            return false;
        }
        if (!Inv.Has(def.Cost)) { reason = "Not enough resources"; return false; }
        return true;
    }

    public Building Place(BType type, int x, int y)
    {
        if (!CanPlace(type, x, y, out _)) return null;
        var def = BuildingDefs.Get(type);
        Inv.TrySpend(def.Cost);
        return AddBuilding(type, x, y, built: false);
    }

    /// <summary>Removes a building. Full refund if never finished, half otherwise.</summary>
    public void Deconstruct(Building b)
    {
        if (b == null || !b.Alive || !b.Def.Buildable) return;
        Inv.Refund(b.Def.Cost, b.UnderConstruction ? 1f : 0.5f);
        RemoveBuilding(b);
    }

    private void DestroyBuilding(Building b)
    {
        if (!b.Alive) return;
        AddEvent(EventLevel.Danger, $"{b.Def.Name} destroyed!", b.CenterX, b.CenterY);
        RemoveBuilding(b);
    }

    private void RemoveBuilding(Building b)
    {
        b.Alive = false;
        for (int ty = b.Y; ty < b.Y + b.Def.H; ty++)
        for (int tx = b.X; tx < b.X + b.Def.W; tx++)
            BuildingAt[Map.Idx(tx, ty)] = 0;
        Buildings[b.Id] = null;
        foreach (var c in Colonists)
        {
            if (c.Workplace == b.Id) c.Workplace = -1;
            if (c.Bed == b.Id) c.Bed = -1;
            if (c.BuildTarget == b.Id) c.BuildTarget = -1;
        }
        BuildingsVersion++;
        _powerDirty = true;
        _flowDirty = true;
    }

    public void DamageBuilding(Building b, float dmg)
    {
        if (!b.Alive) return;
        b.Hp -= dmg;
        b.LastDamagedTime = Time;
        BuildingsVisualVersion++;
        if (b == ShieldGenerator && b.Hp < b.Def.MaxHp * 0.5f && b.Hp + dmg >= b.Def.MaxHp * 0.5f)
            AddEvent(EventLevel.Danger, "The shield generator is at half health!", b.CenterX, b.CenterY);
        if (b.Hp <= 0) DestroyBuilding(b);
    }

    public bool CanUpgrade(Building b, out Cost[] cost)
    {
        cost = null;
        if (b == null || !b.Operational || b.Def.UpgradeCost == null || b.Level >= b.Def.MaxLevel) return false;
        cost = b.Def.UpgradeCost[b.Level - 1];
        return Inv.Has(cost);
    }

    public void Upgrade(Building b)
    {
        if (!CanUpgrade(b, out var cost)) return;
        Inv.TrySpend(cost);
        b.Level++;
        BuildingsVisualVersion++;
        AddEvent(EventLevel.Good, $"{b.Def.Name} upgraded to level {b.Level}.", b.CenterX, b.CenterY);
    }

    public void SetRecipe(Building b, int index)
    {
        if (b?.Def.Recipes == null || index < 0 || index >= b.Def.Recipes.Length) return;
        if (b.Def.Recipes[index].MinLevel > b.Level) return;
        if (b.RecipeIndex == index) return;
        b.RecipeIndex = index;
        b.Progress = 0;
    }

    public void SetDesiredWorkers(Building b, int n)
    {
        if (b == null) return;
        b.DesiredWorkers = Math.Clamp(n, 0, b.Def.Workers);
        _assignTimer = 0;
    }

    public void SetPaused(Building b, bool paused)
    {
        if (b == null) return;
        b.Paused = paused;
        _assignTimer = 0;
    }

    // ------------------------------------------------------------------ power & pathing

    private void RebuildPower()
    {
        _powerDirty = false;
        Power.Rebuild(Buildings);
    }

    private void RecomputeFlow()
    {
        _flowDirty = false;
        _flowTimer = 1f;
        _flowTargets.Clear();
        var g = ShieldGenerator;
        if (g == null || !g.Alive) return;
        for (int ty = g.Y; ty < g.Y + g.Def.H; ty++)
        for (int tx = g.X; tx < g.X + g.Def.W; tx++)
            _flowTargets.Add(Map.Idx(tx, ty));
        Flow.Compute(_flowTargets, BuildingAt, ShieldOpen, false);
    }

    /// <summary>kW a building wants this tick.</summary>
    private float PowerWanted(Building b)
    {
        if (b.Def.PowerUse <= 0 || !b.Operational || b.Paused) return 0;
        if (b.Def.IsTurret || b.Def.Beds > 0) return b.Def.PowerUse;
        // Production buildings draw only while they can work.
        return b.WorkersPresent > 0 && b.Status != BuildingStatus.MissingInput && b.Status != BuildingStatus.Depleted
            ? b.Def.PowerUse
            : 0;
    }

    // ------------------------------------------------------------------ production

    private void UpdateBuildings()
    {
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            if (b.UnderConstruction) { b.Status = BuildingStatus.UnderConstruction; continue; }
            if (b == ShieldGenerator && Time - b.LastDamagedTime > 10f && b.Hp < b.Def.MaxHp)
            {
                b.Hp = Math.Min(b.Def.MaxHp, b.Hp + ShieldRegenPerSecond * Dt);
                BuildingsVisualVersion++;
            }
            bool onGrid = b.Def.PowerUse > 0 || b.Def.IsGenerator || b.Def.IsBattery;
            if (onGrid && b.Network < 0 && b.Def.Recipes == null && !b.Def.IsTurret)
            {
                if (b.Status != BuildingStatus.NoPower) BuildingsVisualVersion++;
                b.Status = BuildingStatus.NoPower;
                continue;
            }
            if (b.Def.BurnsFuel) { if (b.Status == BuildingStatus.Ok) Pollution += b.Def.Pollution * Dt; continue; }
            if (b.Def.Recipes == null) continue;
            ProduceTick(b);
        }
    }

    private void ProduceTick(Building b)
    {
        var def = b.Def;
        var recipe = b.CurrentRecipe;
        BuildingStatus status = BuildingStatus.Ok;

        float staffing = def.Workers > 0 ? Math.Min(1f, b.WorkersPresent / (float)def.Workers) : 1f;
        float power = 1f;
        if (def.PowerUse > 0) power = b.Network >= 0 ? b.PowerSatisfaction : 0f;

        if (b.Paused) status = BuildingStatus.Idle;
        else if (staffing <= 0) status = BuildingStatus.NoWorkers;
        else if (def.PowerUse > 0 && b.Network < 0) status = BuildingStatus.NoPower;
        else if (power <= 0.01f) status = BuildingStatus.NoPower;

        // Extraction buildings need a deposit left under them.
        if (def.NeedsDeposit != null && FindDepositTile(b) < 0) status = BuildingStatus.Depleted;

        // Recipes with inputs load them at the start of each cycle.
        if (status == BuildingStatus.Ok && b.Progress <= 0f && recipe.In.Length > 0)
        {
            if (!Inv.TrySpend(recipe.In)) status = BuildingStatus.MissingInput;
            else b.Progress = 0.0001f;
        }

        if (status == BuildingStatus.Ok && power < 0.99f) status = BuildingStatus.LowPower;
        if (b.Status != status) BuildingsVisualVersion++;
        b.Status = status;
        if (status != BuildingStatus.Ok && status != BuildingStatus.LowPower) return;

        float rate = staffing * power * b.SpeedMultiplier;
        b.Progress += Dt * rate / recipe.Time;
        Pollution += def.Pollution * rate * Dt;
        if (b.Progress < 1f) return;
        b.Progress = 0f;

        if (def.NeedsDeposit != null)
        {
            int tile = FindDepositTile(b);
            if (tile >= 0)
            {
                var kind = Map.Deposit[tile];
                int got = Map.TakeFromDeposit(tile, 1);
                Inv.Add(DepositToRes(kind), got);
            }
        }
        foreach (var o in recipe.Out) Inv.Add(o.Res, o.Amount);
    }

    private int FindDepositTile(Building b)
    {
        for (int ty = b.Y; ty < b.Y + b.Def.H; ty++)
        for (int tx = b.X; tx < b.X + b.Def.W; tx++)
        {
            int i = Map.Idx(tx, ty);
            if (Map.Deposit[i] != Deposit.None && Array.IndexOf(b.Def.NeedsDeposit, Map.Deposit[i]) >= 0) return i;
        }
        return -1;
    }

    public static Res DepositToRes(Deposit d) => d switch
    {
        Deposit.Stone => Res.Stone,
        Deposit.Iron => Res.Iron,
        Deposit.Copper => Res.Copper,
        Deposit.Xeno => Res.Xeno,
        _ => Res.Resin,
    };

    /// <summary>Deposits under a building's footprint, for the info panel.</summary>
    public (Deposit kind, long amount) DepositUnder(Building b)
    {
        if (b.Def.NeedsDeposit == null) return (Deposit.None, 0);
        long total = 0;
        Deposit kind = Deposit.None;
        for (int ty = b.Y; ty < b.Y + b.Def.H; ty++)
        for (int tx = b.X; tx < b.X + b.Def.W; tx++)
        {
            int i = Map.Idx(tx, ty);
            if (Map.Deposit[i] == Deposit.None || Array.IndexOf(b.Def.NeedsDeposit, Map.Deposit[i]) < 0) continue;
            if (kind == Deposit.None) kind = Map.Deposit[i];
            total += Map.Amount[i];
        }
        return (kind, total);
    }

    // ------------------------------------------------------------------ job assignment

    private void AssignBeds()
    {
        var free = new Dictionary<int, int>();
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.Beds > 0) free[b.Id] = b.Def.Beds;
        foreach (var c in Colonists)
            if (c.Bed >= 0 && free.ContainsKey(c.Bed)) free[c.Bed]--;
            else c.Bed = -1;
        foreach (var c in Colonists)
        {
            if (c.Bed >= 0) continue;
            foreach (var kv in free)
            {
                if (kv.Value <= 0) continue;
                c.Bed = kv.Key;
                free[kv.Key] = kv.Value - 1;
                break;
            }
        }
    }

    private static int WorkPriority(BType t) => t switch
    {
        BType.Well => 0,
        BType.Farm => 1,
        BType.ResinHarvester => 2,
        BType.Mine => 3,
        BType.Smelter => 4,
        _ => 5,
    };

    private void AssignJobs()
    {
        // Construction sites.
        var sites = new List<Building>();
        foreach (var b in Buildings)
            if (b != null && b.Alive && b.UnderConstruction) sites.Add(b);

        var available = new List<Colonist>();
        foreach (var c in Colonists)
            if (c.Alive && !c.Drafted) available.Add(c);

        int reserve = sites.Count > 0 ? Math.Min(BuildCrew, available.Count) : 0;
        int workerBudget = available.Count - reserve;

        // Workplaces in priority order.
        var workplaces = new List<Building>();
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.Workers > 0) workplaces.Add(b);
        workplaces.Sort((a, b) => WorkPriority(a.Type) != WorkPriority(b.Type)
            ? WorkPriority(a.Type).CompareTo(WorkPriority(b.Type))
            : a.Id.CompareTo(b.Id));

        // How many workers each workplace should get (one each first, then fill up).
        var target = new Dictionary<int, int>();
        foreach (var w in workplaces) target[w.Id] = 0;
        int budget = workerBudget;
        for (int pass = 0; pass < 2 && budget > 0; pass++)
        {
            foreach (var w in workplaces)
            {
                int want = w.Paused ? 0 : w.DesiredWorkers;
                if (pass == 0) want = Math.Min(want, 1);
                int add = Math.Min(want - target[w.Id], budget);
                if (add <= 0) continue;
                target[w.Id] += add;
                budget -= add;
            }
        }

        // Drop extra workers, keep existing ones where possible so people don't shuffle around.
        var count = new Dictionary<int, int>();
        foreach (var c in available)
        {
            if (c.Workplace < 0) continue;
            if (!target.TryGetValue(c.Workplace, out int t)) { c.Workplace = -1; continue; }
            count.TryGetValue(c.Workplace, out int n);
            if (n >= t) { c.Workplace = -1; continue; }
            count[c.Workplace] = n + 1;
        }

        foreach (var w in workplaces)
        {
            count.TryGetValue(w.Id, out int have);
            int need = target[w.Id] - have;
            while (need > 0)
            {
                Colonist best = null;
                float bestD = float.MaxValue;
                foreach (var c in available)
                {
                    if (c.Workplace >= 0) continue;
                    if (reserve > 0 && c.BuildTarget >= 0) continue; // keep the build crew building
                    float d = Dist2(c.X, c.Y, w.CenterX, w.CenterY);
                    if (d < bestD) { bestD = d; best = c; }
                }
                if (best == null) break;
                best.Workplace = w.Id;
                best.BuildTarget = -1;
                need--;
            }
        }

        // Builders: anyone without a workplace helps on the nearest site with room.
        var builders = new Dictionary<int, int>();
        foreach (var c in available)
        {
            if (c.BuildTarget < 0) continue;
            var site = GetBuilding(c.BuildTarget);
            if (site == null || !site.UnderConstruction || c.Workplace >= 0) { c.BuildTarget = -1; continue; }
            builders.TryGetValue(site.Id, out int n);
            builders[site.Id] = n + 1;
        }
        foreach (var c in available)
        {
            if (c.Workplace >= 0 || c.BuildTarget >= 0) continue;
            Building best = null;
            float bestD = float.MaxValue;
            foreach (var s in sites)
            {
                builders.TryGetValue(s.Id, out int n);
                if (n >= MaxBuildersPerSite) continue;
                float d = Dist2(c.X, c.Y, s.CenterX, s.CenterY);
                if (d < bestD) { bestD = d; best = s; }
            }
            if (best == null) continue;
            c.BuildTarget = best.Id;
            builders.TryGetValue(best.Id, out int m);
            builders[best.Id] = m + 1;
        }
    }

    private void FinishConstruction(Building b)
    {
        b.UnderConstruction = false;
        b.Hp = b.Def.MaxHp;
        b.Status = BuildingStatus.Ok;
        BuildingsVersion++;
        _powerDirty = true;
        _flowDirty = true;
        _assignTimer = 0;
    }

    public int WorkersAssigned(Building b)
    {
        int n = 0;
        foreach (var c in Colonists) if (c.Workplace == b.Id) n++;
        return n;
    }

    public int BuildersAssigned(Building b)
    {
        int n = 0;
        foreach (var c in Colonists) if (c.BuildTarget == b.Id) n++;
        return n;
    }
}
