using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere.View;

/// <summary>The ground: one texture, one sprite, one shader. Ore depletion patches single pixels.</summary>
public partial class TerrainView : Sprite2D
{
    private WorldMap _map;
    private Image _image;
    private ImageTexture _texture;
    private ShaderMaterial _material;

    public void Init(WorldMap map)
    {
        _map = map;
        _image = MapImage.Build(map, markers: false);
        _texture = ImageTexture.CreateFromImage(_image);
        Texture = _texture;
        Centered = false;
        Scale = new Vector2(Palette.TileSize, Palette.TileSize);
        TextureFilter = TextureFilterEnum.Nearest;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };
        Material = _material;
    }

    public void SetZoom(float zoom)
    {
        _material.SetShaderParameter("grid_alpha", Mathf.Clamp((zoom - 1.2f) / 1.5f, 0f, 1f));
    }

    /// <summary>Uploads changed tiles (ore depleted). Call a few times a second at most.</summary>
    public void FlushDirtyTiles()
    {
        if (_map.DirtyTiles.Count == 0) return;
        foreach (int i in _map.DirtyTiles)
            _image.SetPixel(i % _map.W, i / _map.W, MapImage.TileColor(_map, i, false));
        _map.DirtyTiles.Clear();
        _texture.Update(_image);
    }
}

/// <summary>
/// Buildings, wires and status icons, drawn as placeholder blocks in one
/// canvas item. Only redrawn when the simulation says something changed.
/// </summary>
public partial class BuildingLayer : Node2D
{
    private GameScreen _game;
    private int _seenVersion = -1, _seenVisual = -1;
    private float _throttle;
    private bool _seenPipes;

    public void Init(GameScreen game) => _game = game;

    public void Refresh(float delta)
    {
        var sim = _game.Sim;
        _throttle -= delta;
        // Bins and sites fill without a version bump, so also redraw a few times a second.
        if (sim.BuildingsVersion != _seenVersion || _throttle <= 0 || _game.PipesVisible != _seenPipes)
        {
            _seenPipes = _game.PipesVisible;
            _seenVersion = sim.BuildingsVersion;
            _seenVisual = sim.BuildingsVisualVersion;
            _throttle = 0.3f;
            QueueRedraw();
        }
    }

    private static readonly Color PipeColor = new(0.30f, 0.62f, 0.95f);
    private static readonly Color RoadColor = new(0.42f, 0.42f, 0.40f);
    private static readonly Color PlankColor = new(0.45f, 0.33f, 0.20f);

    private bool FluidAt(int tx, int ty)
    {
        var sim = _game.Sim;
        if (tx < 0 || ty < 0 || tx >= sim.Map.W || ty >= sim.Map.H) return false;
        if (sim.PipeAtTile(tx, ty) != null) return true;
        var b = sim.BuildingAtTile(tx, ty);
        return b != null && b.Def.IsFluid;
    }

    public override void _Draw()
    {
        var sim = _game.Sim;
        var map = sim.Map;
        const float T = Palette.TileSize;
        var font = ThemeDB.FallbackFont;

        // Roads first: they are the floor.
        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive || b.Def.Type != BType.Road || b.Planned) continue;
            var rect = new Rect2(b.X * T, b.Y * T, T, T);
            bool water = map.IsWater(map.Idx(b.X, b.Y));
            var c = water ? PlankColor : RoadColor;
            if (b.UnderConstruction) { DrawRect(rect.Grow(-1), new Color(c, 0.35f)); DrawRect(rect.Grow(-1), new Color(c, 0.8f), false, 1f); continue; }
            DrawRect(rect, c);
            if (water)
                for (int k = 1; k < 4; k++) DrawLine(new Vector2(rect.Position.X, rect.Position.Y + k * 4), new Vector2(rect.End.X, rect.Position.Y + k * 4), c.Darkened(0.4f), 1f);
            else DrawRect(rect, c.Darkened(0.2f), false, 1f);
        }

        // Wires, under the poles.
        foreach (var (a, b) in sim.Power.Wires)
            DrawLine(new Vector2(a.CenterX * T, a.CenterY * T), new Vector2(b.CenterX * T, b.CenterY * T),
                new Color(0.15f, 0.12f, 0.08f, 0.9f), 1.5f);

        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive) continue;
            var def = b.Def;
            if (def.Type is BType.Road or BType.Pipe && !b.Planned) continue;
            // Conveyor parts are drawn every frame by the BeltLayer (items move).
            if ((def.Carries || def.Type == BType.Loader) && !b.Planned) continue;
            var rect = new Rect2(b.X * T + 1, b.Y * T + 1, b.W * T - 2, b.H * T - 2);
            var baseColor = Palette.BuildingColor(def);

            if (b.Type == BType.Farm)
            {
                DrawFarm(sim, b, font);
                continue;
            }
            if (b.Type == BType.HarvestZone)
            {
                DrawZone(b);
                continue;
            }
            if (b.Def.IsPile)
            {
                DrawPile(b);
                continue;
            }
            if (b.Planned)
            {
                DrawPlan(b, rect, font);
                continue;
            }

            if (def.Type == BType.PowerPole)
            {
                var c = b.UnderConstruction ? new Color(0.5f, 0.45f, 0.3f, 0.5f) : new Color(0.55f, 0.42f, 0.25f);
                DrawRect(new Rect2(b.X * T + 5, b.Y * T + 5, 6, 6), c);
                DrawRect(new Rect2(b.X * T + 4, b.Y * T + 3, 8, 2), c);
                if (b.UnderConstruction) DrawSiteBars(sim, b, rect);
                continue;
            }
            if (def.Type == BType.Landmine)
            {
                // A small buried disc; hollow while it waits to be re-armed.
                var center = new Vector2(b.CenterX * T, b.CenterY * T);
                if (b.UnderConstruction)
                {
                    DrawArc(center, 4.5f, 0, Mathf.Tau, 16, new Color(0.85f, 0.35f, 0.25f, 0.7f), 1.5f);
                    DrawSiteBars(sim, b, rect);
                }
                else
                {
                    DrawCircle(center, 5, new Color(0.22f, 0.2f, 0.17f));
                    DrawCircle(center, 2, new Color(0.95f, 0.3f, 0.2f));
                }
                continue;
            }
            if (def.Type == BType.Transformer)
            {
                var c = b.UnderConstruction ? new Color(0.5f, 0.5f, 0.6f, 0.5f) : new Color(0.45f, 0.55f, 0.75f);
                DrawRect(new Rect2(b.X * T + 3, b.Y * T + 3, 10, 10), c);
                DrawRect(new Rect2(b.X * T + 5, b.Y * T + 5, 6, 6), c.Lightened(0.4f));
                if (b.UnderConstruction) DrawSiteBars(sim, b, rect);
                continue;
            }

            if (b.UnderConstruction)
            {
                DrawRect(rect, new Color(baseColor, 0.18f));
                DrawRect(rect, new Color(baseColor, 0.8f), false, 1.5f);
                // Scaffolding cross so a site reads differently from a finished building.
                DrawLine(rect.Position, rect.End, new Color(baseColor, 0.35f), 1f);
                DrawLine(new Vector2(rect.End.X, rect.Position.Y), new Vector2(rect.Position.X, rect.End.Y), new Color(baseColor, 0.35f), 1f);
                DrawSiteBars(sim, b, rect);
                continue;
            }

            DrawRect(rect, baseColor.Darkened(0.35f));
            DrawRect(rect.Grow(-2), baseColor.Darkened(0.1f));
            DrawRect(rect, baseColor.Lightened(0.25f), false, 1f);

            if (def.Type == BType.GunTurret)
            {
                var center = new Vector2(b.CenterX * T, b.CenterY * T);
                DrawCircle(center, 7, baseColor.Darkened(0.5f));
                DrawCircle(center, 4, baseColor.Lightened(0.3f));
            }
            else if (def.Type == BType.Battery)
            {
                float fill = def.BatteryCapacity > 0 ? b.Stored / def.BatteryCapacity : 0;
                DrawRect(new Rect2(rect.Position.X + 3, rect.End.Y - 3 - (rect.Size.Y - 6) * fill, rect.Size.X - 6, (rect.Size.Y - 6) * fill), Palette.Good);
            }
            else if (def.Type == BType.WaterPump)
            {
                var center = new Vector2(b.CenterX * T, b.CenterY * T);
                DrawCircle(center, 5, PipeColor.Darkened(0.3f));
                DrawCircle(center, 2.5f, b.Status == BuildingStatus.Ok ? PipeColor.Lightened(0.4f) : Colors.Black);
            }
            else if (def.Type == BType.DrinkStation)
            {
                var center = new Vector2(b.CenterX * T, b.CenterY * T);
                float f = b.Capacity > 0 ? (float)(b.Store[Res.Water] / b.Capacity) : 0;
                DrawCircle(center, 5, new Color(0.1f, 0.15f, 0.2f));
                if (f > 0.02f) DrawCircle(center, 1.5f + 3.5f * f, PipeColor);
            }

            if (!string.IsNullOrEmpty(def.Short) && b.W >= 2)
            {
                int size = b.W >= 3 ? 11 : 9;
                DrawString(font, new Vector2(rect.Position.X, rect.Position.Y + rect.Size.Y / 2 + size / 2f - 1),
                    def.Short, HorizontalAlignment.Center, rect.Size.X, size, new Color(0.05f, 0.05f, 0.05f, 0.9f));
            }
            if (b.Level > 1)
                DrawString(font, new Vector2(rect.Position.X + 2, rect.Position.Y + 9), $"L{b.Level}",
                    HorizontalAlignment.Left, -1, 8, Colors.Black);

            // Storage fill along the bottom edge: bins (amber), warehouses (white), water (blue).
            if (b.Capacity > 0 && b.W >= 2)
            {
                float f = Mathf.Clamp((float)(b.Store.Total() / b.Capacity), 0, 1);
                var col = def.IsWaterTank || def.DrinkSource && !def.IsWarehouse ? PipeColor : def.IsWarehouse ? new Color(0.9f, 0.9f, 0.85f) : Palette.Accent;
                var bar = new Rect2(rect.Position.X + 2, rect.End.Y - 4, rect.Size.X - 4, 3);
                DrawRect(bar, new Color(0, 0, 0, 0.6f));
                DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * f, 3)), f > 0.95f && def.HasOutputBin ? Palette.Bad : col);
            }

            // Upgrade / repair in progress: a badge plus the material and work bars.
            if (b.UpgradePending || b.Repairing || b.RepairOrdered)
            {
                var pos = new Vector2(rect.Position.X + 5, rect.Position.Y + 5);
                DrawCircle(pos, 5, Colors.Black);
                DrawString(font, pos + new Vector2(-5, 4), b.UpgradePending ? "^" : "+", HorizontalAlignment.Center, 10, 10, b.UpgradePending ? Palette.Accent : Palette.Good);
                DrawSiteBars(sim, b, rect);
            }

            // Status pip: red = power, orange = workers, grey = input, purple = depleted, white = bin full, cyan = waiting for materials.
            Color? pip = b.Status switch
            {
                BuildingStatus.NoPower => Palette.Bad,
                BuildingStatus.LowPower => Palette.Warn,
                BuildingStatus.NoWorkers => new Color(1f, 0.55f, 0.1f),
                BuildingStatus.MissingInput => new Color(0.75f, 0.75f, 0.75f),
                BuildingStatus.Depleted => Palette.Resin,
                BuildingStatus.NoFuel => Palette.Bad,
                BuildingStatus.OutputFull => Colors.White,
                BuildingStatus.WaitingForMaterials => new Color(0.4f, 0.85f, 1f),
                _ => null,
            };
            if (pip.HasValue && def.Type != BType.Wall)
            {
                var pos = new Vector2(rect.End.X - 4, rect.Position.Y + 4);
                DrawCircle(pos, 3.5f, Colors.Black);
                DrawCircle(pos, 2.5f, pip.Value);
            }

            if (b.Hp < def.MaxHp - 0.5f)
            {
                float f = Mathf.Clamp(b.Hp / def.MaxHp, 0, 1);
                var bar = new Rect2(rect.Position.X, rect.Position.Y - 4, rect.Size.X, 3);
                DrawRect(bar, new Color(0, 0, 0, 0.7f));
                DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * f, 3)), f > 0.5f ? Palette.Good : f > 0.25f ? Palette.Warn : Palette.Bad);
            }
        }

        // Pipes run underground: only drawn with the pipe overlay (F2) or while placing water buildings.
        if (_game.PipesVisible) DrawPipes(sim);
    }

    private void DrawPipes(Simulation sim)
    {
        const float T = Palette.TileSize;
        // Pipes: a segment toward each connected neighbour.
        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive || b.Def.Type != BType.Pipe || b.Planned) continue;
            var center = new Vector2((b.X + 0.5f) * T, (b.Y + 0.5f) * T);
            var c = b.UnderConstruction ? new Color(PipeColor, 0.45f) : new Color(PipeColor, 0.9f);
            DrawCircle(center, 2.5f, c);
            if (FluidAt(b.X + 1, b.Y)) DrawLine(center, center + new Vector2(T / 2, 0), c, 3f);
            if (FluidAt(b.X - 1, b.Y)) DrawLine(center, center - new Vector2(T / 2, 0), c, 3f);
            if (FluidAt(b.X, b.Y + 1)) DrawLine(center, center + new Vector2(0, T / 2), c, 3f);
            if (FluidAt(b.X, b.Y - 1)) DrawLine(center, center - new Vector2(0, T / 2), c, 3f);
        }

    }

    /// <summary>
    /// A painted farm: each tile gets crop rows in the crop's colour. Sites
    /// are faded, plans are blue. Status, bin and site bars sit on the first tile.
    /// </summary>
    private void DrawFarm(Simulation sim, Building b, Font font)
    {
        const float T = Palette.TileSize;
        var crop = Palette.CropColor(b.Crop);
        var soil = new Color(0.22f, 0.16f, 0.09f);
        int ax = -1, ay = -1;
        for (int y = b.Y; y < b.Y + b.H; y++)
        for (int x = b.X; x < b.X + b.W; x++)
        {
            if (!b.Mask[(y - b.Y) * b.W + (x - b.X)]) continue;
            if (ax < 0) { ax = x; ay = y; }
            var r = new Rect2(x * T, y * T, T, T);
            if (b.Planned)
            {
                DrawRect(r.Grow(-1), new Color(Palette.Plan, 0.12f));
                DrawRect(r.Grow(-1), new Color(Palette.Plan, 0.7f), false, 1f);
                continue;
            }
            DrawRect(r, b.UnderConstruction ? new Color(soil, 0.5f) : soil);
            // Bare while tilled and planted, greening up as it grows, full colour when ripe.
            float ripe = b.FarmStage switch { FarmStage.Tilling => 0f, FarmStage.Planting => 0.12f, FarmStage.Growing => 0.2f + 0.8f * b.Progress, _ => 1f };
            var rowColor = b.UnderConstruction ? new Color(crop, 0.25f) : new Color(crop.Darkened(0.15f), ripe);
            if (b.Crop == Crop.Fruit)
            {
                DrawCircle(r.Position + new Vector2(5, 5), 2.5f, rowColor);
                DrawCircle(r.Position + new Vector2(11, 11), 2.5f, rowColor);
            }
            else
                for (int k = 0; k < 3; k++)
                    DrawRect(new Rect2(r.Position.X + 2, r.Position.Y + 2 + k * 5, T - 4, b.Crop == Crop.Grain ? 3 : 2), rowColor);
        }
        if (ax < 0) return;
        var anchor = new Rect2(ax * T + 1, ay * T + 1, T - 2, T - 2);
        if (b.Planned) return;
        if (b.UnderConstruction) { DrawSiteBars(sim, b, anchor); return; }

        Color? pip = b.Status switch
        {
            BuildingStatus.NoWorkers => new Color(1f, 0.55f, 0.1f),
            BuildingStatus.MissingInput => Palette.Resin,
            BuildingStatus.OutputFull => Colors.White,
            BuildingStatus.Idle => Palette.Warn,
            _ => null,
        };
        if (pip.HasValue)
        {
            var pos = anchor.Position + new Vector2(4, 4);
            DrawCircle(pos, 3.5f, Colors.Black);
            DrawCircle(pos, 2.5f, pip.Value);
        }
        if (b.Capacity > 0)
        {
            float f = Mathf.Clamp((float)(b.Store.Total() / b.Capacity), 0, 1);
            var bar = new Rect2(anchor.Position.X, anchor.End.Y - 3, anchor.Size.X, 3);
            DrawRect(bar, new Color(0, 0, 0, 0.6f));
            DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * f, 3)), f > 0.95f ? Palette.Bad : crop);
        }
        if (b.UpgradePending || b.Repairing || b.RepairOrdered) DrawSiteBars(sim, b, anchor);
    }

    /// <summary>Harvest zone: an amber frame and a pick mark on each tile.</summary>
    private void DrawZone(Building z)
    {
        const float T = Palette.TileSize;
        var c = Palette.Harvest;
        for (int y = z.Y; y < z.Y + z.H; y++)
        for (int x = z.X; x < z.X + z.W; x++)
        {
            if (!z.Mask[(y - z.Y) * z.W + (x - z.X)]) continue;
            var r = new Rect2(x * T + 1, y * T + 1, T - 2, T - 2);
            DrawRect(r, new Color(c, 0.10f));
            DrawRect(r, new Color(c, 0.75f), false, 1f);
            DrawLine(r.Position + new Vector2(4, 11), r.Position + new Vector2(10, 5), new Color(c, 0.9f), 1.5f);
            DrawLine(r.Position + new Vector2(7, 4), r.Position + new Vector2(11, 8), new Color(c, 0.9f), 1.5f);
        }
    }

    /// <summary>Items on the ground: a little stack of crates in the main item's colour.</summary>
    private void DrawPile(Building p)
    {
        const float T = Palette.TileSize;
        Res main = Res.Stone;
        double most = 0;
        for (int r = 0; r < (int)Res.Count; r++)
            if (p.Store[(Res)r] > most) { most = p.Store[(Res)r]; main = (Res)r; }
        var col = Palette.ResColor(main);
        var o = new Vector2(p.X * T, p.Y * T);
        DrawRect(new Rect2(o + new Vector2(2, 7), new Vector2(7, 7)), col.Darkened(0.3f));
        DrawRect(new Rect2(o + new Vector2(7, 8), new Vector2(7, 6)), col.Darkened(0.1f));
        DrawRect(new Rect2(o + new Vector2(4, 2), new Vector2(7, 6)), col);
        DrawRect(new Rect2(o + new Vector2(2, 2), new Vector2(12, 12)), new Color(0, 0, 0, 0.5f), false, 1f);
    }

    /// <summary>A plan: a dashed blue outline and its short name, nothing else.</summary>
    private void DrawPlan(Building b, Rect2 rect, Font font)
    {
        var c = new Color(Palette.Plan, 0.85f);
        DrawRect(rect, new Color(Palette.Plan, 0.07f));
        var p = rect.Position; var e = rect.End;
        DrawDashedLine(p, new Vector2(e.X, p.Y), c, 1.2f, 3f);
        DrawDashedLine(new Vector2(e.X, p.Y), e, c, 1.2f, 3f);
        DrawDashedLine(e, new Vector2(p.X, e.Y), c, 1.2f, 3f);
        DrawDashedLine(new Vector2(p.X, e.Y), p, c, 1.2f, 3f);
        if (!string.IsNullOrEmpty(b.Def.Short) && b.W >= 2)
            DrawString(font, new Vector2(p.X, p.Y + rect.Size.Y / 2 + 4), b.Def.Short, HorizontalAlignment.Center, rect.Size.X, 10, c);
    }

    /// <summary>Two thin bars under a site: materials delivered (blue), then work done (amber).</summary>
    private void DrawSiteBars(Simulation sim, Building b, Rect2 rect)
    {
        var need = sim.MaterialsTarget(b);
        double have = 0, total = 0;
        if (need != null)
            foreach (var c in need) { total += c.Amount; have += Math.Min(c.Amount, b.Materials[c.Res]); }
        float mats = total > 0 ? (float)(have / total) : 1f;
        float work = b.UnderConstruction ? b.BuildProgress / Math.Max(0.01f, b.BuildWork)
            : b.UpgradePending ? b.UpgradeProgress / Math.Max(0.01f, b.Def.UpgradeWork)
            : b.RepairProgress / Simulation.RepairStepWork(b.Def);
        float w = Math.Max(rect.Size.X, 12);
        float x = rect.Position.X + (rect.Size.X - w) / 2;
        var bar1 = new Rect2(x, rect.End.Y + 1, w, 2);
        var bar2 = new Rect2(x, rect.End.Y + 3.5f, w, 2);
        DrawRect(bar1, new Color(0, 0, 0, 0.7f));
        DrawRect(new Rect2(bar1.Position, new Vector2(w * Mathf.Clamp(mats, 0, 1), 2)), new Color(0.4f, 0.85f, 1f));
        DrawRect(bar2, new Color(0, 0, 0, 0.7f));
        DrawRect(new Rect2(bar2.Position, new Vector2(w * Mathf.Clamp(work, 0, 1), 2)), Palette.Accent);
    }
}

/// <summary>Darkens the world at night. Units, shots and the shield are drawn above it so they stay readable.</summary>
public partial class NightLayer : Node2D
{
    private GameScreen _game;
    private float _darkness = -1;

    public void Init(GameScreen game) => _game = game;

    public void Refresh()
    {
        float d = (1f - _game.Sim.Day.Daylight) * 0.5f;
        if (Mathf.Abs(d - _darkness) < 0.004f) return;
        _darkness = d;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_darkness <= 0.001f) return;
        var map = _game.Sim.Map;
        DrawRect(new Rect2(0, 0, map.W * Palette.TileSize, map.H * Palette.TileSize), new Color(0.02f, 0.03f, 0.09f, _darkness));
    }
}

/// <summary>The shield ring, its weak spots and the alien hives.</summary>
public partial class DomeLayer : Node2D
{
    private GameScreen _game;
    private bool _open, _down;
    private float _pulse;

    public void Init(GameScreen game) => _game = game;

    public void Refresh(float delta)
    {
        bool open = _game.Sim.ShieldOpen;
        _pulse += delta;
        if (open != _open || open || _game.Sim.ShieldDown != _down) QueueRedraw();
        _down = _game.Sim.ShieldDown;
        _open = open;
    }

    public override void _Draw()
    {
        var sim = _game.Sim;
        var map = sim.Map;
        const float T = Palette.TileSize;
        var center = new Vector2(map.CenterX * T, map.CenterY * T);
        float r = map.DomeRadius * T;
        if (_down)
        {
            // Earth cut the power: the whole edge is open.
            float g = 0.5f + 0.5f * Mathf.Sin(_pulse * 4f);
            DrawArc(center, r, 0, Mathf.Tau, 256, new Color(1f, 0.2f, 0.1f, 0.35f + 0.4f * g), 4f, true);
        }
        else
        DrawArc(center, r, 0, Mathf.Tau, 256, new Color(Palette.Shield, 0.55f), 3f, true);
        DrawArc(center, r + 5, 0, Mathf.Tau, 256, new Color(Palette.Shield, 0.15f), 6f, true);

        float glow = _open ? 0.6f + 0.4f * Mathf.Sin(_pulse * 5f) : 0.55f;
        var font = ThemeDB.FallbackFont;
        foreach (var spot in map.WeakSpots)
        {
            float half = 2.4f / map.DomeRadius;
            var color = _open ? new Color(1f, 0.25f, 0.15f, glow) : new Color(Palette.WeakSpot, 0.7f);
            DrawArc(center, r, spot.Angle - half, spot.Angle + half, 12, color, _open ? 7f : 4f, true);
            var labelPos = center + new Vector2(Mathf.Cos(spot.Angle), Mathf.Sin(spot.Angle)) * (r + 22);
            DrawString(font, labelPos - new Vector2(40, -4), _open ? "BREACH" : "weak spot", HorizontalAlignment.Center, 80, 11, color);
        }

        foreach (var h in map.Hives)
        {
            var p = new Vector2((h.X + 0.5f) * T, (h.Y + 0.5f) * T);
            DrawCircle(p, 18, new Color(Palette.Hive, 0.25f));
            DrawCircle(p, 10, new Color(Palette.Hive, 0.8f));
            DrawCircle(p, 4, new Color(0.15f, 0f, 0.1f));
        }
    }
}

/// <summary>
/// Colonists and aliens drawn with one MultiMesh each, filled straight from
/// the simulation arrays every frame (one draw call per group, no node per unit).
/// Positions are interpolated between ticks so movement is smooth at any speed.
/// </summary>
public partial class UnitRenderer : Node2D
{
    private const int Stride = 12; // 8 floats Transform2D + 4 floats colour
    private GameScreen _game;
    private MultiMeshInstance2D _colonists, _aliens;
    private float[] _colonistBuf = Array.Empty<float>(), _alienBuf = Array.Empty<float>();

    public void Init(GameScreen game)
    {
        _game = game;
        var tex = MakeDotTexture();
        // A fixed bounding box over the whole map: the buffer is written directly,
        // so without this Godot culls the group using a stale (empty) box.
        var map = game.Sim.Map;
        var bounds = new Aabb(new Vector3(-512, -512, -1), new Vector3(map.W * Palette.TileSize + 1024, map.H * Palette.TileSize + 1024, 2));
        _colonists = MakeInstance(tex, bounds);
        _aliens = MakeInstance(tex, bounds);
        AddChild(_aliens);
        AddChild(_colonists);
    }

    private static MultiMeshInstance2D MakeInstance(Texture2D tex, Aabb bounds)
    {
        var mm = new MultiMesh
        {
            CustomAabb = bounds,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            Mesh = new QuadMesh { Size = Vector2.One },
        };
        return new MultiMeshInstance2D { Multimesh = mm, Texture = tex, TextureFilter = TextureFilterEnum.Linear };
    }

    private static ImageTexture MakeDotTexture()
    {
        const int s = 32;
        var img = Image.CreateEmpty(s, s, false, Image.Format.Rgba8);
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float d = new Vector2(x + 0.5f - s / 2f, y + 0.5f - s / 2f).Length() / (s / 2f);
            Color c = d > 1f ? new Color(0, 0, 0, 0)
                : d > 0.78f ? new Color(0.05f, 0.05f, 0.05f, Mathf.Clamp((1f - d) * 8f, 0, 1))
                : new Color(1, 1, 1, 1);
            img.SetPixel(x, y, c);
        }
        return ImageTexture.CreateFromImage(img);
    }

    public void Refresh(float alpha, float zoom)
    {
        var sim = _game.Sim;
        // Keep units readable when zoomed far out: never smaller than a few screen pixels.
        float minWorld = 6f / Mathf.Max(zoom, 0.05f);
        const float T = Palette.TileSize;

        int n = sim.Colonists.Count;
        EnsureCapacity(_colonists.Multimesh, ref _colonistBuf, n);
        for (int i = 0; i < n; i++)
        {
            var c = sim.Colonists[i];
            float x = Mathf.Lerp(c.PrevX, c.X, alpha) * T, y = Mathf.Lerp(c.PrevY, c.Y, alpha) * T;
            var color = c.Drafted ? Palette.Soldier : c.State == ColonistState.Sleeping ? Palette.ColonistSleeping : Palette.Colonist;
            // Carriers take on the colour of their load so hauling routes read at a glance.
            if (c.CarryAmount > 0 && !c.Drafted) color = color.Lerp(Palette.ResColor(c.CarryRes), 0.6f);
            float size = c.Indoors ? 0f : Mathf.Max(c.Drafted ? 12f : 10f, minWorld);
            Write(_colonistBuf, i, x, y, size, color);
        }
        Upload(_colonists.Multimesh, _colonistBuf, n);

        int m = sim.Aliens.Count;
        EnsureCapacity(_aliens.Multimesh, ref _alienBuf, m);
        for (int i = 0; i < m; i++)
        {
            var a = sim.Aliens[i];
            float x = Mathf.Lerp(a.PrevX, a.X, alpha) * T, y = Mathf.Lerp(a.PrevY, a.Y, alpha) * T;
            bool brute = a.Kind == AlienKind.Brute;
            var color = brute ? Palette.Brute : Palette.Skitter;
            if (a.Hp < a.MaxHp) color = color.Lerp(Colors.White, 0.35f * (1f - a.Hp / a.MaxHp));
            Write(_alienBuf, i, x, y, Mathf.Max(brute ? 20f : 9f, minWorld * (brute ? 1.6f : 1.1f)), color);
        }
        Upload(_aliens.Multimesh, _alienBuf, m);
    }

    private static void EnsureCapacity(MultiMesh mm, ref float[] buf, int needed)
    {
        if (mm.InstanceCount >= needed && buf.Length >= needed * Stride) return;
        int cap = Math.Max(64, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)needed));
        mm.InstanceCount = cap;
        buf = new float[cap * Stride];
    }

    private static void Write(float[] buf, int i, float x, float y, float size, Color c)
    {
        int o = i * Stride;
        // Transform2D layout: x.x, y.x, pad, origin.x, x.y, y.y, pad, origin.y
        buf[o + 0] = size; buf[o + 1] = 0; buf[o + 2] = 0; buf[o + 3] = x;
        buf[o + 4] = 0; buf[o + 5] = size; buf[o + 6] = 0; buf[o + 7] = y;
        buf[o + 8] = c.R; buf[o + 9] = c.G; buf[o + 10] = c.B; buf[o + 11] = c.A;
    }

    private static void Upload(MultiMesh mm, float[] buf, int count)
    {
        RenderingServer.MultimeshSetBuffer(mm.GetRid(), buf);
        mm.VisibleInstanceCount = count;
    }
}

/// <summary>
/// Conveyors: belts with moving chevrons and the items on them, splitters,
/// filter splitters and unloaders. Redrawn every frame, only what's on screen.
/// The belt overlay (F3) dims the rest of the map.
/// </summary>
public partial class BeltLayer : Node2D
{
    private GameScreen _game;
    private float _time;

    public void Init(GameScreen game) => _game = game;

    public override void _Process(double delta) => _time += (float)delta * Mathf.Max(1, _game.Speed);

    private static readonly Color BeltColor = new(0.24f, 0.24f, 0.27f);
    private static readonly Color BeltEdge = new(0.12f, 0.12f, 0.13f);
    private static readonly Color Chevron = new(0.92f, 0.78f, 0.25f);
    private static readonly Color SplitterColor = new(0.45f, 0.48f, 0.55f);
    private static readonly Color MergerColor = new(0.40f, 0.52f, 0.42f);
    private static readonly Color SmartColor = new(0.50f, 0.34f, 0.72f);
    private static readonly Color LoaderColor = new(0.22f, 0.56f, 0.62f);

    public override void _Draw()
    {
        var sim = _game.Sim;
        const float T = Palette.TileSize;
        var view = GetViewportRect();
        var inv = GetCanvasTransform().AffineInverse();
        var tl = inv * view.Position;
        var br = inv * view.End;
        var visible = new Rect2(tl, br - tl).Grow(T * 2);

        if (_game.BeltOverlayVisible)
            DrawRect(visible, new Color(0.02f, 0.03f, 0.05f, 0.55f));

        foreach (var b in sim.Buildings)
        {
            if (b == null || !b.Alive || b.Planned) continue;
            var def = b.Def;
            if (!def.Carries && def.Type != BType.Loader) continue;
            var rect = new Rect2(b.X * T, b.Y * T, T, T);
            if (!visible.Intersects(rect)) continue;
            float a = b.UnderConstruction ? 0.4f : 1f;
            switch (def.Type)
            {
                case BType.Belt:
                    DrawBelt(b, rect, a, 1f);
                    break;
                case BType.Splitter:
                case BType.SmartSplitter:
                    DrawRect(rect.Grow(-1), new Color(def.Type == BType.Splitter ? SplitterColor : SmartColor, a));
                    DrawRect(rect.Grow(-1), new Color(BeltEdge, a), false, 1f);
                    for (int o = 0; o < 3; o++)
                    {
                        int d = Simulation.RotateDir(b.Dir, Simulation.SideTurns[o]);
                        bool closed = def.Type == BType.SmartSplitter && b.Rules[o] == SplitRules.None;
                        if (!closed) DrawArrow(rect, d, 3f, new Color(Chevron, 0.85f * a), 0.36f);
                        if (def.Type == BType.SmartSplitter && b.Rules[o] >= 0)
                        {
                            var p = rect.GetCenter() + new Vector2(Simulation.DirX[d], Simulation.DirY[d]) * 3.5f;
                            DrawCircle(p, 2f, new Color(Palette.ResColor((Res)b.Rules[o]), a));
                        }
                    }
                    break;
                case BType.Tunnel:
                {
                    bool exit = sim.IsTunnelExit(b);
                    DrawBelt(b, rect, a, exit ? 1f : 0.5f);
                    // The mouth: a dark half on the underground side.
                    var f = new Vector2(Simulation.DirX[b.Dir], Simulation.DirY[b.Dir]);
                    var size = new Vector2(T, T) - f.Abs() * (T / 2f);
                    var half = new Rect2(rect.GetCenter() + (exit ? -f : f) * (T / 4f) - size / 2f, size);
                    DrawRect(half, new Color(0.05f, 0.05f, 0.06f, a));
                    DrawRect(rect.Grow(-1), new Color(0.6f, 0.6f, 0.65f, a), false, 1f);
                    break;
                }
                case BType.Merger:
                    DrawRect(rect.Grow(-1), new Color(MergerColor, a));
                    DrawRect(rect.Grow(-1), new Color(BeltEdge, a), false, 1f);
                    DrawArrow(rect, b.Dir, 4f, new Color(Chevron, a), 0.3f);
                    for (int o = 0; o < 3; o++)
                    {
                        // Little inward ticks on the three input sides.
                        int d = Simulation.RotateDir(b.Dir, o + 1);
                        var f = new Vector2(Simulation.DirX[d], Simulation.DirY[d]);
                        DrawLine(rect.GetCenter() + f * 7f, rect.GetCenter() + f * 4f, new Color(Chevron, 0.7f * a), 1.5f);
                    }
                    break;
                case BType.Loader:
                {
                    // A clamp: dark jaws on the building side, the arrow showing which way items go.
                    DrawRect(rect.Grow(-1), new Color(LoaderColor, a));
                    var f = new Vector2(Simulation.DirX[b.Dir], Simulation.DirY[b.Dir]);
                    var side = new Vector2(-f.Y, f.X);
                    for (int k = -1; k <= 1; k += 2)
                        DrawLine(rect.GetCenter() + side * (k * 5f) - f * 6f, rect.GetCenter() + side * (k * 5f) + f * 6f, new Color(BeltEdge, a), 2f);
                    DrawRect(rect.Grow(-1), new Color(BeltEdge, a), false, 1f);
                    DrawArrow(rect, b.Dir, 3.5f, new Color(Chevron, a), 0.15f);
                    if (b.Filter != Res.Count) DrawFilterDot(rect, b.Filter, a);
                    break;
                }
            }
            if (b.Paused)
            {
                DrawRect(rect.Grow(-2), new Color(Palette.Bad, 0.35f));
                DrawRect(new Rect2(rect.GetCenter() + new Vector2(-3, -3), new Vector2(2, 6)), Colors.White);
                DrawRect(new Rect2(rect.GetCenter() + new Vector2(1, -3), new Vector2(2, 6)), Colors.White);
            }
            // Items waiting inside a splitter, merger or loader.
            if (def.Type is not (BType.Belt or BType.Tunnel))
                foreach (var it in b.BeltItems)
                    DrawItem(rect.GetCenter(), it.Res);
            if (b.Hp < def.MaxHp - 0.5f && !b.UnderConstruction)
            {
                float f = Mathf.Clamp(b.Hp / def.MaxHp, 0, 1);
                DrawRect(new Rect2(rect.Position.X, rect.Position.Y - 3, T * f, 2), f > 0.5f ? Palette.Good : Palette.Bad);
            }
        }

        // Ghost arrows while placing conveyor parts.
        if (_game.BuildType is BType bt && BuildingDefs.Get(bt).Rotates)
        {
            var ghosts = _game.GhostPositions();
            var dirs = _game.GhostDirs();
            for (int i = 0; i < ghosts.Count && i < dirs.Count; i++)
            {
                var r = new Rect2(ghosts[i].x * T, ghosts[i].y * T, T, T);
                DrawArrow(r, dirs[i], 5f, new Color(1f, 1f, 1f, 0.9f), 0f);
            }
        }
    }

    /// <summary>A belt tile; items past `showTo` along it are underground (tunnel entrances) and not drawn.</summary>
    private void DrawBelt(Building b, Rect2 rect, float a, float showTo)
    {
        const float T = Palette.TileSize;
        int curve = b.Type == BType.Belt ? _game.Sim.CurveOf(b) : -1;
        if (curve >= 0) { DrawCurvedBelt(b, rect, a, curve); return; }
        bool horizontal = b.Dir is 0 or 2;
        // A slightly narrower strip along the direction of travel.
        var strip = horizontal ? new Rect2(rect.Position.X, rect.Position.Y + 2, T, T - 4) : new Rect2(rect.Position.X + 2, rect.Position.Y, T - 4, T);
        var col = b.Level switch { 2 => new Color(0.30f, 0.26f, 0.20f), 3 => new Color(0.20f, 0.24f, 0.34f), _ => BeltColor };
        DrawRect(strip, new Color(col, a));
        DrawRect(strip, new Color(BeltEdge, a), false, 1f);
        if (b.UnderConstruction)
        {
            DrawArrow(rect, b.Dir, 4f, new Color(Chevron, 0.5f), 0f);
            return;
        }
        // Two chevrons that crawl along at the belt's speed (paused when the game is).
        float speed = Simulation.BeltRate(b.Level) * Simulation.BeltSpacing;
        float phase = (_time * speed) % 0.5f;
        bool moving = b.BeltItems.Count == 0 || b.BeltItems[0].Pos < 0.99f || b.BeltItems.Count < Simulation.BeltSlots;
        if (!moving) phase = 0.25f;
        for (int k = 0; k < 2; k++)
        {
            float t = phase + k * 0.5f - 0.5f;
            DrawChevron(rect, b.Dir, t, new Color(Chevron, 0.55f));
        }
        var dx = Simulation.DirX[b.Dir]; var dy = Simulation.DirY[b.Dir];
        foreach (var it in b.BeltItems)
        {
            if (it.Pos > showTo) continue;
            float t = it.Pos - 0.5f;
            var c = rect.GetCenter() + new Vector2(dx, dy) * (t * T);
            DrawItem(c, it.Res);
        }
    }

    /// <summary>
    /// A corner belt: a quarter ring round the tile corner between the side it's fed from and the side it leaves by.
    /// Items and chevrons follow the arc (Pos 0 at the entry edge, 1 at the exit edge).
    /// </summary>
    private void DrawCurvedBelt(Building b, Rect2 rect, float a, int from)
    {
        const float T = Palette.TileSize;
        var vs = new Vector2(Simulation.DirX[from], Simulation.DirY[from]);
        var vd = new Vector2(Simulation.DirX[b.Dir], Simulation.DirY[b.Dir]);
        var corner = rect.GetCenter() + (vs + vd) * (T / 2f);
        float a0 = (-vd).Angle(), a1 = (-vs).Angle();
        float sweep = Mathf.Wrap(a1 - a0, -Mathf.Pi, Mathf.Pi);
        var col = b.Level switch { 2 => new Color(0.30f, 0.26f, 0.20f), 3 => new Color(0.20f, 0.24f, 0.34f), _ => BeltColor };
        const int Seg = 10;
        DrawArc(corner, T / 2f, a0, a0 + sweep, Seg, new Color(col, a), T - 4f);
        DrawArc(corner, 2f, a0, a0 + sweep, Seg, new Color(BeltEdge, a), 1f);
        DrawArc(corner, T - 2f, a0, a0 + sweep, Seg, new Color(BeltEdge, a), 1f);
        // Point and travel direction at t (0..1) along the arc.
        Vector2 At(float t) => corner + Vector2.FromAngle(a0 + sweep * t) * (T / 2f);
        Vector2 Along(float t) => (At(Mathf.Min(1f, t + 0.02f)) - At(Mathf.Max(0f, t - 0.02f))).Normalized();
        if (b.UnderConstruction)
        {
            DrawArrow(rect, b.Dir, 4f, new Color(Chevron, 0.5f), 0f);
            return;
        }
        float speed = Simulation.BeltRate(b.Level) * Simulation.BeltSpacing;
        float phase = (_time * speed) % 0.5f;
        bool moving = b.BeltItems.Count == 0 || b.BeltItems[0].Pos < 0.99f || b.BeltItems.Count < Simulation.BeltSlots;
        if (!moving) phase = 0.25f;
        for (int k = 0; k < 2; k++)
        {
            float t = phase + k * 0.5f;
            if (t > 1f) continue;
            var f = Along(t);
            var side = new Vector2(-f.Y, f.X);
            var tip = At(t) + f * 2f;
            DrawPolyline(new[] { tip - f * 3f + side * 3f, tip, tip - f * 3f - side * 3f }, new Color(Chevron, 0.55f), 1.5f);
        }
        foreach (var it in b.BeltItems)
            DrawItem(At(Mathf.Clamp(it.Pos, 0f, 1f)), it.Res);
    }

    private void DrawItem(Vector2 c, Res r)
    {
        var box = new Rect2(c - new Vector2(2.5f, 2.5f), new Vector2(5, 5));
        DrawRect(box, Palette.ResColor(r));
        DrawRect(box, Colors.Black, false, 1f);
    }

    /// <summary>A small chevron at offset t (-0.5..0.5 of a tile) along the facing.</summary>
    private void DrawChevron(Rect2 rect, int dir, float t, Color c)
    {
        const float T = Palette.TileSize;
        var f = new Vector2(Simulation.DirX[dir], Simulation.DirY[dir]);
        var side = new Vector2(-f.Y, f.X);
        var tip = rect.GetCenter() + f * (t * T + 2f);
        var p1 = tip - f * 3f + side * 3f;
        var p2 = tip - f * 3f - side * 3f;
        DrawPolyline(new[] { p1, tip, p2 }, c, 1.5f);
    }

    /// <summary>A filled arrow head pointing out of a tile, offset toward the edge by `toward` of a tile.</summary>
    private void DrawArrow(Rect2 rect, int dir, float size, Color c, float toward)
    {
        const float T = Palette.TileSize;
        var f = new Vector2(Simulation.DirX[dir], Simulation.DirY[dir]);
        var side = new Vector2(-f.Y, f.X);
        var center = rect.GetCenter() + f * (toward * T);
        var tip = center + f * size;
        DrawColoredPolygon(new[] { tip, center - f * size * 0.6f + side * size, center - f * size * 0.6f - side * size }, c);
    }

    private void DrawFilterDot(Rect2 rect, Res filter, float a)
    {
        var c = rect.GetCenter();
        if (filter == Res.Count) { DrawCircle(c, 2.5f, new Color(0, 0, 0, 0.6f * a)); return; }
        DrawCircle(c, 3.2f, new Color(0, 0, 0, a));
        DrawCircle(c, 2.4f, new Color(Palette.ResColor(filter), a));
    }
}
