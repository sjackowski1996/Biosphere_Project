using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Items, storage and the job board. Every item lives in a building (bin,
/// warehouse, site, input slot) or in a colonist's hands. Jobs are offered on
/// a shared board that is rebuilt twice a second; idle colonists take the best
/// one by painted priority first, then distance.
/// </summary>
public sealed partial class Simulation
{
    public const int CarryCapacity = 15;
    /// <summary>Construction by colonists takes this many times the building's build time (Sean: 3x). Worker mechs build at full speed.</summary>
    public const float ColonistBuildSlowdown = 3f;

    /// <summary>Colony rules: consumables colonists may not eat or drink. They are still produced and stored.</summary>
    public readonly bool[] Forbidden = new bool[(int)Res.Count];

    public void SetForbidden(Res r, bool forbidden) { Forbidden[(int)r] = forbidden; _boardTimer = 0; }
    public bool IsForbidden(Res r) => Forbidden[(int)r];

    /// <summary>
    /// The food a place should hand out: allowed prepared food first, otherwise raw food.
    /// Within each group the colonist picks what they've gone longest without (variety
    /// lifts morale), then whatever the place has most of.
    /// </summary>
    private Res BestFoodAt(Func<Res, double> amount, Colonist eater = null)
    {
        Res best = Res.Count;
        double bestScore = double.MinValue;
        foreach (var r in ResInfo.PreparedFood) Consider(r);
        if (best != Res.Count) return best;
        foreach (var r in ResInfo.Edible) if (!ResInfo.IsPrepared(r)) Consider(r);
        return best;

        void Consider(Res r)
        {
            double have = amount(r);
            if (IsForbidden(r) || have < 1) return;
            double score = have + (eater != null ? -1e6 * Math.Max(-100, eater.LastAte[(int)r]) : 0);
            if (score > bestScore) { bestScore = score; best = r; }
        }
    }

    public const float WarehouseWorkerRange = 40f;

    private struct Offer
    {
        public JobKind Kind;
        public int Target;   // the building to deliver to, work at, or (gather) empty
        public Res Res;
        public int Amount;   // remaining items, or remaining worker slots for work jobs
        public Slot Slot;
        public int Priority;
        public bool Gather;
        public bool Marked;  // gather order painted by the player
        public bool Restock; // food for a grocery store: only its own clerks take it
        public float X, Y;
    }

    private readonly List<Offer> _offers = new();
    private readonly List<Building> _warehouses = new();
    private readonly List<Building> _drinkSources = new();

    /// <summary>How many jobs of each kind are waiting, for the HUD.</summary>
    public int OpenDeliveries { get; private set; }
    public int OpenGathers { get; private set; }

    // ------------------------------------------------------------------ storage

    private void UpdateStock()
    {
        Stock.Clear();
        InBins.Clear();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            if (b.Def.IsWarehouse) Stock.AddAll(b.Store);
            else if (b.Def.IsWaterTank) Stock.Add(Res.Water, b.Store[Res.Water]);
            else if (b.Def.HasOutputBin || b.Def.IsShop) InBins.AddAll(b.Store);
        }
        CountBeltItems();
        UpdateStockCap();
    }

    public double Available(Building b, Res r) => b.Store[r] - b.Reserved[r];

    public int FreeSpace(Building b) =>
        (int)Math.Floor(b.Capacity - b.Store.Total() - b.StoreIncoming.Total());

    private bool WarehouseTakes(Building w, Res r) => w.Operational && w.Def.IsWarehouse && SpaceFor(w, r) > 0;

    /// <summary>Puts items into the nearest warehouses with room (refunds, dropped loads). Anything that doesn't fit is left on the ground.</summary>
    private void StoreNear(Inventory items, float x, float y)
    {
        CollectWarehouses();
        _warehouses.Sort((a, b) => Dist2(a.CenterX, a.CenterY, x, y).CompareTo(Dist2(b.CenterX, b.CenterY, x, y)));
        for (int r = 0; r < (int)Res.Count; r++)
        {
            double left = Math.Floor(items[(Res)r] + 1e-6);
            if (left <= 0 || r == (int)Res.Water) continue;
            // Only into space allocated to the item; the rest goes on the ground as a pile.
            for (int pass = 0; pass < 1 && left > 0; pass++)
                foreach (var w in _warehouses)
                {
                    int space = SpaceFor(w, (Res)r);
                    if (space <= 0) continue;
                    double put = Math.Min(space, left);
                    w.Store.Add((Res)r, put);
                    left -= put;
                    if (left <= 0) break;
                }
            if (left > 0) (_leftover ??= new Inventory()).Add((Res)r, left);
        }
        if (_leftover != null && !_leftover.IsEmpty)
        {
            var spill = new Inventory();
            spill.AddAll(_leftover);
            _leftover.Clear();
            SpawnPile(spill, x, y);
        }
    }

    private Inventory _leftover;

    private void CollectWarehouses()
    {
        _warehouses.Clear();
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.IsWarehouse) _warehouses.Add(b);
    }

    /// <summary>Materials a site, upgrade or repair still needs, or null if none.</summary>
    public Cost[] MaterialsTarget(Building b)
    {
        if (b.Planned) return null;
        if (b.UnderConstruction) return b.BuildCost;
        if (b.UpgradePending) return NextUpgradeCost(b);
        if (b.Repairing) return BuildingDefs.RepairStepCost(b);
        if (b.BayTask != BayTask.None) return BayTaskCost(b);
        return null;
    }

    /// <summary>What a building currently asks haulers and belts for (tests and UI).</summary>
    public IEnumerable<Cost> InputTargetsFor(Building b) => InputTargets(b);

    /// <summary>Inputs a working building wants kept on hand (three cycles' worth, or 10 fuel).</summary>
    private IEnumerable<Cost> InputTargets(Building b)
    {
        if (!b.Operational || b.Paused) yield break;
        if (b.Def.BurnsFuel) { yield return new Cost(b.Def.FuelRes, 10); yield break; }
        if (b.Type == BType.Farm)
        {
            // About three minutes of bio-resin upkeep on hand.
            // One day of upkeep on hand.
            yield return new Cost(Res.Resin, Math.Max(3, (int)Math.Ceiling(Crops.UpkeepPerDay(b.Area))));
            yield break;
        }
        if (b.Type == BType.Arc)
        {
            foreach (var c in ArcInputTargets(b)) yield return c;
            yield break;
        }
        if (b.Def.IsPad)
        {
            foreach (var c in PadInputTargets(b)) yield return c;
            yield break;
        }
        if (b.Def.IsMechBay)
        {
            // Spare parts for the mech's upkeep and repairs.
            yield return new Cost(Res.RefIron, BayPartsStock);
            yield break;
        }
        if (b.Type == BType.Stable)
        {
            // A day of feed on hand.
            yield return new Cost(Res.Grain, Stables.GrainPerDay);
            yield break;
        }
        var r = b.CurrentRecipe;
        if (r == null) yield break;
        foreach (var c in r.In) yield return new Cost(c.Res, c.Amount * 3);
    }

    // ------------------------------------------------------------------ job board

    private void RebuildJobBoard()
    {
        _offers.Clear();
        CollectWarehouses();
        int deliveries = 0, gathers = 0;

        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            int prio = PriorityOf(b);

            // Deliveries: materials for sites, upgrades and repairs.
            var mats = MaterialsTarget(b);
            if (mats != null)
            {
                bool complete = true;
                foreach (var c in mats)
                {
                    int need = (int)Math.Ceiling(c.Amount - b.Materials[c.Res] - b.MaterialsIncoming[c.Res] - 1e-6);
                    if (b.Materials[c.Res] + 1e-6 < c.Amount) complete = false;
                    if (need <= 0) continue;
                    _offers.Add(new Offer { Kind = JobKind.Haul, Target = b.Id, Res = c.Res, Amount = need, Slot = Slot.Materials, Priority = prio, X = b.CenterX, Y = b.CenterY });
                    deliveries++;
                }
                // Work, once everything is on site. (A bay's own workshop does refits and rebuilds.)
                if (complete && (b.UnderConstruction || b.UpgradePending || b.Repairing))
                {
                    var kind = b.UnderConstruction ? JobKind.Build : b.UpgradePending ? JobKind.Upgrade : JobKind.Repair;
                    int slots = MaxWorkersPerSite - WorkersOnSite(b);
                    if (slots > 0)
                        _offers.Add(new Offer { Kind = kind, Target = b.Id, Amount = slots, Priority = prio, X = b.CenterX, Y = b.CenterY });
                }
            }

            // Deliveries: recipe inputs and fuel, for buildings nobody works at (burners, the A.R.C.).
            // Buildings with workers send their own workers to fetch what they need.
            foreach (var c in b.MaxWorkers > 0 ? System.Linq.Enumerable.Empty<Cost>() : InputTargets(b))
            {
                int need = (int)Math.Ceiling(c.Amount - b.Input[c.Res] - b.InputIncoming[c.Res] - 1e-6);
                if (need <= 0) continue;
                // Only top up once at most two-thirds full, so haulers make worthwhile trips.
                if (b.Input[c.Res] + b.InputIncoming[c.Res] > c.Amount * 0.67) continue;
                _offers.Add(new Offer { Kind = JobKind.Haul, Target = b.Id, Res = c.Res, Amount = need, Slot = Slot.Input, Priority = prio, X = b.CenterX, Y = b.CenterY });
                deliveries++;
            }

            // Restock: grocery shelves, filled by the store's own clerks.
            if (b.Operational && b.Def.IsShop && !b.Paused)
            {
                int need = (int)Math.Floor(b.Capacity - b.Store.Total() - b.StoreIncoming.Total());
                // Stock a mix: the kind the shelves hold least of (prepared first), a third of the shelf at a time.
                var shop = b;
                var stockRes = BestFoodAt(r => Stock[r] < 1 ? 0 : 1 + Stock[r] / (1 + 10 * (shop.Store[r] + shop.StoreIncoming[r])));
                need = Math.Min(need, Math.Max(5, b.Capacity / 3));
                if (need > 0 && stockRes != Res.Count && b.Store.Total() + b.StoreIncoming.Total() <= b.Capacity * 0.67)
                    _offers.Add(new Offer { Kind = JobKind.Haul, Target = b.Id, Res = stockRes, Amount = need, Slot = Slot.Store, Priority = prio, Restock = true, X = b.CenterX, Y = b.CenterY });
            }

            // Gather: output bins with something in them.
            // A building with a belt leading away sends its output down the belt; haulers only
            // step in once the belt backs up and the bin is three-quarters full.
            if (b.Operational && b.Def.HasOutputBin && !(FeedsBelt(b) && b.Store.Total() < b.Capacity * 0.75))
            {
                bool marked = b.Def.IsPile || IsGatherMarked(b);
                for (int r = 0; r < (int)Res.Count; r++)
                {
                    int avail = (int)Math.Floor(Available(b, (Res)r) + 1e-6);
                    if (avail <= 0) continue;
                    _offers.Add(new Offer { Kind = JobKind.Haul, Target = b.Id, Res = (Res)r, Amount = avail, Slot = Slot.Store, Priority = prio, Gather = true, Marked = marked, X = b.CenterX, Y = b.CenterY });
                    if (marked) gathers++;
                }
            }
        }
        OpenDeliveries = deliveries;
        OpenGathers = gathers;
    }

    /// <summary>
    /// Finds and claims the best job for a colonist. Warehouse workers only gather
    /// into their own warehouse; grocery clerks only restock their own store.
    /// </summary>
    private bool TryClaimJob(Unit c, Building own)
    {
        Building ownWarehouse = own != null && own.Def.IsWarehouse ? own : null;
        Building ownShop = own != null && own.Def.IsShop ? own : null;
        int bestIdx = -1;
        float bestScore = float.MinValue;
        Building bestSource = null, bestDest = null;

        for (int k = 0; k < _offers.Count; k++)
        {
            var o = _offers[k];
            if (o.Amount <= 0) continue;
            if (ownWarehouse != null && !o.Gather) continue;
            if (o.Restock != (ownShop != null)) continue;
            if (ownShop != null && o.Target != ownShop.Id) continue;
            float score = o.Priority * 1000f - MathF.Sqrt(Dist2(c.X, c.Y, o.X, o.Y));
            // At equal priority, construction and repair materials go before production inputs.
            if (o.Kind == JobKind.Haul && o.Slot == Slot.Materials) score += 300f;
            if (score <= bestScore) continue;
            var target = GetBuilding(o.Target);
            if (target == null || !target.Alive) continue;

            Building src = null, dst = null;
            if (o.Kind == JobKind.Haul && o.Gather)
            {
                if (ownWarehouse != null)
                {
                    if (Dist2(target.CenterX, target.CenterY, ownWarehouse.CenterX, ownWarehouse.CenterY) > WarehouseWorkerRange * WarehouseWorkerRange) continue;
                    if (!WarehouseTakes(ownWarehouse, o.Res)) continue;
                    dst = ownWarehouse;
                }
                else
                {
                    if (!o.Marked) continue;
                    dst = NearestWarehouse(target.CenterX, target.CenterY, w => WarehouseTakes(w, o.Res));
                    if (dst == null) continue;
                }
                src = target;
            }
            else if (o.Kind == JobKind.Haul)
            {
                src = NearestWarehouse(target.CenterX, target.CenterY, w => Available(w, o.Res) >= 1);
                if (src == null) continue;
                dst = target;
            }
            bestIdx = k;
            bestScore = score;
            bestSource = src;
            bestDest = dst;
        }
        if (bestIdx < 0) return false;

        var offer = _offers[bestIdx];
        var job = new Job { Kind = offer.Kind, Target = offer.Target, Res = offer.Res, Slot = offer.Slot, Priority = offer.Priority, Gather = offer.Gather };
        if (offer.Kind == JobKind.Haul)
        {
            int amount = Math.Min(CarryCapacityOf(c), offer.Amount);
            amount = Math.Min(amount, (int)Math.Floor(Available(bestSource, offer.Res) + 1e-6));
            if (offer.Gather) amount = Math.Min(amount, SpaceFor(bestDest, offer.Res));
            if (amount <= 0) return false;
            job.Source = bestSource.Id;
            job.Target = bestDest.Id;
            job.Slot = offer.Gather ? Slot.Store : offer.Slot;
            job.Amount = amount;
            bestSource.Reserved.Add(offer.Res, amount);
            IncomingFor(bestDest, job.Slot).Add(offer.Res, amount);
            offer.Amount -= amount;
        }
        else
        {
            offer.Amount -= 1;
        }
        _offers[bestIdx] = offer;
        c.Job = job;
        return true;
    }

    private Building NearestWarehouse(float x, float y, Func<Building, bool> ok)
    {
        Building best = null;
        float bestD = float.MaxValue;
        foreach (var w in _warehouses)
        {
            if (!w.Alive || !ok(w)) continue;
            float d = Dist2(w.CenterX, w.CenterY, x, y);
            if (d < bestD) { bestD = d; best = w; }
        }
        return best;
    }

    private static Inventory IncomingFor(Building b, Slot s) => s switch
    {
        Slot.Materials => b.MaterialsIncoming,
        Slot.Input => b.InputIncoming,
        _ => b.StoreIncoming,
    };

    private static Inventory SlotOf(Building b, Slot s) => s switch
    {
        Slot.Materials => b.Materials,
        Slot.Input => b.Input,
        _ => b.Store,
    };

    /// <summary>Cancels a colonist's job and releases everything it reserved. A carried load goes to the nearest warehouse.</summary>
    /// <summary>Work-seconds for one repair step (each step restores 25% health).</summary>
    public static float RepairStepWork(BuildingDef d) => Math.Max(2f, d.MaxHp * 0.25f / 100f);

    public void AbortJob(Unit c)
    {
        var j = c.Job;
        c.Job = null;
        if (j == null) return;
        var target = GetBuilding(j.Target);
        var source = GetBuilding(j.Source);
        switch (j.Kind)
        {
            case JobKind.Haul:
                if (target != null) IncomingFor(target, j.Slot).Add(j.Res, -j.Amount);
                if (j.Stage == 0 && source != null) source.Reserved.Add(j.Res, -j.Amount);
                break;
            case JobKind.Eat:
            case JobKind.Drink:
            case JobKind.Equip:
                if (j.Stage == 0 && source != null) source.Reserved.Add(j.Res, -j.Amount);
                break;
        }
        if (c.CarryAmount > 0)
        {
            var load = new Inventory();
            load.Add(c.CarryRes, c.CarryAmount);
            c.CarryAmount = 0;
            StoreNear(load, c.X, c.Y);
        }
        c.Path.Clear();
        c.PathIndex = 0;
        c.PathGoal = -1;
    }

    // ------------------------------------------------------------------ doing jobs

    /// <summary>Advances a colonist's job by one tick. Returns false when the job is over.</summary>
    private bool RunJob(Unit u)
    {
        var j = u.Job;
        var target = GetBuilding(j.Target);
        if (target == null || !target.Alive) { AbortJob(u); return false; }
        var c = u;

        switch (j.Kind)
        {
            case JobKind.Haul:
                if (j.Stage == 0)
                {
                    var src = GetBuilding(j.Source);
                    if (src == null) { AbortJob(c); return false; }
                    c.State = ColonistState.Hauling;
                    c.Activity = $"Fetching {ResInfo.Name(j.Res).ToLowerInvariant()} from {src.Def.Name}";
                    if (!MoveTowardBuilding(c, src, 1, JobKey(c, 0))) return true;
                    int take = (int)Math.Min(j.Amount, Math.Floor(src.Store[j.Res] + 1e-6));
                    src.Reserved.Add(j.Res, -j.Amount);
                    src.Store.Add(j.Res, -take);
                    IncomingFor(target, j.Slot).Add(j.Res, take - j.Amount);
                    j.Amount = take;
                    if (take <= 0) { c.Job = null; return false; }
                    c.CarryRes = j.Res;
                    c.CarryAmount = take;
                    j.Stage = 1;
                    BuildingsVisualVersion++;
                    return true;
                }
                c.State = ColonistState.Hauling;
                c.Activity = $"Carrying {j.Amount} {ResInfo.Name(j.Res).ToLowerInvariant()} to {target.Def.Name}";
                if (!MoveTowardBuilding(c, target, 1, JobKey(c, 1))) return true;
                IncomingFor(target, j.Slot).Add(j.Res, -j.Amount);
                SlotOf(target, j.Slot).Add(j.Res, c.CarryAmount);
                c.CarryAmount = 0;
                c.Job = null;
                BuildingsVisualVersion++;
                return false;

            case JobKind.Build:
            case JobKind.Upgrade:
            case JobKind.Repair:
                return RunWorkJob(c, target);

            case JobKind.Equip:
                if (u is not Colonist armed) { AbortJob(u); return false; }
                return RunEquipJob(armed, target);
            case JobKind.Eat:
            case JobKind.Drink:
            {
                if (u is not Colonist col) { AbortJob(u); return false; }
                bool eat = j.Kind == JobKind.Eat;
                c.State = ColonistState.Eating;
                c.Activity = eat ? $"Going to eat at {target.Def.Name}" : $"Going to drink at {target.Def.Name}";
                if (!MoveTowardBuilding(c, target, 1, JobKey(c, 0))) return true;
                target.Reserved.Add(j.Res, -j.Amount);
                int got = (int)Math.Min(j.Amount, Math.Floor(target.Store[j.Res] + 1e-6));
                target.Store.Add(j.Res, -got);
                // One item is the whole meal (or drink). Morale from it is counted next morning.
                if (got > 0)
                {
                    if (eat) OnAte(col, j.Res, target.Def.IsShop);
                    else OnDrank(col);
                }
                c.Job = null;
                return false;
            }
        }
        c.Job = null;
        return false;
    }

    private bool RunWorkJob(Unit c, Building b)
    {
        var j = c.Job;
        bool stillWanted = j.Kind switch
        {
            JobKind.Build => b.UnderConstruction,
            JobKind.Upgrade => b.UpgradePending,
            _ => b.Repairing,
        };
        var mats = MaterialsTarget(b);
        if (!stillWanted || mats == null || !HasAll(b.Materials, mats)) { c.Job = null; return false; }

        string what = j.Kind switch { JobKind.Build => "Building", JobKind.Upgrade => "Upgrading", _ => "Repairing" };
        if (!MoveTowardBuilding(c, b, 1, JobKey(c, 2)))
        {
            c.State = ColonistState.Idle;
            c.Activity = $"Walking to {what.ToLowerInvariant()} {b.Def.Name}";
            return true;
        }
        c.State = ColonistState.Building;
        c.Activity = $"{what} {b.Def.Name}";
        float speed = WorkFactor(c) * (c is Mech ? MechBuildPower : 1f);
        // Colonists build new structures three times slower than the build time says; mechs keep full speed.
        if (j.Kind == JobKind.Build && c is Colonist) speed /= ColonistBuildSlowdown;

        switch (j.Kind)
        {
            case JobKind.Build:
                b.BuildProgress += Dt * speed;
                b.Hp = b.Def.MaxHp * (0.25f + 0.75f * Math.Min(1f, b.BuildProgress / b.BuildWork));
                if (b.BuildProgress < b.BuildWork) return true;
                FinishConstruction(b);
                break;
            case JobKind.Upgrade:
                b.UpgradeProgress += Dt * speed;
                if (b.UpgradeProgress < b.Def.UpgradeWork) return true;
                FinishUpgrade(b);
                break;
            default:
                float stepWork = RepairStepWork(b.Def);
                b.RepairProgress += Dt * speed;
                if (b.RepairProgress < stepWork) return true;
                b.RepairProgress = 0;
                b.Materials.Clear();
                b.Hp = Math.Min(b.Def.MaxHp, b.Hp + b.Def.MaxHp * 0.25f);
                if (b.Hp >= b.Def.MaxHp * 0.999f) { b.Repairing = false; b.RepairOrdered = false; }
                break;
        }
        BuildingsVisualVersion++;
        _boardTimer = 0;
        c.Job = null;
        return false;
    }

    private static int JobKey(Unit c, int stage) => 100000 + (c.Job.Target * 8 + stage) * 4 + (int)c.Job.Kind % 4 + (c.Job.Source + 1) * 7919;

    /// <summary>Reserves food or water at the nearest place that has it.</summary>
    private bool TryClaimConsume(Colonist c, bool food)
    {
        Building best = null;
        float bestD = float.MaxValue;
        var res = Res.Water;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            if (food ? !(b.Def.IsWarehouse || b.Def.IsShop) : !b.Def.DrinkSource) continue;
            // Food: any edible item; take whatever the place has most of.
            var have = Res.Water;
            if (food)
            {
                var place = b;
                have = BestFoodAt(r => Available(place, r), c);
                if (have == Res.Count) continue;
            }
            else if (IsForbidden(Res.Water)) return false;
            if (Available(b, have) < 1) continue;
            float d = Dist2(c.X, c.Y, b.CenterX, b.CenterY);
            // A stocked grocery store always wins over a warehouse (warehouse meals hurt morale).
            if (food && !b.Def.IsShop) d += 1e7f;
            if (d < bestD) { bestD = d; best = b; res = have; }
        }
        if (best == null) return false;
        // One item: a meal is one raw or prepared item, a drink is one water.
        int amount = 1;
        if (Available(best, res) < 1 - 1e-6) return false;
        best.Reserved.Add(res, amount);
        c.Job = new Job { Kind = food ? JobKind.Eat : JobKind.Drink, Target = best.Id, Source = best.Id, Res = res, Amount = amount };
        return true;
    }
}
