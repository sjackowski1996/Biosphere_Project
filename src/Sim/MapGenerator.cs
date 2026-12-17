using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// Builds a <see cref="WorldMap"/> from <see cref="MapSettings"/>.
/// Deterministic: the same settings always give the same map.
/// Every stage uses its own salted RNG so changing one slider doesn't
/// reshuffle unrelated features.
/// </summary>
public static class MapGenerator
{
    // Tuning knobs. Change these to reshape every map.
    private const float TerrainScale = 0.035f;
    private const float WaterScale = 0.022f;
    private const float BaseDomeFraction = 0.30f;
    private const float ClearRadius = 12f;

    private static readonly (Deposit kind, float perArea, float radius, int amount, float outsideBias)[] DepositRules =
    {
        // kind,          patches per 256x256, base radius, base amount per tile, share placed outside dome
        (Deposit.Stone,  14f, 5.5f, 900, 0.5f),
        (Deposit.Iron,   12f, 5.0f, 800, 0.55f),
        (Deposit.Copper, 11f, 4.5f, 700, 0.55f),
        (Deposit.Xeno,    6f, 3.0f, 300, 0.85f),
        (Deposit.Resin,  16f, 4.5f, 400, 0.4f),
    };

    public static WorldMap Generate(MapSettings s)
    {
        int size = s.MapSize;
        var map = new WorldMap(size, size);
        ulong seed = s.SeedValue;
        map.Seed = seed;
        map.CenterX = size / 2f;
        map.CenterY = size / 2f;
        map.DomeRadius = Math.Clamp(size * BaseDomeFraction * s.DomeSize, 24f, size / 2f - 14f);

        GenerateTerrain(map, s, seed);
        MarkDome(map);
        PlaceWeakSpots(map, s, new Rng(Rng.Mix(seed, 7)));
        PlaceDeposits(map, s, seed);
        PlaceHives(map, s, new Rng(Rng.Mix(seed, 9)));
        ClearAroundCenter(map);
        PlaceStarterPond(map, new Rng(Rng.Mix(seed, 11)));
        PlaceFertileSoil(map, s, seed);
        PlaceWildFood(map, new Rng(Rng.Mix(seed, 17)));
        PlaceVents(map, s, new Rng(Rng.Mix(seed, 19)));
        return map;
    }

    private static void GenerateTerrain(WorldMap map, MapSettings s, ulong seed)
    {
        var height = new Noise2D(Rng.Mix(seed, 1));
        var moist = new Noise2D(Rng.Mix(seed, 2));
        var variant = new Noise2D(Rng.Mix(seed, 3));

        // Thresholds: higher roughness = more rock, higher water = more lakes.
        float rockThreshold = 0.47f - 0.13f * s.Roughness; // 0.47 halves the rock of the first prototype (0.42)
        float waterThreshold = s.Water <= 0.001f ? 9f : 0.48f - 0.14f * s.Water;

        for (int y = 0; y < map.H; y++)
        for (int x = 0; x < map.W; x++)
        {
            int i = map.Idx(x, y);
            float h = height.Fbm(x * TerrainScale, y * TerrainScale, 4);
            float m = moist.Fbm(x * WaterScale + 50f, y * WaterScale + 50f, 3);
            float v = variant.Fbm(x * 0.08f, y * 0.08f, 2);

            Terrain t = v > 0.08f ? Terrain.Moss : Terrain.Ground;
            if (m > waterThreshold) t = Terrain.Water;
            else if (m > waterThreshold - 0.05f) t = Terrain.Sand;
            else if (h > rockThreshold) t = Terrain.Rock;

            // Map border is always rock so nothing walks off the edge.
            if (x < 2 || y < 2 || x >= map.W - 2 || y >= map.H - 2) t = Terrain.Rock;
            map.Terrain[i] = t;
        }
    }

    private static void MarkDome(WorldMap map)
    {
        float r = map.DomeRadius;
        for (int y = 0; y < map.H; y++)
        for (int x = 0; x < map.W; x++)
        {
            float dx = x + 0.5f - map.CenterX, dy = y + 0.5f - map.CenterY;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            int i = map.Idx(x, y);
            // A 1.5-tile band is always 8-connected, so with no corner cutting
            // nothing can slip through the shield diagonally.
            if (d >= r - 0.75f && d < r + 0.75f) map.Ring[i] = WorldMap.RingSolid;
            else if (d < r - 0.75f) map.InDome[i] = true;
        }
    }

    private static void PlaceWeakSpots(WorldMap map, MapSettings s, Rng rng)
    {
        int count = DifficultyRules.For(s.Difficulty).WeakSpots;
        float start = rng.Range(0f, MathF.Tau);
        float halfWidth = 2.2f / map.DomeRadius; // about 4-5 tiles wide
        for (int k = 0; k < count; k++)
        {
            float a = start + k * MathF.Tau / count + rng.Range(-0.3f, 0.3f);
            var spot = new WeakSpot
            {
                Index = k,
                Angle = a,
                CenterX = map.CenterX + MathF.Cos(a) * map.DomeRadius,
                CenterY = map.CenterY + MathF.Sin(a) * map.DomeRadius,
            };
            map.WeakSpots.Add(spot);

            // Clear the ground on both sides so aliens can actually reach it.
            Clear(map, spot.CenterX, spot.CenterY, 5f);
            for (float t = 1; t < 14; t += 1f)
            {
                Clear(map, spot.CenterX + MathF.Cos(a) * t, spot.CenterY + MathF.Sin(a) * t, 2.5f);
                Clear(map, spot.CenterX - MathF.Cos(a) * t, spot.CenterY - MathF.Sin(a) * t, 2f);
            }
        }

        for (int y = 0; y < map.H; y++)
        for (int x = 0; x < map.W; x++)
        {
            int i = map.Idx(x, y);
            if (map.Ring[i] != WorldMap.RingSolid) continue;
            float a = MathF.Atan2(y + 0.5f - map.CenterY, x + 0.5f - map.CenterX);
            foreach (var spot in map.WeakSpots)
            {
                float diff = MathF.Abs(MathF.IEEERemainder(a - spot.Angle, MathF.Tau));
                if (diff <= halfWidth)
                {
                    map.Ring[i] = (byte)(2 + spot.Index);
                    spot.Tiles.Add(i);
                    break;
                }
            }
        }
    }

    private static void PlaceDeposits(WorldMap map, MapSettings s, ulong seed)
    {
        float areaFactor = (map.W * map.H) / (256f * 256f);
        foreach (var rule in DepositRules)
        {
            var ds = s.Dep(rule.kind);
            if (ds.Frequency <= 0.001f) continue;
            var rng = new Rng(Rng.Mix(seed, 100 + (ulong)rule.kind));
            var shape = new Noise2D(Rng.Mix(seed, 200 + (ulong)rule.kind));

            // A guaranteed starter deposit inside the dome (xeno sits near the edge).
            float startDist = rule.kind == Deposit.Xeno ? map.DomeRadius * 0.82f : rng.Range(0.28f, 0.5f) * map.DomeRadius;
            float startRadius = rule.radius * (rule.kind == Deposit.Xeno ? 0.7f : 1f) * MathF.Sqrt(s.StartingRichness);
            float ang = rng.Range(0f, MathF.Tau);
            Stamp(map, shape, rule.kind,
                map.CenterX + MathF.Cos(ang) * startDist, map.CenterY + MathF.Sin(ang) * startDist,
                Math.Max(2.2f, startRadius), (int)(rule.amount * s.StartingRichness * ds.Richness), clearTerrain: true);

            int patches = (int)MathF.Round(rule.perArea * areaFactor * ds.Frequency);
            for (int p = 0; p < patches; p++)
            {
                bool outside = rng.Chance(rule.outsideBias);
                float cx, cy;
                int tries = 0;
                do
                {
                    cx = rng.Range(4f, map.W - 4f);
                    cy = rng.Range(4f, map.H - 4f);
                    float d = Dist(cx, cy, map.CenterX, map.CenterY);
                    bool isOutside = d > map.DomeRadius + 2;
                    if (isOutside == outside && d > ClearRadius + 6) break;
                } while (++tries < 40);

                // Deposits farther from the shield generator are richer.
                float far = Dist(cx, cy, map.CenterX, map.CenterY) / map.DomeRadius;
                float richness = ds.Richness * (0.8f + 0.4f * far);
                float radius = rule.radius * ds.Size * rng.Range(0.7f, 1.3f);
                Stamp(map, shape, rule.kind, cx, cy, radius, (int)(rule.amount * richness), clearTerrain: false);
            }
        }
    }

    private static void Stamp(WorldMap map, Noise2D shape, Deposit kind, float cx, float cy, float radius, int amount, bool clearTerrain)
    {
        int r = (int)MathF.Ceiling(radius * 1.5f);
        for (int y = (int)cy - r; y <= (int)cy + r; y++)
        for (int x = (int)cx - r; x <= (int)cx + r; x++)
        {
            if (!map.InBounds(x, y) || x < 2 || y < 2 || x >= map.W - 2 || y >= map.H - 2) continue;
            int i = map.Idx(x, y);
            if (map.Ring[i] != WorldMap.RingNone) continue;
            float d = Dist(x + 0.5f, y + 0.5f, cx, cy) / radius;
            d += shape.Sample(x * 0.25f, y * 0.25f) * 0.35f;
            if (d >= 1f) continue;
            if (!map.Walkable(i))
            {
                if (!clearTerrain) continue;
                map.Terrain[i] = Terrain.Ground;
            }
            if (map.Deposit[i] != Deposit.None) continue;
            map.Deposit[i] = kind;
            map.Amount[i] = Math.Max(10, (int)(amount * (1.25f - d)));
        }
    }

    private static void PlaceHives(WorldMap map, MapSettings s, Rng rng)
    {
        if (s.HiveDensity <= 0.001f) return;
        float areaFactor = (map.W * map.H) / (256f * 256f);
        int target = Math.Max(1, (int)MathF.Round(12f * s.HiveDensity * areaFactor));
        float minDist = map.DomeRadius + 6f + 10f * s.HiveDistance;
        int tries = 0;
        while (map.Hives.Count < target && tries++ < target * 200)
        {
            int x = rng.Range(6, map.W - 6), y = rng.Range(6, map.H - 6);
            if (Dist(x, y, map.CenterX, map.CenterY) < minDist) continue;
            bool tooClose = false;
            foreach (var h in map.Hives)
                if (Dist(x, y, h.X, h.Y) < 12) { tooClose = true; break; }
            if (tooClose) continue;
            map.Hives.Add(new Hive(x, y));
            Clear(map, x, y, 2.5f);
        }

        // Always keep at least one hive close enough to matter (unless density is zero).
        if (map.Hives.Count == 0)
        {
            float a = rng.Range(0f, MathF.Tau);
            int x = (int)Math.Clamp(map.CenterX + MathF.Cos(a) * minDist, 6, map.W - 7);
            int y = (int)Math.Clamp(map.CenterY + MathF.Sin(a) * minDist, 6, map.H - 7);
            map.Hives.Add(new Hive(x, y));
            Clear(map, x, y, 2.5f);
        }
    }

    /// <summary>
    /// Colonists can only get water from lakes (wells, pumps), so every map gets
    /// a small pond a short walk from the landing site.
    /// </summary>
    private static void PlaceStarterPond(WorldMap map, Rng rng)
    {
        // Skip if a lake is already close enough.
        int cx = (int)map.CenterX, cy = (int)map.CenterY;
        for (int y = cy - 22; y <= cy + 22; y++)
        for (int x = cx - 22; x <= cx + 22; x++)
        {
            if (!map.InBounds(x, y)) continue;
            int i = map.Idx(x, y);
            if (map.IsWater(i) && map.InDome[i] && Dist(x, y, cx, cy) > ClearRadius + 2) return;
        }
        float a = rng.Range(0f, MathF.Tau);
        float d = ClearRadius + 7f;
        float px = map.CenterX + MathF.Cos(a) * d, py = map.CenterY + MathF.Sin(a) * d;
        float r = 3.4f;
        for (int y = (int)py - 6; y <= (int)py + 6; y++)
        for (int x = (int)px - 6; x <= (int)px + 6; x++)
        {
            if (!map.InBounds(x, y)) continue;
            int i = map.Idx(x, y);
            float dd = Dist(x + 0.5f, y + 0.5f, px, py);
            if (dd < r) { map.Terrain[i] = Terrain.Water; map.Deposit[i] = Deposit.None; map.Amount[i] = 0; }
            else if (dd < r + 1.2f && map.Deposit[i] == Deposit.None) map.Terrain[i] = Terrain.Sand;
        }
    }

    /// <summary>
    /// Fertile soil: smooth noise blobs, strongly boosted within a few tiles
    /// of water so lakeshores are the best farmland. Never on rock, sand, water or ore.
    /// </summary>
    private static void PlaceFertileSoil(WorldMap map, MapSettings s, ulong seed)
    {
        if (s.Fertility <= 0.001f) return;
        const int Reach = 9;
        // Distance to the nearest water tile, capped at Reach (multi-source BFS).
        var dist = new int[map.Count];
        Array.Fill(dist, Reach + 1);
        var queue = new Queue<int>();
        for (int i = 0; i < map.Count; i++)
            if (map.IsWater(i)) { dist[i] = 0; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int d = dist[i] + 1;
            if (d > Reach) continue;
            int x = i % map.W, y = i / map.W;
            if (x > 0 && dist[i - 1] > d) { dist[i - 1] = d; queue.Enqueue(i - 1); }
            if (x < map.W - 1 && dist[i + 1] > d) { dist[i + 1] = d; queue.Enqueue(i + 1); }
            if (y > 0 && dist[i - map.W] > d) { dist[i - map.W] = d; queue.Enqueue(i - map.W); }
            if (y < map.H - 1 && dist[i + map.W] > d) { dist[i + map.W] = d; queue.Enqueue(i + map.W); }
        }

        var noise = new Noise2D(Rng.Mix(seed, 13));
        float threshold = 0.47f - 0.2f * s.Fertility;
        for (int y = 0; y < map.H; y++)
        for (int x = 0; x < map.W; x++)
        {
            int i = map.Idx(x, y);
            var t = map.Terrain[i];
            if (t is Terrain.Rock or Terrain.Water || map.Deposit[i] != Deposit.None) continue;
            float n = noise.Fbm(x * 0.06f, y * 0.06f, 3);
            float shore = dist[i] <= Reach ? 1f - (dist[i] - 1) / (float)Reach : 0f;
            if (n + 0.55f * shore > threshold) map.Fertile[i] = true;
        }
        // Sand right at the water's edge turns into rich silt too.
        for (int i = 0; i < map.Count; i++)
            if (map.Terrain[i] == Terrain.Sand && map.Fertile[i]) map.Terrain[i] = Terrain.Ground;
    }

    public const int WildPlotsPerKind = 4;
    public static bool IsWildFood(Deposit d) => d is Deposit.WildGrain or Deposit.WildFruit or Deposit.WildVeg;

    /// <summary>Items per wild tile (placeholders).</summary>
    public static int WildAmount(Deposit d) => d switch { Deposit.WildGrain => 6, Deposit.WildFruit => 5, _ => 5 };

    /// <summary>
    /// A few small patches of wild grain, fruit and vegetables inside the shield,
    /// already grown at landfall. Picked by hand once; they never grow back.
    /// </summary>
    private static void PlaceWildFood(WorldMap map, Rng rng)
    {
        Deposit[] kinds = { Deposit.WildGrain, Deposit.WildFruit, Deposit.WildVeg };
        int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
        bool Free(int x, int y)
        {
            if (!map.InBounds(x, y)) return false;
            int i = map.Idx(x, y);
            if (!map.InDome[i] || !map.IsLand(i) || map.Terrain[i] == Terrain.Rock || map.Deposit[i] != Deposit.None) return false;
            // Keep the landing site itself clear.
            return Dist(x + 0.5f, y + 0.5f, map.CenterX, map.CenterY) > ClearRadius * 0.6f;
        }
        foreach (var kind in kinds)
        for (int plot = 0; plot < WildPlotsPerKind; plot++)
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                float a = rng.Range(0f, MathF.Tau), r = rng.Range(0.2f, 0.8f) * map.DomeRadius;
                int x = (int)(map.CenterX + MathF.Cos(a) * r), y = (int)(map.CenterY + MathF.Sin(a) * r);
                if (!Free(x, y)) continue;
                // Grow a small blob of 5-9 tiles from the seed tile.
                int want = rng.Range(5, 10), got = 0;
                var frontier = new List<(int x, int y)> { (x, y) };
                while (frontier.Count > 0 && got < want)
                {
                    int k = rng.Range(0, frontier.Count);
                    var (cx, cy) = frontier[k];
                    frontier.RemoveAt(k);
                    if (!Free(cx, cy)) continue;
                    int i = map.Idx(cx, cy);
                    map.Deposit[i] = kind;
                    map.Amount[i] = WildAmount(kind);
                    got++;
                    for (int d = 0; d < 4; d++) frontier.Add((cx + dx[d], cy + dy[d]));
                }
                break;
            }
        }
    }

    /// <summary>Geothermal vents at the default slider, for a dome of the default size.</summary>
    public const float VentsPerDome = 3f;

    /// <summary>
    /// Geothermal vents: a few small dark-red patches inside the shield. They never run out
    /// and can't be dug up; a Geothermal Plant (tier 2) built over one makes steady power.
    /// Placed last with their own random stream, so a seed's other features don't move.
    /// </summary>
    private static void PlaceVents(WorldMap map, MapSettings s, Rng rng)
    {
        float freq = s.Dep(Deposit.Vent).Frequency;
        if (freq <= 0.001f) return;
        float domeScale = map.DomeRadius * map.DomeRadius / (76.8f * 76.8f);
        int count = Math.Max(1, (int)MathF.Round(VentsPerDome * freq * domeScale));
        int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
        bool Free(int x, int y)
        {
            if (!map.InBounds(x, y)) return false;
            int i = map.Idx(x, y);
            if (!map.InDome[i] || !map.IsLand(i) || map.Terrain[i] == Terrain.Rock || map.Deposit[i] != Deposit.None) return false;
            return Dist(x + 0.5f, y + 0.5f, map.CenterX, map.CenterY) > ClearRadius;
        }
        for (int v = 0; v < count; v++)
        {
            for (int attempt = 0; attempt < 80; attempt++)
            {
                float a = rng.Range(0f, MathF.Tau), r = rng.Range(0.25f, 0.85f) * map.DomeRadius;
                int x = (int)(map.CenterX + MathF.Cos(a) * r), y = (int)(map.CenterY + MathF.Sin(a) * r);
                // A 2x2 core so a plant always fits, plus a few loose tiles around it.
                if (!Free(x, y) || !Free(x + 1, y) || !Free(x, y + 1) || !Free(x + 1, y + 1)) continue;
                var tiles = new List<(int x, int y)> { (x, y), (x + 1, y), (x, y + 1), (x + 1, y + 1) };
                int extra = rng.Range(1, 4);
                for (int k = 0; k < extra; k++)
                {
                    var (bx, by) = tiles[rng.Range(0, tiles.Count)];
                    int d = rng.Range(0, 4);
                    if (Free(bx + dx[d], by + dy[d])) tiles.Add((bx + dx[d], by + dy[d]));
                }
                foreach (var (tx, ty) in tiles)
                {
                    int i = map.Idx(tx, ty);
                    map.Deposit[i] = Deposit.Vent;
                    map.Amount[i] = 0; // nothing to dig: vents are never harvested or used up
                }
                break;
            }
        }
    }

    public static int CountVentTilesInDome(WorldMap map)
    {
        int n = 0;
        for (int i = 0; i < map.Count; i++) if (map.InDome[i] && map.Deposit[i] == Deposit.Vent) n++;
        return n;
    }

    private static void ClearAroundCenter(WorldMap map)
    {
        for (int y = 0; y < map.H; y++)
        for (int x = 0; x < map.W; x++)
        {
            if (Dist(x + 0.5f, y + 0.5f, map.CenterX, map.CenterY) > ClearRadius) continue;
            int i = map.Idx(x, y);
            if (!map.Walkable(i)) map.Terrain[i] = Terrain.Ground;
            map.Deposit[i] = Deposit.None;
            map.Amount[i] = 0;
        }
    }

    /// <summary>Turns rock and water into ground within a radius (keeps deposits).</summary>
    private static void Clear(WorldMap map, float cx, float cy, float radius)
    {
        int r = (int)MathF.Ceiling(radius);
        for (int y = (int)cy - r; y <= (int)cy + r; y++)
        for (int x = (int)cx - r; x <= (int)cx + r; x++)
        {
            if (x < 2 || y < 2 || x >= map.W - 2 || y >= map.H - 2) continue;
            if (Dist(x + 0.5f, y + 0.5f, cx, cy) > radius) continue;
            int i = map.Idx(x, y);
            if (!map.Walkable(i)) map.Terrain[i] = Terrain.Ground;
        }
    }

    private static float Dist(float ax, float ay, float bx, float by)
    {
        float dx = ax - bx, dy = ay - by;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Summary numbers for the preview panel.</summary>
    public static Dictionary<Deposit, long> CountDepositsInDome(WorldMap map)
    {
        var result = new Dictionary<Deposit, long>();
        for (int i = 0; i < map.Count; i++)
        {
            if (!map.InDome[i] || map.Deposit[i] is Deposit.None or Deposit.Vent) continue;
            result.TryGetValue(map.Deposit[i], out long v);
            result[map.Deposit[i]] = v + map.Amount[i];
        }
        return result;
    }
}
