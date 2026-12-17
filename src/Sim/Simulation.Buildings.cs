using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed partial class Simulation
{
    public const int MaxWorkersPerSite = 3;
    public const int WellWaterRange = 4;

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
            Status = built ? BuildingStatus.Ok : BuildingStatus.WaitingForMaterials,
            W = def.W,
            H = def.H,
            Area = def.W * def.H,
            BuildCost = def.Cost,
            BuildWork = def.BuildWork,
            Capacity = def.StorageCapacity,
            MaxWorkers = def.Workers,
        };
        Buildings.Add(b);
        var grid = GridFor(def);
        if (grid != null)
            for (int ty = y; ty < y + def.H; ty++)
            for (int tx = x; tx < x + def.W; tx++)
                grid[Map.Idx(tx, ty)] = b.Id + 1;
        if (built) OnBuildingCompleted(b, announce: false);
        BuildingsVersion++;
        _powerDirty = true;
        _flowDirty = true;
        _fluidDirty = true;
        return b;
    }

    /// <summary>
    /// Checks whether a building fits. Materials are not needed up front: the
    /// site waits for haulers to bring them. The reason is shown on the build cursor.
    /// </summary>
    public bool CanPlace(BType type, int x, int y, out string reason)
    {
        var def = BuildingDefs.Get(type);
        reason = null;
        if (!def.Buildable) { reason = "Can't be built"; return false; }
        if (!FreeBuild && LockReason(def) is { } locked) { reason = locked; return false; }
        if (def.Unique && Buildings.Exists(o => o != null && o.Alive && o.Type == type)) { reason = "You can only have one"; return false; }
        if (def.PaintedZone)
        {
            for (int ty = y; ty < y + 3; ty++)
            for (int tx = x; tx < x + 3; tx++)
                if (!CanFarmTile(tx, ty, out reason)) return false;
            return true;
        }
        bool hasDeposit = def.NeedsDeposit == null;
        var grid = GridFor(def) ?? BuildingAt;

        for (int ty = y; ty < y + def.H; ty++)
        for (int tx = x; tx < x + def.W; tx++)
        {
            if (!Map.InBounds(tx, ty)) { reason = "Off the map"; return false; }
            int i = Map.Idx(tx, ty);
            if (!Map.InDome[i]) { reason = "Outside the shield"; return false; }
            if (grid[i] != 0) { reason = "Space is taken"; return false; }
            if (Map.Terrain[i] == Terrain.Rock) { reason = "On rock"; return false; }

            switch (def.Placement)
            {
                case Placement.Land:
                case Placement.NearWater:
                    if (Map.IsWater(i)) { reason = "On water"; return false; }
                    break;
                case Placement.Fertile:
                    if (Map.IsWater(i)) { reason = "On water"; return false; }
                    if (!Map.Fertile[i]) { reason = "Needs fertile soil on every tile"; return false; }
                    break;
                case Placement.RoadRule:
                    if (Map.IsWater(i) && !TouchesLandOrRoad(tx, ty)) { reason = "Build out from the shore or another road"; return false; }
                    break;
                case Placement.PumpRule:
                    if (!Map.IsWater(i)) { reason = "Pumps go on water"; return false; }
                    if (!TouchesLandOrRoad(tx, ty)) { reason = "Must touch the shore or a road"; return false; }
                    break;
                case Placement.PipeRule:
                    if (Map.IsWater(i) && !HasRoad(i)) { reason = "Pipes need land or a road"; return false; }
                    break;
            }
            if (def.NeedsDeposit != null && Array.IndexOf(def.NeedsDeposit, Map.Deposit[i]) >= 0) hasDeposit = true;
        }
        if (!hasDeposit)
        {
            reason = type == BType.ResinHarvester ? "Needs bio-resin flora underneath" : type == BType.Mine ? "Needs ore or bio-resin flora underneath" : type == BType.GeothermalPlant ? "Must be placed on a geothermal vent tile" : "Needs an ore deposit underneath";
            return false;
        }
        if (def.Placement == Placement.NearWater && !WaterNear(x, y, def.W, def.H, WellWaterRange))
        {
            reason = $"Must be within {WellWaterRange} tiles of water";
            return false;
        }
        return true;
    }

    private bool HasRoad(int i)
    {
        int id = BuildingAt[i] - 1;
        return id >= 0 && Buildings[id].Type == BType.Road;
    }

    private bool TouchesLandOrRoad(int x, int y)
    {
        int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
        for (int k = 0; k < 4; k++)
        {
            int nx = x + dx[k], ny = y + dy[k];
            if (!Map.InBounds(nx, ny)) continue;
            int n = Map.Idx(nx, ny);
            if (Map.IsLand(n) || HasRoad(n)) return true;
        }
        return false;
    }

    public bool WaterNear(int x, int y, int w, int h, int range)
    {
        for (int ty = y - range; ty < y + h + range; ty++)
        for (int tx = x - range; tx < x + w + range; tx++)
            if (Map.InBounds(tx, ty) && Map.IsWater(Map.Idx(tx, ty))) return true;
        return false;
    }

    /// <summary>Places a construction site. Haulers bring the materials, then builders work.</summary>
    public Building Place(BType type, int x, int y, bool plan = false)
    {
        // Farms are painted zones; placing one as a block paints a 3x3 vegetable field.
        if (BuildingDefs.Get(type).PaintedZone)
        {
            var tiles = new List<int>();
            for (int ty = y; ty < y + 3; ty++)
            for (int tx = x; tx < x + 3; tx++)
            {
                if (!CanFarmTile(tx, ty, out _)) return null;
                tiles.Add(Map.Idx(tx, ty));
            }
            return PlaceFarm(tiles, Crop.Vegetables, plan);
        }
        if (!CanPlace(type, x, y, out _)) return null;
        var b = AddBuilding(type, x, y, built: false);
        if (b.Def.Layer == BuildLayer.Main) ClearZonesUnder(b);
        if (plan)
        {
            b.Planned = true;
            b.Status = BuildingStatus.Planned;
        }
        _boardTimer = 0;
        return b;
    }

    // ------------------------------------------------------------------ painted farms

    /// <summary>Whether one tile can become farmland: fertile, free, inside the dome.</summary>
    public bool CanFarmTile(int tx, int ty, out string reason)
    {
        reason = null;
        if (!Map.InBounds(tx, ty)) { reason = "Off the map"; return false; }
        int i = Map.Idx(tx, ty);
        if (!Map.InDome[i]) { reason = "Outside the shield"; return false; }
        if (BuildingAt[i] != 0) { reason = "Space is taken"; return false; }
        if (!Map.IsLand(i)) { reason = "Not on land"; return false; }
        if (!Map.Fertile[i]) { reason = "Not fertile soil"; return false; }
        if (Map.Deposit[i] != Deposit.None) { reason = "Wild plants here: harvest them first (M)"; return false; }
        return true;
    }

    /// <summary>
    /// Builds a farm from painted tiles (any shape). Cost, build time, upkeep,
    /// workers and output bin all scale with the number of tiles.
    /// </summary>
    public Building PlaceFarm(IReadOnlyCollection<int> tiles, Crop crop, bool plan = false)
    {
        var valid = new List<int>();
        foreach (int i in tiles)
            if (CanFarmTile(i % Map.W, i / Map.W, out _) && !valid.Contains(i)) valid.Add(i);
        if (valid.Count == 0 || valid.Count > Crops.MaxTiles) return null;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (int i in valid)
        {
            int x = i % Map.W, y = i / Map.W;
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
        }
        var def = BuildingDefs.Get(BType.Farm);
        int area = valid.Count;
        var b = new Building
        {
            Id = Buildings.Count,
            Type = BType.Farm,
            Def = def,
            X = x0,
            Y = y0,
            W = x1 - x0 + 1,
            H = y1 - y0 + 1,
            Area = area,
            UnderConstruction = true,
            Hp = def.MaxHp * 0.25f,
            Crop = crop,
            BuildCost = new[] { new Cost(Res.Resin, Crops.Cost(area)) },
            BuildWork = Math.Max(4f, area * Crops.WorkSecondsPerTile),
            Capacity = Math.Max(20, area * Crops.BinPerTile),
            MaxWorkers = Crops.Workers(area),
            Status = plan ? BuildingStatus.Planned : BuildingStatus.WaitingForMaterials,
            Planned = plan,
        };
        b.DesiredWorkers = b.MaxWorkers;
        b.Mask = new bool[b.W * b.H];
        foreach (int i in valid)
        {
            b.Mask[(i / Map.W - y0) * b.W + (i % Map.W - x0)] = true;
            BuildingAt[i] = b.Id + 1;
        }
        Buildings.Add(b);
        BuildingsVersion++;
        _flowDirty = true;
        _boardTimer = 0;
        return b;
    }

    public void SetCrop(Building b, Crop crop)
    {
        if (b == null || b.Type != BType.Farm || b.Crop == crop) return;
        b.Crop = crop;
        // Whatever was in the ground is lost; the tilled field is replanted.
        if (b.FarmStage != FarmStage.Tilling) b.FarmStage = FarmStage.Planting;
        b.Progress = 0;
        b.StaffSum = b.StaffTime = b.WaterSum = 0;
        BuildingsVisualVersion++;
    }

    /// <summary>Farm work: grows the crop while staffed and fed bio-resin upkeep.</summary>
    /// <summary>
    /// Farm cycle: till (once), plant, grow for a day, harvest one big batch, replant.
    /// Field work goes at the speed of the workers present; the batch shrinks with how
    /// short-staffed the field was while it grew. Bio-resin upkeep (1 per food) is paid while it grows.
    /// </summary>
    private void FarmTick(Building b)
    {
        float staffing = b.MaxWorkers > 0 ? Math.Min(1f, b.WorkersPresent / (float)b.MaxWorkers) : 1f;
        bool growing = b.FarmStage == FarmStage.Growing;
        float upkeep = growing ? Crops.UpkeepPerDay(b.Area) / Day.DayLengthSeconds * Dt : 0f;
        float batch = Crops.Batch(b.Crop, b.Area) * FarmQuality(b) * IrrigationBonus(b);

        BuildingStatus status = BuildingStatus.Ok;
        if (b.Paused) status = BuildingStatus.Idle;
        else if (growing && b.Input[Res.Resin] < upkeep) status = BuildingStatus.MissingInput;
        else if (b.FarmStage == FarmStage.Harvesting && b.Store.Total() + b.StoreIncoming.Total() + batch > b.Capacity) status = BuildingStatus.OutputFull;
        else if (b.FarmStage != FarmStage.Growing && b.WorkersPresent <= 0) status = BuildingStatus.NoWorkers;
        SetStatus(b, status);
        if (status is BuildingStatus.Idle or BuildingStatus.MissingInput) return;

        b.Input[Res.Resin] -= upkeep;
        AddPollution(b, b.Def.Pollution * b.Area / 9f * Dt);
        if (status != BuildingStatus.Ok) return;

        if (b.FarmStage == FarmStage.Growing)
        {
            b.StaffSum += staffing * Dt;
            if (b.FluidNetwork >= 0) b.WaterSum += b.WaterSat * Dt;
            b.StaffTime += Dt;
            b.Progress += Dt / (Crops.GrowDays * Day.DayLengthSeconds);
            if (b.Progress < 1f) return;
            b.Progress = 0f;
            b.FarmStage = FarmStage.Harvesting;
            BuildingsVisualVersion++;
            return;
        }

        float perTile = b.FarmStage switch { FarmStage.Tilling => Crops.TillPerTile, FarmStage.Planting => Crops.PlantPerTile, _ => Crops.HarvestPerTile };
        b.Progress += Dt * b.WorkersPresent * CrewFactor(b) / (perTile * b.Area);
        if (b.Progress < 1f) return;
        b.Progress = 0f;
        switch (b.FarmStage)
        {
            case FarmStage.Tilling:
                b.FarmStage = FarmStage.Planting;
                break;
            case FarmStage.Planting:
                b.FarmStage = FarmStage.Growing;
                b.StaffSum = b.StaffTime = b.WaterSum = 0;
                break;
            case FarmStage.Harvesting:
                b.Store.Add(Crops.Output(b.Crop), batch);
                AddEvent(EventLevel.Good, $"{Crops.Name(b.Crop)} harvested: {batch:0} from a {b.Area}-tile field.", b.CenterX, b.CenterY);
                b.FarmStage = FarmStage.Planting;
                break;
        }
        BuildingsVisualVersion++;
    }

    /// <summary>
    /// Stable: while staffed, livestock eat grain and grow toward the weekly batch, which is
    /// always 3 meat per grain eaten. Short staff makes the whole thing run slower (both the
    /// eating and the week); with nobody there it stops. A worker mech counts as a full crew.
    /// </summary>
    private void StableTick(Building b)
    {
        if (b.Paused) { SetStatus(b, BuildingStatus.Idle); return; }
        float staffing = b.MaxWorkers > 0 ? Math.Min(1f, b.WorkersPresent / (float)b.MaxWorkers) : 1f;
        float speed = staffing * CrewFactor(b) * b.MechBoost;
        float day = Day.DayLengthSeconds;

        if (b.Progress < 1f)
        {
            if (speed <= 0) { SetStatus(b, BuildingStatus.NoWorkers); return; }
            float feed = Stables.GrainPerDay / day * Dt * speed;
            if (b.Input[Res.Grain] < feed) { SetStatus(b, BuildingStatus.MissingInput); return; }
            b.Input[Res.Grain] -= feed;
            b.FedGrain += feed;
            b.Progress = Math.Min(1f, b.Progress + Dt * speed / (Stables.CycleDays * day));
            AddPollution(b, b.Def.Pollution * speed * Dt);
            SetStatus(b, BuildingStatus.Ok);
            return;
        }
        float batch = StableBatch(b);
        if (b.Store.Total() + b.StoreIncoming.Total() + batch > b.Capacity) { SetStatus(b, BuildingStatus.OutputFull); return; }
        b.Store.Add(Res.Meat, batch);
        AddEvent(EventLevel.Good, $"Stable: {batch:0} meat ready from {b.FedGrain:0} grain.", b.CenterX, b.CenterY);
        b.Progress = 0;
        b.FedGrain = 0;
        b.StaffSum = b.StaffTime = b.WaterSum = 0;
        BuildingsVisualVersion++;
    }

    /// <summary>This week's meat: always 3 per grain eaten.</summary>
    public static float StableBatch(Building b) => Stables.MeatPerGrain * b.FedGrain;

    /// <summary>Share of a full batch the field will give: its average staffing while it grew.</summary>
    /// <summary>Extra yield on an irrigated field: up to +50%, by how much of the growing time it had water.</summary>
    public const float IrrigationYield = 0.5f;

    public float IrrigationBonus(Building b) =>
        !IsResearched(Techs.Irrigation) || b.StaffTime <= 0 ? 1f : 1f + IrrigationYield * Math.Clamp(b.WaterSum / b.StaffTime, 0f, 1f);

    public static float FarmQuality(Building b) =>
        b.StaffTime <= 0 ? 1f : Math.Max(Crops.MinQuality, b.StaffSum / b.StaffTime);

    /// <summary>Average work speed of the colonists working here (morale, hunger, exhaustion); 1 with nobody.</summary>
    public static float CrewFactor(Building b) => b.CrewCount > 0 ? b.CrewSum / b.CrewCount : 1f;

    /// <summary>Start Job order: turns plans in a tile rectangle into real construction sites.</summary>
    public int StartPlans(int x0, int y0, int x1, int y1)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        int n = 0;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Alive || !b.Planned) continue;
            if (b.X + b.W - 1 < x0 || b.X > x1 || b.Y + b.H - 1 < y0 || b.Y > y1) continue;
            b.Planned = false;
            b.Status = BuildingStatus.WaitingForMaterials;
            n++;
        }
        if (n > 0) { BuildingsVisualVersion++; _boardTimer = 0; _flowDirty = true; }
        return n;
    }

    public int StartAllPlans() => StartPlans(0, 0, Map.W - 1, Map.H - 1);

    public int PlanCount
    {
        get
        {
            int n = 0;
            foreach (var b in Buildings) if (b != null && b.Alive && b.Planned) n++;
            return n;
        }
    }

    /// <summary>Repair order on (or off) for every damaged building touching a tile rectangle.</summary>
    public int OrderRepair(int x0, int y0, int x1, int y1, bool on)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        int n = 0;
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational) continue;
            if (b.X + b.W - 1 < x0 || b.X > x1 || b.Y + b.H - 1 < y0 || b.Y > y1) continue;
            if (on && b.Hp >= b.Def.MaxHp - 0.5f) continue;
            SetRepairOrder(b, on);
            n++;
        }
        return n;
    }

    public void SetRepairOrder(Building b, bool on)
    {
        if (b == null || !b.Operational) return;
        if (on && b.Hp >= b.Def.MaxHp - 0.5f) return;
        if (b.RepairOrdered == on) return;
        b.RepairOrdered = on;
        if (!on && b.Repairing)
        {
            b.Repairing = false;
            b.RepairProgress = 0;
            ReturnMaterials(b);
        }
        BuildingsVisualVersion++;
        _boardTimer = 0;
    }

    /// <summary>
    /// Removes a building. Cancelling a site refunds everything delivered;
    /// deconstructing refunds half the cost. Refunds and anything stored inside
    /// go to the nearest warehouses with room.
    /// </summary>
    public void Deconstruct(Building b)
    {
        if (b != null && b.Alive && b.Type == BType.HarvestZone)
        {
            RemoveZoneTiles(b, b.X, b.Y, b.X + b.W - 1, b.Y + b.H - 1);
            return;
        }
        if (b == null || !b.Alive || !b.Def.Buildable) return;
        var refund = new Inventory();
        if (b.UnderConstruction) refund.AddAll(b.Materials);
        else
        {
            foreach (var c in b.BuildCost) refund.Add(c.Res, Math.Floor(c.Amount * 0.5));
            refund.AddAll(b.Materials);
        }
        refund.AddAll(b.Input);
        SpillBeltItems(b, refund);
        if (!b.Def.IsWarehouse) refund.AddAll(b.Store);
        refund[Res.Water] = 0;
        float cx = b.CenterX, cy = b.CenterY;
        RemoveBuilding(b);
        StoreNear(refund, cx, cy);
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
        var grid = GridFor(b.Def);
        if (grid != null)
        for (int ty = b.Y; ty < b.Y + b.H; ty++)
        for (int tx = b.X; tx < b.X + b.W; tx++)
        {
            int i = Map.Idx(tx, ty);
            if (grid[i] != b.Id + 1) continue;
            grid[i] = 0;
            if (b.Type == BType.Road && Map.Bridged[i])
            {
                Map.Bridged[i] = false;
                Map.DirtyTiles.Add(i);
                // A pipe on a removed bridge falls into the lake.
                if (PipeAt[i] > 0 && GetBuilding(PipeAt[i] - 1) is { } pipe) RemoveBuilding(pipe);
            }
        }
        if (b.Def.IsMechBay) RemoveMechOf(b);
        foreach (var m in Mechs)
            if (m.Alive && m.Assigned == b.Id) m.Assigned = -1;
        foreach (var m in Mechs)
            if (m.Alive && m.Job != null && (m.Job.Target == b.Id || (m.Job.Source == b.Id && m.Job.Stage == 0))) AbortJob(m);
        Buildings[b.Id] = null;
        foreach (var c in Colonists)
        {
            if (c.Workplace == b.Id) c.Workplace = -1;
            if (c.Bed == b.Id) c.Bed = -1;
            if (c.Patient == b.Id) c.Patient = -1;
            if (c.Job != null && (c.Job.Target == b.Id || (c.Job.Source == b.Id && c.Job.Stage == 0))) AbortJob(c);
        }
        BuildingsVersion++;
        _powerDirty = true;
        _flowDirty = true;
        _fluidDirty = true;
        _boardTimer = 0;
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

    /// <summary>Turns a construction site into a working building (its builder finished, or sandbox free build).</summary>
    private void FinishConstruction(Building b)
    {
        b.UnderConstruction = false;
        b.Materials.Clear();
        b.Hp = b.Def.MaxHp;
        b.Status = BuildingStatus.Ok;
        OnBuildingCompleted(b, announce: true);
        BuildingsVersion++;
        _powerDirty = _flowDirty = _fluidDirty = true;
        _assignTimer = 0;
    }

    private void FinishUpgrade(Building b)
    {
        b.UpgradePending = false;
        b.UpgradeProgress = 0;
        b.Materials.Clear();
        b.Level++;
        AddEvent(EventLevel.Good, $"{b.Def.Name} upgraded to level {b.Level}.", b.CenterX, b.CenterY);
        if (b.Def.IsMechBay) OnBayUpgraded(b);
    }

    private void OnBuildingCompleted(Building b, bool announce)
    {
        if (b.Type == BType.Road)
        {
            int i = Map.Idx(b.X, b.Y);
            if (Map.IsWater(i))
            {
                Map.Bridged[i] = true;
                Map.DirtyTiles.Add(i);
            }
        }
        if (announce && b.W * b.H > 1)
            AddEvent(EventLevel.Good, $"{b.Def.Name} finished.", b.CenterX, b.CenterY);
        if (b.Def.IsMechBay) OnBayCompleted(b);
    }

    // ------------------------------------------------------------------ upgrades, settings

    public Cost[] NextUpgradeCost(Building b) =>
        b?.Def.UpgradeCost == null || b.Level >= b.Def.MaxLevel ? null : b.Def.UpgradeCost[b.Level - 1];

    public bool CanUpgrade(Building b) => b != null && b.Operational && !b.UpgradePending && b.BayTask == BayTask.None && NextUpgradeCost(b) != null && (FreeBuild || IsResearched(UpgradeTechFor(b)));

    /// <summary>Orders an upgrade: haulers bring materials, then a colonist works on it.</summary>
    public void RequestUpgrade(Building b)
    {
        if (!CanUpgrade(b)) return;
        ReturnMaterials(b);
        b.Repairing = false;
        b.UpgradePending = true;
        b.UpgradeProgress = 0;
        BuildingsVisualVersion++;
        _boardTimer = 0;
    }

    public void CancelUpgrade(Building b)
    {
        if (b == null || !b.UpgradePending) return;
        b.UpgradePending = false;
        b.UpgradeProgress = 0;
        ReturnMaterials(b);
        BuildingsVisualVersion++;
    }

    /// <summary>Sends delivered materials back to storage and cancels deliveries on the way.</summary>
    private void ReturnMaterials(Building b)
    {
        foreach (var c in Colonists)
            if (c.Job != null && c.Job.Target == b.Id && (c.Job.Slot == Slot.Materials || c.Job.Kind != JobKind.Haul)) AbortJob(c);
        if (!b.Materials.IsEmpty)
        {
            var back = new Inventory();
            back.AddAll(b.Materials);
            b.Materials.Clear();
            StoreNear(back, b.CenterX, b.CenterY);
        }
    }

    public void SetRecipe(Building b, int index)
    {
        if (b?.Def.Recipes == null || index < 0 || index >= b.Def.Recipes.Length) return;
        if (b.Def.Recipes[index].MinLevel > b.Level) return;
        if (b.RecipeIndex == index) return;
        b.RecipeIndex = index;
        b.Progress = 0;
        // Inputs for the old recipe go back to storage.
        foreach (var c in Colonists)
            if (c.Job != null && c.Job.Target == b.Id && c.Job.Slot == Slot.Input) AbortJob(c);
        if (!b.Input.IsEmpty)
        {
            var back = new Inventory();
            back.AddAll(b.Input);
            b.Input.Clear();
            StoreNear(back, b.CenterX, b.CenterY);
        }
    }

    public void SetDesiredWorkers(Building b, int n)
    {
        if (b == null) return;
        b.DesiredWorkers = Math.Clamp(n, 0, b.MaxWorkers);
        _assignTimer = 0;
    }

    public void SetPaused(Building b, bool paused)
    {
        if (b == null) return;
        b.Paused = paused;
        _assignTimer = 0;
    }

    public void SetAccepts(Building b, Res r, bool accepts)
    {
        if (b == null || !b.Def.IsWarehouse || r == Res.Water) return;
        // Accepting an item gives it whatever space is still unallocated; refusing frees its space.
        SetLimit(b, r, accepts ? (b.Limit[(int)r] > 0 ? b.Limit[(int)r] : -1) : 0);
    }

    // ------------------------------------------------------------------ priorities & gather marks

    public void PaintPriority(int x0, int y0, int x1, int y1, int value)
    {
        value = Math.Clamp(value, 1, 10);
        ForRect(x0, y0, x1, y1, i => Priority[i] = (byte)value);
        MarksVersion++;
        _boardTimer = 0;
    }

    public void SetGatherMark(int x0, int y0, int x1, int y1, bool on)
    {
        ForRect(x0, y0, x1, y1, i => GatherMark[i] = on);
        MarksVersion++;
        _boardTimer = 0;
    }

    public void SetBuildingGather(Building b, bool on)
    {
        ForFootprint(b, i => GatherMark[i] = on);
        MarksVersion++;
        _boardTimer = 0;
    }

    public void SetBuildingPriority(Building b, int value)
    {
        value = Math.Clamp(value, 1, 10);
        ForFootprint(b, i => Priority[i] = (byte)value);
        MarksVersion++;
        _boardTimer = 0;
    }

    /// <summary>Calls f for every tile a building covers (respects painted-farm shapes).</summary>
    public void ForFootprint(Building b, Action<int> f)
    {
        for (int ty = b.Y; ty < b.Y + b.H; ty++)
        for (int tx = b.X; tx < b.X + b.W; tx++)
            if (b.Mask == null || b.Mask[(ty - b.Y) * b.W + (tx - b.X)]) f(Map.Idx(tx, ty));
    }

    private void ForRect(int x0, int y0, int x1, int y1, Action<int> f)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        for (int y = Math.Max(0, y0); y <= Math.Min(Map.H - 1, y1); y++)
        for (int x = Math.Max(0, x0); x <= Math.Min(Map.W - 1, x1); x++)
            f(Map.Idx(x, y));
    }

    /// <summary>A building's priority: the highest painted value under it.</summary>
    public int PriorityOf(Building b)
    {
        int p = 1;
        ForFootprint(b, i => p = Math.Max(p, Priority[i]));
        return p;
    }

    public bool IsGatherMarked(Building b)
    {
        bool marked = false;
        ForFootprint(b, i => marked |= GatherMark[i]);
        return marked;
    }

    // ------------------------------------------------------------------ power & pathing

    private void RebuildPower()
    {
        _powerDirty = false;
        Power.Rebuild(Buildings);
    }

    private int[] _solidAt;

    private void RecomputeFlow()
    {
        _flowDirty = false;
        _flowTimer = 1f;
        _flowTargets.Clear();
        var g = ShieldGenerator;
        if (g == null || !g.Alive) return;
        for (int ty = g.Y; ty < g.Y + g.H; ty++)
        for (int tx = g.X; tx < g.X + g.W; tx++)
            _flowTargets.Add(Map.Idx(tx, ty));
        // Aliens path around solid buildings only; floors (roads, fields, plans) cost nothing extra.
        if (_solidAt == null || _solidAt.Length != BuildingAt.Length) _solidAt = new int[BuildingAt.Length];
        for (int i = 0; i < BuildingAt.Length; i++)
        {
            int id = BuildingAt[i] - 1;
            _solidAt[i] = id >= 0 && Buildings[id] is { Alive: true } b && !b.IsFloor ? 1 : 0;
        }
        Flow.Compute(_flowTargets, _solidAt, ShieldOpen, ShieldDown);
    }

    /// <summary>kW a building wants this tick.</summary>
    private float PowerWanted(Building b)
    {
        if (b.Def.PowerUse <= 0 || !b.Operational || b.Paused) return 0;
        if (b.Def.IsTurret || b.Def.Beds > 0 || b.Type == BType.RadarTower) return b.Def.PowerUse;
        // Bays power their mech around the clock (and their workshop while it builds one).
        if (b.Def.IsMechBay) return MechOf(b) != null || b.BayTask == BayTask.Rebuild ? BayPower(b) : 0;
        if (b.Def.PumpRate > 0) return b.Status == BuildingStatus.Idle ? 0 : b.Def.PowerUse;
        if (b.Type == BType.Arc) return CurrentResearch != null ? b.Def.PowerUse : 0;
        // Production buildings draw only while they can work (automatic ones, like drills, need nobody there).
        return (b.WorkersPresent > 0 || b.MaxWorkers == 0) && b.Status is not (BuildingStatus.MissingInput or BuildingStatus.Depleted or BuildingStatus.OutputFull)
            ? b.Def.PowerUse
            : 0;
    }

    // ------------------------------------------------------------------ production

    private void UpdateBuildings()
    {
        // Index loop: removing a pile or zone can spawn a new pile mid-update.
        for (int k = 0, n = Buildings.Count; k < n; k++)
        {
            var b = Buildings[k];
            if (b == null || !b.Alive) continue;
            if (b.Planned) continue;
            if (b.UnderConstruction)
            {
                var st = HasAll(b.Materials, b.BuildCost) ? BuildingStatus.UnderConstruction : BuildingStatus.WaitingForMaterials;
                if (b.Status != st) { b.Status = st; BuildingsVisualVersion++; }
                continue;
            }

            // Repairs happen only when the player orders them (nothing heals by itself).
            if (b.RepairOrdered && !b.Repairing && !b.UpgradePending && b.BayTask == BayTask.None && b.Hp < b.Def.MaxHp - 0.5f && Time - b.LastDamagedTime > 3f)
            {
                b.Repairing = true;
                b.RepairProgress = 0;
                _boardTimer = 0;
            }

            if (b.Def.IsPad) { PadTick(b); continue; }

            bool onGrid = b.Def.PowerUse > 0 || b.Def.IsGenerator || b.Def.IsBattery;
            if (onGrid && b.Network < 0 && b.Def.Recipes == null && !b.Def.IsTurret)
            {
                SetStatus(b, BuildingStatus.NoPower);
                continue;
            }
            if (b.Def.BurnsFuel)
            {
                if (b.Status == BuildingStatus.Ok) AddPollution(b, b.Def.Pollution * Dt);
                continue;
            }
            if (b.Type == BType.Farm) { FarmTick(b); continue; }
            if (b.Type == BType.Stable) { StableTick(b); continue; }
            if (b.Def.IsPile) { PileTick(b); continue; }
            if (b.Type == BType.HarvestZone) { ZoneTick(b); continue; }
            if (b.Type == BType.Arc) { ArcTick(b); continue; }
            if (b.Type == BType.LaunchPad) { PadTick(b); continue; }
            if (b.Def.IsMechBay) { BayTick(b); continue; }
            if (b.Def.PatientBeds > 0) { InfirmaryTick(b); continue; }
            if (b.Def.Recipes == null) continue;
            ProduceTick(b);
        }
    }

    private void SetStatus(Building b, BuildingStatus s)
    {
        if (b.Status == s) return;
        b.Status = s;
        BuildingsVisualVersion++;
    }

    private void ProduceTick(Building b)
    {
        var def = b.Def;
        var recipe = b.CurrentRecipe;
        BuildingStatus status = BuildingStatus.Ok;

        float staffing = b.MaxWorkers > 0 ? Math.Min(1f, b.WorkersPresent / (float)b.MaxWorkers) : 1f;
        float power = 1f;
        if (def.PowerUse > 0) power = b.Network >= 0 ? b.PowerSatisfaction : 0f;

        int outAmount = 0;
        foreach (var o in recipe.Out) outAmount += o.Amount;
        if (def.NeedsDeposit != null) outAmount = 1;

        if (b.Paused) status = BuildingStatus.Idle;
        else if (b.Store.Total() + b.StoreIncoming.Total() + outAmount > b.Capacity) status = BuildingStatus.OutputFull;
        else if (staffing <= 0) status = BuildingStatus.NoWorkers;
        else if (def.PowerUse > 0 && b.Network < 0) status = BuildingStatus.NoPower;
        else if (power <= 0.01f) status = BuildingStatus.NoPower;

        if (def.NeedsDeposit != null && FindDepositTile(b) < 0) status = BuildingStatus.Depleted;

        // Recipes with inputs load them from the input slot at the start of each cycle.
        if (status == BuildingStatus.Ok && b.Progress <= 0f && recipe.In.Length > 0)
        {
            if (!HasAll(b.Input, recipe.In)) status = BuildingStatus.MissingInput;
            else
            {
                foreach (var c in recipe.In) b.Input[c.Res] -= c.Amount;
                b.Progress = 0.0001f;
            }
        }

        if (status == BuildingStatus.Ok && power < 0.99f) status = BuildingStatus.LowPower;
        SetStatus(b, status);
        if (status != BuildingStatus.Ok && status != BuildingStatus.LowPower) return;

        float rate = staffing * power * b.SpeedMultiplier * b.MechBoost * CrewFactor(b);
        b.Progress += Dt * rate / recipe.Time;
        AddPollution(b, def.Pollution * rate * Dt);
        if (b.Progress < 1f) return;
        b.Progress = 0f;

        if (def.NeedsDeposit != null)
        {
            int tile = FindDepositTile(b);
            if (tile >= 0)
            {
                var kind = Map.Deposit[tile];
                int got = Map.TakeFromDeposit(tile, 1);
                b.Store.Add(DepositToRes(kind), got);
            }
        }
        foreach (var o in recipe.Out) b.Store.Add(o.Res, o.Amount);
        if (b.Capacity > 0 && b.Store.Total() > b.Capacity)
            b.Store[recipe.Out.Length > 0 ? recipe.Out[0].Res : Res.Stone] -= b.Store.Total() - b.Capacity;
        BuildingsVisualVersion++;
    }

    public static bool HasAll(Inventory inv, Cost[] costs)
    {
        if (costs == null) return true;
        foreach (var c in costs)
            if (inv[c.Res] + 1e-6 < c.Amount) return false;
        return true;
    }

    private int FindDepositTile(Building b)
    {
        for (int ty = b.Y; ty < b.Y + b.H; ty++)
        for (int tx = b.X; tx < b.X + b.W; tx++)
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
        Deposit.WildGrain => Res.Grain,
        Deposit.WildFruit => Res.Fruit,
        Deposit.WildVeg => Res.Vegetables,
        _ => Res.Resin,
    };

    /// <summary>Deposits under a building's footprint, for the info panel.</summary>
    public (Deposit kind, long amount) DepositUnder(Building b)
    {
        if (b.Def.NeedsDeposit == null) return (Deposit.None, 0);
        long total = 0;
        Deposit kind = Deposit.None;
        for (int ty = b.Y; ty < b.Y + b.H; ty++)
        for (int tx = b.X; tx < b.X + b.W; tx++)
        {
            int i = Map.Idx(tx, ty);
            if (Map.Deposit[i] == Deposit.None || Array.IndexOf(b.Def.NeedsDeposit, Map.Deposit[i]) < 0) continue;
            if (kind == Deposit.None) kind = Map.Deposit[i];
            total += Map.Amount[i];
        }
        return (kind, total);
    }

    // ------------------------------------------------------------------ beds & workplaces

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
        BType.WorkerBay or BType.BattleBay => 1,
        BType.Farm => 1,
        BType.Lander => 2,
        BType.Warehouse => 2,
        BType.ResinHarvester => 3,
        BType.Mine => 4,
        BType.Smelter => 5,
        _ => 6,
    };

    /// <summary>
    /// Fills workplaces (production, wells, warehouse workers). The crew
    /// reserve stays free for construction, deliveries, gathering and repairs.
    /// </summary>
    private void AssignWorkplaces()
    {
        var available = new List<Colonist>();
        foreach (var c in Colonists)
            if (c.Alive && !c.Drafted) available.Add(c);

        int reserve = Math.Min(Crew, available.Count);
        int budget = available.Count - reserve;

        var workplaces = new List<Building>();
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.MaxWorkers > 0) workplaces.Add(b);
        workplaces.Sort((a, b) =>
        {
            int pa = PriorityOf(a), pb = PriorityOf(b);
            if (pa != pb) return pb.CompareTo(pa);
            return WorkPriority(a.Type) != WorkPriority(b.Type)
                ? WorkPriority(a.Type).CompareTo(WorkPriority(b.Type))
                : a.Id.CompareTo(b.Id);
        });

        // Worker mechs assigned to a building stand in for 10 colonists each.
        var mechCrew = new Dictionary<int, int>();
        foreach (var m in Mechs)
            if (m.Alive && m.Kind == MechKind.Worker && m.Assigned >= 0)
                mechCrew[m.Assigned] = (mechCrew.TryGetValue(m.Assigned, out int mc) ? mc : 0) + MechWorkEquivalent;

        // How many workers each workplace should get (one each first, then fill up).
        var target = new Dictionary<int, int>();
        foreach (var w in workplaces) target[w.Id] = 0;
        for (int pass = 0; pass < 2 && budget > 0; pass++)
        {
            foreach (var w in workplaces)
            {
                int want = w.Paused ? 0 : w.DesiredWorkers;
                // A bay fed by a belt needs no one to carry its spare parts.
                if (w.Def.IsMechBay && IsBeltFed(w)) want = 0;
                if (mechCrew.TryGetValue(w.Id, out int byMechs)) want = Math.Max(0, want - byMechs);
                if (pass == 0) want = Math.Min(want, 1);
                int add = Math.Min(want - target[w.Id], budget);
                if (add <= 0) continue;
                target[w.Id] += add;
                budget -= add;
            }
        }

        // Drop extra workers; keep existing ones where possible so people don't shuffle around.
        var count = new Dictionary<int, int>();
        foreach (var c in available)
        {
            if (c.Workplace < 0) continue;
            if (!target.TryGetValue(c.Workplace, out int t)) { LeaveWorkplace(c); continue; }
            count.TryGetValue(c.Workplace, out int n);
            if (n >= t) { LeaveWorkplace(c); continue; }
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
                    if (c.Workplace >= 0 || c.CarryAmount > 0) continue;
                    float d = Dist2(c.X, c.Y, w.CenterX, w.CenterY);
                    if (d < bestD) { bestD = d; best = c; }
                }
                if (best == null) break;
                AbortJob(best);
                best.Workplace = w.Id;
                need--;
            }
        }
    }

    private void LeaveWorkplace(Colonist c)
    {
        c.Workplace = -1;
        if (c.Job != null && c.Job.Gather) AbortJob(c);
    }

    public int WorkersAssigned(Building b)
    {
        int n = 0;
        foreach (var c in Colonists) if (c.Workplace == b.Id) n++;
        return n;
    }

    public int WorkersOnSite(Building b)
    {
        int n = 0;
        foreach (var c in Colonists)
            if (c.Job != null && c.Job.Target == b.Id && c.Job.Kind is JobKind.Build or JobKind.Upgrade or JobKind.Repair) n++;
        return n;
    }
}
