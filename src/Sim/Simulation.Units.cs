using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

public sealed partial class Simulation
{
    // Colonist tuning (per second of game time, tuned for a 12-minute day).
    private const float ColonistSpeed = 2.6f;
    private const float FoodDrain = 1.5f / ReferenceDaySeconds;   // eats ~3 food a day
    private const float WaterDrain = 2.0f / ReferenceDaySeconds;  // drinks ~4 water a day
    private const float RestDrain = 1f / (0.75f * ReferenceDaySeconds);
    private const float RestGainBed = 1f / (0.28f * ReferenceDaySeconds);
    private const float StarveDamage = 100f / 240f;
    private const float SoldierRange = 7f, SoldierDamage = 7f, SoldierCooldown = 0.7f;
    private const float AlienAggroRange = 4.5f;

    // ------------------------------------------------------------------ orders from the player

    public void SetDrafted(IEnumerable<Colonist> list, bool drafted)
    {
        int n = 0;
        foreach (var c in list)
        {
            if (!c.Alive || c.Drafted == drafted) continue;
            c.Drafted = drafted;
            c.HasOrder = false;
            c.Path.Clear();
            c.PathIndex = 0;
            c.PathGoal = -1;
            if (drafted) { c.Workplace = -1; c.BuildTarget = -1; }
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
        bool sleepTime = Day.Phase is DayPhase.Dusk or DayPhase.Night;

        // Reset per-tick building counters.
        foreach (var b in Buildings) if (b != null) b.WorkersPresent = 0;

        foreach (var c in Colonists)
        {
            if (!c.Alive) continue;
            c.PrevX = c.X;
            c.PrevY = c.Y;
            UpdateNeeds(c);
            if (!c.Alive) continue;

            if (c.Drafted)
            {
                UpdateSoldier(c);
                continue;
            }

            bool exhausted = c.Rest < 0.08f;
            bool wantsSleep = exhausted || (sleepTime && c.State == ColonistState.Sleeping) ||
                              (sleepTime && c.Rest < 0.98f);
            if (c.State == ColonistState.Sleeping && !sleepTime && c.Rest > 0.3f) wantsSleep = false;

            if (wantsSleep) { DoSleep(c); continue; }

            if (c.BuildTarget >= 0 && GetBuilding(c.BuildTarget) is { } site && site.UnderConstruction)
            {
                DoBuild(c, site);
                continue;
            }
            if (c.Workplace >= 0 && GetBuilding(c.Workplace) is { } work && work.Operational)
            {
                DoWork(c, work);
                continue;
            }
            DoIdle(c);
        }
    }

    private void UpdateNeeds(Colonist c)
    {
        bool sleeping = c.State == ColonistState.Sleeping;
        c.Food -= FoodDrain * Dt;
        c.Water -= WaterDrain * Dt;
        if (c.Food < 0.5f && Inv.TryTake(Res.Food, 1)) c.Food += 0.5f;
        if (c.Water < 0.5f && Inv.TryTake(Res.Water, 1)) c.Water += 0.5f;
        c.Food = Math.Clamp(c.Food, 0, 1);
        c.Water = Math.Clamp(c.Water, 0, 1);

        if (sleeping)
        {
            bool inBed = c.Bed >= 0 && GetBuilding(c.Bed) is { } bed && bed.Operational &&
                         Dist2(c.X, c.Y, bed.CenterX, bed.CenterY) < (bed.Def.W + 1) * (bed.Def.W + 1);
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
        c.Activity = bed != null ? "Sleeping" : "Sleeping rough (no bed)";
    }

    private void DoBuild(Colonist c, Building site)
    {
        if (!MoveTowardBuilding(c, site, 1, 2000 + site.Id))
        {
            c.State = ColonistState.Idle;
            c.Activity = $"Walking to build {site.Def.Name}";
            return;
        }
        c.State = ColonistState.Building;
        c.Activity = $"Building {site.Def.Name}";
        float speed = c.Rest < 0.2f ? 0.6f : 1f;
        site.BuildProgress += Dt * speed;
        site.Hp = site.Def.MaxHp * (0.25f + 0.75f * Math.Min(1f, site.BuildProgress / site.Def.BuildWork));
        if (site.BuildProgress >= site.Def.BuildWork)
        {
            FinishConstruction(site);
            c.BuildTarget = -1;
        }
    }

    private void DoWork(Colonist c, Building work)
    {
        if (!MoveTowardBuilding(c, work, 1, 3000 + work.Id))
        {
            c.State = ColonistState.Idle;
            c.Activity = $"Commuting to {work.Def.Name}";
            return;
        }
        c.State = ColonistState.Working;
        c.Activity = $"Working at {work.Def.Name}";
        work.WorkersPresent++;
    }

    private void DoIdle(Colonist c)
    {
        c.State = ColonistState.Idle;
        c.Activity = "Idle";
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
    private bool MoveTowardBuilding(Colonist c, Building b, int margin, int key)
    {
        int tx = (int)MathF.Floor(c.X), ty = (int)MathF.Floor(c.Y);
        if (tx >= b.X - margin && ty >= b.Y - margin && tx < b.X + b.Def.W + margin && ty < b.Y + b.Def.H + margin)
        {
            c.Path.Clear();
            c.PathIndex = 0;
            return true;
        }
        if (c.PathGoal != key || (!c.Moving && c.RepathTimer <= 0))
        {
            c.PathGoal = key;
            c.PathIndex = 0;
            if (!Paths.Find(tx, ty, b.X, b.Y, b.Def.W, b.Def.H, margin, c.Path)) c.RepathTimer = 3f;
        }
        c.RepathTimer -= Dt;
        FollowPath(c);
        return false;
    }

    private bool MoveTowardPoint(Colonist c, float x, float y, int key)
    {
        if (Dist2(c.X, c.Y, x, y) < 0.04f) return true;
        int tx = (int)MathF.Floor(c.X), ty = (int)MathF.Floor(c.Y);
        int gx = (int)MathF.Floor(x), gy = (int)MathF.Floor(y);
        if (tx == gx && ty == gy)
        {
            StepToward(c, x, y, ColonistSpeed);
            return false;
        }
        if (c.PathGoal != key || (!c.Moving && c.RepathTimer <= 0))
        {
            c.PathGoal = key;
            c.PathIndex = 0;
            if (!Paths.Find(tx, ty, gx, gy, 1, 1, 0, c.Path)) { c.RepathTimer = 2f; c.HasOrder = false; }
        }
        c.RepathTimer -= Dt;
        FollowPath(c);
        return false;
    }

    private void FollowPath(Colonist c)
    {
        if (!c.Moving) return;
        float speed = ColonistSpeed * (c.Rest < 0.15f ? 0.6f : 1f);
        int next = c.Path[c.PathIndex];
        float nx = next % Map.W + 0.5f, ny = next / Map.W + 0.5f;
        if (StepToward(c, nx, ny, speed)) c.PathIndex++;
    }

    private static bool StepToward(Colonist c, float x, float y, float speed)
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
        float best = SoldierRange * SoldierRange;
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
            DamageAlien(target, SoldierDamage);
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

    // ------------------------------------------------------------------ aliens

    private void SpawnRaid(int size)
    {
        // Hives that can actually reach the dome tonight.
        var hives = new List<Hive>();
        foreach (var h in Map.Hives)
        {
            int i = Map.Idx(h.X, h.Y);
            if (Flow.Dist[i] != FlowField.Unreachable) hives.Add(h);
        }
        if (hives.Count == 0) return;

        // Pick a weak spot, attack from the hives closest to it.
        var spot = Map.WeakSpots[_rng.Range(0, Map.WeakSpots.Count)];
        hives.Sort((a, b) => Dist2(a.X, a.Y, spot.CenterX, spot.CenterY).CompareTo(Dist2(b.X, b.Y, spot.CenterX, spot.CenterY)));
        int used = Math.Min(hives.Count, 1 + size / 15);
        int brutes = Day.Day >= Rules.GraceDays + 3 ? size / 8 : 0;

        for (int n = 0; n < size; n++)
        {
            var h = hives[n % used];
            float x = h.X + 0.5f + _rng.Range(-2f, 2f), y = h.Y + 0.5f + _rng.Range(-2f, 2f);
            int t = TileOf(x, y);
            if (t < 0 || !Map.Walkable(t)) { x = h.X + 0.5f; y = h.Y + 0.5f; }
            SpawnAlien(n < brutes ? AlienKind.Brute : AlienKind.Skitter, x, y);
        }

        var first = hives[0];
        AddEvent(EventLevel.Danger,
            $"Night raid! {size} aliens are coming from the {Compass(first.X - Map.CenterX, first.Y - Map.CenterY)}.",
            spot.CenterX, spot.CenterY);
    }

    public Alien SpawnAlien(AlienKind kind, float x, float y)
    {
        float hpMult = Rules.AlienHealthMult * (1f + 0.04f * Math.Max(0, Day.Day - 1));
        var a = new Alien { Id = _nextAlienId++, Kind = kind, X = x, Y = y, PrevX = x, PrevY = y };
        switch (kind)
        {
            case AlienKind.Brute:
                a.MaxHp = 220 * hpMult; a.Speed = 1.3f; a.Damage = 35; a.AttackInterval = 1.4f;
                break;
            default:
                a.MaxHp = 28 * hpMult; a.Speed = 3.0f; a.Damage = 5; a.AttackInterval = 0.8f;
                break;
        }
        a.Hp = a.MaxHp;
        Aliens.Add(a);
        return a;
    }

    public int PlannedRaidSize()
    {
        if (!Rules.Raids || Map.Hives.Count == 0) return 0;
        int day = Day.Day;
        if (day < Rules.GraceDays) return 0;
        float size = Rules.RaidBase + Rules.RaidGrowthPerDay * (day - Rules.GraceDays) + Pollution / 40f;
        size *= 0.6f + 0.4f * Math.Min(Settings.HiveDensity, 2.5f);
        return Math.Clamp((int)MathF.Round(size), 1, 500);
    }

    private void DamageAlien(Alien a, float dmg)
    {
        if (!a.Alive) return;
        a.Hp -= dmg;
        if (a.Hp > 0) return;
        a.Alive = false;
        AliensKilled++;
        Inv.Add(Res.AlienRemains, a.Kind == AlienKind.Brute ? 3 : 1);
    }

    private void UpdateTurrets()
    {
        foreach (var b in Buildings)
        {
            if (b == null || !b.Operational || !b.Def.IsTurret) continue;
            float power = b.Network >= 0 ? b.PowerSatisfaction : 0f;
            b.Status = b.Network < 0 || power <= 0.01f ? BuildingStatus.NoPower
                : power < 0.99f ? BuildingStatus.LowPower : BuildingStatus.Ok;
            b.TurretCooldown -= Dt * power;
            if (b.TurretCooldown > 0 || Aliens.Count == 0) continue;

            Alien target = null;
            float best = b.Def.TurretRange * b.Def.TurretRange;
            foreach (var a in Aliens)
            {
                if (!a.Alive) continue;
                float d = Dist2(b.CenterX, b.CenterY, a.X, a.Y);
                if (d < best) { best = d; target = a; }
            }
            if (target == null) continue;
            b.TurretCooldown = b.Def.TurretCooldown;
            PendingShots.Add(new Shot(b.CenterX, b.CenterY, target.X, target.Y, false));
            DamageAlien(target, b.Def.TurretDamage);
        }
    }

    private void UpdateAliens()
    {
        foreach (var a in Aliens)
        {
            if (!a.Alive) continue;
            a.PrevX = a.X;
            a.PrevY = a.Y;
            a.AttackCooldown -= Dt;
            int tile = TileOf(a.X, a.Y);
            if (tile < 0) { a.Alive = false; continue; }
            bool inside = Map.InDome[tile];

            // 1. Colonists nearby: chase and bite.
            Colonist prey = null;
            float best = AlienAggroRange * AlienAggroRange;
            if (inside)
            {
                foreach (var c in Colonists)
                {
                    if (!c.Alive) continue;
                    float d = Dist2(a.X, a.Y, c.X, c.Y);
                    if (d < best) { best = d; prey = c; }
                }
            }
            if (prey != null)
            {
                if (best < 0.8f * 0.8f)
                {
                    if (a.AttackCooldown <= 0)
                    {
                        a.AttackCooldown = a.AttackInterval;
                        prey.Hp -= a.Damage;
                        PendingShots.Add(new Shot(a.X, a.Y, prey.X, prey.Y, true));
                        if (prey.Hp <= 0) KillColonist(prey, "was killed by aliens");
                    }
                    continue;
                }
                if (StepAlien(a, prey.X, prey.Y)) continue;
            }

            // 2. Follow the flow field toward the shield generator, chewing through what's in the way.
            int here = BuildingAt[tile] - 1;
            if (here >= 0 && Buildings[here] is { Alive: true } standingOn)
            {
                AttackBuilding(a, standingOn);
                continue;
            }
            if (Flow.Dist[tile] == FlowField.Unreachable) continue;
            int next = Flow.Next(tile, ShieldOpen, false);
            if (next < 0) continue;
            int bid = BuildingAt[next] - 1;
            if (bid >= 0 && Buildings[bid] is { Alive: true } blocker)
            {
                AttackBuilding(a, blocker);
                continue;
            }
            StepAlien(a, next % Map.W + 0.5f, next / Map.W + 0.5f);
        }
    }

    private void AttackBuilding(Alien a, Building b)
    {
        if (a.AttackCooldown > 0) return;
        a.AttackCooldown = a.AttackInterval;
        PendingShots.Add(new Shot(a.X, a.Y, b.CenterX, b.CenterY, true));
        DamageBuilding(b, a.Damage);
    }

    /// <summary>Moves an alien toward a point if the tile ahead is passable for it.</summary>
    private bool StepAlien(Alien a, float x, float y)
    {
        float dx = x - a.X, dy = y - a.Y;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 1e-4f) return true;
        float step = Math.Min(d, a.Speed * Dt);
        float nx = a.X + dx / d * step, ny = a.Y + dy / d * step;
        int t = TileOf(nx, ny);
        if (t < 0 || !Flow.Passable(t, ShieldOpen, false)) return false;
        int bid = BuildingAt[t] - 1;
        if (bid >= 0 && t != TileOf(a.X, a.Y)) return false; // don't walk into buildings, attack them instead
        a.X = nx;
        a.Y = ny;
        return true;
    }
}
