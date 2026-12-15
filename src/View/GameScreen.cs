using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Biosphere.UI;
using Godot;

namespace Biosphere.View;

/// <summary>
/// One running Biosphere. Owns the <see cref="Simulation"/>, steps it on a
/// fixed tick, and routes input. Rendering nodes only read the simulation.
/// </summary>
public partial class GameScreen : Node2D
{
    public Simulation Sim { get; private set; }
    public event Action ExitToMenu;
    public event Action<MapSettings> Restart;

    // Speed: 0 = paused, otherwise ticks-per-second multiplier.
    public int Speed { get; private set; } = 1;
    private int _speedBeforePause = 1;
    private double _accumulator;
    private bool _wasRaid;

    // Rendering
    private TerrainView _terrain;
    private BuildingLayer _buildings;
    private PowerOverlay _power;
    private NightLayer _night;
    private DomeLayer _dome;
    private UnitRenderer _units;
    private FxLayer _fx;
    private GameCamera _camera;
    private Hud _hud;
    private float _terrainFlush;

    // Interaction state (read by the overlay and HUD)
    public Building SelectedBuilding { get; private set; }
    public readonly List<Colonist> SelectedColonists = new();
    public BType? BuildType { get; private set; }
    public bool PowerOverlayOn { get; private set; }
    public bool BoxSelecting { get; private set; }
    public Rect2 BoxRect { get; private set; }
    public bool GhostSingle { get; private set; } = true;
    public Vector2 LastOrderPos { get; private set; }
    public float LastOrderTime { get; private set; } = -1;

    private Vector2 _pressWorld;
    private bool _leftDown;
    private (int x, int y) _dragStartTile;
    private readonly List<(int x, int y)> _ghost = new();

    public void Init(MapSettings settings)
    {
        Sim = new Simulation(settings);
    }

    public override void _Ready()
    {
        _terrain = new TerrainView { Name = "Terrain", ZIndex = 0 };
        _terrain.Init(Sim.Map);
        AddChild(_terrain);

        _buildings = new BuildingLayer { Name = "Buildings", ZIndex = 1 };
        _buildings.Init(this);
        AddChild(_buildings);

        _power = new PowerOverlay { Name = "PowerOverlay", ZIndex = 2, Visible = false };
        _power.Init(this);
        AddChild(_power);

        _night = new NightLayer { Name = "Night", ZIndex = 3 };
        _night.Init(this);
        AddChild(_night);

        _dome = new DomeLayer { Name = "Dome", ZIndex = 4 };
        _dome.Init(this);
        AddChild(_dome);

        _units = new UnitRenderer { Name = "Units", ZIndex = 5 };
        _units.Init(this);
        AddChild(_units);

        _fx = new FxLayer { Name = "Fx", ZIndex = 6 };
        _fx.Init(this);
        AddChild(_fx);

        const float T = Palette.TileSize;
        _camera = new GameCamera
        {
            Name = "Camera",
            Bounds = new Rect2(0, 0, Sim.Map.W * T, Sim.Map.H * T),
        };
        AddChild(_camera);
        _camera.MakeCurrent();
        _camera.CenterOn(new Vector2(Sim.Map.CenterX * T, Sim.Map.CenterY * T));

        _hud = new Hud();
        _hud.Init(this);
        AddChild(_hud);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (Speed > 0 && !Sim.IsGameOver)
        {
            _accumulator += delta * Speed;
            int maxSteps = Speed * 4; // don't spiral if a frame was slow
            int steps = 0;
            while (_accumulator >= Simulation.Dt && steps < maxSteps)
            {
                Sim.Tick();
                _accumulator -= Simulation.Dt;
                steps++;
            }
            if (steps == maxSteps) _accumulator = 0;
        }

        // Drop to 1x when a raid starts so the player can react (design doc option).
        bool raid = Sim.Aliens.Count > 0;
        if (raid && !_wasRaid && Speed > 1) SetSpeed(1);
        _wasRaid = raid;

        PruneSelection();

        float alpha = (float)(_accumulator / Simulation.Dt);
        _buildings.Refresh(dt);
        _night.Refresh();
        _dome.Refresh(dt);
        _units.Refresh(Mathf.Clamp(alpha, 0, 1), _camera.Zoom.X);
        _fx.Refresh(dt);
        if (_power.Visible) _power.Refresh(dt);
        _terrain.SetZoom(_camera.Zoom.X);

        _terrainFlush -= dt;
        if (_terrainFlush <= 0)
        {
            _terrainFlush = 0.5f;
            _terrain.FlushDirtyTiles();
        }

        if (BuildType != null) UpdateGhost();
        _hud.Refresh(dt);
    }

    private void PruneSelection()
    {
        if (SelectedBuilding != null && !SelectedBuilding.Alive) SelectedBuilding = null;
        SelectedColonists.RemoveAll(c => !c.Alive);
    }

    // ------------------------------------------------------------------ commands from the HUD

    public void SetSpeed(int speed)
    {
        Speed = Math.Clamp(speed, 0, 3);
        if (Speed > 0) _speedBeforePause = Speed;
    }

    public void TogglePause() => SetSpeed(Speed == 0 ? _speedBeforePause : 0);

    public void TogglePowerOverlay() => SetPowerOverlay(!PowerOverlayOn);

    public void SetPowerOverlay(bool on)
    {
        PowerOverlayOn = on;
        _power.Visible = on || (BuildType is BType bt && BuildingDefs.Get(bt).Category == "Power");
        if (_power.Visible) _power.QueueRedraw();
    }

    public void BeginBuild(BType type)
    {
        BuildType = type;
        SelectedBuilding = null;
        SelectedColonists.Clear();
        SetPowerOverlay(PowerOverlayOn);
    }

    public void CancelBuild()
    {
        BuildType = null;
        _ghost.Clear();
        SetPowerOverlay(PowerOverlayOn);
    }

    public void SelectBuilding(Building b)
    {
        SelectedBuilding = b;
        SelectedColonists.Clear();
    }

    public void ClearSelection()
    {
        SelectedBuilding = null;
        SelectedColonists.Clear();
    }

    public void ToggleDraft()
    {
        if (SelectedColonists.Count > 0)
        {
            bool anyUndrafted = SelectedColonists.Exists(c => !c.Drafted);
            Sim.SetDrafted(SelectedColonists, anyUndrafted);
            return;
        }
        // Nothing selected: draft everyone, or send everyone back to work.
        bool anyDrafted = Sim.Colonists.Exists(c => c.Drafted);
        Sim.SetDrafted(Sim.Colonists, !anyDrafted);
        if (!anyDrafted)
        {
            SelectedBuilding = null;
            SelectedColonists.AddRange(Sim.Colonists);
        }
    }

    public void DeconstructSelected()
    {
        if (SelectedBuilding == null) return;
        Sim.Deconstruct(SelectedBuilding);
        SelectedBuilding = null;
    }

    public void JumpTo(float tileX, float tileY)
    {
        _camera.CenterOn(new Vector2(tileX * Palette.TileSize, tileY * Palette.TileSize));
    }

    public void RequestExitToMenu() => ExitToMenu?.Invoke();
    public void RequestRestart() => Restart?.Invoke(Sim.Settings);

    // ------------------------------------------------------------------ input

    public override void _UnhandledInput(InputEvent e)
    {
        if (_camera.HandleInput(e)) { GetViewport().SetInputAsHandled(); return; }

        if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (HandleKey(key)) GetViewport().SetInputAsHandled();
            return;
        }

        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left) OnLeft(mb.Pressed);
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed) OnRight();
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion && _leftDown && BuildType == null)
        {
            var now = GetGlobalMousePosition();
            if (BoxSelecting || now.DistanceTo(_pressWorld) * _camera.Zoom.X > 6)
            {
                BoxSelecting = true;
                BoxRect = new Rect2(_pressWorld, now - _pressWorld).Abs();
            }
        }
    }

    private bool HandleKey(InputEventKey key)
    {
        switch (key.Keycode)
        {
            case Key.Space: TogglePause(); return true;
            case Key.Key1: SetSpeed(1); return true;
            case Key.Key2: SetSpeed(2); return true;
            case Key.Key3: SetSpeed(3); return true;
            case Key.P: TogglePowerOverlay(); return true;
            case Key.R: ToggleDraft(); return true;
            case Key.B: _hud.ToggleBuildMenu(); return true;
            case Key.F1: _hud.ToggleHelp(); return true;
            case Key.Delete:
            case Key.X:
                DeconstructSelected();
                return true;
            case Key.Escape:
                if (BuildType != null) CancelBuild();
                else if (SelectedBuilding != null || SelectedColonists.Count > 0) ClearSelection();
                else _hud.TogglePauseMenu();
                return true;
            case Key.Home:
            case Key.H:
                JumpTo(Sim.Map.CenterX, Sim.Map.CenterY);
                return true;
        }
        return false;
    }

    private (int x, int y) MouseTile()
    {
        var p = GetGlobalMousePosition() / Palette.TileSize;
        return ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
    }

    private void OnLeft(bool pressed)
    {
        if (pressed)
        {
            _leftDown = true;
            _pressWorld = GetGlobalMousePosition();
            if (BuildType != null)
            {
                _dragStartTile = GhostOrigin(MouseTile());
                UpdateGhost();
            }
            return;
        }

        // Release
        if (!_leftDown) return;
        _leftDown = false;
        if (BuildType is BType bt)
        {
            foreach (var (x, y) in _ghost) Sim.Place(bt, x, y);
            UpdateGhost();
            return;
        }

        if (BoxSelecting)
        {
            BoxSelecting = false;
            SelectInBox(BoxRect);
            return;
        }
        ClickSelect();
    }

    private void OnRight()
    {
        if (BuildType != null) { CancelBuild(); return; }
        if (SelectedColonists.Count > 0)
        {
            // Right-click drafts the selected colonists and sends them there.
            var undrafted = SelectedColonists.FindAll(c => !c.Drafted);
            if (undrafted.Count > 0) Sim.SetDrafted(undrafted, true);
            var p = GetGlobalMousePosition() / Palette.TileSize;
            Sim.OrderMove(SelectedColonists, p.X, p.Y);
            LastOrderPos = GetGlobalMousePosition();
            LastOrderTime = _fx.Now;
            return;
        }
        ClearSelection();
    }

    private void ClickSelect()
    {
        var p = GetGlobalMousePosition() / Palette.TileSize;
        Colonist best = null;
        float bestD = 0.7f * 0.7f;
        foreach (var c in Sim.Colonists)
        {
            float d = (c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y);
            if (d < bestD) { bestD = d; best = c; }
        }
        SelectedColonists.Clear();
        SelectedBuilding = null;
        if (best != null)
        {
            SelectedColonists.Add(best);
            return;
        }
        var (tx, ty) = MouseTile();
        SelectedBuilding = Sim.BuildingAtTile(tx, ty);
    }

    private void SelectInBox(Rect2 worldRect)
    {
        SelectedBuilding = null;
        SelectedColonists.Clear();
        const float T = Palette.TileSize;
        foreach (var c in Sim.Colonists)
            if (worldRect.HasPoint(new Vector2(c.X * T, c.Y * T))) SelectedColonists.Add(c);
    }

    // ------------------------------------------------------------------ build cursor

    private (int x, int y) GhostOrigin((int x, int y) tile)
    {
        var def = BuildingDefs.Get(BuildType!.Value);
        return (tile.x - (def.W - 1) / 2, tile.y - (def.H - 1) / 2);
    }

    /// <summary>Walls drag out a straight line; power poles drag out a line spaced to stay connected.</summary>
    private void UpdateGhost()
    {
        _ghost.Clear();
        if (BuildType is not BType bt) return;
        var def = BuildingDefs.Get(bt);
        var end = GhostOrigin(MouseTile());
        bool draggable = bt == BType.Wall || bt == BType.PowerPole;
        if (!_leftDown || !draggable)
        {
            _ghost.Add(end);
            GhostSingle = true;
            return;
        }
        GhostSingle = false;
        var start = _dragStartTile;
        int dx = end.x - start.x, dy = end.y - start.y;
        bool horizontal = Math.Abs(dx) >= Math.Abs(dy);
        int len = horizontal ? Math.Abs(dx) : Math.Abs(dy);
        int dir = Math.Sign(horizontal ? dx : dy);
        int step = bt == BType.PowerPole ? (int)def.WireReach - 1 : 1;
        for (int k = 0; k <= len; k += step)
            _ghost.Add(horizontal ? (start.x + k * dir, start.y) : (start.x, start.y + k * dir));
        if (bt == BType.PowerPole && len % step != 0)
            _ghost.Add(horizontal ? (start.x + len * dir, start.y) : (start.x, start.y + len * dir));
    }

    public IReadOnlyList<(int x, int y)> GhostPositions() => _ghost;
}
