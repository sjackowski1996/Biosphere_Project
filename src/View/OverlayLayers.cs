using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere.View;

/// <summary>Power overlay (F1): pole coverage, wires and anything that isn't powered.</summary>
public partial class PowerOverlay : Node2D
{
    private GameScreen _game;
    private int _seen = -1;
    private float _timer;

    public void Init(GameScreen game) => _game = game;

    public void Refresh(float delta)
    {
        _timer -= delta;
        if (_game.Sim.BuildingsVersion != _seen || _timer <= 0)
        {
            _seen = _game.Sim.BuildingsVersion;
            _timer = 0.5f;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        var sim = _game.Sim;
        const float T = Palette.TileSize;
        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive || !b.Def.IsPole || b.UnderConstruction) continue;
            float r = b.Def.SupplyRadius;
            var net = b.Network >= 0 && b.Network < sim.Power.Networks.Count ? sim.Power.Networks[b.Network] : null;
            var tint = net == null ? Palette.Power : net.Satisfaction > 0.99f ? Palette.Power : net.Satisfaction > 0.4f ? Palette.Warn : Palette.Bad;
            var rect = new Rect2((b.CenterX - r) * T, (b.CenterY - r) * T, r * 2 * T, r * 2 * T);
            DrawRect(rect, new Color(tint, 0.10f));
            DrawRect(rect, new Color(tint, 0.35f), false, 1f);
        }
        foreach (var (a, b) in sim.Power.Wires)
            DrawLine(new Vector2(a.CenterX * T, a.CenterY * T), new Vector2(b.CenterX * T, b.CenterY * T), new Color(Palette.Power, 0.9f), 2f);

        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive) continue;
            bool onGrid = b.Def.PowerUse > 0 || b.Def.IsGenerator || b.Def.IsBattery;
            if (!onGrid || b.Def.IsPole && b.Def.Type != BType.Lander) continue;
            var rect = new Rect2(b.X * T, b.Y * T, b.W * T, b.H * T);
            if (b.Network < 0)
                DrawRect(rect, new Color(Palette.Bad, 0.9f), false, 2f);
            else if (b.Def.IsGenerator)
                DrawRect(rect, new Color(Palette.Good, 0.9f), false, 2f);
        }
    }
}

/// <summary>
/// Things redrawn every frame: shot tracers, selection rings, the build
/// cursor, box select and move markers. Everything goes in one batched pass.
/// </summary>
public partial class FxLayer : Node2D
{
    private struct Tracer
    {
        public Vector2 A, B;
        public float Life;
        public bool Alien;
    }

    private GameScreen _game;
    private readonly List<Tracer> _tracers = new();
    private readonly List<Vector2> _linePoints = new();
    private readonly List<Color> _lineColors = new();
    private float _time;

    public void Init(GameScreen game) => _game = game;

    public void Refresh(float delta)
    {
        var sim = _game.Sim;
        const float T = Palette.TileSize;
        _time += delta;
        foreach (var s in sim.PendingShots)
            _tracers.Add(new Tracer { A = new Vector2(s.X1 * T, s.Y1 * T), B = new Vector2(s.X2 * T, s.Y2 * T), Life = 0.12f, Alien = s.FromAlien });
        sim.PendingShots.Clear();
        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            var t = _tracers[i];
            t.Life -= delta;
            if (t.Life <= 0) { _tracers[i] = _tracers[^1]; _tracers.RemoveAt(_tracers.Count - 1); }
            else _tracers[i] = t;
        }
        if (_tracers.Count > 3000) _tracers.RemoveRange(0, _tracers.Count - 3000);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var sim = _game.Sim;
        const float T = Palette.TileSize;
        var font = ThemeDB.FallbackFont;

        // Tracers: one batched multiline call.
        _linePoints.Clear();
        _lineColors.Clear();
        foreach (var t in _tracers)
        {
            _linePoints.Add(t.A);
            _linePoints.Add(t.B);
            var c = t.Alien ? new Color(0.9f, 0.3f, 1f, t.Life * 6f) : new Color(1f, 0.95f, 0.55f, t.Life * 8f);
            _lineColors.Add(c);
        }
        if (_linePoints.Count > 0) DrawMultilineColors(_linePoints.ToArray(), _lineColors.ToArray(), 1.5f);

        // Selected building.
        var sel = _game.SelectedBuilding;
        if (sel != null && sel.Alive && sel.Mask != null)
            DrawShapeOutline(sel, Palette.Accent);
        else if (sel != null && sel.Alive)
        {
            var rect = new Rect2(sel.X * T - 2, sel.Y * T - 2, sel.W * T + 4, sel.H * T + 4);
            DrawRect(rect, Palette.Accent, false, 2f);
            if (sel.Def.IsTurret)
                DrawArc(new Vector2(sel.CenterX * T, sel.CenterY * T), sel.Def.TurretRange * T, 0, Mathf.Tau, 64, new Color(Palette.Bad, 0.6f), 1.5f, true);
            if (sel.Def.IsPole)
                DrawCoverage(sel.CenterX, sel.CenterY, sel.Def.SupplyRadius);
        }

        // Selected colonists.
        foreach (var c in _game.SelectedColonists)
        {
            if (!c.Alive) continue;
            var p = new Vector2(c.X * T, c.Y * T);
            DrawArc(p, 9, 0, Mathf.Tau, 16, c.Drafted ? Palette.Soldier : Colors.White, 1.5f, true);
            // Weapon range, so choke points can be laid out without counting tiles.
            DrawArc(p, Simulation.SoldierRangeOf(c) * T, 0, Mathf.Tau, 48, new Color(c.Drafted ? Palette.Soldier : Colors.White, c.Drafted ? 0.45f : 0.2f), 1f, true);
            if (c.Drafted && c.HasOrder)
                DrawDashedLine(p, new Vector2(c.OrderX * T, c.OrderY * T), new Color(Palette.Soldier, 0.5f), 1f, 4f);
        }

        DrawMechs(sim, font);

        // Box select.
        if (_game.BoxSelecting)
        {
            var r = _game.BoxRect;
            DrawRect(r, new Color(1, 1, 1, 0.08f));
            DrawRect(r, new Color(1, 1, 1, 0.6f), false, 1f);
        }

        // Gather / priority tool: the dragged box, or the hovered tile, plus a label.
        // Farm painting: the tiles painted so far, and a preview of the dragged box.
        if (_game.CurrentTool == Tool.FarmPaint)
        {
            var crop = Palette.CropColor(_game.FarmCrop);
            var map = sim.Map;
            foreach (int i in _game.FarmTiles)
            {
                var r = new Rect2(i % map.W * T, i / map.W * T, T, T);
                DrawRect(r, new Color(crop, 0.35f));
                DrawRect(r.Grow(-1), new Color(crop, 0.9f), false, 1f);
            }
            if (_game.Marqueeing)
            {
                var t = _game.MarqueeTiles;
                for (int y = t.Position.Y; y < t.End.Y; y++)
                for (int x = t.Position.X; x < t.End.X; x++)
                {
                    if (!map.InBounds(x, y)) continue;
                    var r = new Rect2(x * T + 4, y * T + 4, T - 8, T - 8);
                    if (_game.FarmErasing) DrawRect(r, new Color(1f, 0.4f, 0.3f, 0.7f));
                    else DrawRect(r, sim.CanFarmTile(x, y, out _) ? new Color(crop, 0.8f) : new Color(1f, 0.3f, 0.25f, 0.45f));
                }
            }
            else
            {
                var m = GetGlobalMousePosition() / T;
                int mx = (int)Mathf.Floor(m.X), my = (int)Mathf.Floor(m.Y);
                bool ok = sim.CanFarmTile(mx, my, out string why);
                var r = new Rect2(mx * T, my * T, T, T);
                DrawRect(r, ok ? new Color(crop, 0.9f) : new Color(Palette.Bad, 0.9f), false, 1.5f);
                DrawString(font, new Vector2(r.Position.X, r.End.Y + 13), ok ? $"Farm: {_game.FarmTiles.Count} tiles" : why, HorizontalAlignment.Left, -1, 12, ok ? crop : Palette.Bad);
            }
        }

        if (_game.CurrentTool is Tool.Gather or Tool.Ungather or Tool.Priority or Tool.StartJob or Tool.Repair or Tool.Harvest or Tool.Cancel or Tool.ClearBelt or Tool.Copy)
        {
            var color = _game.CurrentTool switch
            {
                Tool.Gather => new Color(0.45f, 1f, 0.5f),
                Tool.Ungather => new Color(1f, 0.55f, 0.45f),
                Tool.StartJob => Palette.Plan,
                Tool.Repair => new Color(0.5f, 1f, 0.7f),
                Tool.Harvest => Palette.Harvest,
                Tool.Cancel => Palette.Bad,
                Tool.ClearBelt => new Color(1f, 0.75f, 0.3f),
                Tool.Copy => new Color(0.55f, 0.8f, 1f),
                _ => MarksLayer.PriorityColor(_game.PriorityBrush),
            };
            Rect2 r;
            if (_game.Marqueeing)
            {
                var t = _game.MarqueeTiles;
                r = new Rect2(t.Position.X * T, t.Position.Y * T, t.Size.X * T, t.Size.Y * T);
            }
            else
            {
                var m = GetGlobalMousePosition() / T;
                r = new Rect2(Mathf.Floor(m.X) * T, Mathf.Floor(m.Y) * T, T, T);
            }
            DrawRect(r, new Color(color, 0.15f));
            DrawRect(r, new Color(color, 0.9f), false, 1.5f);
            if (_game.CurrentTool == Tool.Harvest && _game.Marqueeing)
            {
                var t = _game.MarqueeTiles;
                for (int y = t.Position.Y; y < t.End.Y; y++)
                for (int x = t.Position.X; x < t.End.X; x++)
                    if (sim.CanHarvestTile(x, y)) DrawRect(new Rect2(x * T + 4, y * T + 4, T - 8, T - 8), new Color(color, 0.8f));
            }
            string label = _game.CurrentTool switch
            {
                Tool.Gather => "Gather",
                Tool.Ungather => "Clear gather",
                Tool.StartJob => "Start job",
                Tool.Repair => "Repair",
                Tool.Harvest => "Harvest by hand",
                Tool.Cancel => "Cancel orders",
                Tool.ClearBelt => "Clear belts",
                Tool.Copy => "Copy: drag over what to copy, or click a building",
                _ => $"Priority {_game.PriorityBrush}",
            };
            DrawString(font, new Vector2(r.Position.X, r.End.Y + 13), label, HorizontalAlignment.Left, -1, 12, color);
        }

        // Build cursor.
        if (_game.BuildType is BType bt)
        {
            var def = BuildingDefs.Get(bt);
            if (def.IsPole) DrawWirePreview(sim, def);
            foreach (var (x, y) in _game.GhostPositions())
            {
                bool ok = sim.CanPlace(bt, x, y, out string reason);
                var color = !ok ? new Color(1f, 0.3f, 0.25f, 0.35f) : _game.PlanMode ? new Color(Palette.Plan, 0.35f) : new Color(0.4f, 1f, 0.5f, 0.35f);
                var rect = new Rect2(x * T, y * T, def.W * T, def.H * T);
                DrawRect(rect, color);
                DrawRect(rect, new Color(color, 0.9f), false, 1.5f);
                if (def.IsPole) DrawCoverage(x + def.W / 2f, y + def.H / 2f, def.SupplyRadius);
                if (def.IsTurret)
                    DrawArc(new Vector2((x + def.W / 2f) * T, (y + def.H / 2f) * T), def.TurretRange * T, 0, Mathf.Tau, 64, new Color(Palette.Bad, 0.5f), 1f, true);
                if (!ok && reason != null && _game.GhostSingle)
                    DrawString(font, new Vector2(rect.Position.X - 40, rect.End.Y + 14), reason, HorizontalAlignment.Center, rect.Size.X + 80, 12, Palette.Bad);
            }
        }

        if (_game.Pasting != null) DrawPaste(sim, font);

        if (_game.StaffOverlay) DrawStaffing(sim, font);

        // Move marker that fades out.
        if (_game.LastOrderTime > 0 && _time - _game.LastOrderTime < 0.8f)
        {
            float k = 1f - (_time - _game.LastOrderTime) / 0.8f;
            DrawArc(_game.LastOrderPos, 6 + 10 * (1 - k), 0, Mathf.Tau, 24, new Color(Palette.Soldier, k), 2f, true);
        }
    }

    public float Now => _time;

    private int[] _assigned = System.Array.Empty<int>();

    /// <summary>Tab overlay: assigned / max workers on every workplace. Red = nobody, amber = short.</summary>
    /// <summary>Wires the pole(s) being placed would make: to existing poles and to each other. No line = out of reach.</summary>
    private void DrawWirePreview(Simulation sim, BuildingDef def)
    {
        const float T = Palette.TileSize;
        var ghosts = _game.GhostPositions();
        var wire = new Color(Palette.Power, 0.85f);
        for (int g = 0; g < ghosts.Count; g++)
        {
            var (x, y) = ghosts[g];
            if (!sim.CanPlace(def.Type, x, y, out _)) continue;
            var a = new Vector2(x + def.W / 2f, y + def.H / 2f);
            bool linked = false;
            foreach (var b in sim.Buildings)
            {
                if (b == null || !b.Alive || !b.Def.IsPole) continue;
                float reach = System.Math.Min(def.WireReach, b.Def.WireReach);
                var c = new Vector2(b.CenterX, b.CenterY);
                if (a.DistanceSquaredTo(c) > reach * reach) continue;
                DrawLine(a * T, c * T, wire, 2f);
                linked = true;
            }
            for (int h = 0; h < g; h++)
            {
                var o = new Vector2(ghosts[h].x + def.W / 2f, ghosts[h].y + def.H / 2f);
                if (a.DistanceSquaredTo(o) > def.WireReach * def.WireReach) continue;
                DrawLine(a * T, o * T, wire, 2f);
                linked = true;
            }
            if (!linked && _game.GhostSingle)
                DrawString(ThemeDB.FallbackFont, new Vector2(x * T - 60, (y + def.H) * T + 26), "No pole in reach", HorizontalAlignment.Center, def.W * T + 120, 12, Palette.Warn);
        }
    }

    /// <summary>The layout being pasted: each part green (fits), blue (plan) or red (won't), belts with their arrows, pole wires.</summary>
    private void DrawPaste(Simulation sim, Font font)
    {
        const float T = Palette.TileSize;
        var layout = _game.Pasting;
        var (ox, oy) = _game.PasteOrigin();
        int fits = 0;
        var wire = new Color(Palette.Power, 0.6f);
        for (int i = 0; i < layout.Parts.Count; i++)
        {
            var p = layout.Parts[i];
            var def = BuildingDefs.Get(p.Type);
            bool ok = sim.CanPastePart(p, ox, oy, out _);
            if (ok) fits++;
            var color = !ok ? new Color(1f, 0.3f, 0.25f, 0.35f) : _game.PlanMode ? new Color(Palette.Plan, 0.35f) : new Color(0.4f, 1f, 0.5f, 0.35f);
            if (def.Layer == BuildLayer.Pipe) color = new Color(color, 0.2f);
            if (p.Mask != null)
            {
                for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                    if (p.Mask[y * p.W + x]) DrawRect(new Rect2((ox + p.Dx + x) * T, (oy + p.Dy + y) * T, T, T), color);
                continue;
            }
            var rect = new Rect2((ox + p.Dx) * T, (oy + p.Dy) * T, p.W * T, p.H * T);
            if (def.Layer == BuildLayer.Pipe) { DrawRect(rect.Grow(-T * 0.35f), new Color(color, 0.8f)); continue; }
            DrawRect(rect, color);
            DrawRect(rect, new Color(color, 0.9f), false, 1.5f);
            if (p.W > 1 && !string.IsNullOrEmpty(def.Short))
                DrawString(font, new Vector2(rect.Position.X, rect.GetCenter().Y + 5), def.Short, HorizontalAlignment.Center, rect.Size.X, 12, new Color(1, 1, 1, 0.85f));
            if (def.Rotates)
            {
                // Arrow along the facing.
                var c = rect.GetCenter();
                var d = new Vector2(Simulation.DirX[p.Dir], Simulation.DirY[p.Dir]);
                var side = new Vector2(-d.Y, d.X);
                DrawColoredPolygon(new[] { c + d * 5f, c - d * 3f + side * 4f, c - d * 3f - side * 4f }, new Color(1, 1, 1, 0.9f));
            }
            if (def.IsPole)
            {
                // Wires to other poles in the layout and to poles already standing.
                var a = new Vector2(ox + p.Dx + p.W / 2f, oy + p.Dy + p.H / 2f);
                for (int j = 0; j < i; j++)
                {
                    var q = layout.Parts[j];
                    var qd = BuildingDefs.Get(q.Type);
                    if (!qd.IsPole) continue;
                    var b = new Vector2(ox + q.Dx + q.W / 2f, oy + q.Dy + q.H / 2f);
                    float reach = System.Math.Min(def.WireReach, qd.WireReach);
                    if (a.DistanceSquaredTo(b) <= reach * reach) DrawLine(a * T, b * T, wire, 2f);
                }
                foreach (var b in sim.Buildings)
                {
                    if (b == null || !b.Alive || !b.Def.IsPole) continue;
                    float reach = System.Math.Min(def.WireReach, b.Def.WireReach);
                    var c2 = new Vector2(b.CenterX, b.CenterY);
                    if (a.DistanceSquaredTo(c2) <= reach * reach) DrawLine(a * T, c2 * T, wire, 2f);
                }
            }
        }
        var box = new Rect2(ox * T, oy * T, layout.W * T, layout.H * T);
        DrawRect(box, new Color(0.55f, 0.8f, 1f, 0.8f), false, 1f);
        string name = string.IsNullOrEmpty(layout.Name) ? "Copied layout" : layout.Name;
        string fitText = fits == layout.Parts.Count ? "" : $" · {layout.Parts.Count - fits} won't fit";
        DrawString(font, new Vector2(box.Position.X, box.Position.Y - 20), $"{name}: {layout.Summary()}{fitText}", HorizontalAlignment.Left, -1, 12, fits > 0 ? new Color(0.55f, 0.8f, 1f) : Palette.Bad);
        DrawString(font, new Vector2(box.Position.X, box.Position.Y - 6), "Click to paste · R turn · right-click put away" + (_game.PlanMode ? " · plan mode" : ""), HorizontalAlignment.Left, -1, 11, Palette.TextDim);
    }

    private void DrawStaffing(Simulation sim, Font font)
    {
        const float T = Palette.TileSize;
        if (_assigned.Length < sim.Buildings.Count) _assigned = new int[sim.Buildings.Count + 64];
        System.Array.Clear(_assigned);
        foreach (var c in sim.Colonists)
            if (c.Alive && c.Workplace >= 0 && c.Workplace < _assigned.Length) _assigned[c.Workplace]++;
        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Operational || b.MaxWorkers <= 0) continue;
            int n = _assigned[b.Id];
            var (ax, ay) = b.Mask != null ? b.Anchor : ((int)b.CenterX, (int)b.CenterY);
            var p = b.Mask != null ? new Vector2((ax + 0.5f) * T, (ay + 0.5f) * T) : new Vector2(b.CenterX * T, b.CenterY * T);
            string text = $"{n}/{b.MaxWorkers}";
            var col = n == 0 ? Palette.Bad : n < b.DesiredWorkers ? Palette.Warn : Palette.Good;
            var box = new Rect2(p.X - 17, p.Y - 9, 34, 17);
            DrawRect(box, new Color(0, 0, 0, 0.8f));
            DrawRect(box, col, false, 1.5f);
            DrawString(font, new Vector2(box.Position.X, box.Position.Y + 13), text, HorizontalAlignment.Center, box.Size.X, 12, col);
        }
    }

    /// <summary>
    /// Mechs out of their bays: a chunky body in the mech's colour with a letter
    /// (W or B), a health bar once damaged, and for the selected one its weapon
    /// range, guard post or assigned building. Placeholder art.
    /// </summary>
    private void DrawMechs(Simulation sim, Font font)
    {
        const float T = Palette.TileSize;
        foreach (var m in sim.Mechs)
        {
            if (!m.Alive || m.Docked) continue;
            var p = new Vector2(m.X * T, m.Y * T);
            bool battle = m.Kind == MechKind.Battle;
            var col = battle ? Palette.BattleMech : Palette.WorkerMech;
            if (m.Down != null) col = col.Darkened(0.5f);
            float half = battle ? 11f : 9f;
            var body = new Rect2(p.X - half, p.Y - half, half * 2, half * 2);
            DrawRect(body.Grow(2), new Color(0, 0, 0, 0.85f));
            DrawRect(body, col);
            DrawRect(body.Grow(-3), col.Darkened(0.35f), false, 2f);
            if (m.CarryAmount > 0) DrawRect(new Rect2(p.X - 4, p.Y - 4, 8, 8), Palette.ResColor(m.CarryRes));
            DrawString(font, new Vector2(body.Position.X, p.Y + 5), battle ? "B" : "W", HorizontalAlignment.Center, body.Size.X, 13, Colors.Black);
            if (m.PilotId >= 0) DrawCircle(new Vector2(body.End.X - 3, body.Position.Y + 3), 3f, Palette.Colonist);
            if (m.Hp < m.MaxHp - 0.5f)
            {
                var bar = new Rect2(body.Position.X, body.Position.Y - 6, body.Size.X, 3);
                DrawRect(bar, new Color(0, 0, 0, 0.8f));
                DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * Mathf.Clamp(m.Hp / m.MaxHp, 0, 1), 3)), m.Hp < m.MaxHp * 0.3f ? Palette.Bad : Palette.Good);
            }
        }

        var sel = _game.SelectedMech;
        if (sel == null || !sel.Alive) return;
        var bay = sim.GetBuilding(sel.Bay);
        var at = sel.Docked && bay != null ? new Vector2(bay.CenterX * T, bay.CenterY * T) : new Vector2(sel.X * T, sel.Y * T);
        var accent = sel.Kind == MechKind.Battle ? Palette.BattleMech : Palette.WorkerMech;
        DrawArc(at, 16, 0, Mathf.Tau, 24, Colors.White, 2f, true);
        if (sel.Kind == MechKind.Battle)
        {
            var gun = sim.GunOf(sel);
            if (!sel.Docked) DrawArc(at, gun.Range * T, 0, Mathf.Tau, 64, new Color(accent, 0.55f), 1.5f, true);
            if (sel.HasGuard)
            {
                var g = new Vector2(sel.GuardX * T, sel.GuardY * T);
                DrawDashedLine(at, g, new Color(accent, 0.6f), 1.5f, 5f);
                DrawArc(g, 7, 0, Mathf.Tau, 16, accent, 2f, true);
                DrawLine(g + new Vector2(-5, 0), g + new Vector2(5, 0), accent, 1.5f);
                DrawLine(g + new Vector2(0, -5), g + new Vector2(0, 5), accent, 1.5f);
                if (at.DistanceTo(g) > 2.5f * T) DrawString(font, g + new Vector2(-40, -10), "Guard post", HorizontalAlignment.Center, 80, 11, accent);
            }
        }
        else if (sel.Assigned >= 0 && sim.GetBuilding(sel.Assigned) is { Alive: true } work)
        {
            DrawDashedLine(at, new Vector2(work.CenterX * T, work.CenterY * T), new Color(accent, 0.6f), 1.5f, 5f);
            DrawRect(new Rect2(work.X * T - 2, work.Y * T - 2, work.W * T + 4, work.H * T + 4), accent, false, 2f);
        }
        if (bay != null) DrawRect(new Rect2(bay.X * T - 3, bay.Y * T - 3, bay.W * T + 6, bay.H * T + 6), new Color(accent, 0.7f), false, 1.5f);
    }

    /// <summary>Outlines the outer edges of a painted shape (farms).</summary>
    private void DrawShapeOutline(Building b, Color c)
    {
        const float T = Palette.TileSize;
        bool In(int x, int y) => x >= b.X && y >= b.Y && x < b.X + b.W && y < b.Y + b.H && b.Mask[(y - b.Y) * b.W + (x - b.X)];
        for (int y = b.Y; y < b.Y + b.H; y++)
        for (int x = b.X; x < b.X + b.W; x++)
        {
            if (!In(x, y)) continue;
            float px = x * T, py = y * T;
            if (!In(x, y - 1)) DrawLine(new Vector2(px, py), new Vector2(px + T, py), c, 2f);
            if (!In(x, y + 1)) DrawLine(new Vector2(px, py + T), new Vector2(px + T, py + T), c, 2f);
            if (!In(x - 1, y)) DrawLine(new Vector2(px, py), new Vector2(px, py + T), c, 2f);
            if (!In(x + 1, y)) DrawLine(new Vector2(px + T, py), new Vector2(px + T, py + T), c, 2f);
        }
    }

    private void DrawCoverage(float cx, float cy, float r)
    {
        const float T = Palette.TileSize;
        var rect = new Rect2((cx - r) * T, (cy - r) * T, r * 2 * T, r * 2 * T);
        DrawRect(rect, new Color(Palette.Power, 0.12f));
        DrawRect(rect, new Color(Palette.Power, 0.6f), false, 1f);
    }
}

/// <summary>
/// Gather marks (always shown) and the priority overlay (shown while the
/// priority brush is active). Redrawn only when marks or the tool change.
/// </summary>
public partial class MarksLayer : Node2D
{
    private GameScreen _game;
    private int _seenMarks = -1, _seenBuildings = -1;
    private Tool _seenTool;

    public void Init(GameScreen game) => _game = game;

    public void Refresh()
    {
        var sim = _game.Sim;
        if (sim.MarksVersion == _seenMarks && sim.BuildingsVersion == _seenBuildings && _game.CurrentTool == _seenTool) return;
        _seenMarks = sim.MarksVersion;
        _seenBuildings = sim.BuildingsVersion;
        _seenTool = _game.CurrentTool;
        QueueRedraw();
    }

    public static Color PriorityColor(int p)
    {
        // 1 = cool blue, 5 = neutral, 10 = hot red.
        float t = (p - 1) / 9f;
        return t < 0.45f ? new Color(0.35f, 0.6f, 1f).Lerp(new Color(0.85f, 0.85f, 0.85f), t / 0.45f)
            : new Color(0.85f, 0.85f, 0.85f).Lerp(new Color(1f, 0.3f, 0.2f), (t - 0.45f) / 0.55f);
    }

    public override void _Draw()
    {
        var sim = _game.Sim;
        var map = sim.Map;
        const float T = Palette.TileSize;
        var font = ThemeDB.FallbackFont;
        bool showPriority = _game.CurrentTool == Tool.Priority;

        if (showPriority)
        {
            for (int i = 0; i < sim.Priority.Length; i++)
            {
                int p = sim.Priority[i];
                if (p == Simulation.DefaultPriority) continue;
                DrawRect(new Rect2(i % map.W * T, i / map.W * T, T, T), new Color(PriorityColor(p), 0.28f));
            }
            foreach (var b in sim.Buildings)
            {
                if (b == null || !b.Alive || b.Def.Type is BType.Wall or BType.Road or BType.Pipe or BType.PowerPole or BType.Transformer or BType.Pile) continue;
                int p = sim.PriorityOf(b);
                var c = new Vector2(b.CenterX * T, b.CenterY * T);
                DrawCircle(c, 8, new Color(0, 0, 0, 0.75f));
                DrawString(font, c + new Vector2(-10, 4), p.ToString(), HorizontalAlignment.Center, 20, 11, PriorityColor(p));
            }
        }

        // Gather marks: a green corner tick per tile, plus a box around marked buildings.
        var mark = new Color(0.45f, 1f, 0.5f, 0.85f);
        for (int i = 0; i < sim.GatherMark.Length; i++)
        {
            if (!sim.GatherMark[i]) continue;
            float x = i % map.W * T, y = i / map.W * T;
            DrawRect(new Rect2(x, y, T, T), new Color(0.3f, 0.9f, 0.4f, 0.10f));
            if (sim.BuildingAt[i] != 0) continue;
            DrawLine(new Vector2(x + 3, y + 8), new Vector2(x + 6, y + 11), mark, 1.5f);
            DrawLine(new Vector2(x + 6, y + 11), new Vector2(x + 12, y + 4), mark, 1.5f);
        }
        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive || !b.Def.HasOutputBin || !sim.IsGatherMarked(b)) continue;
            var (ax, ay) = b.Anchor;
            var p = b.Mask != null ? new Vector2(ax * T + 8, ay * T + 8) : new Vector2(b.X * T + 7, (b.Y + b.H) * T - 7);
            DrawCircle(p, 6, new Color(0.05f, 0.2f, 0.08f, 0.9f));
            DrawLine(p + new Vector2(-3, 0), p + new Vector2(-1, 3), mark, 1.5f);
            DrawLine(p + new Vector2(-1, 3), p + new Vector2(3, -3), mark, 1.5f);
        }
    }
}
