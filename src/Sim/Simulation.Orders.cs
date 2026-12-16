using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Player orders that aren't buildings: manual harvest zones, the Cancel
/// order, and items left on the ground when storage is full.
/// </summary>
public sealed partial class Simulation
{
    // Manual harvesting (placeholders). A drill with a full crew makes 1 item every 3 s.
    public const int HandCarry = 10;                  // colonists carry this much before a warehouse trip
    public const float HandHarvestSeconds = 12f;      // per item, per colonist: slower than a drill
    public const int MechCarry = 100;                 // worker mechs (not in the game yet)
    public const float MechHarvestSeconds = 3f;       // drill speed

    // Ground piles decay: a share per second plus a small fixed amount.
    private const float PileDecayShare = 0.004f, PileDecayFlat = 0.03f;
    private float _lastFullWarning = -999f;

    // ------------------------------------------------------------------ harvest zones

    /// <summary>Tiles a harvest order can cover: a deposit inside the dome, not under a building or another zone.</summary>
    public bool CanHarvestTile(int tx, int ty)
    {
        if (!Map.InBounds(tx, ty)) return false;
        int i = Map.Idx(tx, ty);
        return Map.InDome[i] && Map.Deposit[i] != Deposit.None && Map.Amount[i] > 0 && Map.Walkable(i)
               && BuildingAt[i] == 0 && ZoneAt[i] == 0;
    }

    /// <summary>Main deposit kind in a zone and the total amount left on its tiles.</summary>
    public (Deposit kind, int amount) ZoneDeposit(Building z)
    {
        Deposit kind = Deposit.None; int total = 0;
        ForFootprint(z, i =>
        {
            if (Map.Deposit[i] == Deposit.None) return;
            if (kind == Deposit.None) kind = Map.Deposit[i];
            total += Map.Amount[i];
        });
        return (kind, total);
    }

    /// <summary>
    /// Harvest order over a tile rectangle: every deposit tile in it joins one
    /// new zone, with one worker wanted per tile.
    /// </summary>
    public Building OrderHarvest(int x0, int y0, int x1, int y1)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        var tiles = new List<int>();
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (CanHarvestTile(x, y)) tiles.Add(Map.Idx(x, y));
        if (tiles.Count == 0) return null;

        int ax = int.MaxValue, ay = int.MaxValue, bx = int.MinValue, by = int.MinValue;
        foreach (int i in tiles)
        {
            int x = i % Map.W, y = i / Map.W;
            ax = Math.Min(ax, x); ay = Math.Min(ay, y); bx = Math.Max(bx, x); by = Math.Max(by, y);
        }
        var def = BuildingDefs.Get(BType.HarvestZone);
        var z = new Building
        {
            Id = Buildings.Count, Type = BType.HarvestZone, Def = def,
            X = ax, Y = ay, W = bx - ax + 1, H = by - ay + 1,
            Hp = def.MaxHp, BuildCost = Array.Empty<Cost>(), BuildWork = 0,
            Status = BuildingStatus.Ok,
        };
        z.Mask = new bool[z.W * z.H];
        foreach (int i in tiles)
        {
            z.Mask[(i / Map.W - ay) * z.W + (i % Map.W - ax)] = true;
            ZoneAt[i] = z.Id + 1;
        }
        Buildings.Add(z);
        SetZoneArea(z, tiles.Count, fresh: true);
        BuildingsVersion++;
        _assignTimer = 0;
        return z;
    }

    private void SetZoneArea(Building z, int area, bool fresh = false)
    {
        z.Area = area;
        z.MaxWorkers = area;
        z.DesiredWorkers = fresh ? area : Math.Min(z.DesiredWorkers, area);
        _assignTimer = 0;
    }

    /// <summary>A new building over a harvest zone takes those tiles out of the zone (a drill replaces the hand work).</summary>
    private void ClearZonesUnder(Building b)
    {
        var zones = new HashSet<int>();
        ForFootprint(b, i => { if (ZoneAt[i] > 0) zones.Add(ZoneAt[i] - 1); });
        foreach (int id in zones)
            if (GetBuilding(id) is { Alive: true } z) RemoveZoneTiles(z, b.X, b.Y, b.X + b.W - 1, b.Y + b.H - 1);
    }

    /// <summary>Removes the zone's tiles inside a rectangle; the zone goes away when no tiles are left.</summary>
    private int RemoveZoneTiles(Building z, int x0, int y0, int x1, int y1)
    {
        int removed = 0;
        for (int y = Math.Max(y0, z.Y); y <= Math.Min(y1, z.Y + z.H - 1); y++)
        for (int x = Math.Max(x0, z.X); x <= Math.Min(x1, z.X + z.W - 1); x++)
        {
            int m = (y - z.Y) * z.W + (x - z.X);
            if (!z.Mask[m]) continue;
            z.Mask[m] = false;
            ZoneAt[Map.Idx(x, y)] = 0;
            removed++;
        }
        if (removed == 0) return 0;
        int left = z.Area - removed;
        foreach (var c in Colonists)
            if (c.Workplace == z.Id && c.HarvestTile >= 0 && ZoneAt[c.HarvestTile] != z.Id + 1) c.HarvestTile = -1;
        if (left <= 0)
        {
            z.Area = 0;
            RemoveBuilding(z);
        }
        else
        {
            SetZoneArea(z, left);
            BuildingsVersion++;
        }
        return removed;
    }

    private void ZoneTick(Building z)
    {
        bool any = false;
        ForFootprint(z, i => any |= Map.Amount[i] > 0 && Map.Deposit[i] != Deposit.None);
        if (!any)
        {
            AddEvent(EventLevel.Info, "A harvest zone is worked out.", z.CenterX, z.CenterY);
            RemoveBuilding(z);
            return;
        }
        SetStatus(z, z.Paused ? BuildingStatus.Idle : z.WorkersPresent > 0 ? BuildingStatus.Ok : BuildingStatus.NoWorkers);
    }

    /// <summary>
    /// A harvest worker's day: walk to a deposit tile, dig or pick one item at a
    /// time, and once carrying 10 (or the tile runs dry) take the load to the
    /// closest warehouse that accepts it.
    /// </summary>
    private void DoHarvest(Colonist c, Building z)
    {
        bool tileOk = c.HarvestTile >= 0 && ZoneAt[c.HarvestTile] == z.Id + 1 && Map.Amount[c.HarvestTile] > 0
                      && Map.Deposit[c.HarvestTile] != Deposit.None;
        if (!tileOk) c.HarvestTile = PickHarvestTile(c, z);

        Res tileRes = c.HarvestTile >= 0 ? DepositToRes(Map.Deposit[c.HarvestTile]) : Res.Count;
        if (c.CarryAmount > 0 && (c.CarryAmount >= HandCarry || c.HarvestTile < 0 || tileRes != c.CarryRes))
        {
            DeliverHarvest(c);
            return;
        }
        if (c.HarvestTile < 0)
        {
            c.State = ColonistState.Idle;
            c.Activity = "Harvester: nothing left to harvest here";
            return;
        }

        int tx = c.HarvestTile % Map.W, ty = c.HarvestTile / Map.W;
        if (!MoveTowardPoint(c, tx + 0.5f, ty + 0.5f, 6_000_000 + c.HarvestTile))
        {
            c.State = ColonistState.Idle;
            c.Activity = "Walking to the harvest zone";
            return;
        }
        z.WorkersPresent++;
        c.State = ColonistState.Working;
        c.Activity = $"Harvesting {ResInfo.Name(tileRes).ToLowerInvariant()} by hand ({c.CarryAmount}/{HandCarry})";
        c.HarvestProgress += Dt * MoraleFactor(c) * (c.Rest < 0.2f ? 0.6f : 1f) / HandHarvestSeconds;
        if (c.HarvestProgress < 1f) return;
        c.HarvestProgress = 0f;
        int got = Map.TakeFromDeposit(c.HarvestTile, 1);
        if (got <= 0) { c.HarvestTile = -1; return; }
        c.CarryRes = tileRes;
        c.CarryAmount += got;
    }

    private int PickHarvestTile(Colonist c, Building z)
    {
        // One worker per tile: prefer tiles nobody else is on, then the closest.
        int best = -1;
        float bestScore = float.MaxValue;
        ForFootprint(z, i =>
        {
            if (Map.Amount[i] <= 0 || Map.Deposit[i] == Deposit.None) return;
            bool taken = false;
            foreach (var o in Colonists)
                if (o != c && o.Alive && o.HarvestTile == i) { taken = true; break; }
            float d = Dist2(c.X, c.Y, i % Map.W + 0.5f, i / Map.W + 0.5f) + (taken ? 1e6f : 0f);
            if (d < bestScore) { bestScore = d; best = i; }
        });
        return best;
    }

    /// <summary>Takes a carried load (from harvesting) to the closest warehouse that accepts it.</summary>
    private void DeliverHarvest(Colonist c)
    {
        CollectWarehouses();
        var w = NearestWarehouse(c.X, c.Y, b => WarehouseTakes(b, c.CarryRes));
        c.State = ColonistState.Hauling;
        if (w == null)
        {
            // Nowhere to put it: leave it on the ground and carry on.
            var load = new Inventory();
            load.Add(c.CarryRes, c.CarryAmount);
            c.CarryAmount = 0;
            SpawnPile(load, c.X, c.Y);
            return;
        }
        c.Activity = $"Taking {c.CarryAmount} {ResInfo.Name(c.CarryRes).ToLowerInvariant()} to {w.Def.Name}";
        if (!MoveTowardBuilding(c, w, 1, 7_000_000 + w.Id)) return;
        int put = Math.Min(c.CarryAmount, Math.Max(0, FreeSpace(w)));
        w.Store.Add(c.CarryRes, put);
        if (put < c.CarryAmount)
        {
            var rest = new Inventory();
            rest.Add(c.CarryRes, c.CarryAmount - put);
            SpawnPile(rest, c.X, c.Y);
        }
        c.CarryAmount = 0;
        BuildingsVisualVersion++;
    }

    // ------------------------------------------------------------------ cancel order

    /// <summary>
    /// The Cancel order over a tile rectangle: removes harvest zone tiles and
    /// gather marks, deletes plans, cancels construction sites (full refund),
    /// upgrades and repair orders. Returns how many things it cancelled.
    /// </summary>
    public int CancelOrders(int x0, int y0, int x1, int y1)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        int n = 0;
        bool hadMarks = false;
        ForRect(x0, y0, x1, y1, i => { if (GatherMark[i]) { GatherMark[i] = false; hadMarks = true; } });
        if (hadMarks) { n++; MarksVersion++; }

        var hit = new List<Building>();
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive) continue;
            if (b.X + b.W - 1 < x0 || b.X > x1 || b.Y + b.H - 1 < y0 || b.Y > y1) continue;
            bool inside = false;
            ForFootprint(b, i =>
            {
                int x = i % Map.W, y = i / Map.W;
                inside |= x >= x0 && x <= x1 && y >= y0 && y <= y1;
            });
            if (inside) hit.Add(b);
        }
        foreach (var b in hit)
        {
            if (!b.Alive) continue;
            if (b.Type == BType.HarvestZone) { if (RemoveZoneTiles(b, x0, y0, x1, y1) > 0) n++; continue; }
            if (b.Def.IsPile) continue;
            if (b.Planned || b.UnderConstruction) { Deconstruct(b); n++; continue; }
            if (b.UpgradePending) { CancelUpgrade(b); n++; }
            if (b.RepairOrdered) { SetRepairOrder(b, false); n++; }
        }
        _boardTimer = 0;
        return n;
    }

    // ------------------------------------------------------------------ ground piles

    /// <summary>Leaves items on the ground (merging with a pile within a tile or so) and warns about full storage.</summary>
    private void SpawnPile(Inventory items, float x, float y)
    {
        if (items.Total() < 0.5) return;
        Building pile = null;
        foreach (var b in Buildings)
            if (b != null && b.Alive && b.Def.IsPile && Dist2(b.X + 0.5f, b.Y + 0.5f, x, y) < 2.5f) { pile = b; break; }
        if (pile != null)
        {
            pile.Store.AddAll(items);
            pile.Store[Res.Water] = 0;
        }
        else
        {
            // Piles are created at the end of the tick: this can be called while the building list is being walked.
            int k = _pendingPiles.FindIndex(pp => Dist2(pp.x, pp.y, x, y) < 2.5f);
            if (k >= 0) _pendingPiles[k].items.AddAll(items);
            else
            {
                var copy = new Inventory();
                copy.AddAll(items);
                _pendingPiles.Add((x, y, copy));
            }
        }
        BuildingsVisualVersion++;
        _boardTimer = 0;
        if (Time - _lastFullWarning > 30f)
        {
            _lastFullWarning = Time;
            AddEvent(EventLevel.Warning, "Warehouses are full: items were left on the ground, where they slowly decay. Build or empty a warehouse.", x, y);
        }
    }

    private readonly List<(float x, float y, Inventory items)> _pendingPiles = new();

    private void FlushPiles()
    {
        foreach (var (x, y, items) in _pendingPiles)
        {
            int tx = Math.Clamp((int)MathF.Floor(x), 0, Map.W - 1), ty = Math.Clamp((int)MathF.Floor(y), 0, Map.H - 1);
            var pile = AddBuilding(BType.Pile, tx, ty, built: true);
            pile.Store.AddAll(items);
            pile.Store[Res.Water] = 0;
        }
        _pendingPiles.Clear();
    }

    private void PileTick(Building p)
    {
        for (int r = 0; r < (int)Res.Count; r++)
        {
            double have = p.Store[(Res)r];
            if (have <= 0) continue;
            p.Store[(Res)r] = have - (have * PileDecayShare + PileDecayFlat) * Dt;
        }
        if (p.Store.Total() < 0.5)
        {
            RemoveBuilding(p);
            BuildingsVisualVersion++;
        }
    }
}
