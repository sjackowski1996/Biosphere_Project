using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// One Dijkstra pass from the shield generator over the whole map gives every
/// tile a distance. Each alien just steps to its cheapest neighbour, so a swarm
/// of any size costs the same to path. Buildings are passable at a high cost:
/// aliens go around walls when they can and chew through them when they can't.
/// </summary>
public sealed class FlowField
{
    public const int Unreachable = int.MaxValue;
    private const int StraightCost = 10, DiagonalCost = 14;
    public int BuildingCost = 120;

    private readonly WorldMap _map;
    public readonly int[] Dist;
    private readonly PriorityQueue<int, int> _queue = new();

    private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };

    public FlowField(WorldMap map)
    {
        _map = map;
        Dist = new int[map.Count];
    }

    public bool Passable(int i, bool shieldOpen, bool solarFlare)
    {
        if (!_map.Walkable(i)) return false;
        byte ring = _map.Ring[i];
        if (ring == WorldMap.RingNone) return true;
        if (solarFlare) return true;
        return ring >= 2 && shieldOpen;
    }

    public void Compute(IReadOnlyList<int> targets, int[] buildingAt, bool shieldOpen, bool solarFlare)
    {
        Array.Fill(Dist, Unreachable);
        _queue.Clear();
        foreach (int t in targets)
        {
            Dist[t] = 0;
            _queue.Enqueue(t, 0);
        }

        int w = _map.W, h = _map.H;
        while (_queue.TryDequeue(out int cur, out int d))
        {
            if (d > Dist[cur]) continue;
            int cx = cur % w, cy = cur / w;
            for (int k = 0; k < 8; k++)
            {
                int nx = cx + Dx[k], ny = cy + Dy[k];
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int ni = ny * w + nx;
                if (!Passable(ni, shieldOpen, solarFlare)) continue;
                if (k >= 4 && (!Passable(cy * w + nx, shieldOpen, solarFlare) || !Passable(ny * w + cx, shieldOpen, solarFlare)))
                    continue;
                int step = k < 4 ? StraightCost : DiagonalCost;
                if (buildingAt[cur] > 0) step += BuildingCost;
                int nd = d + step;
                if (nd < Dist[ni])
                {
                    Dist[ni] = nd;
                    _queue.Enqueue(ni, nd);
                }
            }
        }
    }

    /// <summary>Cheapest neighbour of tile i, or -1 if none is better.</summary>
    public int Next(int i, bool shieldOpen, bool solarFlare)
    {
        int w = _map.W, h = _map.H;
        int cx = i % w, cy = i / w;
        int best = -1, bestD = Dist[i];
        for (int k = 0; k < 8; k++)
        {
            int nx = cx + Dx[k], ny = cy + Dy[k];
            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
            int ni = ny * w + nx;
            if (Dist[ni] >= bestD) continue;
            if (k >= 4 && (!Passable(cy * w + nx, shieldOpen, solarFlare) || !Passable(ny * w + cx, shieldOpen, solarFlare)))
                continue;
            best = ni;
            bestD = Dist[ni];
        }
        return best;
    }
}
