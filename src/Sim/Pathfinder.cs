using System;
using System.Collections.Generic;

namespace Biosphere.Sim;

/// <summary>
/// A* on the tile grid for colonists. Eight directions, no corner cutting.
/// Reuses its arrays between searches (generation stamps) so it does not
/// allocate per request. Goal is a rectangle so colonists can walk up to
/// buildings they cannot stand inside.
/// </summary>
public sealed class Pathfinder
{
    private readonly int _w, _h;
    private readonly Func<int, bool> _passable;
    /// <summary>Tiles that are quicker to walk (roads). A step between two of them costs <see cref="FastCost"/>.</summary>
    private readonly Func<int, bool> _fast;
    public const float FastCost = 0.8f;
    private readonly float[] _g;
    private readonly int[] _parent;
    private readonly int[] _stamp;
    private readonly bool[] _closed;
    private int _gen;
    private readonly PriorityQueue<int, float> _open = new();

    public int MaxExpanded = 40000;

    private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };
    private static readonly float[] Cost = { 1, 1, 1, 1, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

    public Pathfinder(int w, int h, Func<int, bool> passable, Func<int, bool> fast = null)
    {
        _fast = fast;
        _w = w;
        _h = h;
        _passable = passable;
        int n = w * h;
        _g = new float[n];
        _parent = new int[n];
        _stamp = new int[n];
        _closed = new bool[n];
    }

    /// <summary>
    /// Finds a path from (sx,sy) to any tile inside the goal rectangle
    /// (gx,gy,gw,gh) grown by <paramref name="margin"/>. Returns false when unreachable.
    /// </summary>
    public bool Find(int sx, int sy, int gx, int gy, int gw, int gh, int margin, List<int> result)
    {
        result.Clear();
        int minX = gx - margin, minY = gy - margin, maxX = gx + gw - 1 + margin, maxY = gy + gh - 1 + margin;
        bool InGoal(int x, int y) => x >= minX && y >= minY && x <= maxX && y <= maxY;
        float H(int x, int y)
        {
            int dx = Math.Max(0, Math.Max(minX - x, x - maxX));
            int dy = Math.Max(0, Math.Max(minY - y, y - maxY));
            float h = Math.Max(dx, dy) + 0.4142f * Math.Min(dx, dy);
            // With roads, the cheapest step is a road step: keep the estimate admissible.
            return _fast == null ? h : h * FastCost;
        }

        if (sx < 0 || sy < 0 || sx >= _w || sy >= _h) return false;
        if (InGoal(sx, sy)) return true;

        _gen++;
        _open.Clear();
        int start = sy * _w + sx;
        Touch(start);
        _g[start] = 0;
        _parent[start] = -1;
        _open.Enqueue(start, H(sx, sy));
        int expanded = 0;

        while (_open.Count > 0)
        {
            int cur = _open.Dequeue();
            if (_closed[cur]) continue;
            _closed[cur] = true;
            int cx = cur % _w, cy = cur / _w;
            if (InGoal(cx, cy))
            {
                for (int p = cur; p != start; p = _parent[p]) result.Add(p);
                result.Reverse();
                return true;
            }
            if (++expanded > MaxExpanded) return false;

            for (int d = 0; d < 8; d++)
            {
                int nx = cx + Dx[d], ny = cy + Dy[d];
                if (nx < 0 || ny < 0 || nx >= _w || ny >= _h) continue;
                int ni = ny * _w + nx;
                bool goalTile = InGoal(nx, ny);
                if (!goalTile && !_passable(ni)) continue;
                if (d >= 4)
                {
                    // No cutting corners past blocked tiles.
                    if (!_passable(cy * _w + nx) || !_passable(ny * _w + cx)) continue;
                }
                Touch(ni);
                if (_closed[ni]) continue;
                float step = Cost[d];
                if (_fast != null && _fast(cur) && _fast(ni)) step *= FastCost;
                float ng = _g[cur] + step;
                if (ng < _g[ni])
                {
                    _g[ni] = ng;
                    _parent[ni] = cur;
                    _open.Enqueue(ni, ng + H(nx, ny));
                }
            }
        }
        return false;
    }

    private void Touch(int i)
    {
        if (_stamp[i] == _gen) return;
        _stamp[i] = _gen;
        _g[i] = float.MaxValue;
        _closed[i] = false;
    }
}
