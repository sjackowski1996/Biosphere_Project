using System;
using System.Collections.Generic;
using System.IO;

namespace Biosphere.Sim;

/// <summary>
/// Daily records for the HUD's detail windows: how much of each item was made
/// and spent, colonist need averages, and pollution made and absorbed. Index 0
/// is today; 1..3 are the days before it.
///
/// Made/spent come from the change in everything the colony physically holds
/// (warehouses, tanks, bins, building inputs, site materials, loads being
/// carried, items on the ground). Hauling only moves items, so it cancels out:
/// what is left is production, harvesting and deliveries (made) and eating,
/// recipes, construction, upkeep, fuel, shipping and decay (spent).
/// </summary>
public sealed partial class Simulation
{
    public const int HistoryDays = 4;
    public const int NeedCount = 5;
    public static readonly string[] NeedNames = { "Health", "Food", "Water", "Rest", "Morale" };

    /// <summary>Day number of index 0 (today).</summary>
    public int HistoryDay { get; private set; } = 1;
    public readonly double[,] Made = new double[HistoryDays, (int)Res.Count];
    public readonly double[,] Spent = new double[HistoryDays, (int)Res.Count];
    /// <summary>Sum of colony-average needs (0..1) per sample, and the number of samples, per day.</summary>
    public readonly double[,] NeedSums = new double[HistoryDays, NeedCount];
    public readonly int[] NeedSamples = new int[HistoryDays];
    /// <summary>Pollution added by each building type, and absorbed by the planet, per day.</summary>
    public readonly double[,] PollutionMade = new double[HistoryDays, BuildingDefs.TypeCount];
    public readonly double[] PollutionAbsorbed = new double[HistoryDays];
    /// <summary>Refined iron mech bays used for upkeep and repairs, per day.</summary>
    public readonly double[] MechPartsUsed = new double[HistoryDays];

    /// <summary>
    /// Storage room per item across the colony: for each warehouse that accepts it,
    /// its per-item limit (or its whole capacity when unlimited). Water: tank capacity.
    /// </summary>
    public readonly Inventory StockCap = new();

    private readonly double[] _holdings = new double[(int)Res.Count];
    private readonly double[] _scratch = new double[(int)Res.Count];

    private void AddPollution(Building b, float amount)
    {
        Pollution += amount;
        PollutionMade[0, (int)b.Type] += amount;
    }

    private void UpdateHistory()
    {
        ComputeHoldings();

        for (int i = 0; i < _scratch.Length; i++)
        {
            double d = _scratch[i] - _holdings[i];
            if (d > 1e-9) Made[0, i] += d;
            else if (d < -1e-9) Spent[0, i] -= d;
        }
        Array.Copy(_scratch, _holdings, _scratch.Length);

        // Colony needs, sampled once per second of game time.
        if (TickCount % TickRate == 0 && Colonists.Count > 0)
        {
            double hp = 0, food = 0, water = 0, rest = 0, morale = 0;
            foreach (var c in Colonists)
            {
                hp += Math.Clamp(c.Hp / 100f, 0f, 1f);
                food += c.Food; water += c.Water; rest += c.Rest; morale += c.Morale;
            }
            double n = Colonists.Count;
            NeedSums[0, 0] += hp / n;
            NeedSums[0, 1] += food / n;
            NeedSums[0, 2] += water / n;
            NeedSums[0, 3] += rest / n;
            NeedSums[0, 4] += morale / n;
            NeedSamples[0]++;
        }
    }

    /// <summary>Everything the colony physically holds, into _scratch.</summary>
    private void ComputeHoldings()
    {
        Array.Clear(_scratch);
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            AddInto(_scratch, b.Store);
            AddInto(_scratch, b.Materials);
            AddInto(_scratch, b.Input);
            foreach (var it in b.BeltItems) _scratch[(int)it.Res] += 1;
        }
        foreach (var c in Colonists) if (c.CarryAmount > 0) _scratch[(int)c.CarryRes] += c.CarryAmount;
        foreach (var m in Mechs) if (m.CarryAmount > 0) _scratch[(int)m.CarryRes] += m.CarryAmount;
    }

    /// <summary>Starts the made/spent ledger from the current state (new game or just loaded).</summary>
    private void ResetHoldings()
    {
        ComputeHoldings();
        Array.Copy(_scratch, _holdings, _scratch.Length);
    }

    private static void AddInto(double[] into, Inventory inv)
    {
        if (inv.IsEmpty) return;
        for (int i = 0; i < into.Length; i++) into[i] += inv[(Res)i];
    }

    private void RollHistory(int newDay)
    {
        int shift = Math.Clamp(newDay - HistoryDay, 1, HistoryDays);
        for (int d = HistoryDays - 1; d >= 0; d--)
        {
            int from = d - shift;
            for (int i = 0; i < (int)Res.Count; i++)
            {
                Made[d, i] = from >= 0 ? Made[from, i] : 0;
                Spent[d, i] = from >= 0 ? Spent[from, i] : 0;
            }
            for (int i = 0; i < NeedCount; i++) NeedSums[d, i] = from >= 0 ? NeedSums[from, i] : 0;
            NeedSamples[d] = from >= 0 ? NeedSamples[from] : 0;
            for (int i = 0; i < BuildingDefs.TypeCount; i++) PollutionMade[d, i] = from >= 0 ? PollutionMade[from, i] : 0;
            PollutionAbsorbed[d] = from >= 0 ? PollutionAbsorbed[from] : 0;
            MechPartsUsed[d] = from >= 0 ? MechPartsUsed[from] : 0;
        }
        HistoryDay = newDay;
    }

    /// <summary>Average of a colony need over day index d (0 = today), or -1 if there are no samples.</summary>
    public double NeedAverage(int d, int need) => NeedSamples[d] > 0 ? NeedSums[d, need] / NeedSamples[d] : -1;

    public double PollutionMadeOn(int d)
    {
        double t = 0;
        for (int i = 0; i < BuildingDefs.TypeCount; i++) t += PollutionMade[d, i];
        return t;
    }

    // ------------------------------------------------------------------ warehouse limits

    /// <summary>How many more of an item a warehouse will take: what's left of the space allocated to it.</summary>
    public int SpaceFor(Building w, Res r)
    {
        if (w.Def.TakeOnly) return 0;
        int limit = w.Limit[(int)r];
        if (limit <= 0) return 0;
        int free = FreeSpace(w);
        int room = (int)Math.Floor(limit - w.Store[r] - w.StoreIncoming[r] + 1e-6);
        return Math.Max(0, Math.Min(free, room));
    }

    /// <summary>Space shared out to items so far.</summary>
    public int AllocatedSpace(Building b)
    {
        int n = 0;
        for (int i = 0; i < (int)Res.Count; i++) n += Math.Max(0, b.Limit[i]);
        return n;
    }

    /// <summary>Space not yet given to any item.</summary>
    public int UnallocatedSpace(Building b) => Math.Max(0, b.Capacity - AllocatedSpace(b));

    /// <summary>
    /// Allocates warehouse space to one item: 0 removes it from the warehouse, -1 gives it all the
    /// space still unallocated. The total never goes over the warehouse's capacity.
    /// </summary>
    public void SetLimit(Building b, Res r, int amount)
    {
        if (b == null || !b.Def.IsWarehouse || b.Def.TakeOnly || r == Res.Water) return;
        int others = AllocatedSpace(b) - Math.Max(0, b.Limit[(int)r]);
        int max = Math.Max(0, b.Capacity - others);
        int v = amount < 0 ? max : Math.Clamp(amount, 0, max);
        b.Limit[(int)r] = v;
        b.Accepts[(int)r] = v > 0;
        _boardTimer = 0;
    }

    /// <summary>Shares a warehouse's space evenly over the given items (others get none).</summary>
    public void AllocateEvenly(Building b, IEnumerable<Res> items)
    {
        if (b == null || !b.Def.IsWarehouse || b.Def.TakeOnly) return;
        var list = new List<Res>();
        foreach (var r in items) if (r != Res.Water && !list.Contains(r)) list.Add(r);
        for (int i = 0; i < (int)Res.Count; i++) { b.Limit[i] = 0; b.Accepts[i] = false; }
        if (list.Count == 0) return;
        int share = b.Capacity / list.Count;
        foreach (var r in list) { b.Limit[(int)r] = share; b.Accepts[(int)r] = share > 0; }
        _boardTimer = 0;
    }

    /// <summary>
    /// Saves from before allocations: each warehouse keeps the items it holds (space = what's stored,
    /// rounded up to 10) and any limit the player set; everything else is refused.
    /// </summary>
    private void MigrateWarehouseAllocations()
    {
        foreach (var b in Buildings)
        {
            if (b == null || !b.Def.IsWarehouse || b.Def.TakeOnly) continue;
            var want = new int[(int)Res.Count];
            for (int i = 0; i < (int)Res.Count; i++)
            {
                if (i == (int)Res.Water) continue;
                int stored = (int)Math.Ceiling(b.Store[(Res)i] + b.StoreIncoming[(Res)i] - 1e-6);
                int keep = stored > 0 ? (stored + 9) / 10 * 10 : 0;
                if (b.Accepts[i] && b.Limit[i] > 0) keep = Math.Max(keep, b.Limit[i]);
                want[i] = keep;
            }
            int total = 0;
            foreach (int v in want) total += v;
            // Over capacity (old limits could overlap): scale down, never below what's stored.
            if (total > b.Capacity)
                for (int i = 0; i < want.Length && total > b.Capacity; i++)
                {
                    int stored = (int)Math.Ceiling(b.Store[(Res)i] - 1e-6);
                    int cut = Math.Min(want[i] - stored, total - b.Capacity);
                    if (cut > 0) { want[i] -= cut; total -= cut; }
                }
            for (int i = 0; i < want.Length; i++) { b.Limit[i] = want[i]; b.Accepts[i] = want[i] > 0; }
        }
    }

    private void UpdateStockCap()
    {
        StockCap.Clear();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            if (b.Def.IsWaterTank) { StockCap.Add(Res.Water, b.Capacity); continue; }
            if (!b.Def.IsWarehouse) continue;
            for (int i = 0; i < (int)Res.Count; i++)
            {
                if (i == (int)Res.Water) continue;
                // The lander only ever holds what's left of its landing supplies.
                if (b.Def.TakeOnly) { StockCap.Add((Res)i, b.Store[(Res)i]); continue; }
                int lim = b.Limit[i];
                if (lim > 0) StockCap.Add((Res)i, lim);
            }
        }
        // The lander's water supply has no tank of its own: count what's left of it as room.
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.IsWarehouse) StockCap.Add(Res.Water, b.Store[Res.Water]);
    }

    // ------------------------------------------------------------------ radar

    /// <summary>A powered Radar Tower is standing: the raid forecast is known.</summary>
    public bool HasRadar
    {
        get
        {
            foreach (var b in Buildings)
                if (b != null && b.Type == BType.RadarTower && b.Operational && b.PowerSatisfaction > 0.5f) return true;
            return false;
        }
    }

    // ------------------------------------------------------------------ save (version 3)

    private void WriteHistory(BinaryWriter w)
    {
        w.Write(HistoryDays);
        w.Write((int)Res.Count);
        w.Write(NeedCount);
        w.Write(BuildingDefs.TypeCount);
        w.Write(HistoryDay);
        for (int d = 0; d < HistoryDays; d++)
        {
            for (int i = 0; i < (int)Res.Count; i++) { w.Write(Made[d, i]); w.Write(Spent[d, i]); }
            for (int i = 0; i < NeedCount; i++) w.Write(NeedSums[d, i]);
            w.Write(NeedSamples[d]);
            for (int i = 0; i < BuildingDefs.TypeCount; i++) w.Write(PollutionMade[d, i]);
            w.Write(PollutionAbsorbed[d]);
            w.Write(MechPartsUsed[d]);
        }
        int warehouses = 0;
        foreach (var b in Buildings) if (b != null) warehouses++;
        w.Write(warehouses);
        foreach (var b in Buildings)
        {
            if (b == null) continue;
            w.Write(b.Id);
            WriteInts(w, b.Limit);
        }
    }

    private void ReadHistory(BinaryReader r)
    {
        int days = r.ReadInt32(), res = r.ReadInt32(), needs = r.ReadInt32(), types = r.ReadInt32();
        HistoryDay = r.ReadInt32();
        for (int d = 0; d < days; d++)
        {
            bool keep = d < HistoryDays;
            for (int i = 0; i < res; i++)
            {
                double m = r.ReadDouble(), s = r.ReadDouble();
                if (keep && i < (int)Res.Count) { Made[d, i] = m; Spent[d, i] = s; }
            }
            for (int i = 0; i < needs; i++) { double v = r.ReadDouble(); if (keep && i < NeedCount) NeedSums[d, i] = v; }
            int samples = r.ReadInt32();
            if (keep) NeedSamples[d] = samples;
            for (int i = 0; i < types; i++) { double v = r.ReadDouble(); if (keep && i < BuildingDefs.TypeCount) PollutionMade[d, i] = v; }
            double ab = r.ReadDouble(), parts = r.ReadDouble();
            if (keep) { PollutionAbsorbed[d] = ab; MechPartsUsed[d] = parts; }
        }
        int n = r.ReadInt32();
        var tmp = new int[(int)Res.Count];
        for (int k = 0; k < n; k++)
        {
            int id = r.ReadInt32();
            Array.Fill(tmp, -1);
            ReadInts(r, tmp);
            var b = GetBuilding(id);
            if (b != null) Array.Copy(tmp, b.Limit, tmp.Length);
        }
    }
}
