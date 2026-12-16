using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>Weapon numbers for battle mechs (placeholders).</summary>
public readonly record struct MechGun(string Name, float Range, float Damage, float Cooldown, float Splash);

/// <summary>
/// Worker and battle mechs. Each mech lives in its own bay, which powers it
/// around the clock, keeps its spare parts and repairs it between shifts.
/// Worker mechs work by day (run a building, or haul, build and repair);
/// battle mechs fight at night. Level 1 mechs need a colonist pilot.
/// All numbers here are placeholders.
/// </summary>
public sealed partial class Simulation
{
    // ---- tuning
    /// <summary>A worker mech at a building counts as this many colonists.</summary>
    public const int MechWorkEquivalent = 10;
    /// <summary>Worker mechs build and repair this many times faster than a colonist.</summary>
    public const float MechBuildPower = 3f;
    public const float WorkerMechSpeed = 3.0f, BattleMechSpeed = 2.4f;
    /// <summary>Refined iron used up each time a mech goes out on shift.</summary>
    public const int MechServiceParts = 2;
    /// <summary>Health restored per refined iron while docked, and how fast.</summary>
    public const float MechRepairPerPart = 40f, MechRepairRate = 20f;
    /// <summary>Spare parts a bay keeps on hand (haulers top it up).</summary>
    public const int BayPartsStock = 12;
    /// <summary>A docked mech won't go out below this share of its health.</summary>
    public const float MechDeployHealth = 0.3f;
    public const float RefitSeconds = 20f, RebuildSeconds = 30f;
    public static readonly Cost[] RefitCost = { new(Res.RefIron, 10), new(Res.RefCopper, 10) };
    /// <summary>Battle mechs chase aliens this far beyond their weapon range, but no further than this from their post.</summary>
    public const float MechAggroExtra = 5f, MechLeash = 12f;

    public static Cost[] RebuildCost(MechKind k) => k == MechKind.Worker
        ? new[] { new Cost(Res.RefIron, 20), new Cost(Res.RefCopper, 10) }
        : new[] { new Cost(Res.RefIron, 25), new Cost(Res.RefCopper, 15) };

    public static MechGun Gun(MechWeapon w) => w switch
    {
        MechWeapon.Rockets => new MechGun("Rocket pods", 10f, 40f, 1.5f, 1.8f),
        MechWeapon.Laser => new MechGun("Laser", 11f, 12f, 0.15f, 0f),
        _ => new MechGun("Machine gun", 8f, 6f, 0.2f, 0f),
    };

    public static string WeaponName(MechWeapon w) => Gun(w).Name;

    public static string ModuleName(MechModule m) => m switch
    {
        MechModule.HeavyArmor => "Heavy armor",
        MechModule.Hotshot => "Hotshot",
        MechModule.GreasedAndTuned => "Greased & tuned",
        _ => "No module",
    };

    public static string ModuleBlurb(MechModule m) => m switch
    {
        MechModule.HeavyArmor => "+50% health, 20% slower.",
        MechModule.Hotshot => "+30% weapon damage.",
        MechModule.GreasedAndTuned => "Fires 25% faster and moves 25% faster.",
        _ => "",
    };

    /// <summary>The newest weapon a bay of this level can mount.</summary>
    public static MechWeapon BestWeapon(int level) => (MechWeapon)Math.Clamp(level - 1, 0, 2);

    public readonly List<Mech> Mechs = new();
    private int _nextMechId;

    // ------------------------------------------------------------------ stats

    public static bool NeedsPilot(Mech m) => m.Level <= 1;

    public static float MechMaxHp(MechKind kind, int level, MechModule module)
    {
        float hp = kind == MechKind.Worker ? 300f + 100f * (level - 1) : 700f + 150f * (level - 1);
        if (module == MechModule.HeavyArmor) hp *= 1.5f;
        return hp;
    }

    private static float MechMoveSpeed(Mech m)
    {
        if (m.Kind == MechKind.Worker) return WorkerMechSpeed * (m.Level >= 2 ? 1.5f : 1f);
        float s = BattleMechSpeed;
        if (m.Module == MechModule.HeavyArmor) s *= 0.8f;
        if (m.Module == MechModule.GreasedAndTuned) s *= 1.25f;
        return s;
    }

    /// <summary>Worker mechs from level 2 work and move 1.5x as fast.</summary>
    private static float MechWorkSpeed(Mech m) => m.Kind == MechKind.Worker && m.Level >= 2 ? 1.5f : 1f;

    public static int HarvestCarry(Unit u) => u is Mech ? MechCarry : HandCarry;

    public static int CarryCapacityOf(Unit u) => u is Mech ? MechCarry : CarryCapacity;

    /// <summary>Kilowatts a bay draws while it has a mech (Work Horse worker mechs at level 3 need half).</summary>
    public static float BayPower(Building b) =>
        b.Def.PowerUse * (b.Def.MechBay == MechKind.Worker && b.Level >= 3 ? 0.5f : 1f);

    public MechGun GunOf(Mech m)
    {
        var g = Gun(m.Weapon);
        float dmg = g.Damage * (m.Module == MechModule.Hotshot ? 1.3f : 1f);
        float cd = g.Cooldown / (m.Module == MechModule.GreasedAndTuned ? 1.25f : 1f);
        return g with { Damage = dmg, Cooldown = cd };
    }

    public Mech MechOf(Building bay)
    {
        if (bay == null) return null;
        foreach (var m in Mechs) if (m.Alive && m.Bay == bay.Id) return m;
        return null;
    }

    public Colonist PilotOf(Mech m)
    {
        if (m.PilotId < 0) return null;
        foreach (var c in Colonists) if (c.Id == m.PilotId) return c.Alive ? c : null;
        return null;
    }

    /// <summary>The mech a colonist is riding in, if any.</summary>
    public Mech MechRiddenBy(Colonist c)
    {
        foreach (var m in Mechs) if (m.Alive && m.PilotId == c.Id) return m;
        return null;
    }

    /// <summary>Whether the mech's shift is on: worker mechs work by day, battle mechs at night.</summary>
    public bool OnShift(Mech m) => m.Kind == MechKind.Worker
        ? Day.Phase is DayPhase.Dawn or DayPhase.Day
        : Day.Phase is DayPhase.Dusk or DayPhase.Night;

    private static bool PilotNeedsBreak(Colonist c) => c.Food < 0.3f || c.Water < 0.3f || c.Rest < 0.12f;

    /// <summary>Mechs walk where colonists do, and also outside the shield.</summary>
    public bool MechPassable(int i)
    {
        if (!Map.Walkable(i)) return false;
        int id = BuildingAt[i] - 1;
        if (id < 0) return true;
        var b = Buildings[id];
        return !(b.Def.BlocksColonists && !b.UnderConstruction);
    }

    /// <summary>Buildings a worker mech can run: production, wells, farms, stables, harvest zones. Not research, storage or shops.</summary>
    public static bool CanMechWorkAt(Building b) =>
        b != null && b.Alive && !b.Planned && b.MaxWorkers > 0 && !b.Def.ColonistsOnly && !b.Def.IsWarehouse && !b.Def.IsShop && !b.Def.IsMechBay;

    // ------------------------------------------------------------------ player orders

    /// <summary>Puts a worker mech to work at a building, or back on logistics (null).</summary>
    public bool AssignMech(Mech m, Building b)
    {
        if (m == null || m.Kind != MechKind.Worker) return false;
        if (b != null && !CanMechWorkAt(b)) return false;
        int id = b?.Id ?? -1;
        if (m.Assigned == id) return true;
        if (m.Job != null) AbortJob(m);
        m.Assigned = id;
        m.HarvestTile = -1;
        m.Path.Clear(); m.PathIndex = 0; m.PathGoal = -1;
        _assignTimer = 0;
        return true;
    }

    /// <summary>Battle mechs: move there now and stand guard there every night.</summary>
    public void OrderMechMove(Mech m, float x, float y)
    {
        if (m == null || m.Kind != MechKind.Battle) return;
        m.HasGuard = true;
        m.GuardX = x; m.GuardY = y;
        m.HasOrder = !m.Docked;
        m.OrderX = x; m.OrderY = y;
        m.PathGoal = -1;
    }

    public void ClearGuardPost(Mech m)
    {
        if (m == null) return;
        m.HasGuard = false;
        m.HasOrder = false;
        m.PathGoal = -1;
    }

    public void SetStandDown(Mech m, bool standDown)
    {
        if (m == null) return;
        m.StandDown = standDown;
    }

    /// <summary>Weapon and module the battle mech gets, free, when its bay is next upgraded.</summary>
    public void SetUpgradeLoadout(Building bay, MechWeapon w, MechModule module)
    {
        if (bay?.Def.MechBay != MechKind.Battle) return;
        int next = Math.Min(bay.Level + 1, bay.Def.MaxLevel);
        if ((int)w > next - 1) return;
        bay.UpgradeWeapon = w;
        bay.UpgradeModule = module;
    }

    public bool CanRefit(Building bay) =>
        bay?.Def.MechBay == MechKind.Battle && bay.Operational && bay.BayTask == BayTask.None && !bay.UpgradePending && !bay.Repairing && MechOf(bay) != null;

    /// <summary>Swaps a battle mech's weapon or module: haulers bring the parts, then the bay works on the docked mech.</summary>
    public bool RequestRefit(Building bay, MechWeapon w, MechModule module)
    {
        if (!CanRefit(bay)) return false;
        var m = MechOf(bay);
        if ((int)w > bay.Level - 1) return false;
        if (m.Weapon == w && m.Module == module) return false;
        bay.BayTask = BayTask.Refit;
        bay.BayTaskProgress = 0;
        bay.RefitWeapon = w;
        bay.RefitModule = module;
        BuildingsVisualVersion++;
        _boardTimer = 0;
        return true;
    }

    public void CancelRefit(Building bay)
    {
        if (bay == null || bay.BayTask != BayTask.Refit) return;
        bay.BayTask = BayTask.None;
        bay.BayTaskProgress = 0;
        ReturnMaterials(bay);
        BuildingsVisualVersion++;
    }

    private Cost[] BayTaskCost(Building b) => b.BayTask switch
    {
        BayTask.Refit => RefitCost,
        BayTask.Rebuild => RebuildCost(b.Def.MechBay ?? MechKind.Worker),
        _ => null,
    };

    // ------------------------------------------------------------------ bays

    private Mech SpawnMech(Building bay)
    {
        var kind = bay.Def.MechBay ?? MechKind.Worker;
        int n = 1;
        foreach (var o in Mechs) if (o.Kind == kind) n++;
        var m = new Mech
        {
            Id = _nextMechId++,
            Kind = kind,
            Name = $"{(kind == MechKind.Worker ? "Worker" : "Battle")} Mech #{n}",
            Bay = bay.Id,
            Level = bay.Level,
            Docked = true,
            X = bay.CenterX, Y = bay.CenterY, PrevX = bay.CenterX, PrevY = bay.CenterY,
            Weapon = bay.BayTask == BayTask.Rebuild ? bay.RefitWeapon : BestWeapon(bay.Level),
            Module = bay.BayTask == BayTask.Rebuild ? bay.RefitModule : MechModule.None,
        };
        if ((int)m.Weapon > bay.Level - 1) m.Weapon = BestWeapon(bay.Level);
        m.MaxHp = MechMaxHp(kind, m.Level, m.Module);
        m.Hp = m.MaxHp;
        Mechs.Add(m);
        return m;
    }

    private void OnBayCompleted(Building b)
    {
        b.UpgradeWeapon = BestWeapon(b.Level + 1);
        if (MechOf(b) != null) return;
        var m = SpawnMech(b);
        AddEvent(EventLevel.Good, $"{m.Name} is ready in its bay." + (NeedsPilot(m) ? " A colonist will be assigned as its pilot." : ""), b.CenterX, b.CenterY);
    }

    /// <summary>A bay upgrade upgrades its mech: worker buffs apply on their own; battle mechs take the loadout picked for the upgrade.</summary>
    private void OnBayUpgraded(Building b)
    {
        if (b.Level >= 2)
        {
            // Autonomous from level 2: the pilot goes back to the colony.
            b.MaxWorkers = 0;
            b.DesiredWorkers = 0;
            _assignTimer = 0;
        }
        var m = MechOf(b);
        if (m != null)
        {
            m.Level = b.Level;
            if (m.Kind == MechKind.Battle)
            {
                if ((int)b.UpgradeWeapon <= b.Level - 1) m.Weapon = b.UpgradeWeapon;
                m.Module = b.UpgradeModule;
            }
            float share = m.MaxHp > 0 ? m.Hp / m.MaxHp : 1f;
            m.MaxHp = MechMaxHp(m.Kind, m.Level, m.Module);
            m.Hp = m.MaxHp * share;
        }
        b.UpgradeWeapon = BestWeapon(b.Level + 1);
        if (m != null) b.UpgradeModule = m.Module;
    }

    private void BayTick(Building b)
    {
        var m = MechOf(b);
        bool powered = b.Network >= 0 && b.PowerSatisfaction >= 0.5f;

        // Workshop: refits happen on the docked mech; a replacement mech is built from scratch.
        var cost = BayTaskCost(b);
        if (cost != null && HasAll(b.Materials, cost) && powered)
        {
            bool canWork = b.BayTask == BayTask.Rebuild || (m != null && m.Docked);
            if (canWork)
            {
                b.BayTaskProgress += Dt * b.PowerSatisfaction;
                float need = b.BayTask == BayTask.Refit ? RefitSeconds : RebuildSeconds;
                if (b.BayTaskProgress >= need)
                {
                    if (b.BayTask == BayTask.Refit && m != null)
                    {
                        float share = m.Hp / m.MaxHp;
                        m.Weapon = b.RefitWeapon;
                        m.Module = b.RefitModule;
                        m.MaxHp = MechMaxHp(m.Kind, m.Level, m.Module);
                        m.Hp = m.MaxHp * share;
                        AddEvent(EventLevel.Good, $"{m.Name} refitted: {WeaponName(m.Weapon).ToLowerInvariant()}, {ModuleName(m.Module).ToLowerInvariant()}.", b.CenterX, b.CenterY);
                    }
                    else if (b.BayTask == BayTask.Rebuild && m == null)
                    {
                        m = SpawnMech(b);
                        AddEvent(EventLevel.Good, $"The bay has built a replacement: {m.Name}.", b.CenterX, b.CenterY);
                    }
                    b.BayTask = BayTask.None;
                    b.BayTaskProgress = 0;
                    b.Materials.Clear();
                    BuildingsVisualVersion++;
                    _boardTimer = 0;
                }
            }
        }

        BuildingStatus status;
        if (b.Network < 0 || !powered) status = BuildingStatus.NoPower;
        else if (m == null) status = BuildingStatus.WaitingForMaterials;
        else if (b.Input[Res.RefIron] < MechServiceParts && m.Docked) status = BuildingStatus.MissingInput;
        else if (NeedsPilot(m) && b.MaxWorkers > 0 && WorkersAssigned(b) == 0) status = BuildingStatus.NoWorkers;
        else if (m.Docked && !OnShift(m)) status = BuildingStatus.Idle;
        else status = BuildingStatus.Ok;
        SetStatus(b, status);
    }

    // ------------------------------------------------------------------ mechs

    private void UpdateMechs()
    {
        for (int k = 0; k < Mechs.Count; k++)
        {
            var m = Mechs[k];
            if (!m.Alive) continue;
            m.PrevX = m.X;
            m.PrevY = m.Y;
            m.AttackCooldown -= Dt;
            var bay = GetBuilding(m.Bay);
            if (bay == null || !bay.Alive) { m.Alive = false; continue; }

            var pilot = PilotOf(m);
            if (pilot == null && m.PilotId >= 0) m.PilotId = -1;

            bool powered = bay.Operational && bay.Network >= 0 && bay.PowerSatisfaction >= 0.5f;
            if (!powered)
            {
                m.Down = bay.Network < 0 ? "Powered down: its bay is not on the power grid" : "Powered down: its bay is short of power";
                m.State = ColonistState.Idle;
                m.Activity = m.Down;
                m.Path.Clear(); m.PathIndex = 0;
                continue;
            }
            m.Down = null;

            if (m.Docked) { DockedTick(m, bay, pilot); continue; }

            bool goHome = !OnShift(m) || m.StandDown
                || (NeedsPilot(m) && pilot == null)
                || (pilot != null && PilotNeedsBreak(pilot));
            if (goHome) { ReturnToBay(m, bay, pilot); continue; }
            if (m.Kind == MechKind.Worker) WorkerMechTick(m, bay);
            else BattleMechTick(m, bay);
        }
    }

    private void DockedTick(Mech m, Building bay, Colonist pilot)
    {
        m.X = m.PrevX = bay.CenterX;
        m.Y = m.PrevY = bay.CenterY;
        m.State = ColonistState.Sleeping;
        bool shift = OnShift(m) && !m.StandDown;

        // Pilots climb out when the shift is over, when they need a break, or once the mech runs itself.
        if (pilot != null && (!shift || PilotNeedsBreak(pilot) || !NeedsPilot(m) || pilot.Workplace != bay.Id))
            Disembark(m, pilot, bay);

        // Repairs, only here in the bay: spare parts in, health back.
        bool repairing = false;
        if (m.Hp < m.MaxHp - 0.01f)
        {
            float heal = Math.Min(MechRepairRate * Dt, m.MaxHp - m.Hp);
            double parts = heal / MechRepairPerPart;
            if (bay.Input[Res.RefIron] >= parts + 1e-6)
            {
                bay.Input[Res.RefIron] -= parts;
                MechPartsUsed[0] += parts;
                m.Hp += heal;
                repairing = true;
            }
        }

        string why;
        if (!shift) why = m.StandDown ? "Standing down in its bay" : m.Kind == MechKind.Worker ? "Off shift: parked in its bay until dawn" : "Off shift: parked in its bay until dusk";
        else if (bay.BayTask == BayTask.Refit && HasAll(bay.Materials, RefitCost)) why = "Being refitted";
        else if (m.Hp < m.MaxHp * MechDeployHealth) why = repairing ? "Being repaired" : "Too damaged to go out: needs refined iron in the bay for repairs";
        else if (bay.Input[Res.RefIron] < MechServiceParts) why = "Powered down: no spare parts (haulers bring refined iron to the bay)";
        else if (NeedsPilot(m) && PilotOf(m) == null) why = WorkersAssigned(bay) == 0 ? "Waiting for a pilot: no colonist free to fly it" : "Waiting for its pilot";
        else why = null;

        if (why != null)
        {
            m.Activity = repairing && !why.StartsWith("Being") ? $"{why} (repairing)" : why;
            if (why.StartsWith("Powered down")) m.Down = why;
            return;
        }

        // Out on shift.
        bay.Input[Res.RefIron] -= MechServiceParts;
        MechPartsUsed[0] += MechServiceParts;
        var (ex, ey) = BayExit(bay);
        m.Docked = false;
        m.X = m.PrevX = ex;
        m.Y = m.PrevY = ey;
        m.Path.Clear(); m.PathIndex = 0; m.PathGoal = -1;
        if (m.Kind == MechKind.Battle && m.HasGuard) { m.HasOrder = true; m.OrderX = m.GuardX; m.OrderY = m.GuardY; }
        m.Activity = "Heading out";
        BuildingsVisualVersion++;
    }

    private void ReturnToBay(Mech m, Building bay, Colonist pilot)
    {
        // Finish a delivery already in hand, then head home.
        if (m.Job is { Kind: JobKind.Haul, Stage: 1 }) { RunJob(m); return; }
        if (m.Job != null) AbortJob(m);
        if (m.CarryAmount > 0) { DeliverHarvest(m); return; }
        m.HasOrder = false;
        m.State = ColonistState.Idle;
        m.Activity = "Returning to its bay";
        if (!MoveTowardBuilding(m, bay, 1, 9_000_000 + bay.Id)) return;
        m.Docked = true;
        m.Path.Clear(); m.PathIndex = 0; m.PathGoal = -1;
        m.HarvestTile = -1;
        m.X = m.PrevX = bay.CenterX;
        m.Y = m.PrevY = bay.CenterY;
        if (pilot != null) Disembark(m, pilot, bay);
        BuildingsVisualVersion++;
    }

    /// <summary>A free tile next to the bay where the mech (and its pilot) can stand.</summary>
    private (float x, float y) BayExit(Building b)
    {
        for (int ring = 0; ring < 3; ring++)
        for (int ty = b.Y - 1 - ring; ty <= b.Y + b.H + ring; ty++)
        for (int tx = b.X - 1 - ring; tx <= b.X + b.W + ring; tx++)
        {
            if (!Map.InBounds(tx, ty)) continue;
            int i = Map.Idx(tx, ty);
            if (ColonistPassable(i)) return (tx + 0.5f, ty + 0.5f);
        }
        return (b.CenterX, b.Y + b.H + 0.5f);
    }

    /// <summary>A colonist on shift at a bay climbs into its docked mech.</summary>
    private bool TryBoard(Colonist c, Building bay)
    {
        var m = MechOf(bay);
        if (m == null || !m.Docked || m.PilotId >= 0 || !NeedsPilot(m) || !OnShift(m) || m.StandDown || PilotNeedsBreak(c)) return false;
        m.PilotId = c.Id;
        c.Indoors = true;
        c.Path.Clear(); c.PathIndex = 0; c.PathGoal = -1;
        return true;
    }

    private void Disembark(Mech m, Colonist c, Building bay)
    {
        m.PilotId = -1;
        c.Indoors = false;
        float x = m.X, y = m.Y;
        int t = TileOf(x, y);
        if (m.Docked || t < 0 || !ColonistPassable(t)) (x, y) = BayExit(bay);
        c.X = c.PrevX = x;
        c.Y = c.PrevY = y;
        c.Path.Clear(); c.PathIndex = 0; c.PathGoal = -1;
        c.State = ColonistState.Idle;
    }

    /// <summary>A colonist whose workplace is a mech bay: walk there and climb in when the mech is ready.</summary>
    private void DoPilot(Colonist c, Building bay)
    {
        if (!MoveTowardBuilding(c, bay, 1, 3000 + bay.Id))
        {
            c.State = ColonistState.Idle;
            c.Activity = $"Walking to the {bay.Def.Name}";
            return;
        }
        bay.WorkersPresent++;
        if (TryBoard(c, bay)) return;
        var m = MechOf(bay);
        c.State = ColonistState.Working;
        c.Activity = m == null ? "Pilot: waiting for the bay to build a mech"
            : !m.Docked ? "Pilot: waiting for the mech to come back"
            : !OnShift(m) ? "Pilot: off shift"
            : m.Activity?.StartsWith("Powered down") == true ? "Pilot: the mech is powered down"
            : "Pilot: waiting by the mech";
    }

    private void WorkerMechTick(Mech m, Building bay)
    {
        if (m.Job != null) { RunJob(m); return; }

        if (m.Assigned >= 0)
        {
            var w = GetBuilding(m.Assigned);
            if (!CanMechWorkAt(w)) m.Assigned = -1;
            else if (w.Type == BType.HarvestZone)
            {
                DoHarvest(m, w);
                return;
            }
            else if (w.Operational)
            {
                if (m.CarryAmount > 0) { DeliverHarvest(m); return; }
                if (!MoveTowardBuilding(m, w, 1, 3000 + w.Id))
                {
                    m.State = ColonistState.Idle;
                    m.Activity = $"Heading to the {BuildingName(w)}";
                    return;
                }
                m.State = ColonistState.Working;
                m.Activity = $"Running the {BuildingName(w)}";
                w.WorkersPresent += MechWorkEquivalent;
                w.MechsPresent++;
                w.MechBoost = Math.Max(w.MechBoost, MechWorkSpeed(m));
                return;
            }
            else
            {
                m.State = ColonistState.Idle;
                m.Activity = $"Waiting for the {BuildingName(w)} to be built";
                MoveTowardBuilding(m, w, 2, 3000 + w.Id);
                return;
            }
        }

        if (m.CarryAmount > 0) { DeliverHarvest(m); return; }
        // Logistics: the same job board colonists use, 100 items a trip.
        if (SearchJob(m, null)) { RunJob(m); return; }
        m.State = ColonistState.Idle;
        m.Activity = "Logistics: no jobs right now";
        if (Dist2(m.X, m.Y, bay.CenterX, bay.CenterY) > 16) MoveTowardBuilding(m, bay, 2, 9_500_000 + bay.Id);
        else m.Path.Clear();
    }

    private string BuildingName(Building b) => b.Type == BType.Farm ? $"{Crops.Name(b.Crop).ToLowerInvariant()} farm" : b.Def.Name.ToLowerInvariant();

    private void BattleMechTick(Mech m, Building bay)
    {
        m.State = ColonistState.Drafted;
        var gun = GunOf(m);

        // Fire at the nearest alien in range.
        Alien target = null;
        float best = gun.Range * gun.Range;
        foreach (var a in Aliens)
        {
            if (!a.Alive) continue;
            float d = Dist2(m.X, m.Y, a.X, a.Y);
            if (d < best) { best = d; target = a; }
        }
        if (target != null && m.AttackCooldown <= 0)
        {
            m.AttackCooldown = gun.Cooldown;
            PendingShots.Add(new Shot(m.X, m.Y, target.X, target.Y, false));
            if (gun.Splash > 0)
            {
                float tx = target.X, ty = target.Y;
                foreach (var a in Aliens)
                    if (a.Alive && Dist2(a.X, a.Y, tx, ty) <= gun.Splash * gun.Splash) DamageAlien(a, gun.Damage);
            }
            else DamageAlien(target, gun.Damage);
        }

        float postX = m.HasGuard ? m.GuardX : bay.CenterX, postY = m.HasGuard ? m.GuardY : bay.Y + bay.H + 1.5f;
        if (m.HasOrder)
        {
            m.Activity = target != null ? $"Fighting on the move ({gun.Name.ToLowerInvariant()})" : "Moving to its guard post";
            if (MoveTowardPoint(m, m.OrderX, m.OrderY, 8_000_000 + (int)(m.OrderX * 7 + m.OrderY * 131))) { m.HasOrder = false; m.Path.Clear(); }
            return;
        }

        // Chase aliens that come near, but don't wander far from the post.
        Alien chase = null;
        float reach = gun.Range + MechAggroExtra, chaseBest = reach * reach;
        foreach (var a in Aliens)
        {
            if (!a.Alive || Dist2(a.X, a.Y, postX, postY) > MechLeash * MechLeash) continue;
            float d = Dist2(m.X, m.Y, a.X, a.Y);
            if (d < chaseBest) { chaseBest = d; chase = a; }
        }
        if (chase != null && chaseBest > gun.Range * gun.Range * 0.7f)
        {
            m.Activity = $"Engaging ({gun.Name.ToLowerInvariant()})";
            MoveTowardPoint(m, chase.X, chase.Y, 8_500_000 + chase.Id % 100_000);
            return;
        }
        if (target != null)
        {
            m.Activity = $"Fighting ({gun.Name.ToLowerInvariant()})";
            m.Path.Clear();
            return;
        }
        if (Dist2(m.X, m.Y, postX, postY) > 1.5f * 1.5f)
        {
            m.Activity = m.HasGuard ? "Returning to its guard post" : "Guarding its bay";
            MoveTowardPoint(m, postX, postY, 8_900_000 + (int)(postX * 7 + postY * 131));
            return;
        }
        m.Path.Clear();
        m.Activity = m.HasGuard ? "Holding its guard post" : "Guarding its bay";
    }

    // ------------------------------------------------------------------ damage

    public void DamageMech(Mech m, float dmg)
    {
        if (!m.Alive || m.Docked) return;
        m.Hp -= dmg;
        if (m.Hp > 0) return;
        m.Hp = 0;
        m.Alive = false;
        var bay = GetBuilding(m.Bay);
        var pilot = PilotOf(m);
        if (m.Job != null) AbortJob(m);
        if (m.CarryAmount > 0) { var load = new Inventory(); load.Add(m.CarryRes, m.CarryAmount); m.CarryAmount = 0; SpawnPile(load, m.X, m.Y); }
        AddEvent(EventLevel.Danger, $"{m.Name} was destroyed!", m.X, m.Y);
        if (pilot != null)
        {
            int t = TileOf(m.X, m.Y);
            if (t >= 0 && Map.InDome[t] && bay != null)
            {
                Disembark(m, pilot, bay);
                pilot.Hp -= 40f;
                if (pilot.Hp <= 0) KillColonist(pilot, "died when the mech went down");
                else AddEvent(EventLevel.Warning, $"{pilot.Name} crawled out of the wreck, hurt.", pilot.X, pilot.Y);
            }
            else
            {
                m.PilotId = -1;
                pilot.Indoors = false;
                KillColonist(pilot, "was lost with the mech outside the shield");
            }
        }
        if (bay != null && bay.Alive && bay.BayTask != BayTask.Rebuild)
        {
            if (bay.BayTask == BayTask.Refit) ReturnMaterials(bay);
            bay.BayTask = BayTask.Rebuild;
            bay.BayTaskProgress = 0;
            bay.RefitWeapon = m.Weapon;
            bay.RefitModule = m.Module;
            _boardTimer = 0;
        }
    }

    /// <summary>The bay is gone: so is its mech. A pilot inside climbs out (or is lost outside the shield).</summary>
    private void RemoveMechOf(Building bay)
    {
        var m = MechOf(bay);
        if (m == null) return;
        var pilot = PilotOf(m);
        if (m.Job != null) AbortJob(m);
        m.Alive = false;
        if (pilot == null) return;
        int t = TileOf(m.X, m.Y);
        if (m.Docked || (t >= 0 && Map.InDome[t]))
        {
            m.PilotId = -1;
            pilot.Indoors = false;
            float x = m.X, y = m.Y;
            if (t < 0 || !ColonistPassable(t)) (x, y) = (bay.CenterX, bay.Y + bay.H + 0.5f);
            pilot.X = pilot.PrevX = x;
            pilot.Y = pilot.PrevY = y;
            pilot.Path.Clear(); pilot.PathIndex = 0; pilot.PathGoal = -1;
        }
        else
        {
            m.PilotId = -1;
            pilot.Indoors = false;
            KillColonist(pilot, "was stranded outside the shield when the mech shut down for good");
        }
    }
}
