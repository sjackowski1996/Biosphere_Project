using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere.View;

/// <summary>Power overlay (P): pole coverage, wires and anything that isn't powered.</summary>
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
            var rect = new Rect2(b.X * T, b.Y * T, b.Def.W * T, b.Def.H * T);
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
        if (sel != null && sel.Alive)
        {
            var rect = new Rect2(sel.X * T - 2, sel.Y * T - 2, sel.Def.W * T + 4, sel.Def.H * T + 4);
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
            if (c.Drafted && c.HasOrder)
                DrawDashedLine(p, new Vector2(c.OrderX * T, c.OrderY * T), new Color(Palette.Soldier, 0.5f), 1f, 4f);
        }

        // Box select.
        if (_game.BoxSelecting)
        {
            var r = _game.BoxRect;
            DrawRect(r, new Color(1, 1, 1, 0.08f));
            DrawRect(r, new Color(1, 1, 1, 0.6f), false, 1f);
        }

        // Build cursor.
        if (_game.BuildType is BType bt)
        {
            var def = BuildingDefs.Get(bt);
            foreach (var (x, y) in _game.GhostPositions())
            {
                bool ok = sim.CanPlace(bt, x, y, out string reason);
                var color = ok ? new Color(0.4f, 1f, 0.5f, 0.35f) : new Color(1f, 0.3f, 0.25f, 0.35f);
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

        // Move marker that fades out.
        if (_game.LastOrderTime > 0 && _time - _game.LastOrderTime < 0.8f)
        {
            float k = 1f - (_time - _game.LastOrderTime) / 0.8f;
            DrawArc(_game.LastOrderPos, 6 + 10 * (1 - k), 0, Mathf.Tau, 24, new Color(Palette.Soldier, k), 2f, true);
        }
    }

    public float Now => _time;

    private void DrawCoverage(float cx, float cy, float r)
    {
        const float T = Palette.TileSize;
        var rect = new Rect2((cx - r) * T, (cy - r) * T, r * 2 * T, r * 2 * T);
        DrawRect(rect, new Color(Palette.Power, 0.12f));
        DrawRect(rect, new Color(Palette.Power, 0.6f), false, 1f);
    }
}
