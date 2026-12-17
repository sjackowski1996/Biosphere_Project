using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Conveyors, in the spirit of Satisfactory. Belts carry one lane of items in
/// the direction they face. Belts never touch buildings directly: a Loader on
/// any edge of a building is the connection, loading it from a belt or
/// unloading it onto one. Splitters take one belt and feed up to three,
/// Mergers take up to three and feed one, and Smart Splitters route by a rule
/// on each output.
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
    /// <summary>Splitters and mergers hold one item and pass it on quickly, so they never slow a line.</summary>
    private const float SplitterTilesPerSecond = 2.5f;

    public static readonly int[] DirX = { 1, 0, -1, 0 };
    public static readonly int[] DirY = { 0, 1, 0, -1 };
    public static readonly string[] DirNames = { "east", "south", "west", "north" };
    /// <summary>Output order of a splitter relative to its facing: left, front, right.</summary>
    public static readonly int[] SideTurns = { -1, 0, 1 };
    public static readonly string[] SideNames = { "Left", "Front", "Right" };

    /// <summary>Items riding belts and waiting in splitters, mergers and loaders (not counted as stored).</summary>
    public readonly Inventory OnBelts = new();

    private readonly List<Building> _beltOrder = new();
    private readonly List<Building> _loaders = new();
    private readonly HashSet<int> _feedsBelt = new();
    /// <summary>Underground belts: entrance id -> its exit.</summary>
    private readonly Dictionary<int, Building> _tunnelExit = new();
    private readonly HashSet<int> _tunnelIsExit = new();
    /// <summary>An underground belt pairs with the next one facing the same way within this many tiles.</summary>
    public const int TunnelReach = 6;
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

    /// <summary>The only item a loader passes (Res.Count = any).</summary>
    public void SetFilter(Building b, Res r)
    {
        if (b == null || b.Type != BType.Loader || r == Res.Water) return;
        b.Filter = r;
        BuildingsVisualVersion++;
    }

    /// <summary>A smart splitter's rule for one output: 0 = left, 1 = front, 2 = right.</summary>
    public void SetRule(Building b, int output, int rule)
    {
        if (b == null || b.Type != BType.SmartSplitter || output < 0 || output > 2) return;
        if (rule == (int)Res.Water || rule >= (int)Res.Count || rule < SplitRules.None) return;
        b.Rules[output] = rule;
        BuildingsVisualVersion++;
    }

    // ------------------------------------------------------------------ neighbours

    private Building MainAt(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return null;
        int id = BuildingAt[Map.Idx(tx, ty)] - 1;
        return id >= 0 ? Buildings[id] : null;
    }

    private Building Neighbour(Building b, int dir) => MainAt(b.X + DirX[dir], b.Y + DirY[dir]);

    /// <summary>The building in front of a conveyor part (where its arrow points).</summary>
    public Building FrontOf(Building b) => Neighbour(b, b.Dir);

    /// <summary>The building behind a conveyor part.</summary>
    public Building BackOf(Building b) => Neighbour(b, RotateDir(b.Dir, 2));

    private static bool IsConveyor(Building b) => b != null && (b.Def.Carries || b.Type == BType.Loader);
    /// <summary>Built, alive and not paused (a paused belt part neither moves nor takes items).</summary>
    private static bool Working(Building b) => b != null && b.Alive && b.Operational && !b.Planned && !b.Paused;

    /// <summary>The exit an underground belt entrance sends items to, or null.</summary>
    public Building TunnelExitOf(Building b) { EnsureBeltOrder(); return b != null && _tunnelExit.TryGetValue(b.Id, out var e) ? e : null; }
    public bool IsTunnelExit(Building b) { EnsureBeltOrder(); return b != null && _tunnelIsExit.Contains(b.Id); }

    /// <summary>A paused junction (splitter, smart splitter or merger) stops the lines through it until it's resumed.</summary>
    public void SetBeltPaused(Building b, bool paused)
    {
        if (b == null || b.Type is not (BType.Splitter or BType.SmartSplitter or BType.Merger)) return;
        b.Paused = paused;
        BuildingsVisualVersion++;
    }

    /// <summary>
    /// Clear Belt order: everything on the belt parts in a tile box is dumped on the ground beside them,
    /// where haulers pick it up for the nearest warehouse that takes it (and what doesn't fit rots, like any overflow).
    /// </summary>
    public int ClearBelts(int x0, int y0, int x1, int y1)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        int n = 0;
        var dump = new Inventory();
        float sx = 0, sy = 0; int parts = 0;
        for (int y = Math.Max(0, y0); y <= Math.Min(Map.H - 1, y1); y++)
        for (int x = Math.Max(0, x0); x <= Math.Min(Map.W - 1, x1); x++)
        {
            var b = MainAt(x, y);
            if (b == null || !IsConveyor(b) || b.BeltItems.Count == 0) continue;
            n += b.BeltItems.Count;
            SpillBeltItems(b, dump);
            sx += b.X + 0.5f; sy += b.Y + 0.5f; parts++;
            BuildingsVisualVersion++;
        }
        if (parts > 0) SpawnPile(dump, sx / parts, sy / parts);
        return n;
    }

    /// <summary>Which side of `to` a neighbour `from` is on, as a direction from `to`, or -1 if not adjacent.</summary>
    private static int SideOf(Building to, Building from)
    {
        for (int d = 0; d < 4; d++)
            if (to.X + DirX[d] == from.X && to.Y + DirY[d] == from.Y) return d;
        return -1;
    }

    /// <summary>A building a loader can take items out of: a production bin or a warehouse.</summary>
    private static bool CanUnload(Building b) =>
        b != null && !IsConveyor(b) && (b.Def.IsWarehouse || (b.Def.HasOutputBin && !b.Def.IsPile && b.Type != BType.Farm));

    /// <summary>Whether a loader takes this building's output (its output goes onto belts first).</summary>
    public bool FeedsBelt(Building b)
    {
        EnsureBeltOrder();
        return b != null && _feedsBelt.Contains(b.Id);
    }

    /// <summary>Whether a loader pushes items into this building from a belt.</summary>
    public bool IsBeltFed(Building b)
    {
        EnsureBeltOrder();
        if (b == null) return false;
        foreach (var l in _loaders)
            if (l.Alive && !l.UnderConstruction && FrontOf(l) == b && BackOf(l) is { } back && IsConveyor(back)) return true;
        return false;
    }

    /// <summary>What a loader is doing, for its panel.</summary>
    public string LoaderMode(Building l)
    {
        var back = BackOf(l); var front = FrontOf(l);
        bool fromBuilding = back != null && !IsConveyor(back), toBuilding = front != null && !IsConveyor(front);
        if (fromBuilding && toBuilding) return $"Handing items from {back.Def.Name} to {front.Def.Name}";
        if (fromBuilding) return CanUnload(back) ? $"Unloading {back.Def.Name}" + (front == null ? " (no belt in front)" : "") : $"{back.Def.Name} has nothing to unload";
        if (toBuilding) return $"Loading {front.Def.Name}" + (back == null ? " (no belt behind)" : "");
        return "Not against a building: point it into one, or away from one";
    }

    // ------------------------------------------------------------------ tick

    private void EnsureBeltOrder()
    {
        if (_beltOrderVersion == BuildingsVersion) return;
        _beltOrderVersion = BuildingsVersion;
        _beltOrder.Clear();
        _loaders.Clear();
        _feedsBelt.Clear();
        _tunnelExit.Clear();
        _tunnelIsExit.Clear();
        PairTunnels();

        var depth = new Dictionary<int, int>();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            if (b.Type == BType.Loader)
            {
                _loaders.Add(b);
                if (BackOf(b) is { } src && CanUnload(src) && !src.Def.IsWarehouse) _feedsBelt.Add(src.Id);
                continue;
            }
            if (b.Def.Carries) _beltOrder.Add(b);
        }
        // Downstream first: count the belt steps to the end of each line.
        int Depth(Building b)
        {
            if (depth.TryGetValue(b.Id, out int d)) return d;
            depth[b.Id] = 0; // guards against loops
            var next = b.Type == BType.Belt ? FrontOf(b)
                : b.Type == BType.Tunnel ? (_tunnelExit.TryGetValue(b.Id, out var exit) ? exit : FrontOf(b))
                : null;
            d = next != null && next.Def.Carries ? Depth(next) + 1 : 0;
            depth[b.Id] = d;
            return d;
        }
        foreach (var b in _beltOrder) Depth(b);
        foreach (var b in Buildings)
            if (b != null && b.Alive && b.Type == BType.Belt) b.CurveFrom = FindCurve(b);
        _beltOrder.Sort((a, b) =>
        {
            int c = depth[a.Id].CompareTo(depth[b.Id]);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

    private void UpdateBelts()
    {
        EnsureBeltOrder();
        if (_beltOrder.Count == 0 && _loaders.Count == 0) return;

        foreach (var b in _beltOrder)
        {
            if (!b.Alive || b.BeltItems.Count == 0) continue;
            switch (b.Type)
            {
                case BType.Belt:
                case BType.Tunnel: MoveBelt(b); break;
                case BType.Merger: MoveMerger(b); break;
                default: MoveSplitter(b); break;
            }
        }
        foreach (var l in _loaders)
            if (l.Alive) LoaderTick(l);
    }

    /// <summary>Tiles an item travels on this belt part: 1, or the whole underground run for a tunnel entrance.</summary>
    private float RunLength(Building b) =>
        b.Type == BType.Tunnel && _tunnelExit.TryGetValue(b.Id, out var exit) ? Math.Abs(exit.X - b.X) + Math.Abs(exit.Y - b.Y) : 1f;

    private void MoveBelt(Building b)
    {
        if (!Working(b)) return;
        float step = BeltRate(b.Level) * BeltSpacing * Dt;
        float run = RunLength(b);
        var items = b.BeltItems;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            float limit = i == 0 ? run : items[i - 1].Pos - BeltSpacing;
            it.Pos = Math.Max(it.Pos, Math.Min(it.Pos + step, limit));
            items[i] = it;
        }
        // The front item hands over to whatever is ahead.
        var next = b.Type == BType.Tunnel && _tunnelExit.TryGetValue(b.Id, out var exit) ? exit : FrontOf(b);
        if (items[0].Pos >= run - 1e-4f && Handover(b, items[0].Res, next))
        {
            items.RemoveAt(0);
            BuildingsVisualVersion++;
        }
    }

    /// <summary>Advances the one item a splitter or merger holds; true once it's ready to leave.</summary>
    private bool ReadyToLeave(Building s)
    {
        if (!Working(s)) return false;
        var it = s.BeltItems[0];
        it.Pos = Math.Min(1f, it.Pos + SplitterTilesPerSecond * Dt);
        s.BeltItems[0] = it;
        return it.Pos >= 1f;
    }

    private void MoveMerger(Building m)
    {
        if (!ReadyToLeave(m)) return;
        if (!Handover(m, m.BeltItems[0].Res, FrontOf(m))) return;
        m.BeltItems.RemoveAt(0);
        BuildingsVisualVersion++;
    }

    /// <summary>
    /// Splitters hand the item to their outputs (left, front, right) in turn, skipping blocked ones.
    /// Smart splitters first look for outputs whose rule wants the item, and use Overflow outputs only when those are all blocked.
    /// </summary>
    private void MoveSplitter(Building s)
    {
        if (!ReadyToLeave(s)) return;
        var res = s.BeltItems[0].Res;
        bool smart = s.Type == BType.SmartSplitter;
        bool named = false;
        if (smart)
            foreach (int rule in s.Rules) named |= rule == (int)res;

        for (int pass = 0; pass < (smart ? 2 : 1); pass++)
        {
            for (int k = 0; k < 3; k++)
            {
                int o = (s.RoundRobin + k) % 3;
                if (smart)
                {
                    int rule = s.Rules[o];
                    bool wants = pass == 0
                        ? rule == SplitRules.Any || rule == (int)res || (rule == SplitRules.Rest && !named)
                        : rule == SplitRules.Overflow;
                    if (!wants) continue;
                }
                var n = Neighbour(s, RotateDir(s.Dir, SideTurns[o]));
                if (!Handover(s, res, n)) continue;
                s.BeltItems.RemoveAt(0);
                s.RoundRobin = (o + 1) % 3;
                BuildingsVisualVersion++;
                return;
            }
        }
    }

    /// <summary>
    /// Moves one item from a conveyor part into the conveyor part (or, for loaders, the building) in front of it.
    /// Belts: straight on or round a corner it enters at the start; onto the side of a belt it merges halfway along.
    /// </summary>
    private bool Handover(Building from, Res res, Building to)
    {
        if (!Working(to)) return false;
        switch (to.Type)
        {
            case BType.Belt:
            {
                // Never onto a belt that points straight back.
                if (SideOf(to, from) == to.Dir) return false;
                bool behind = to.X - DirX[to.Dir] == from.X && to.Y - DirY[to.Dir] == from.Y;
                bool corner = to.CurveFrom >= 0 && SideOf(to, from) == to.CurveFrom;
                return TryInsert(to, res, behind || corner ? 0f : 0.5f);
            }
            case BType.Splitter:
            case BType.SmartSplitter:
            case BType.Loader:
                // One way in: from behind. Loaders also only take their chosen item.
                if (to.BeltItems.Count > 0 || SideOf(to, from) != RotateDir(to.Dir, 2)) return false;
                if (to.Type == BType.Loader && to.Filter != Res.Count && to.Filter != res) return false;
                to.BeltItems.Add(new BeltItem(res, 0f));
                return true;
            case BType.Merger:
                return MergerAccepts(to, from, res);
            case BType.Tunnel:
            {
                // Entrance: from the belt behind it. Exit: only from its own entrance (never from the tile behind,
                // which may be a line crossing over).
                bool exitSide = _tunnelIsExit.Contains(to.Id);
                bool ok = exitSide ? _tunnelExit.TryGetValue(from.Id, out var e) && e == to : SideOf(to, from) == RotateDir(to.Dir, 2);
                if (!ok) return false;
                int cap = (int)(BeltSlots * RunLength(to));
                if (to.BeltItems.Count >= cap) return false;
                if (to.BeltItems.Count > 0 && to.BeltItems[^1].Pos < BeltSpacing - 1e-4f) return false;
                to.BeltItems.Add(new BeltItem(res, 0f));
                return true;
            }
        }
        // Only a loader connects to a building.
        return from.Type == BType.Loader && AcceptFromBelt(to, res);
    }

    /// <summary>A merger takes from its left, back and right inputs in turn; an input with nothing waiting is skipped.</summary>
    private bool MergerAccepts(Building m, Building from, Res res)
    {
        if (m.BeltItems.Count > 0) return false;
        int side = SideOf(m, from);
        if (side < 0 || side == m.Dir) return false;
        // Inputs in turn order: left, back, right (as directions from the merger).
        int[] inputs = { RotateDir(m.Dir, -1), RotateDir(m.Dir, 2), RotateDir(m.Dir, 1) };
        int mine = Array.IndexOf(inputs, side);
        for (int k = 0; k < 3; k++)
        {
            int o = (m.RoundRobin + k) % 3;
            if (o == mine) break;
            if (InputWaiting(m, inputs[o])) return false; // an earlier input in the turn order has an item ready
        }
        m.BeltItems.Add(new BeltItem(res, 0f));
        m.RoundRobin = (mine + 1) % 3;
        return true;
    }

    /// <summary>Whether the conveyor on that side of a merger has an item ready to come in.</summary>
    private bool InputWaiting(Building m, int side)
    {
        var n = Neighbour(m, side);
        if (!Working(n) || n.BeltItems.Count == 0) return false;
        if (n.Type == BType.Belt) return n.Dir == RotateDir(side, 2) && n.BeltItems[0].Pos >= 1f - 1e-4f;
        return n.Def.Carries && n.BeltItems[0].Pos >= 1f; // a splitter feeding the merger directly
    }

    /// <summary>
    /// Pairs underground belts: walking each line in the direction it faces, an unpaired piece takes the
    /// next piece facing the same way within reach as its exit.
    /// </summary>
    /// <summary>
    /// Corners work like Factorio's: a belt fed from exactly one side and not from behind turns into a curve,
    /// so items coming in from that side ride round it from the start instead of merging halfway along.
    /// </summary>
    private int FindCurve(Building belt)
    {
        int back = RotateDir(belt.Dir, 2);
        if (OutputsInto(Neighbour(belt, back), belt)) return -1;
        int found = -1;
        foreach (int turn in new[] { -1, 1 })
        {
            int side = RotateDir(belt.Dir, turn);
            if (!OutputsInto(Neighbour(belt, side), belt)) continue;
            if (found >= 0) return -1;
            found = side;
        }
        return found;
    }

    /// <summary>Whether a conveyor part sends items into the tile of `to` (tunnel entrances send theirs underground).</summary>
    private bool OutputsInto(Building n, Building to)
    {
        if (n == null || !n.Alive || n == to) return false;
        bool Points(int d) => n.X + DirX[d] == to.X && n.Y + DirY[d] == to.Y;
        switch (n.Type)
        {
            case BType.Belt:
            case BType.Merger:
            case BType.Loader:
                return Points(n.Dir);
            case BType.Tunnel:
                return !_tunnelExit.ContainsKey(n.Id) && Points(n.Dir);
            case BType.Splitter:
            case BType.SmartSplitter:
                foreach (int t in SideTurns)
                    if (Points(RotateDir(n.Dir, t))) return n.Type == BType.Splitter || n.Rules[t + 1] != SplitRules.None;
                return false;
            default:
                return false;
        }
    }

    /// <summary>The side a corner belt takes items from (a direction from the belt), or -1 when it runs straight.</summary>
    public int CurveOf(Building b) { EnsureBeltOrder(); return b != null && b.Type == BType.Belt ? b.CurveFrom : -1; }

    private void PairTunnels()
    {
        var tunnels = new List<Building>();
        foreach (var b in Buildings) if (b != null && b.Alive && b.Type == BType.Tunnel) tunnels.Add(b);
        if (tunnels.Count < 2) return;
        // Upstream first along each piece's facing.
        tunnels.Sort((a, b) =>
        {
            if (a.Dir != b.Dir) return a.Dir.CompareTo(b.Dir);
            int pa = a.X * DirX[a.Dir] + a.Y * DirY[a.Dir], pb = b.X * DirX[b.Dir] + b.Y * DirY[b.Dir];
            return pa != pb ? pa.CompareTo(pb) : a.Id.CompareTo(b.Id);
        });
        foreach (var t in tunnels)
        {
            if (_tunnelIsExit.Contains(t.Id)) continue;
            for (int k = 1; k <= TunnelReach; k++)
            {
                var n = MainAt(t.X + DirX[t.Dir] * k, t.Y + DirY[t.Dir] * k);
                if (n == null || n.Type != BType.Tunnel || n.Dir != t.Dir || _tunnelIsExit.Contains(n.Id) || _tunnelExit.ContainsKey(n.Id)) continue;
                _tunnelExit[t.Id] = n;
                _tunnelIsExit.Add(n.Id);
                break;
            }
        }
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

    /// <summary>A building taking one item from a loader: warehouses within their limits, shops take food, everything else only what it needs.</summary>
    private bool AcceptFromBelt(Building b, Res res)
    {
        if (res == Res.Water || !b.Operational || b.Planned) return false;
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

    /// <summary>
    /// A loader moves items from behind it to in front of it at belt speed. Behind is a belt (which hands
    /// items in) or a building (the loader pulls from its bin or stock); in front is a belt or a building.
    /// </summary>
    private void LoaderTick(Building l)
    {
        if (!Working(l)) return;
        var back = BackOf(l);
        var front = FrontOf(l);
        bool pulls = back != null && !IsConveyor(back);

        BuildingStatus status = BuildingStatus.Ok;
        if (l.Paused) status = BuildingStatus.Idle;
        else if (front == null || (!IsConveyor(front) && !pulls && back == null)) status = BuildingStatus.Idle;
        else if (pulls && !CanUnload(back)) status = BuildingStatus.Idle;
        else if (l.BeltItems.Count == 0 && pulls && !back.Operational) status = BuildingStatus.MissingInput;
        if (status != BuildingStatus.Ok) { SetStatus(l, status); return; }

        // Fill the loader's one-item slot from the building behind it.
        if (l.BeltItems.Count == 0 && pulls)
        {
            var r = PickToUnload(l, back);
            if (r == Res.Count) { SetStatus(l, BuildingStatus.MissingInput); return; }
            back.Store.Add(r, -1);
            l.BeltItems.Add(new BeltItem(r, 0f));
            BuildingsVisualVersion++;
        }
        if (l.BeltItems.Count == 0) { SetStatus(l, BuildingStatus.MissingInput); return; }

        var it = l.BeltItems[0];
        it.Pos = Math.Min(1f, it.Pos + BeltRate(l.Level) * Dt);
        l.BeltItems[0] = it;
        if (it.Pos < 1f) { SetStatus(l, BuildingStatus.Ok); return; }
        if (!Handover(l, it.Res, front)) { SetStatus(l, BuildingStatus.OutputFull); return; }
        l.BeltItems.RemoveAt(0);
        SetStatus(l, BuildingStatus.Ok);
        BuildingsVisualVersion++;
    }

    /// <summary>The next item a loader takes out of a building: its chosen item, or each item in turn.</summary>
    private Res PickToUnload(Building l, Building from)
    {
        if (l.Filter != Res.Count)
            return Available(from, l.Filter) >= 1 - 1e-6 ? l.Filter : Res.Count;
        int n = (int)Res.Count;
        for (int k = 0; k < n; k++)
        {
            var r = (Res)((l.RoundRobin + k) % n);
            if (r == Res.Water || Available(from, r) < 1 - 1e-6) continue;
            l.RoundRobin = ((int)r + 1) % n;
            return r;
        }
        return Res.Count;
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
        foreach (var b in _loaders)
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

    /// <summary>Version 5: smart splitter rules.</summary>
    private void WriteSplitRules(System.IO.BinaryWriter w)
    {
        int n = 0;
        foreach (var b in Buildings) if (b != null && b.Type == BType.SmartSplitter) n++;
        w.Write(n);
        foreach (var b in Buildings)
        {
            if (b == null || b.Type != BType.SmartSplitter) continue;
            w.Write(b.Id);
            foreach (int rule in b.Rules) w.Write(rule);
        }
    }

    private void ReadSplitRules(System.IO.BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            for (int k = 0; k < 3; k++) { int rule = r.ReadInt32(); if (b != null) b.Rules[k] = rule; }
        }
    }

    /// <summary>
    /// Version 4 saves come from the first conveyor build: its filter splitter (now the smart splitter)
    /// sent one item straight on and the rest out the sides, and its unloader is now a loader.
    /// </summary>
    private void UpgradeVersion4Conveyors()
    {
        foreach (var b in Buildings)
        {
            if (b == null || b.Type != BType.SmartSplitter || b.Filter == Res.Count) continue;
            b.Rules[0] = SplitRules.Rest; b.Rules[1] = (int)b.Filter; b.Rules[2] = SplitRules.Rest;
            b.Filter = Res.Count;
        }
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
