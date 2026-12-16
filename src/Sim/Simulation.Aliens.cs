using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>Raids, alien movement and attacks, turrets.</summary>
public sealed partial class Simulation
{
    private const float AlienAggroRange = 4.5f;
    private readonly Inventory _remains = new();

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
        // Prototype shortcut: remains go straight to the nearest warehouse. Later they can drop as piles to gather.
        _remains.Clear();
        _remains.Add(Res.AlienRemains, a.Kind == AlienKind.Brute ? 3 : 1);
        StoreNear(_remains, a.X, a.Y);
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
            if (here >= 0 && Buildings[here] is { Alive: true, IsFloor: false } standingOn)
            {
                AttackBuilding(a, standingOn);
                continue;
            }
            if (Flow.Dist[tile] == FlowField.Unreachable) continue;
            int next = Flow.Next(tile, ShieldOpen, false);
            if (next < 0) continue;
            int bid = BuildingAt[next] - 1;
            if (bid >= 0 && Buildings[bid] is { Alive: true, IsFloor: false } blocker)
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
        if (bid >= 0 && t != TileOf(a.X, a.Y) && Buildings[bid] is { IsFloor: false }) return false; // don't walk into buildings, attack them instead
        a.X = nx;
        a.Y = ny;
        return true;
    }
}
