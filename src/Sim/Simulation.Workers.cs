using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// The fine-tune round of 2026-12-17: workers assigned to a building fetch their
/// own inputs (and never haul their output), launch pad crews load cargo and
/// unload drop pods, roads speed walking up, and building rates per second.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>Walking on a road is this much faster.</summary>
    public const float RoadSpeedBonus = 1.25f;
    /// <summary>Items a pad worker moves out of a drop pod per second.</summary>
    public const float UnloadPerSecond = 4f;

    // ------------------------------------------------------------------ roads

    /// <summary>A finished road on this tile.</summary>
    public bool IsRoadTile(int i)
    {
        if (i < 0 || i >= BuildingAt.Length) return false;
        int id = BuildingAt[i] - 1;
        return id >= 0 && Buildings[id] is { Type: BType.Road, UnderConstruction: false, Alive: true };
    }

    private float RoadFactor(Unit u)
    {
        int t = TileOf(u.X, u.Y);
        return t >= 0 && IsRoadTile(t) ? RoadSpeedBonus : 1f;
    }

    // ------------------------------------------------------------------ assigned workers

    /// <summary>
    /// A worker at its workplace with nothing in hand: fetch a missing input from
    /// whichever is closer, a warehouse or another building's output bin.
    /// Returns true when a fetch job was started.
    /// </summary>
    private bool TryFetchInput(Unit u, Building work)
    {
        if (u.CarryAmount > 0 || u.Job != null) return false;
        u.JobSearchTimer -= Dt;
        if (u.JobSearchTimer > 0) return false;
        u.JobSearchTimer = 0.5f;
        bool pad = work.Def.IsPad;
        foreach (var c in InputTargets(work))
        {
            double have = work.Input[c.Res] + work.InputIncoming[c.Res];
            // Top up once two-thirds down, so trips are worthwhile. Pads load everything the quota needs.
            if (!pad && have > c.Amount * 0.67) continue;
            int need = (int)Math.Ceiling(c.Amount - have - 1e-6);
            if (need <= 0) continue;
            var src = NearestInputSource(u, work, c.Res);
            if (src == null) continue;
            int amount = Math.Min(Math.Min(CarryCapacityOf(u), need), (int)Math.Floor(Available(src, c.Res) + 1e-6));
            if (amount <= 0) continue;
            src.Reserved.Add(c.Res, amount);
            work.InputIncoming.Add(c.Res, amount);
            u.Job = new Job { Kind = JobKind.Haul, Source = src.Id, Target = work.Id, Res = c.Res, Slot = Slot.Input, Amount = amount, Priority = PriorityOf(work) };
            u.Path.Clear(); u.PathIndex = 0; u.PathGoal = -1;
            return true;
        }
        return false;
    }

    /// <summary>The closest place, to the worker, with the item to spare: a warehouse or another building's output bin.</summary>
    private Building NearestInputSource(Unit u, Building work, Res r)
    {
        Building best = null;
        float bestD = float.MaxValue;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            bool warehouse = b.Def.IsWarehouse;
            if (!warehouse && !b.Def.HasOutputBin) continue;
            if (!warehouse && b == work) continue;
            if (Available(b, r) < 1) continue;
            float d = Dist2(u.X, u.Y, b.CenterX, b.CenterY);
            if (d < bestD) { bestD = d; best = b; }
        }
        return best;
    }

    /// <summary>What an input-less, stocked or blocked workplace's worker is doing while waiting.</summary>
    private static string WaitingText(Building work) => work.Status switch
    {
        BuildingStatus.OutputFull => $"Idle at {work.Def.Name}: the output bin is full",
        BuildingStatus.MissingInput => $"At {work.Def.Name}: no inputs in storage to fetch",
        BuildingStatus.NoPower => $"At {work.Def.Name}: no power",
        _ => $"Working at {work.Def.Name}",
    };

    // ------------------------------------------------------------------ launch pads

    /// <summary>
    /// Earth's cargo comes down at the lander and goes straight into its supplies (Earth is the
    /// only thing that can add to the lander). What doesn't fit goes to the nearest warehouses.
    /// </summary>
    private void LandDropPod(Inventory items, float x, float y)
    {
        var l = Lander;
        if (l == null || !l.Operational) { StoreNear(items, x, y); return; }
        var rest = new Inventory();
        for (int i = 0; i < (int)Res.Count; i++)
        {
            var r = (Res)i;
            double n = Math.Floor(items[r] + 1e-6);
            if (n <= 0) continue;
            double fit = Math.Max(0, Math.Min(n, Math.Floor(l.Capacity - l.Store.Total() - l.StoreIncoming.Total() + 1e-6)));
            if (fit > 0) l.Store.Add(r, fit);
            if (n - fit > 0) rest.Add(r, n - fit);
        }
        if (rest.Total() >= 1) StoreNear(rest, l.CenterX, l.CenterY);
        UpdateStock();
        BuildingsVisualVersion++;
    }

    /// <summary>A pad worker: unload the drop pod first, then load what Earth wants.</summary>
    private void DoPadWork(Unit u, Building pad)
    {
        if (u.CarryAmount > 0) { DeliverHarvest(u); return; }
        if (pad.Unload.Total() >= 1 - 1e-6)
        {
            if (!MoveTowardBuilding(u, pad, 1, 3000 + pad.Id))
            {
                u.State = ColonistState.Idle;
                u.Activity = $"Walking to the {pad.Def.Name.ToLowerInvariant()}";
                return;
            }
            u.State = ColonistState.Working;
            u.Activity = "Unloading Earth's drop pod";
            UnloadPod(pad, UnloadPerSecond * WorkFactor(u) * Dt);
            return;
        }
        if (TryFetchInput(u, pad)) { RunJob(u); return; }
        if (!MoveTowardBuilding(u, pad, 2, 3500 + pad.Id))
        {
            u.State = ColonistState.Idle;
            u.Activity = $"Walking to the {pad.Def.Name.ToLowerInvariant()}";
            return;
        }
        u.State = ColonistState.Idle;
        u.Activity = pad.Cooldown > 0 ? "Launch crew: waiting for the rocket to come back"
            : ShippingNeeds().Total() < 1 ? "Launch crew: nothing for Earth right now"
            : PadMissingText(pad);
    }

    /// <summary>Why a launch crew is waiting: everything loaded, or which item can't be found (or is spoken for).</summary>
    private string PadMissingText(Building pad)
    {
        foreach (var c in PadInputTargets(pad))
        {
            if (pad.Input[c.Res] + pad.InputIncoming[c.Res] + 1e-6 >= c.Amount) continue;
            double stored = 0, free = 0;
            foreach (var b in Buildings)
            {
                if (b == null || !b.Operational || b == pad) continue;
                if (!b.Def.IsWarehouse && !b.Def.HasOutputBin) continue;
                stored += b.Store[c.Res];
                free += Math.Max(0, Available(b, c.Res));
            }
            string name = ResInfo.Name(c.Res).ToLowerInvariant();
            if (stored >= 1 && free < 1) return $"Launch crew: all the {name} is spoken for (construction or other jobs)";
            if (stored < 1) return $"Launch crew: no {name} in storage";
        }
        return "Launch crew: cargo loaded, waiting to launch";
    }

    /// <summary>Moves items out of the pod into the pad's own storage (the lander) or the nearest warehouses.</summary>
    private void UnloadPod(Building pad, float amount)
    {
        pad.UnloadCarry += amount;
        while (pad.UnloadCarry >= 1f)
        {
            Res r = Res.Count;
            for (int i = 0; i < (int)Res.Count; i++)
                if (pad.Unload[(Res)i] >= 1 - 1e-6) { r = (Res)i; break; }
            if (r == Res.Count) { pad.UnloadCarry = 0; return; }
            pad.UnloadCarry -= 1f;
            pad.Unload[r] -= 1;
            if (pad.Def.IsWarehouse && !pad.Def.TakeOnly && SpaceFor(pad, r) >= 1) pad.Store.Add(r, 1);
            else { var one = new Inventory(); one.Add(r, 1); StoreNear(one, pad.CenterX, pad.CenterY); }
            BuildingsVisualVersion++;
        }
    }

    // ------------------------------------------------------------------ rates

    /// <summary>
    /// Items per second a building takes in and puts out: right now (with its current
    /// staff, power and level) and at best (full staff, full power). Empty for non-producers.
    /// </summary>
    public (List<(Res res, float now, float best)> input, List<(Res res, float now, float best)> output) Rates(Building b)
    {
        var ins = new List<(Res, float, float)>();
        var outs = new List<(Res, float, float)>();
        var recipe = b?.CurrentRecipe;
        if (b == null || recipe == null || !b.Operational || b.Def.Recipes == null) return (ins, outs);
        float best = b.SpeedMultiplier / recipe.Time;
        float staffing = b.MaxWorkers > 0 ? Math.Min(1f, b.WorkersPresent / (float)b.MaxWorkers) : 1f;
        float power = b.Def.PowerUse > 0 ? (b.Network >= 0 ? b.PowerSatisfaction : 0f) : 1f;
        bool running = (b.Status is BuildingStatus.Ok or BuildingStatus.LowPower) && !b.Paused;
        float now = running ? staffing * power * b.SpeedMultiplier * b.MechBoost * CrewFactor(b) / recipe.Time : 0f;
        foreach (var c in recipe.In) ins.Add((c.Res, c.Amount * now, c.Amount * best));
        foreach (var c in recipe.Out) outs.Add((c.Res, c.Amount * now, c.Amount * best));
        if (b.Def.NeedsDeposit != null)
        {
            var (kind, _) = DepositUnder(b);
            if (kind != Deposit.None) outs.Add((DepositToRes(kind), now, best));
        }
        return (ins, outs);
    }

    // ------------------------------------------------------------------ saves

    private void WriteFineTuneState(System.IO.BinaryWriter w)
    {
        int n = 0;
        foreach (var b in Buildings) if (b != null && b.Def.IsPad) n++;
        w.Write(n);
        foreach (var b in Buildings)
        {
            if (b == null || !b.Def.IsPad) continue;
            w.Write(b.Id);
            w.Write(b.UnloadCarry);
            WriteInventory(w, b.Unload);
        }
    }

    private void ReadFineTuneState(System.IO.BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            float carry = r.ReadSingle();
            var inv = new Inventory();
            ReadInventory(r, inv);
            if (b == null) continue;
            b.UnloadCarry = carry;
            b.Unload.AddAll(inv);
        }
    }

    /// <summary>
    /// Saves from before this round: harvesters become drills, drills and the lander
    /// take their new numbers, mech bays get their parts carrier back, pilots retire.
    /// </summary>
    private void UpgradeVersion6Save()
    {
        foreach (var b in Buildings)
        {
            if (b == null) continue;
            if (b.Type == BType.ResinHarvester)
            {
                b.Type = BType.Mine;
                b.Def = BuildingDefs.Get(BType.Mine);
            }
            if (b.Type is BType.Mine or BType.Lander or BType.LaunchPad || b.Def.IsMechBay)
            {
                b.MaxWorkers = b.Def.Workers;
                // Bays used to drop their pilot at level 2, and the old pad had no workers: staff both again.
                bool restaff = b.DesiredWorkers == 0 && (b.Def.IsMechBay || b.Type == BType.LaunchPad);
                b.DesiredWorkers = Math.Clamp(restaff ? b.MaxWorkers : b.DesiredWorkers, 0, b.MaxWorkers);
                if (b.Def.StorageCapacity > b.Capacity) b.Capacity = b.Def.StorageCapacity;
            }
        }
        foreach (var c in Colonists)
        {
            if (c.Workplace >= 0 && GetBuilding(c.Workplace) is { } w && w.MaxWorkers == 0) c.Workplace = -1;
            if (c.Bed >= 0 && GetBuilding(c.Bed) is { } bed && bed.Def.Beds == 0) c.Bed = -1;
        }
        foreach (var m in Mechs) m.Module = MechModule.None;
        foreach (var b in Buildings)
            if (b != null && b.Def.IsMechBay) { b.RefitModule = MechModule.None; b.UpgradeModule = MechModule.None; }
    }
}
