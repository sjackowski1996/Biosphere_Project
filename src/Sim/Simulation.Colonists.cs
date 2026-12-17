using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>Colonist needs, schedule, jobs, movement and soldiering.</summary>
public sealed partial class Simulation
{
    // Colonist tuning (per second of game time, tuned for a 12-minute day).
    private const float ColonistSpeed = 2.6f;
    private const float SoldierCooldown = 0.7f;

    // ------------------------------------------------------------------ orders from the player

    public void SetDrafted(IEnumerable<Colonist> list, bool drafted)
    {
        int n = 0, refused = 0;
        foreach (var c in list)
        {
            if (!c.Alive || c.Drafted == drafted) continue;
            if (drafted && MechRiddenBy(c) != null) continue; // already fighting, inside a mech
            if (drafted && RefusesDraft(c)) { refused++; continue; }
            c.Drafted = drafted;
            c.HasOrder = false;
            AbortJob(c);
            if (drafted) c.Workplace = -1;
            n++;
        }
        _assignTimer = 0;
        if (n > 0) AddEvent(EventLevel.Info, drafted ? $"{n} colonists drafted." : $"{n} colonists back to work.");
        if (refused > 0) AddEvent(EventLevel.Warning, refused == 1 ? "1 colonist refused to be drafted: morale below 30." : $"{refused} colonists refused to be drafted: morale below 30.");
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
            if (b != null) { b.WorkersPresent = 0; b.MechsPresent = 0; b.MechBoost = 1f; b.CrewCount = 0; b.CrewSum = 0; }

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

            // 1. Sleep from dusk to dawn. Unfinished jobs are dropped. Before bed they
            //    have the evening drink (and the day's meal, if they never got one).
            bool sleepTime = NightShift(c) ? Day.Phase == DayPhase.Day : nightTime;
            if (sleepTime)
            {
                // Finish a delivery that's already in hand, then go to bed.
                if (c.Job is { Kind: JobKind.Haul, Stage: 1 }) { RunJob(c); continue; }
                if (c.Job is not { Kind: JobKind.Eat or JobKind.Drink }) AbortJob(c);
                else { RunJob(c); continue; }
                if (c.State != ColonistState.Sleeping && c.NeedRetryTimer <= 0)
                {
                    if ((WantsDrink(c) && TryClaimConsume(c, food: false)) || (WantsMeal(c) && TryClaimConsume(c, food: true)))
                    {
                        RunJob(c);
                        continue;
                    }
                    c.NeedRetryTimer = 3f;
                }
                c.NeedRetryTimer -= Dt;
                DoSleep(c);
                continue;
            }

            // Awake and assigned to a production building: they count toward its staff the
            // whole time, including while fetching its inputs, eating or walking to it.
            CountAsStaff(c);

            // 2. Eat and drink before anything else (unless carrying a load).
            if (c.Job == null || (c.Job.Kind == JobKind.Haul && c.Job.Stage == 0) || c.Job.Kind is JobKind.Build or JobKind.Upgrade or JobKind.Repair)
            {
                // Breakfast (one meal, one drink) first thing; if there was nothing, keep looking all day.
                bool thirsty = WantsDrink(c), hungry = WantsMeal(c);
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

    /// <summary>Production buildings whose assigned colonists count as staff wherever they are (not storage, shops, pads, bays or harvest zones, which run their own errands).</summary>
    private static bool StaffedOnAssignment(Building b) =>
        b.Operational && !b.Def.IsWarehouse && !b.Def.IsShop && !b.Def.IsPad && !b.Def.IsMechBay && b.Type != BType.HarvestZone;

    private void CountAsStaff(Colonist c)
    {
        if (c.Workplace < 0 || GetBuilding(c.Workplace) is not { } w || !StaffedOnAssignment(w)) return;
        w.WorkersPresent++;
        w.CrewCount++;
        w.CrewSum += ColonistWorkFactor(c);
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

    /// <summary>Walking speed in tiles per second: colonists slow down when exhausted or laden.</summary>
    private float MoveSpeed(Unit u)
    {
        if (u is Mech m) return MechMoveSpeed(m) * RoadFactor(m);
        var c = (Colonist)u;
        return RoadFactor(c) * ColonistSpeed * (c.Exhausted ? ExhaustedSpeed : 1f) * (c.CarryAmount > 0 ? 0.85f : 1f);
    }

    /// <summary>How fast a unit builds, repairs and harvests compared to a rested, fed colonist at neutral morale.</summary>
    private float WorkFactor(Unit u)
    {
        if (u is Mech m) return MechWorkSpeed(m);
        var c = (Colonist)u;
        return ColonistWorkFactor(c);
    }

    /// <summary>Exhausted 75%, Hungry/Starving slower, morale up to +15% (70+) or down to -15% (below 30).</summary>
    public static float ColonistWorkFactor(Colonist c) => (c.Exhausted ? ExhaustedSpeed : 1f) * HungerFactor(c) * MoraleFactor(c);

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
            c.AttackCooldown = SoldierCooldown * (c.Exhausted ? 1f / ExhaustedSpeed : 1f);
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
