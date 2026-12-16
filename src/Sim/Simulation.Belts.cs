using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Conveyors. Belts carry one lane of items in the direction they face. There
/// are no inserter arms: a belt pointing into a building feeds it (recipe
/// inputs, fuel, warehouse stock within its limits), and a belt leading away
/// from a production building takes items out of its output bin. Splitters
/// share items between the belts leading away from them; filter splitters send
/// one chosen item straight on and everything else to the sides; unloaders pull
/// one chosen item out of a warehouse.
///
/// Belts tick downstream first so a full line moves as one, and only belts with
/// items on them do any work.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>Most items on one belt tile; items keep this far apart (in tiles).</summary>
    public const int BeltSlots = 4;
    public const float BeltSpacing = 1f / BeltSlots;
    /// <summary>Items a second by level: conveyor, fast, mag.</summary>
    public static float BeltRate(int level) => level switch { 2 => 4f, 3 => 8f, _ => 2f };
    /// <summary>Splitters hold one item and pass it on quickly, so they never slow a line.</summary>
    private const float SplitterTilesPerSecond = 2.5f;

    public static readonly int[] DirX = { 1, 0, -1, 0 };
    public static readonly int[] DirY = { 0, 1, 0, -1 };
    public static readonly string[] DirNames = { "east", "south", "west", "north" };

    /// <summary>Items riding belts and waiting in splitters (not counted as stored).</summary>
    public readonly Inventory OnBelts = new();

    private readonly List<Building> _beltOrder = new();
    private readonly List<(Building from, Building belt)> _outputPorts = new();
    private readonly List<Building> _unloaders = new();
    private readonly HashSet<int> _feedsBelt = new();
    private int _beltOrderVersion = -1;

    // ------------------------------------------------------------------ placing

    public static int RotateDir(int dir, int by) => ((dir + by) % 4 + 4) % 4;

    /// <summary>Places a conveyor part facing a direction.</summary>
    public Building Place(BType type, int x, int y, bool plan, int dir)
    {
        var b = Place(type, x, y, plan);
        if (b != null && b.Def.Rotates) { b.Dir = dir & 3; BuildingsVersion++; }
        return b;
    }

    /// <summary>Turns a placed conveyor part a quarter turn (clockwise for +1). Items on it stay.</summary>
    public void Rotate(Building b, int by = 1)
    {
        if (b == null || !b.Alive || !b.Def.Rotates) return;
        b.Dir = RotateDir(b.Dir, by);
        BuildingsVersion++;
    }

    /// <summary>The item a filter splitter sorts out, or an unloader pulls (Res.Count = none).</summary>
    public void SetFilter(Building b, Res r)
    {
        if (b == null || b.Type is not (BType.FilterSplitter or BType.Unloader)) return;
        if (r == Res.Water) return;
        b.Filter = r;
        b.Progress = 0;
        BuildingsVisualVersion++;
    }

    // ------------------------------------------------------------------ neighbours

    private Building MainAt(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return null;
        int id = BuildingAt[Map.Idx(tx, ty)] - 1;
        return id >= 0 ? Buildings[id] : null;
    }

    /// <summary>The building in front of a conveyor part (where its arrow points).</summary>
    public Building FrontOf(Building b) => MainAt(b.X + DirX[b.Dir], b.Y + DirY[b.Dir]);

    /// <summary>The building behind a conveyor part.</summary>
    public Building BackOf(Building b) => MainAt(b.X - DirX[b.Dir], b.Y - DirY[b.Dir]);

    private static bool IsBelt(Building b) => b != null && b.Type == BType.Belt;
    private static bool IsSplitterLike(Building b) => b != null && b.Type is BType.Splitter or BType.FilterSplitter;
    private static bool Working(Building b) => b != null && b.Alive && b.Operational && !b.Planned;

    /// <summary>A production building whose output bin a belt can take from.</summary>
    private static bool HasBeltOutput(Building b) =>
        b != null && b.Def.HasOutputBin && !b.Def.IsPile && b.Type != BType.Farm && !b.Def.Carries;

    /// <summary>Whether a belt leads away from this building (its output goes onto belts first).</summary>
    public bool FeedsBelt(Building b)
    {
        EnsureBeltOrder();
        return b != null && _feedsBelt.Contains(b.Id);
    }

    // ------------------------------------------------------------------ tick

    private void EnsureBeltOrder()
    {
        if (_beltOrderVersion == BuildingsVersion) return;
        _beltOrderVersion = BuildingsVersion;
        _beltOrder.Clear();
        _outputPorts.Clear();
        _unloaders.Clear();
        _feedsBelt.Clear();

        var depth = new Dictionary<int, int>();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            if (b.Type == BType.Unloader) _unloaders.Add(b);
            if (!b.Def.Carries) continue;
            _beltOrder.Add(b);
            if (b.Type == BType.Belt && BackOf(b) is { } src && HasBeltOutput(src))
            {
                _outputPorts.Add((src, b));
                _feedsBelt.Add(src.Id);
            }
        }
        // Downstream first: count the belt steps to the end of each line.
        int Depth(Building b)
        {
            if (depth.TryGetValue(b.Id, out int d)) return d;
            depth[b.Id] = 0; // guards against loops
            var next = b.Type == BType.Belt ? FrontOf(b) : null;
            d = next != null && next.Def.Carries ? Depth(next) + 1 : 0;
            depth[b.Id] = d;
            return d;
        }
        foreach (var b in _beltOrder) Depth(b);
        _beltOrder.Sort((a, b) =>
        {
            int c = depth[a.Id].CompareTo(depth[b.Id]);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

    private void UpdateBelts()
    {
        EnsureBeltOrder();
        if (_beltOrder.Count == 0 && _unloaders.Count == 0) return;

        foreach (var b in _beltOrder)
        {
            if (!b.Alive || b.BeltItems.Count == 0) continue;
            if (b.Type == BType.Belt) MoveBelt(b);
            else MoveSplitter(b);
        }
        foreach (var (from, belt) in _outputPorts)
            if (Working(from) && Working(belt)) PushOutput(from, belt);
        foreach (var u in _unloaders)
            if (u.Alive) UnloaderTick(u);
    }

    private void MoveBelt(Building b)
    {
        if (!Working(b)) return;
        float step = BeltRate(b.Level) * BeltSpacing * Dt;
        var items = b.BeltItems;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            float limit = i == 0 ? 1f : items[i - 1].Pos - BeltSpacing;
            it.Pos = Math.Max(it.Pos, Math.Min(it.Pos + step, limit));
            items[i] = it;
        }
        // The front item hands over to whatever is ahead.
        if (items[0].Pos >= 1f - 1e-4f && Handover(b, items[0].Res, FrontOf(b)))
        {
            items.RemoveAt(0);
            BuildingsVisualVersion++;
        }
    }

    private void MoveSplitter(Building s)
    {
        if (!Working(s)) return;
        var it = s.BeltItems[0];
        it.Pos = Math.Min(1f, it.Pos + SplitterTilesPerSecond * Dt);
        s.BeltItems[0] = it;
        if (it.Pos < 1f) return;

        // Outputs: every neighbouring belt leading away from the splitter, taken in turn.
        int front = s.Dir;
        bool filtered = s.Type == BType.FilterSplitter && s.Filter != Res.Count;
        bool matches = filtered && it.Res == s.Filter;
        for (int k = 0; k < 4; k++)
        {
            int d = (s.RoundRobin + k) & 3;
            if (filtered)
            {
                // The chosen item only goes out the front; everything else only out the other sides.
                if (matches != (d == front)) continue;
            }
            var n = MainAt(s.X + DirX[d], s.Y + DirY[d]);
            bool ok;
            if (IsBelt(n) && n.Dir == d) ok = Handover(s, it.Res, n);
            else if (filtered && matches && d == front && n != null && !n.Def.Carries) ok = Handover(s, it.Res, n);
            else continue;
            if (!ok) continue;
            s.BeltItems.RemoveAt(0);
            s.RoundRobin = (d + 1) & 3;
            BuildingsVisualVersion++;
            return;
        }
    }

    /// <summary>
    /// Moves one item from a conveyor part (or an unloader) into the building in front of it.
    /// Belts: straight on or round a corner it enters at the start; onto the side of a belt it merges halfway along.
    /// </summary>
    private bool Handover(Building from, Res res, Building to)
    {
        if (!Working(to)) return false;
        if (to.Type == BType.Belt)
        {
            // Never onto a belt that points straight back.
            if (to.Dir == RotateDir(from.Dir, 2) && from.Def.Rotates) return false;
            bool behind = to.X - DirX[to.Dir] == from.X && to.Y - DirY[to.Dir] == from.Y;
            return TryInsert(to, res, behind ? 0f : 0.5f);
        }
        if (IsSplitterLike(to))
        {
            if (to.BeltItems.Count > 0) return false;
            to.BeltItems.Add(new BeltItem(res, 0f));
            return true;
        }
        if (to.Type == BType.Unloader) return false;
        return AcceptFromBelt(to, res);
    }

    /// <summary>Puts an item on a belt at a position if there's a gap for it.</summary>
    private static bool TryInsert(Building belt, Res res, float pos)
    {
        var items = belt.BeltItems;
        if (items.Count >= BeltSlots) return false;
        int at = items.Count;
        for (int i = 0; i < items.Count; i++)
        {
            if (Math.Abs(items[i].Pos - pos) < BeltSpacing - 1e-4f) return false;
            if (items[i].Pos < pos && at == items.Count) at = i;
        }
        items.Insert(at, new BeltItem(res, pos));
        return true;
    }

    /// <summary>A building taking one item off a belt: warehouses within their limits, shops take food, everything else only what it needs.</summary>
    private bool AcceptFromBelt(Building b, Res res)
    {
        if (res == Res.Water) return false;
        if (b.Def.IsWarehouse)
        {
            if (SpaceFor(b, res) < 1) return false;
            b.Store.Add(res, 1);
            return true;
        }
        if (b.Def.IsShop)
        {
            if (!ResInfo.IsEdible(res) || FreeSpace(b) < 1) return false;
            b.Store.Add(res, 1);
            return true;
        }
        foreach (var c in InputTargets(b))
        {
            if (c.Res != res) continue;
            if (b.Input[res] + b.InputIncoming[res] + 1 > c.Amount + 1e-6) return false;
            b.Input.Add(res, 1);
            return true;
        }
        return false;
    }

    /// <summary>A production building puts one item from its bin on the belt leading away, when there's room.</summary>
    private void PushOutput(Building from, Building belt)
    {
        var items = belt.BeltItems;
        if (items.Count > 0 && items[^1].Pos < BeltSpacing - 1e-4f) return;
        int n = (int)Res.Count;
        for (int k = 0; k < n; k++)
        {
            var r = (Res)((from.RoundRobin + k) % n);
            if (r == Res.Water || Available(from, r) < 1 - 1e-6) continue;
            if (!TryInsert(belt, r, 0f)) return;
            from.Store.Add(r, -1);
            from.RoundRobin = ((int)r + 1) % n;
            BuildingsVisualVersion++;
            return;
        }
    }

    private void UnloaderTick(Building u)
    {
        if (!u.Operational || u.Planned) return;
        var src = BackOf(u);
        var dst = FrontOf(u);
        BuildingStatus status = BuildingStatus.Ok;
        float power = u.Network >= 0 ? u.PowerSatisfaction : 0f;
        if (u.Paused || u.Filter == Res.Count) status = BuildingStatus.Idle;
        else if (u.Network < 0 || power <= 0.01f) status = BuildingStatus.NoPower;
        else if (src == null || !src.Def.IsWarehouse || !src.Operational) status = BuildingStatus.MissingInput;
        else if (Available(src, u.Filter) < 1 - 1e-6) status = BuildingStatus.MissingInput;
        else if (dst == null) status = BuildingStatus.OutputFull;
        SetStatus(u, status);
        if (status != BuildingStatus.Ok) return;

        AddPollution(u, u.Def.Pollution * Dt);
        if (u.Progress < 1f) u.Progress = Math.Min(1f, u.Progress + BeltRate(u.Level) * power * Dt);
        if (u.Progress < 1f) return;
        if (!Handover(u, u.Filter, dst)) { SetStatus(u, BuildingStatus.OutputFull); return; }
        src.Store.Add(u.Filter, -1);
        u.Progress -= 1f;
        BuildingsVisualVersion++;
    }

    /// <summary>Items on belts go to the nearest warehouse (or the ground) when a belt is removed.</summary>
    private void SpillBeltItems(Building b, Inventory into)
    {
        foreach (var it in b.BeltItems) into.Add(it.Res, 1);
        b.BeltItems.Clear();
    }

    private void CountBeltItems()
    {
        OnBelts.Clear();
        EnsureBeltOrder();
        foreach (var b in _beltOrder)
            foreach (var it in b.BeltItems) OnBelts.Add(it.Res, 1);
    }

    // ------------------------------------------------------------------ saves (version 4)

    private void WriteBeltState(System.IO.BinaryWriter w)
    {
        int n = 0;
        foreach (var b in Buildings) if (b != null && (b.Def.Rotates || b.Def.Carries || b.RoundRobin != 0 || b.Filter != Res.Count)) n++;
        w.Write(n);
        foreach (var b in Buildings)
        {
            if (b == null || !(b.Def.Rotates || b.Def.Carries || b.RoundRobin != 0 || b.Filter != Res.Count)) continue;
            w.Write(b.Id);
            w.Write(b.Dir);
            w.Write((int)b.Filter);
            w.Write(b.RoundRobin);
            w.Write(b.BeltItems.Count);
            foreach (var it in b.BeltItems) { w.Write((int)it.Res); w.Write(it.Pos); }
        }
        // The job board's warehouse list (kept between board rebuilds), so haulers pick the same sources after a load.
        w.Write(_warehouses.Count);
        foreach (var wh in _warehouses) w.Write(wh.Id);
    }

    private void ReadBeltState(System.IO.BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            int dir = r.ReadInt32();
            var filter = (Res)r.ReadInt32();
            int rr = r.ReadInt32();
            int items = r.ReadInt32();
            var list = new List<BeltItem>(items);
            for (int k = 0; k < items; k++) list.Add(new BeltItem((Res)r.ReadInt32(), r.ReadSingle()));
            if (b == null) continue;
            b.Dir = dir; b.Filter = filter; b.RoundRobin = rr;
            b.BeltItems.Clear();
            b.BeltItems.AddRange(list);
        }
        _warehouses.Clear();
        int nw = r.ReadInt32();
        for (int i = 0; i < nw; i++)
            if (GetBuilding(r.ReadInt32()) is { } wh) _warehouses.Add(wh);
    }
}
