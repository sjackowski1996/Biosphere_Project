using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>Colonist needs, schedule, jobs, movement and soldiering.</summary>
public sealed partial class Simulation
{
    // Colonist tuning (per second of game time, tuned for a 12-minute day).
    private const float ColonistSpeed = 2.6f;
    private const float FoodDrain = 1.5f / ReferenceDaySeconds;   // eats ~3 food a day
    private const float WaterDrain = 2.0f / ReferenceDaySeconds;  // drinks ~4 water a day
    private const float RestDrain = 1f / (0.75f * ReferenceDaySeconds);
    private const float RestGainBed = 1f / (0.28f * ReferenceDaySeconds);
    private const float StarveDamage = 100f / 240f;
    private const float HungryAt = 0.4f;
    private const float SoldierCooldown = 0.7f;

    // ------------------------------------------------------------------ orders from the player

    public void SetDrafted(IEnumerable<Colonist> list, bool drafted)
    {
        int n = 0;
        foreach (var c in list)
        {
            if (!c.Alive || c.Drafted == drafted) continue;
            if (drafted && MechRiddenBy(c) != null) continue; // already fighting, inside a mech
            c.Drafted = drafted;
            c.HasOrder = false;
            AbortJob(c);
            if (drafted) c.Workplace = -1;
            n++;
        }
        _assignTimer = 0;
        if (n > 0) AddEvent(EventLevel.Info, drafted ? $"{n} colonists drafted." : $"{n} colonists back to work.");
    }

    /// <summary>Sends drafted colonists to a spot, spreading them in a small grid.</summary>
    public void OrderMove(IList<Colonist> list, float x, float y)
    {
        int count = 0;
        foreach (var c in list) if (c.Drafted) count++;
        int side = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(count)));
        int k = 0;
        foreach (var c in list)
        {
            if (!c.Drafted) continue;
            float ox = (k % side - (side - 1) / 2f) * 1.1f;
            float oy = (k / side - (side - 1) / 2f) * 1.1f;
            c.HasOrder = true;
            c.OrderX = x + ox;
            c.OrderY = y + oy;
            c.PathGoal = -1;
            k++;
        }
    }

    // ------------------------------------------------------------------ colonists

    private void UpdateColonists()
    {
        bool nightTime = Day.Phase is DayPhase.Dusk or DayPhase.Night;

        foreach (var b in Buildings)
            if (b != null) { b.WorkersPresent = 0; b.MechsPresent = 0; b.MechBoost = 1f; }

        foreach (var c in Colonists)
        {
            if (!c.Alive) continue;
            c.PrevX = c.X;
            c.PrevY = c.Y;
            c.Indoors = false;
            UpdateNeeds(c);
            if (!c.Alive) continue;

            // Riding in a mech: hidden inside it; the mech decides when to come home.
            if (MechRiddenBy(c) is { } ride)
            {
                c.Indoors = true;
                c.X = c.PrevX = ride.X;
                c.Y = c.PrevY = ride.Y;
                c.State = ColonistState.Working;
                c.Activity = ride.Down != null ? $"Piloting {ride.Name} ({ride.Down.ToLowerInvariant()})" : $"Piloting {ride.Name}: {ride.Activity}";
                continue;
            }

            if (c.Drafted)
            {
                UpdateSoldier(c);
                continue;
            }

            // Hurt colonists rest in an infirmary, if there is a free cot.
            if (UpdatePatient(c)) continue;

            // 1. Sleep at night (or when exhausted). Unfinished jobs are dropped.
            //    Battle mech pilots fly at night, so they sleep by day.
            bool sleepTime = NightShift(c) ? Day.Phase == DayPhase.Day : nightTime;
            bool exhausted = c.Rest < 0.08f;
            bool wantsSleep = exhausted || (sleepTime && (c.State == ColonistState.Sleeping || c.Rest < 0.98f));
            if (c.State == ColonistState.Sleeping && !sleepTime && c.Rest > 0.3f) wantsSleep = false;
            if (wantsSleep)
            {
                // Finish a delivery that's already in hand, then go to bed.
                if (c.Job is { Kind: JobKind.Haul, Stage: 1 } && !exhausted) { RunJob(c); continue; }
                if (c.Job is not { Kind: JobKind.Eat or JobKind.Drink }) AbortJob(c);
                else { RunJob(c); continue; }
                // Top up before bed so nobody wakes up parched.
                if (c.State != ColonistState.Sleeping && !exhausted &&
                    ((c.Water < 0.75f && TryClaimConsume(c, food: false)) || (c.Food < 0.75f && TryClaimConsume(c, food: true))))
                {
                    RunJob(c);
                    continue;
                }
                DoSleep(c);
                continue;
            }

            // 2. Eat and drink before anything else (unless carrying a load).
            if (c.Job == null || (c.Job.Kind == JobKind.Haul && c.Job.Stage == 0) || c.Job.Kind is JobKind.Build or JobKind.Upgrade or JobKind.Repair)
            {
                bool thirsty = c.Water < HungryAt, hungry = c.Food < HungryAt;
                if ((thirsty || hungry) && c.NeedRetryTimer <= 0)
                {
                    // Only drop the current job once food or water has actually been found.
                    // (Aborting first made thirsty colonists drop and re-take jobs forever
                    // when nothing drinkable existed, so they jittered on the spot.)
                    var old = c.Job;
                    c.Job = null;
                    bool claimed = (thirsty && TryClaimConsume(c, food: false)) || (hungry && TryClaimConsume(c, food: true));
                    if (claimed)
                    {
                        var consume = c.Job;
                        c.Job = old;
                        if (old != null) AbortJob(c);
                        c.Job = consume;
                        c.Path.Clear();
                        c.PathIndex = 0;
                        c.PathGoal = -1;
                    }
                    else
                    {
                        // Nothing to eat or drink anywhere: keep working and look again shortly.
                        c.Job = old;
                        c.NeedRetryTimer = 3f;
                        WarnNoSupply(thirsty && !HasDrinkable() ? "Colonists are thirsty and have nothing to drink. Water tanks only feed drink stations: put a drink station on the pipes, or build a well."
                                                               : "Colonists are hungry and there is no food in storage.");
                    }
                }
                c.NeedRetryTimer -= Dt;
            }

            // A spare rifle in storage: pick it up before the next errand.
            if (c.Job == null && c.CarryAmount == 0 && Day.Phase == DayPhase.Day && TryClaimRifle(c)) { RunJob(c); continue; }

            // 3. A job in progress.
            if (c.Job != null)
            {
                RunJob(c);
                continue;
            }

            // 4. Workplace: production staff work on site, warehouse workers gather.
            var work = c.Workplace >= 0 ? GetBuilding(c.Workplace) : null;
            if (work != null && work.Operational)
            {
                if (work.Def.IsPad)
                {
                    DoPadWork(c, work);
                    continue;
                }
                if (work.Type == BType.HarvestZone)
                {
                    DoHarvest(c, work);
                    continue;
                }
                if (work.Def.IsWarehouse || work.Def.IsShop)
                {
                    if (SearchJob(c, work)) { RunJob(c); continue; }
                    WaitAt(c, work, work.Def.IsShop ? "Grocery clerk: shelves stocked" : "Warehouse worker: nothing to gather nearby");
                    continue;
                }
                DoWork(c, work);
                continue;
            }

            // A load left over from harvesting (zone cancelled or reassigned) goes to storage first.
            if (c.CarryAmount > 0) { DeliverHarvest(c); continue; }

            // 5. Crew: construction, deliveries, gathering, repairs.
            if (SearchJob(c, null)) { RunJob(c); continue; }
            DoIdle(c);
        }
    }

    /// <summary>Mechs run themselves now, so nobody works nights (kept for the sleep rule).</summary>
    private static bool NightShift(Colonist c) => false;

    private bool SearchJob(Unit c, Building ownWarehouse)
    {
        c.JobSearchTimer -= Dt;
        if (c.JobSearchTimer > 0) return false;
        c.JobSearchTimer = 0.5f;
        return TryClaimJob(c, ownWarehouse);
    }

    private void UpdateNeeds(Colonist c)
    {
        bool sleeping = c.State == ColonistState.Sleeping;
        float drain = sleeping ? 0.5f : 1f; // slower metabolism while asleep
        c.Food = Math.Clamp(c.Food - FoodDrain * drain * Dt, 0, 1);
        // Morale slowly settles back toward neutral; hunger and thirst drag it down.
        c.Morale += (0.5f - c.Morale) * 0.0005f * Dt;
        if (c.Food <= 0.15f || c.Water <= 0.15f) c.Morale -= 0.004f * Dt;
        c.Morale = Math.Clamp(c.Morale, 0f, 1f);
        c.Water = Math.Clamp(c.Water - WaterDrain * drain * Dt, 0, 1);

        if (sleeping)
        {
            bool inBed = c.Bed >= 0 && GetBuilding(c.Bed) is { } bed && bed.Operational &&
                         Dist2(c.X, c.Y, bed.CenterX, bed.CenterY) < (bed.W + 1) * (bed.W + 1);
            c.Rest += RestGainBed * (inBed ? 1f : 0.5f) * Dt;
            if (c.Food > 0 && c.Water > 0) c.Hp = Math.Min(100, c.Hp + 0.3f * Dt);
        }
        else
        {
            c.Rest -= RestDrain * (c.Drafted ? 1.5f : 1f) * Dt;
        }
        c.Rest = Math.Clamp(c.Rest, 0, 1);

        if (c.Food <= 0 || c.Water <= 0)
        {
            c.Hp -= StarveDamage * Dt;
            if (c.Hp <= 0) KillColonist(c, c.Food <= 0 ? "starved" : "died of thirst");
        }
    }

    private float _lastSupplyWarning = -999f;

    private void WarnNoSupply(string text)
    {
        if (Time - _lastSupplyWarning < 45f) return;
        _lastSupplyWarning = Time;
        AddEvent(EventLevel.Warning, text);
    }

    private bool HasDrinkable()
    {
        foreach (var b in Buildings)
            if (b != null && b.Operational && b.Def.DrinkSource && Available(b, Res.Water) >= 1) return true;
        return false;
    }

    private void KillColonist(Colonist c, string how)
    {
        if (!c.Alive) return;
        c.Alive = false;
        AddEvent(EventLevel.Danger, $"{c.Name} {how}.", c.X, c.Y);
    }

    private void DoSleep(Colonist c)
    {
        var bed = c.Bed >= 0 ? GetBuilding(c.Bed) : null;
        if (bed != null && bed.Operational)
        {
            if (!MoveTowardBuilding(c, bed, 1, 1000 + bed.Id))
            {
                c.State = ColonistState.Idle;
                c.Activity = "Heading to bed";
                return;
            }
        }
        c.State = ColonistState.Sleeping;
        // In bed means inside the building: hidden from view and from aliens.
        c.Indoors = bed != null && bed.Operational;
        c.Activity = c.Indoors ? $"Asleep inside the {bed.Def.Name.ToLowerInvariant()}" : "Sleeping rough (no bed)";
    }

    /// <summary>
    /// A worker at its workplace. It fetches missing inputs itself (from storage or a
    /// nearby output bin, whichever is closer) but never hauls the output away: when the
    /// bin is full it idles until someone gathers it or a belt takes it.
    /// </summary>
    private void DoWork(Colonist c, Building work)
    {
        if (c.CarryAmount > 0) { DeliverHarvest(c); return; }
        if (TryFetchInput(c, work)) { RunJob(c); return; }
        if (!MoveTowardBuilding(c, work, 1, 3000 + work.Id))
        {
            c.State = ColonistState.Idle;
            c.Activity = $"Commuting to {work.Def.Name}";
            return;
        }
        if (work.Def.IsMechBay)
        {
            c.State = ColonistState.Working;
            c.Activity = work.Input[Res.RefIron] < BayPartsStock * 0.67 ? "Mech technician: no refined iron in storage to fetch" : "Mech technician: the bay is stocked with parts";
            return;
        }
        c.State = work.Status == BuildingStatus.OutputFull ? ColonistState.Idle : ColonistState.Working;
        c.Activity = WaitingText(work);
        work.WorkersPresent++;
    }

    private void WaitAt(Colonist c, Building b, string activity)
    {
        c.State = ColonistState.Idle;
        if (MoveTowardBuilding(c, b, 2, 3500 + b.Id)) c.Activity = activity;
        else c.Activity = $"Walking to {b.Def.Name}";
    }

    private void DoIdle(Colonist c)
    {
        c.State = ColonistState.Idle;
        c.Activity = "Idle: no jobs available";
        // Loiter near the lander so idle people are easy to find.
        var home = Lander != null && Lander.Alive ? Lander : ShieldGenerator;
        if (home == null) return;
        if (Dist2(c.X, c.Y, home.CenterX, home.CenterY) > 36)
            MoveTowardBuilding(c, home, 2, 4000 + home.Id);
        else
            c.Path.Clear();
    }

    /// <summary>
    /// Walks a colonist toward a building. Returns true once it is next to it.
    /// The key identifies the goal so the path is only recomputed when it changes.
    /// </summary>
    private bool MoveTowardBuilding(Unit c, Building b, int margin, int key)
    {
        int tx = (int)MathF.Floor(c.X), ty = (int)MathF.Floor(c.Y);
        if (tx >= b.X - margin && ty >= b.Y - margin && tx < b.X + b.W + margin && ty < b.Y + b.H + margin)
        {
            c.Path.Clear();
            c.PathIndex = 0;
            return true;
        }
        if (c.PathGoal != key || (!c.Moving && c.RepathTimer <= 0))
        {
            c.PathGoal = key;
            c.PathIndex = 0;
            if (!PathsFor(c).Find(tx, ty, b.X, b.Y, b.W, b.H, margin, c.Path))
            {
                c.RepathTimer = 3f;
                // Unreachable: give the job up so someone else (or nobody) tries.
                if (c.Job != null && c.Job.Target == b.Id || c.Job?.Source == b.Id) AbortJob(c);
            }
        }
        c.RepathTimer -= Dt;
        FollowPath(c);
        return false;
    }

    private bool MoveTowardPoint(Unit c, float x, float y, int key)
    {
        if (Dist2(c.X, c.Y, x, y) < 0.04f) return true;
        int tx = (int)MathF.Floor(c.X), ty = (int)MathF.Floor(c.Y);
        int gx = (int)MathF.Floor(x), gy = (int)MathF.Floor(y);
        if (tx == gx && ty == gy)
        {
            StepToward(c, x, y, MoveSpeed(c));
            return false;
        }
        if (c.PathGoal != key || (!c.Moving && c.RepathTimer <= 0))
        {
            c.PathGoal = key;
            c.PathIndex = 0;
            if (!PathsFor(c).Find(tx, ty, gx, gy, 1, 1, 0, c.Path)) { c.RepathTimer = 2f; c.HasOrder = false; }
        }
        c.RepathTimer -= Dt;
        FollowPath(c);
        return false;
    }

    /// <summary>Walking speed in tiles per second: colonists slow down when tired, laden or unhappy.</summary>
    private float MoveSpeed(Unit u)
    {
        if (u is Mech m) return MechMoveSpeed(m) * RoadFactor(m);
        var c = (Colonist)u;
        return RoadFactor(c) * ColonistSpeed * (c.Rest < 0.15f ? 0.6f : 1f) * (c.CarryAmount > 0 ? 0.85f : 1f) * MoraleFactor(c);
    }

    /// <summary>How fast a unit builds, repairs and harvests compared to a rested colonist at neutral morale.</summary>
    private float WorkFactor(Unit u)
    {
        if (u is Mech m) return MechWorkSpeed(m);
        var c = (Colonist)u;
        return (c.Rest < 0.2f ? 0.6f : 1f) * MoraleFactor(c);
    }

    private Pathfinder PathsFor(Unit u) => u is Mech ? MechPaths : Paths;

    private void FollowPath(Unit c)
    {
        if (!c.Moving) return;
        float speed = MoveSpeed(c);
        int next = c.Path[c.PathIndex];
        float nx = next % Map.W + 0.5f, ny = next / Map.W + 0.5f;
        if (StepToward(c, nx, ny, speed)) c.PathIndex++;
    }

    private static bool StepToward(Unit c, float x, float y, float speed)
    {
        float dx = x - c.X, dy = y - c.Y;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        float step = speed * Dt;
        if (d <= step) { c.X = x; c.Y = y; return true; }
        c.X += dx / d * step;
        c.Y += dy / d * step;
        return false;
    }

    private void UpdateSoldier(Colonist c)
    {
        c.State = ColonistState.Drafted;
        c.AttackCooldown -= Dt;

        // Fire at the nearest alien in range. Tired soldiers shoot slower.
        Alien target = null;
        float range = SoldierRangeOf(c);
        float best = range * range;
        foreach (var a in Aliens)
        {
            if (!a.Alive) continue;
            float d = Dist2(c.X, c.Y, a.X, a.Y);
            if (d < best) { best = d; target = a; }
        }
        if (target != null && c.AttackCooldown <= 0)
        {
            c.AttackCooldown = SoldierCooldown * (c.Rest < 0.2f ? 1.5f : 1f);
            PendingShots.Add(new Shot(c.X, c.Y, target.X, target.Y, false));
            DamageAlien(target, SoldierDamageOf(c));
        }

        if (c.HasOrder)
        {
            c.Activity = target != null ? "Fighting" : "Moving to position";
            if (MoveTowardPoint(c, c.OrderX, c.OrderY, 5000 + (int)(c.OrderX * 7 + c.OrderY * 131))) { c.HasOrder = false; c.Path.Clear(); }
        }
        else
        {
            c.Activity = target != null ? "Fighting" : "Holding position";
        }
    }
}
