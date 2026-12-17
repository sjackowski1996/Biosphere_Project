using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Biosphere.Sim;

/// <summary>
/// Save games: the whole simulation written to a binary stream and read back.
/// A loaded game carries on exactly as the saved one would have (SimCheck
/// checks this tick for tick). The map is stored in full, so old saves keep
/// working even if map generation changes later.
///
/// Adding state: write it at the end of <see cref="WriteState"/>, read it at the
/// end of <see cref="ReadState"/> behind <c>if (version >= N)</c>, and bump
/// <see cref="SaveVersion"/>. Lists of items are stored with their length, so
/// new resources or building types added at the end of their enums are safe.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>Format version of the simulation body. Bump when the layout changes.</summary>
    public const int SaveVersion = 10;

    public void WriteState(BinaryWriter w)
    {
        w.Write(SaveVersion);

        // ---- settings and map
        WriteSettings(w, Settings);
        WriteMap(w, Map);

        // ---- clock, counters, flags
        w.Write(Day.Day);
        w.Write(Day.TimeOfDay);
        w.Write(Day.DayLengthSeconds);
        w.Write(TickCount);
        w.Write(Time);
        w.Write(Pollution);
        w.Write(AliensKilled);
        w.Write(Crew);
        WriteString(w, GameOverReason);
        w.Write(ShieldOpen);
        w.Write(NextRaidSize);
        w.Write(_powerDirty);
        w.Write(_flowDirty);
        w.Write(_fluidDirty);
        w.Write(_flowTimer);
        w.Write(_assignTimer);
        w.Write(_boardTimer);
        w.Write((int)_lastPhase);
        w.Write(_nextColonistId);
        w.Write(_nextAlienId);
        w.Write(_rng.State);
        w.Write(_lastSupplyWarning);
        w.Write(_lastFullWarning);

        // ---- tile layers
        WriteInts(w, BuildingAt);
        WriteInts(w, PipeAt);
        WriteInts(w, ZoneAt);
        w.Write(Priority.Length);
        w.Write(Priority);
        WriteBools(w, GatherMark);
        WriteBools(w, Forbidden);
        WriteInts(w, Flow.Dist);

        // ---- buildings (index = id, null when removed)
        w.Write(Buildings.Count);
        foreach (var b in Buildings)
        {
            w.Write(b != null);
            if (b != null) WriteBuilding(w, b);
        }
        w.Write(ShieldGenerator?.Id ?? -1);
        w.Write(Lander?.Id ?? -1);

        // ---- colonists and aliens
        w.Write(Colonists.Count);
        foreach (var c in Colonists) WriteColonist(w, c);
        w.Write(Aliens.Count);
        foreach (var a in Aliens) WriteAlien(w, a);

        // ---- raid in progress
        w.Write(_raidTotal);
        w.Write(_raidSpawned);
        w.Write(_raidBrutes);
        w.Write(_raidWaves);
        w.Write(_raidWave);
        w.Write(RaidLeftToSpawn);

        // ---- job board (rebuilt twice a second, but colonists take from it in between)
        w.Write(_offers.Count);
        foreach (var o in _offers)
        {
            w.Write((int)o.Kind);
            w.Write(o.Target);
            w.Write((int)o.Res);
            w.Write(o.Amount);
            w.Write((int)o.Slot);
            w.Write(o.Priority);
            w.Write(o.Gather);
            w.Write(o.Marked);
            w.Write(o.Restock);
            w.Write(o.X);
            w.Write(o.Y);
        }

        // ---- research
        var done = _researched.OrderBy(s => s, StringComparer.Ordinal).ToList();
        w.Write(done.Count);
        foreach (string id in done) w.Write(id);
        var progress = _techProgress.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        w.Write(progress.Count);
        foreach (var kv in progress) { w.Write(kv.Key); w.Write(kv.Value); }
        WriteString(w, CurrentResearch);
        w.Write(_arcTimer);

        // ---- Earth
        w.Write(Reputation);
        w.Write(QuotasMet);
        w.Write(QuotasMissed);
        w.Write(ShieldDown);
        w.Write(ShutoffScheduled);
        w.Write(_nextQuotaTime);
        w.Write(_nextOfferId);
        w.Write(CurrentQuota != null);
        if (CurrentQuota != null)
        {
            w.Write(CurrentQuota.Number);
            w.Write(CurrentQuota.IssuedTime);
            w.Write(CurrentQuota.DueTime);
            WriteLines(w, CurrentQuota.Lines);
        }
        w.Write(Offers.Count);
        foreach (var o in Offers)
        {
            w.Write(o.Id);
            WriteString(w, o.Title);
            WriteString(w, o.Pitch);
            WriteLines(w, o.Lines);
            w.Write((int)o.RewardKind);
            w.Write(o.RewardItems.Count);
            foreach (var c in o.RewardItems) { w.Write((int)c.Res); w.Write(c.Amount); }
            w.Write(o.RewardColonists);
            w.Write(o.ExpiresTime);
            w.Write(o.Accepted);
        }

        // ---- message log
        w.Write(Events.Count);
        foreach (var e in Events)
        {
            w.Write(e.Time);
            w.Write((int)e.Level);
            w.Write(e.Text ?? "");
            w.Write(e.X);
            w.Write(e.Y);
        }

        // ---- last tick's grid and job numbers, so a paused, freshly loaded game shows them
        w.Write(Power.Networks.Count);
        foreach (var n in Power.Networks)
        {
            w.Write(n.Generation); w.Write(n.Capacity); w.Write(n.Demand);
            w.Write(n.Stored); w.Write(n.StorageCapacity); w.Write(n.Satisfaction);
        }
        w.Write(OpenDeliveries);
        w.Write(OpenGathers);

        // ---- version 2: mechs and their bays
        WriteMechState(w);

        // ---- version 3: daily history and per-item warehouse limits
        WriteHistory(w);

        // ---- version 4: conveyors (facing, filters, items on belts)
        WriteBeltState(w);

        // ---- version 5: smart splitter rules
        WriteSplitRules(w);

        // ---- version 6: tier 2 (rifles, infirmary cots, irrigation, mines) and the run
        WritePrototypeState(w);
        WriteFineTuneState(w);
        WriteNeedsState(w);
        // ---- version 9: research queue, quota payouts
        WriteQueueAndPayouts(w);
    }

    private void WriteMechState(BinaryWriter w)
    {
        int bays = 0;
        foreach (var b in Buildings) if (b != null) bays++;
        w.Write(bays);
        foreach (var b in Buildings)
        {
            if (b == null) continue;
            w.Write(b.Id);
            w.Write((int)b.BayTask);
            w.Write(b.BayTaskProgress);
            w.Write((int)b.RefitWeapon);
            w.Write((int)b.RefitModule);
            w.Write((int)b.UpgradeWeapon);
            w.Write((int)b.UpgradeModule);
            w.Write(b.MechsPresent);
            w.Write(b.MechBoost);
        }
        w.Write(_nextMechId);
        w.Write(Mechs.Count);
        foreach (var m in Mechs)
        {
            w.Write(m.Id);
            w.Write(m.Name ?? "");
            w.Write((int)m.Kind);
            w.Write(m.Bay);
            w.Write(m.Level);
            w.Write(m.Alive);
            w.Write(m.X); w.Write(m.Y); w.Write(m.PrevX); w.Write(m.PrevY);
            w.Write(m.Hp); w.Write(m.MaxHp);
            w.Write((int)m.State);
            w.Write(m.Activity ?? "");
            WriteString(w, m.Down);
            w.Write(m.Docked);
            w.Write(m.PilotId);
            w.Write(m.StandDown);
            w.Write(m.Assigned);
            w.Write(m.HasGuard);
            w.Write(m.GuardX); w.Write(m.GuardY);
            w.Write((int)m.Weapon);
            w.Write((int)m.Module);
            w.Write(m.RepairProgress);
            WriteJob(w, m.Job);
            w.Write((int)m.CarryRes);
            w.Write(m.CarryAmount);
            w.Write(m.JobSearchTimer);
            w.Write(m.HarvestTile);
            w.Write(m.HarvestProgress);
            w.Write(m.HasOrder);
            w.Write(m.OrderX); w.Write(m.OrderY);
            w.Write(m.AttackCooldown);
            w.Write(m.TargetAlien);
            w.Write(m.Path.Count);
            foreach (int p in m.Path) w.Write(p);
            w.Write(m.PathIndex);
            w.Write(m.PathGoal);
            w.Write(m.RepathTimer);
        }
    }

    private void ReadMechState(BinaryReader r)
    {
        int bays = r.ReadInt32();
        for (int i = 0; i < bays; i++)
        {
            var b = GetBuilding(r.ReadInt32());
            var task = (BayTask)r.ReadInt32();
            float progress = r.ReadSingle();
            var rw = (MechWeapon)r.ReadInt32();
            var rm = (MechModule)r.ReadInt32();
            var uw = (MechWeapon)r.ReadInt32();
            var um = (MechModule)r.ReadInt32();
            int present = r.ReadInt32();
            float boost = r.ReadSingle();
            if (b == null) continue;
            b.BayTask = task; b.BayTaskProgress = progress;
            b.RefitWeapon = rw; b.RefitModule = rm;
            b.UpgradeWeapon = uw; b.UpgradeModule = um;
            b.MechsPresent = present; b.MechBoost = boost;
        }
        _nextMechId = r.ReadInt32();
        int nm = r.ReadInt32();
        for (int i = 0; i < nm; i++)
        {
            var m = new Mech
            {
                Id = r.ReadInt32(),
                Name = r.ReadString(),
                Kind = (MechKind)r.ReadInt32(),
                Bay = r.ReadInt32(),
                Level = r.ReadInt32(),
                Alive = r.ReadBoolean(),
                X = r.ReadSingle(), Y = r.ReadSingle(), PrevX = r.ReadSingle(), PrevY = r.ReadSingle(),
                Hp = r.ReadSingle(), MaxHp = r.ReadSingle(),
                State = (ColonistState)r.ReadInt32(),
                Activity = r.ReadString(),
                Down = ReadString(r),
                Docked = r.ReadBoolean(),
                PilotId = r.ReadInt32(),
                StandDown = r.ReadBoolean(),
                Assigned = r.ReadInt32(),
                HasGuard = r.ReadBoolean(),
                GuardX = r.ReadSingle(), GuardY = r.ReadSingle(),
                Weapon = (MechWeapon)r.ReadInt32(),
                Module = (MechModule)r.ReadInt32(),
                RepairProgress = r.ReadSingle(),
            };
            m.Job = ReadJob(r);
            m.CarryRes = (Res)r.ReadInt32();
            m.CarryAmount = r.ReadInt32();
            m.JobSearchTimer = r.ReadSingle();
            m.HarvestTile = r.ReadInt32();
            m.HarvestProgress = r.ReadSingle();
            m.HasOrder = r.ReadBoolean();
            m.OrderX = r.ReadSingle(); m.OrderY = r.ReadSingle();
            m.AttackCooldown = r.ReadSingle();
            m.TargetAlien = r.ReadInt32();
            int np = r.ReadInt32();
            for (int k = 0; k < np; k++) m.Path.Add(r.ReadInt32());
            m.PathIndex = r.ReadInt32();
            m.PathGoal = r.ReadInt32();
            m.RepathTimer = r.ReadSingle();
            Mechs.Add(m);
        }
    }

    private static void WriteJob(BinaryWriter w, Job j)
    {
        w.Write(j != null);
        if (j == null) return;
        w.Write((int)j.Kind);
        w.Write(j.Target);
        w.Write(j.Source);
        w.Write((int)j.Res);
        w.Write(j.Amount);
        w.Write((int)j.Slot);
        w.Write(j.Stage);
        w.Write(j.Priority);
        w.Write(j.Gather);
    }

    private static Job ReadJob(BinaryReader r)
    {
        if (!r.ReadBoolean()) return null;
        return new Job
        {
            Kind = (JobKind)r.ReadInt32(),
            Target = r.ReadInt32(),
            Source = r.ReadInt32(),
            Res = (Res)r.ReadInt32(),
            Amount = r.ReadInt32(),
            Slot = (Slot)r.ReadInt32(),
            Stage = r.ReadInt32(),
            Priority = r.ReadInt32(),
            Gather = r.ReadBoolean(),
        };
    }

    /// <summary>Reads a simulation written by <see cref="WriteState"/>. Throws <see cref="InvalidDataException"/> on a bad or newer file.</summary>
    public static Simulation ReadState(BinaryReader r)
    {
        int version = r.ReadInt32();
        if (version < 1 || version > SaveVersion)
            throw new InvalidDataException(version > SaveVersion
                ? "This save was made by a newer version of the game."
                : "This save file is damaged.");

        var settings = ReadSettings(r);
        var map = ReadMap(r);
        var sim = new Simulation(settings, map);
        sim.ReadBody(r, version);
        return sim;
    }

    private void ReadBody(BinaryReader r, int version)
    {
        Day.Day = r.ReadInt32();
        Day.TimeOfDay = r.ReadSingle();
        Day.DayLengthSeconds = r.ReadSingle();
        TickCount = r.ReadInt64();
        Time = r.ReadSingle();
        Pollution = r.ReadSingle();
        AliensKilled = r.ReadInt32();
        Crew = r.ReadInt32();
        GameOverReason = ReadString(r);
        ShieldOpen = r.ReadBoolean();
        NextRaidSize = r.ReadInt32();
        _powerDirty = r.ReadBoolean();
        _flowDirty = r.ReadBoolean();
        _fluidDirty = r.ReadBoolean();
        _flowTimer = r.ReadSingle();
        _assignTimer = r.ReadSingle();
        _boardTimer = r.ReadSingle();
        _lastPhase = (DayPhase)r.ReadInt32();
        _nextColonistId = r.ReadInt32();
        _nextAlienId = r.ReadInt32();
        _rng.State = r.ReadUInt64();
        _lastSupplyWarning = r.ReadSingle();
        _lastFullWarning = r.ReadSingle();

        ReadInts(r, BuildingAt);
        ReadInts(r, PipeAt);
        ReadInts(r, ZoneAt);
        int pn = r.ReadInt32();
        var pr = r.ReadBytes(pn);
        Array.Copy(pr, Priority, Math.Min(pn, Priority.Length));
        ReadBools(r, GatherMark);
        ReadBools(r, Forbidden);
        ReadInts(r, Flow.Dist);

        int nb = r.ReadInt32();
        for (int i = 0; i < nb; i++)
            Buildings.Add(r.ReadBoolean() ? ReadBuilding(r) : null);
        ShieldGenerator = GetBuilding(r.ReadInt32());
        Lander = GetBuilding(r.ReadInt32());

        int nc = r.ReadInt32();
        for (int i = 0; i < nc; i++) Colonists.Add(ReadColonist(r));
        int na = r.ReadInt32();
        for (int i = 0; i < na; i++) Aliens.Add(ReadAlien(r));

        _raidTotal = r.ReadInt32();
        _raidSpawned = r.ReadInt32();
        _raidBrutes = r.ReadInt32();
        _raidWaves = r.ReadInt32();
        _raidWave = r.ReadInt32();
        RaidLeftToSpawn = r.ReadInt32();

        int no = r.ReadInt32();
        for (int i = 0; i < no; i++)
        {
            _offers.Add(new Offer
            {
                Kind = (JobKind)r.ReadInt32(),
                Target = r.ReadInt32(),
                Res = (Res)r.ReadInt32(),
                Amount = r.ReadInt32(),
                Slot = (Slot)r.ReadInt32(),
                Priority = r.ReadInt32(),
                Gather = r.ReadBoolean(),
                Marked = r.ReadBoolean(),
                Restock = r.ReadBoolean(),
                X = r.ReadSingle(),
                Y = r.ReadSingle(),
            });
        }

        int nd = r.ReadInt32();
        for (int i = 0; i < nd; i++) _researched.Add(r.ReadString());
        int np = r.ReadInt32();
        for (int i = 0; i < np; i++) { string k = r.ReadString(); _techProgress[k] = r.ReadInt32(); }
        CurrentResearch = ReadString(r);
        _arcTimer = r.ReadSingle();

        Reputation = r.ReadSingle();
        QuotasMet = r.ReadInt32();
        QuotasMissed = r.ReadInt32();
        ShieldDown = r.ReadBoolean();
        ShutoffScheduled = r.ReadBoolean();
        _nextQuotaTime = r.ReadSingle();
        _nextOfferId = r.ReadInt32();
        if (r.ReadBoolean())
        {
            var q = new Quota { Number = r.ReadInt32(), IssuedTime = r.ReadSingle(), DueTime = r.ReadSingle() };
            ReadLines(r, q.Lines);
            CurrentQuota = q;
        }
        int nOffers = r.ReadInt32();
        for (int i = 0; i < nOffers; i++)
        {
            var o = new SpecialOffer { Id = r.ReadInt32(), Title = ReadString(r), Pitch = ReadString(r) };
            ReadLines(r, o.Lines);
            o.RewardKind = (OfferReward)r.ReadInt32();
            int ni = r.ReadInt32();
            for (int k = 0; k < ni; k++) o.RewardItems.Add(new Cost((Res)r.ReadInt32(), r.ReadInt32()));
            o.RewardColonists = r.ReadInt32();
            o.ExpiresTime = r.ReadSingle();
            o.Accepted = r.ReadBoolean();
            Offers.Add(o);
        }

        int ne = r.ReadInt32();
        for (int i = 0; i < ne; i++)
            Events.Add(new GameEvent(r.ReadSingle(), (EventLevel)r.ReadInt32(), r.ReadString(), r.ReadSingle(), r.ReadSingle()));

        // Derived state: networks and storage totals are pure functions of the buildings.
        RebuildPower();
        RebuildFluids();
        int nn = r.ReadInt32();
        for (int i = 0; i < nn; i++)
        {
            float gen = r.ReadSingle(), cap = r.ReadSingle(), dem = r.ReadSingle(), sto = r.ReadSingle(), stoCap = r.ReadSingle(), sat = r.ReadSingle();
            if (i >= Power.Networks.Count) continue;
            var n = Power.Networks[i];
            n.Generation = gen; n.Capacity = cap; n.Demand = dem; n.Stored = sto; n.StorageCapacity = stoCap; n.Satisfaction = sat;
        }
        OpenDeliveries = r.ReadInt32();
        OpenGathers = r.ReadInt32();
        if (version >= 2) ReadMechState(r);
        if (version >= 3) ReadHistory(r);
        else HistoryDay = Day.Day;
        if (version >= 4) ReadBeltState(r);
        else CollectWarehouses();
        if (version >= 5) ReadSplitRules(r);
        else if (version == 4) UpgradeVersion4Conveyors();
        if (version >= 6) ReadPrototypeState(r);
        if (version >= 7) ReadFineTuneState(r);
        else UpgradeVersion6Save();
        if (version >= 8) ReadNeedsState(r);
        else UpgradeVersion7Needs();
        if (version >= 9) ReadQueueAndPayouts(r);
        else UpgradeVersion8Earth();
        if (version < 10) { UpgradeVersion9Lander(); MigrateWarehouseAllocations(); }
        UpdateStock();
        ResetHoldings();
        BuildingsVersion++;
        BuildingsVisualVersion++;
        MarksVersion++;
    }

    // ------------------------------------------------------------------ settings

    private static void WriteSettings(BinaryWriter w, MapSettings s)
    {
        w.Write(s.Seed ?? "");
        w.Write((int)s.Difficulty);
        w.Write(MapSettings.SliderDefs.Count);
        foreach (var def in MapSettings.SliderDefs)
        {
            w.Write(def.Key);
            w.Write(def.Get(s));
        }
    }

    private static MapSettings ReadSettings(BinaryReader r)
    {
        var s = new MapSettings { Seed = r.ReadString(), Difficulty = (Difficulty)r.ReadInt32() };
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            string key = r.ReadString();
            float v = r.ReadSingle();
            MapSettings.SliderDefs.Find(d => d.Key == key)?.Set(s, v);
        }
        return s;
    }

    // ------------------------------------------------------------------ map

    private static void WriteMap(BinaryWriter w, WorldMap m)
    {
        w.Write(m.W);
        w.Write(m.H);
        w.Write(m.Seed);
        w.Write(m.CenterX);
        w.Write(m.CenterY);
        w.Write(m.DomeRadius);
        int n = m.Count;
        for (int i = 0; i < n; i++) w.Write((byte)m.Terrain[i]);
        for (int i = 0; i < n; i++) w.Write((byte)m.Deposit[i]);
        WriteInts(w, m.Amount);
        WriteBools(w, m.InDome);
        w.Write(m.Ring);
        WriteBools(w, m.Bridged);
        WriteBools(w, m.Fertile);
        w.Write(m.Hives.Count);
        foreach (var h in m.Hives) { w.Write(h.X); w.Write(h.Y); }
        w.Write(m.WeakSpots.Count);
        foreach (var ws in m.WeakSpots)
        {
            w.Write(ws.Index);
            w.Write(ws.Angle);
            w.Write(ws.CenterX);
            w.Write(ws.CenterY);
            w.Write(ws.Tiles.Count);
            foreach (int t in ws.Tiles) w.Write(t);
        }
    }

    private static WorldMap ReadMap(BinaryReader r)
    {
        int width = r.ReadInt32(), height = r.ReadInt32();
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096) throw new InvalidDataException("This save file is damaged.");
        var m = new WorldMap(width, height)
        {
            Seed = r.ReadUInt64(),
            CenterX = r.ReadSingle(),
            CenterY = r.ReadSingle(),
            DomeRadius = r.ReadSingle(),
        };
        int n = m.Count;
        var terrain = r.ReadBytes(n);
        for (int i = 0; i < n; i++) m.Terrain[i] = (Terrain)terrain[i];
        var deposit = r.ReadBytes(n);
        for (int i = 0; i < n; i++) m.Deposit[i] = (Deposit)deposit[i];
        ReadInts(r, m.Amount);
        ReadBools(r, m.InDome);
        Array.Copy(r.ReadBytes(n), m.Ring, n);
        ReadBools(r, m.Bridged);
        ReadBools(r, m.Fertile);
        int nh = r.ReadInt32();
        for (int i = 0; i < nh; i++) m.Hives.Add(new Hive(r.ReadInt32(), r.ReadInt32()));
        int nw = r.ReadInt32();
        for (int i = 0; i < nw; i++)
        {
            var ws = new WeakSpot { Index = r.ReadInt32(), Angle = r.ReadSingle(), CenterX = r.ReadSingle(), CenterY = r.ReadSingle() };
            int nt = r.ReadInt32();
            for (int k = 0; k < nt; k++) ws.Tiles.Add(r.ReadInt32());
            m.WeakSpots.Add(ws);
        }
        return m;
    }

    // ------------------------------------------------------------------ entities

    private static void WriteBuilding(BinaryWriter w, Building b)
    {
        w.Write(b.Id);
        w.Write((int)b.Type);
        w.Write(b.X);
        w.Write(b.Y);
        w.Write(b.W);
        w.Write(b.H);
        w.Write(b.Mask != null);
        if (b.Mask != null) WriteBools(w, b.Mask);
        w.Write(b.Area);
        WriteCosts(w, b.BuildCost);
        w.Write(b.BuildWork);
        w.Write(b.Capacity);
        w.Write(b.MaxWorkers);
        w.Write((int)b.Crop);
        w.Write(b.Hp);
        w.Write(b.Alive);
        w.Write(b.UnderConstruction);
        w.Write(b.Planned);
        w.Write(b.BuildProgress);
        w.Write(b.Level);
        w.Write(b.DesiredWorkers);
        w.Write(b.WorkersPresent);
        w.Write(b.RecipeIndex);
        w.Write(b.Progress);
        w.Write((int)b.FarmStage);
        w.Write(b.StaffSum);
        w.Write(b.StaffTime);
        w.Write((int)b.Status);
        w.Write(b.Paused);
        w.Write(b.Network);
        w.Write(b.PowerSatisfaction);
        w.Write(b.FuelSeconds);
        w.Write(b.Stored);
        w.Write(b.TurretCooldown);
        w.Write(b.LastDamagedTime);
        WriteInventory(w, b.Store);
        WriteInventory(w, b.Reserved);
        WriteInventory(w, b.StoreIncoming);
        WriteInventory(w, b.Materials);
        WriteInventory(w, b.MaterialsIncoming);
        WriteInventory(w, b.Input);
        WriteInventory(w, b.InputIncoming);
        WriteBools(w, b.Accepts);
        w.Write(b.UpgradePending);
        w.Write(b.UpgradeProgress);
        w.Write(b.RepairOrdered);
        w.Write(b.Repairing);
        w.Write(b.RepairProgress);
        w.Write(b.FluidNetwork);
        w.Write(b.PumpedLastTick);
        w.Write(b.Cooldown);
        w.Write(b.AutoLaunch);
    }

    private static Building ReadBuilding(BinaryReader r)
    {
        var b = new Building { Id = r.ReadInt32(), Type = (BType)r.ReadInt32() };
        b.Def = BuildingDefs.Get(b.Type);
        b.X = r.ReadInt32();
        b.Y = r.ReadInt32();
        b.W = r.ReadInt32();
        b.H = r.ReadInt32();
        if (r.ReadBoolean()) { b.Mask = new bool[b.W * b.H]; ReadBools(r, b.Mask); }
        b.Area = r.ReadInt32();
        b.BuildCost = ReadCosts(r);
        b.BuildWork = r.ReadSingle();
        b.Capacity = r.ReadInt32();
        b.MaxWorkers = r.ReadInt32();
        b.Crop = (Crop)r.ReadInt32();
        b.Hp = r.ReadSingle();
        b.Alive = r.ReadBoolean();
        b.UnderConstruction = r.ReadBoolean();
        b.Planned = r.ReadBoolean();
        b.BuildProgress = r.ReadSingle();
        b.Level = r.ReadInt32();
        b.DesiredWorkers = r.ReadInt32();
        b.WorkersPresent = r.ReadInt32();
        b.RecipeIndex = r.ReadInt32();
        b.Progress = r.ReadSingle();
        b.FarmStage = (FarmStage)r.ReadInt32();
        b.StaffSum = r.ReadSingle();
        b.StaffTime = r.ReadSingle();
        b.Status = (BuildingStatus)r.ReadInt32();
        b.Paused = r.ReadBoolean();
        b.Network = r.ReadInt32();
        b.PowerSatisfaction = r.ReadSingle();
        b.FuelSeconds = r.ReadSingle();
        b.Stored = r.ReadSingle();
        b.TurretCooldown = r.ReadSingle();
        b.LastDamagedTime = r.ReadSingle();
        ReadInventory(r, b.Store);
        ReadInventory(r, b.Reserved);
        ReadInventory(r, b.StoreIncoming);
        ReadInventory(r, b.Materials);
        ReadInventory(r, b.MaterialsIncoming);
        ReadInventory(r, b.Input);
        ReadInventory(r, b.InputIncoming);
        ReadBools(r, b.Accepts);
        b.UpgradePending = r.ReadBoolean();
        b.UpgradeProgress = r.ReadSingle();
        b.RepairOrdered = r.ReadBoolean();
        b.Repairing = r.ReadBoolean();
        b.RepairProgress = r.ReadSingle();
        b.FluidNetwork = r.ReadInt32();
        b.PumpedLastTick = r.ReadSingle();
        b.Cooldown = r.ReadSingle();
        b.AutoLaunch = r.ReadBoolean();
        return b;
    }

    private static void WriteColonist(BinaryWriter w, Colonist c)
    {
        w.Write(c.Id);
        w.Write(c.Name ?? "");
        w.Write(c.Backstory ?? "");
        w.Write(c.Alive);
        w.Write(c.X); w.Write(c.Y); w.Write(c.PrevX); w.Write(c.PrevY);
        w.Write(c.Hp);
        w.Write(c.Food); w.Write(c.Water); w.Write(c.Rest);
        w.Write(c.Morale);
        w.Write((int)c.State);
        w.Write(c.Activity ?? "");
        w.Write(c.Workplace);
        w.Write(c.Bed);
        w.Write(c.Job != null);
        if (c.Job != null)
        {
            var j = c.Job;
            w.Write((int)j.Kind);
            w.Write(j.Target);
            w.Write(j.Source);
            w.Write((int)j.Res);
            w.Write(j.Amount);
            w.Write((int)j.Slot);
            w.Write(j.Stage);
            w.Write(j.Priority);
            w.Write(j.Gather);
        }
        w.Write((int)c.CarryRes);
        w.Write(c.CarryAmount);
        w.Write(c.JobSearchTimer);
        w.Write(c.HarvestTile);
        w.Write(c.HarvestProgress);
        w.Write(c.Drafted);
        w.Write(c.HasOrder);
        w.Write(c.OrderX); w.Write(c.OrderY);
        w.Write(c.AttackCooldown);
        w.Write(c.TargetAlien);
        w.Write(c.Path.Count);
        foreach (int p in c.Path) w.Write(p);
        w.Write(c.PathIndex);
        w.Write(c.PathGoal);
        w.Write(c.NeedRetryTimer);
        w.Write(c.Indoors);
        w.Write(c.RepathTimer);
    }

    private static Colonist ReadColonist(BinaryReader r)
    {
        var c = new Colonist
        {
            Id = r.ReadInt32(),
            Name = r.ReadString(),
            Backstory = r.ReadString(),
            Alive = r.ReadBoolean(),
            X = r.ReadSingle(), Y = r.ReadSingle(), PrevX = r.ReadSingle(), PrevY = r.ReadSingle(),
            Hp = r.ReadSingle(),
            Food = r.ReadSingle(), Water = r.ReadSingle(), Rest = r.ReadSingle(),
            Morale = r.ReadSingle(),
            State = (ColonistState)r.ReadInt32(),
            Activity = r.ReadString(),
            Workplace = r.ReadInt32(),
            Bed = r.ReadInt32(),
        };
        if (r.ReadBoolean())
        {
            c.Job = new Job
            {
                Kind = (JobKind)r.ReadInt32(),
                Target = r.ReadInt32(),
                Source = r.ReadInt32(),
                Res = (Res)r.ReadInt32(),
                Amount = r.ReadInt32(),
                Slot = (Slot)r.ReadInt32(),
                Stage = r.ReadInt32(),
                Priority = r.ReadInt32(),
                Gather = r.ReadBoolean(),
            };
        }
        c.CarryRes = (Res)r.ReadInt32();
        c.CarryAmount = r.ReadInt32();
        c.JobSearchTimer = r.ReadSingle();
        c.HarvestTile = r.ReadInt32();
        c.HarvestProgress = r.ReadSingle();
        c.Drafted = r.ReadBoolean();
        c.HasOrder = r.ReadBoolean();
        c.OrderX = r.ReadSingle(); c.OrderY = r.ReadSingle();
        c.AttackCooldown = r.ReadSingle();
        c.TargetAlien = r.ReadInt32();
        int np = r.ReadInt32();
        for (int i = 0; i < np; i++) c.Path.Add(r.ReadInt32());
        c.PathIndex = r.ReadInt32();
        c.PathGoal = r.ReadInt32();
        c.NeedRetryTimer = r.ReadSingle();
        c.Indoors = r.ReadBoolean();
        c.RepathTimer = r.ReadSingle();
        return c;
    }

    private static void WriteAlien(BinaryWriter w, Alien a)
    {
        w.Write(a.Id);
        w.Write((int)a.Kind);
        w.Write(a.Alive);
        w.Write(a.X); w.Write(a.Y); w.Write(a.PrevX); w.Write(a.PrevY);
        w.Write(a.Hp); w.Write(a.MaxHp);
        w.Write(a.Speed); w.Write(a.Damage); w.Write(a.AttackInterval);
        w.Write(a.AttackCooldown);
    }

    private static Alien ReadAlien(BinaryReader r) => new()
    {
        Id = r.ReadInt32(),
        Kind = (AlienKind)r.ReadInt32(),
        Alive = r.ReadBoolean(),
        X = r.ReadSingle(), Y = r.ReadSingle(), PrevX = r.ReadSingle(), PrevY = r.ReadSingle(),
        Hp = r.ReadSingle(), MaxHp = r.ReadSingle(),
        Speed = r.ReadSingle(), Damage = r.ReadSingle(), AttackInterval = r.ReadSingle(),
        AttackCooldown = r.ReadSingle(),
    };

    // ------------------------------------------------------------------ primitives

    private static void WriteString(BinaryWriter w, string s)
    {
        w.Write(s != null);
        if (s != null) w.Write(s);
    }

    private static string ReadString(BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;

    private static void WriteInts(BinaryWriter w, int[] a)
    {
        w.Write(a.Length);
        foreach (int v in a) w.Write(v);
    }

    /// <summary>Reads into an existing array; extra saved values are skipped, missing ones left alone.</summary>
    private static void ReadInts(BinaryReader r, int[] into)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int v = r.ReadInt32();
            if (i < into.Length) into[i] = v;
        }
    }

    private static void WriteBools(BinaryWriter w, bool[] a)
    {
        w.Write(a.Length);
        foreach (bool v in a) w.Write(v);
    }

    private static void ReadBools(BinaryReader r, bool[] into)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            bool v = r.ReadBoolean();
            if (i < into.Length) into[i] = v;
        }
    }

    private static void WriteInventory(BinaryWriter w, Inventory inv)
    {
        w.Write((int)Res.Count);
        for (int i = 0; i < (int)Res.Count; i++) w.Write(inv[(Res)i]);
    }

    private static void ReadInventory(BinaryReader r, Inventory inv)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            double v = r.ReadDouble();
            if (i < (int)Res.Count) inv[(Res)i] = v;
        }
    }

    private static void WriteCosts(BinaryWriter w, Cost[] costs)
    {
        w.Write(costs?.Length ?? -1);
        if (costs == null) return;
        foreach (var c in costs) { w.Write((int)c.Res); w.Write(c.Amount); }
    }

    private static Cost[] ReadCosts(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n < 0) return null;
        var a = new Cost[n];
        for (int i = 0; i < n; i++) a[i] = new Cost((Res)r.ReadInt32(), r.ReadInt32());
        return a;
    }

    private static void WriteLines(BinaryWriter w, List<ShipLine> lines)
    {
        w.Write(lines.Count);
        foreach (var l in lines) { w.Write((int)l.Res); w.Write(l.Amount); w.Write(l.Shipped); }
    }

    private static void ReadLines(BinaryReader r, List<ShipLine> into)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) into.Add(new ShipLine { Res = (Res)r.ReadInt32(), Amount = r.ReadInt32(), Shipped = r.ReadInt32() });
    }

    // ------------------------------------------------------------------ version 9

    private void WriteQueueAndPayouts(BinaryWriter w)
    {
        w.Write(_researchQueue.Count);
        foreach (var id in _researchQueue) w.Write(id);
        w.Write(CurrentQuota != null);
        if (CurrentQuota == null) return;
        w.Write((int)CurrentQuota.Reward);
        w.Write(CurrentQuota.RewardColonists);
        WriteInventory(w, CurrentQuota.RewardSupplies);
    }

    private void ReadQueueAndPayouts(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _researchQueue.Add(r.ReadString());
        if (!r.ReadBoolean()) return;
        var reward = (QuotaReward)r.ReadInt32();
        int col = r.ReadInt32();
        var inv = new Inventory();
        ReadInventory(r, inv);
        if (CurrentQuota == null) return;
        CurrentQuota.Reward = reward;
        CurrentQuota.RewardColonists = col;
        CurrentQuota.RewardSupplies.AddAll(inv);
    }

    /// <summary>Saves from before version 9: the open quota gets its two payouts (nothing picked yet).</summary>
    private void UpgradeVersion8Earth()
    {
        if (CurrentQuota != null) SetQuotaRewards(CurrentQuota);
    }

    /// <summary>
    /// Saves from before version 10: the lander stops being the launch pad. Rocket cargo and an
    /// unopened drop pod go back into its landing supplies, and its launch crew is let go.
    /// </summary>
    private void UpgradeVersion9Lander()
    {
        var l = Lander;
        if (l == null) return;
        l.Store.AddAll(l.Input);
        l.Store.AddAll(l.Unload);
        l.Input.Clear();
        l.Unload.Clear();
        l.InputIncoming.Clear();
        l.UnloadCarry = 0;
        l.MaxWorkers = 0;
        l.DesiredWorkers = 0;
        foreach (var c in Colonists)
        {
            if (c.Workplace == l.Id) c.Workplace = -1;
            if (c.Job != null && c.Job.Target == l.Id && c.Job.Slot == Slot.Input) AbortJob(c);
        }
        foreach (var m in Mechs)
        {
            if (m.Alive && m.Job != null && m.Job.Target == l.Id && m.Job.Slot == Slot.Input) AbortJob(m);
        }
    }
}
