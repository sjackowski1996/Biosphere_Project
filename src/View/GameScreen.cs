using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Biosphere.UI;
using Godot;

namespace Biosphere.View;

/// <summary>What a left click does on the map.</summary>
public enum Tool
{
    Select,
    Build,
    Gather,     // mark tiles or a building: haul its items to storage
    Ungather,   // clear gather marks
    Priority,   // paint job priority 1-10
    StartJob,   // turn plans into construction sites
    Repair,     // order repairs on damaged buildings
    FarmPaint,  // paint farm tiles, pick a crop, then accept
    Harvest,    // manual harvest zone over deposits
    Cancel,     // cancel any order in a box
    ClearBelt,  // dump what's on belts in a box onto the ground for haulers
    Copy,       // copy everything built in a box (Ctrl+C), then paste it with Ctrl+V
}

/// <summary>
/// One running Biosphere. Owns the <see cref="Simulation"/>, steps it on a
/// fixed tick, and routes input. Rendering nodes only read the simulation.
/// </summary>
public partial class GameScreen : Node2D
{
    public Simulation Sim { get; private set; }
    public event Action ExitToMenu;
    public event Action<MapSettings> Restart;
    public event Action<Simulation, SaveInfo> LoadRequested;

    // Speed: 0 = paused, otherwise ticks-per-second multiplier.
    public int Speed { get; private set; } = 1;
    private int _speedBeforePause = 1;
    private double _accumulator;
    private bool _wasRaid;

    // Rendering
    private TerrainView _terrain;
    private BuildingLayer _buildings;
    private PowerOverlay _power;
    private BeltLayer _belts;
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
    /// <summary>A selected mech (one at a time). Right-click orders it.</summary>
    public Mech SelectedMech { get; private set; }
    public BType? BuildType { get; private set; }
    public Tool CurrentTool { get; private set; } = Tool.Select;
    public int PriorityBrush { get; private set; } = 7;
    /// <summary>When on, placing a building only leaves a plan outline.</summary>
    public bool PlanMode { get; private set; }
    /// <summary>Tiles painted for the next farm, waiting for the player to accept.</summary>
    public readonly HashSet<int> FarmTiles = new();
    public Crop FarmCrop { get; set; } = Crop.Vegetables;
    public bool FarmErasing { get; private set; }
    /// <summary>Tab: show assigned/max workers on every building.</summary>
    public bool StaffOverlay { get; private set; }

    public void ToggleStaffOverlay() => StaffOverlay = !StaffOverlay;
    /// <summary>Tile rectangle being dragged by a gather or priority tool.</summary>
    public bool Marqueeing { get; private set; }
    public Rect2I MarqueeTiles { get; private set; }
    private MarksLayer _marks;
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
    private readonly List<int> _ghostDirs = new();

    private SaveInfo _loadedFrom;
    private int _autosaveDay;
    /// <summary>Game time of the last save or load, for the "unsaved progress" warning.</summary>
    public float LastSavedTime { get; private set; } = -1;
    public const string QuicksaveName = "Quicksave";

    public void Init(MapSettings settings)
    {
        Sim = new Simulation(settings);
        _autosaveDay = Sim.Day.Day;
        ApplySandbox();
        if (DevSandbox.Available && DevSandbox.FullOnStart)
        {
            Sim.SandboxUnlockAllResearch();
            Sim.SandboxFillWarehouses();
        }
    }

    /// <summary>Carries the session's sandbox free build switch into a new or loaded game (editor runs only).</summary>
    private void ApplySandbox() => Sim.FreeBuild = DevSandbox.Available && DevSandbox.FreeBuild;

    /// <summary>Starts from a loaded save. The game opens paused so the player can get their bearings.</summary>
    public void Init(Simulation sim, SaveInfo info)
    {
        Sim = sim;
        _loadedFrom = info;
        _autosaveDay = Sim.Day.Day;
        LastSavedTime = Sim.Time;
        Speed = 0;
        ApplySandbox();
    }

    public bool HasUnsavedProgress => Sim.Time - LastSavedTime > 5f && !Sim.IsGameOver;

    /// <summary>Camera position and zoom, stored in saves.</summary>
    public (float x, float y, float zoom) ViewState => (_camera.Position.X, _camera.Position.Y, _camera.Zoom.X);

    public SaveInfo SaveTo(string name, bool autosave = false)
    {
        var (x, y, z) = ViewState;
        var info = autosave ? GameSettings.Saves.Autosave(Sim, x, y, z) : GameSettings.Saves.Save(Sim, name, x, y, z);
        LastSavedTime = Sim.Time;
        return info;
    }

    public void QuickSave()
    {
        try
        {
            SaveTo(QuicksaveName);
            _hud.Toast("Quick saved (F9 to load it)");
        }
        catch (Exception e) { _hud.Toast("Quick save failed: " + e.Message, true); }
    }

    public void QuickLoad()
    {
        var saves = GameSettings.Saves;
        if (!saves.Exists(QuicksaveName)) { _hud.Toast("No quick save yet (F5 makes one)", true); return; }
        try
        {
            var (sim, info) = saves.Load(saves.PathFor(QuicksaveName));
            LoadRequested?.Invoke(sim, info);
        }
        catch (Exception e) { _hud.Toast("Quick load failed: " + SaveGames.Friendly(e), true); }
    }

    public void RequestLoad(Simulation sim, SaveInfo info) => LoadRequested?.Invoke(sim, info);

    private void CheckAutosave()
    {
        if (Sim.Day.Day == _autosaveDay) return;
        _autosaveDay = Sim.Day.Day;
        if (!GameSettings.Current.Autosave || Sim.IsGameOver) return;
        try
        {
            var info = SaveTo(null, autosave: true);
            _hud.Toast($"Autosaved ({info.Name})");
        }
        catch (Exception e) { _hud.Toast("Autosave failed: " + e.Message, true); }
    }

    public override void _Ready()
    {
        _terrain = new TerrainView { Name = "Terrain", ZIndex = 0 };
        _terrain.Init(Sim.Map);
        AddChild(_terrain);

        _buildings = new BuildingLayer { Name = "Buildings", ZIndex = 1 };
        _buildings.Init(this);
        AddChild(_buildings);

        _belts = new BeltLayer { Name = "Belts", ZIndex = 1 };
        _belts.Init(this);
        AddChild(_belts);

        _marks = new MarksLayer { Name = "Marks", ZIndex = 2 };
        _marks.Init(this);
        AddChild(_marks);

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
        if (_loadedFrom != null && _loadedFrom.CameraX >= 0)
        {
            float z = Mathf.Clamp(_loadedFrom.Zoom, _camera.MinZoom, _camera.MaxZoom);
            _camera.Zoom = new Vector2(z, z);
            _camera.CenterOn(new Vector2(_loadedFrom.CameraX, _loadedFrom.CameraY));
        }

        _hud = new Hud();
        _hud.Init(this);
        AddChild(_hud);
        if (_loadedFrom != null) _hud.Toast($"Loaded \"{_loadedFrom.Name}\". Paused: press Space to carry on.");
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

        // Sandbox free build also finishes sites placed while paused.
        if (Sim.FreeBuild && Speed == 0) Sim.SandboxFinishSites();

        CheckAutosave();

        // Drop to 1x when a raid starts so the player can react (design doc option).
        bool raid = Sim.Aliens.Count > 0;
        if (raid && !_wasRaid && Speed > 1) SetSpeed(1);
        _wasRaid = raid;

        PruneSelection();
        if (_rightHeld && Time.GetTicksMsec() - _rightDownAt > InspectHoldMs) InspectTile = MouseTile();

        float alpha = (float)(_accumulator / Simulation.Dt);
        _buildings.Refresh(dt);
        _belts.QueueRedraw();
        _night.Refresh();
        _dome.Refresh(dt);
        _units.Refresh(Mathf.Clamp(alpha, 0, 1), _camera.Zoom.X);
        _fx.Refresh(dt);
        _marks.Refresh();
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
        _hud.UpdateInspector(InspectTile);
    }

    private void PruneSelection()
    {
        if (SelectedBuilding != null && !SelectedBuilding.Alive) SelectedBuilding = null;
        SelectedColonists.RemoveAll(c => !c.Alive);
        if (SelectedMech != null && !SelectedMech.Alive) SelectedMech = null;
    }

    public void SelectMech(Mech m)
    {
        SelectedBuilding = null;
        SelectedColonists.Clear();
        SelectedMech = m;
    }

    // ------------------------------------------------------------------ commands from the HUD

    public void SetSpeed(int speed)
    {
        Speed = Math.Clamp(speed, 0, 3);
        if (Speed > 0) _speedBeforePause = Speed;
    }

    public void TogglePause() => SetSpeed(Speed == 0 ? _speedBeforePause : 0);

    public void TogglePowerOverlay() => SetPowerOverlay(!PowerOverlayOn);

    /// <summary>Pipes are underground: shown only with the pipe overlay, while placing water buildings, or with a water building selected.</summary>
    public bool PipeOverlayOn { get; private set; }

    /// <summary>Tile being inspected while the right mouse button is held, or null.</summary>
    public (int x, int y)? InspectTile { get; private set; }
    public void DevInspect(int x, int y) => InspectTile = (x, y);
    public void DevRules() => _hud.ToggleRules();
    public void DevPauseMenu(string which)
    {
        if (which == "save") _hud.DevOpenSaveLoad(true);
        else if (which == "load") _hud.DevOpenSaveLoad(false);
        else if (which == "settings") _hud.DevOpenSettings();
        else _hud.TogglePauseMenu();
    }
    public void DevResearch() => _hud.ToggleResearch();
    public void DevEarth() => _hud.ToggleEarth();
    public void DevHud(string which) => _hud.DevOpenStat(which);
    private bool _rightHeld;
    private ulong _rightDownAt;
    private const ulong InspectHoldMs = 250;
    public void TogglePipeOverlay() => PipeOverlayOn = !PipeOverlayOn;

    /// <summary>Belt overlay (F3): dims the map so belts, their arrows and the items on them stand out.</summary>
    public bool BeltOverlayOn { get; private set; }
    public void ToggleBeltOverlay() => BeltOverlayOn = !BeltOverlayOn;
    public bool BeltOverlayVisible => BeltOverlayOn
        || (BuildType is BType bt2 && BuildingDefs.Get(bt2).Category == "Logistics" && BuildingDefs.Get(bt2).Rotates);

    /// <summary>Facing for the next conveyor part: 0 east, 1 south, 2 west, 3 north.</summary>
    public int PlaceDir { get; private set; }

    /// <summary>
    /// R: rotates the conveyor part being placed, or the selected one; otherwise drafts as before.
    /// Shift+R turns the other way.
    /// </summary>
    /// <summary>R: turns the paste, the conveyor part in hand, or the selected conveyor part. (Drafting is F.)</summary>
    public void Rotate(bool reverse)
    {
        int by = reverse ? -1 : 1;
        if (Pasting != null) { Pasting = reverse ? Pasting.RotatedClockwise().RotatedClockwise().RotatedClockwise() : Pasting.RotatedClockwise(); return; }
        if (BuildType is BType bt && BuildingDefs.Get(bt).Rotates) { PlaceDir = Simulation.RotateDir(PlaceDir, by); return; }
        if (SelectedBuilding is { Alive: true } b && b.Def.Rotates) { Sim.Rotate(b, by); PlaceDir = b.Dir; }
    }
    public bool PipesVisible => PipeOverlayOn
        || (Pasting != null && Pasting.Parts.Exists(p => BuildingDefs.Get(p.Type).Layer == BuildLayer.Pipe))
        || (BuildType is BType bt && BuildingDefs.Get(bt).Category == "Water")
        || (SelectedBuilding != null && SelectedBuilding.Alive && SelectedBuilding.Def.IsFluid);

    public void SetPowerOverlay(bool on)
    {
        PowerOverlayOn = on;
        _power.Visible = on || (BuildType is BType bt && BuildingDefs.Get(bt).Category == "Power");
        if (_power.Visible) _power.QueueRedraw();
    }

    public void BeginBuild(BType type)
    {
        Pasting = null;
        CurrentTool = Tool.Build;
        BuildType = type;
        SelectedBuilding = null;
        SelectedColonists.Clear(); SelectedMech = null;
        SetPowerOverlay(PowerOverlayOn);
    }

    public void CancelBuild()
    {
        if (CurrentTool == Tool.Build) CurrentTool = Tool.Select;
        BuildType = null;
        _ghost.Clear();
        SetPowerOverlay(PowerOverlayOn);
    }

    /// <summary>Picks a map tool (gather, ungather, priority). Picking the active one again returns to select.</summary>
    public void SetTool(Tool tool)
    {
        if (BuildType != null) CancelBuild();
        Pasting = null;
        CurrentTool = CurrentTool == tool ? Tool.Select : tool;
        Marqueeing = false;
        if (CurrentTool != Tool.FarmPaint) FarmTiles.Clear();
        if (CurrentTool != Tool.Select) { SelectedColonists.Clear(); SelectedMech = null; }
    }

    public void SetPriorityBrush(int value) => PriorityBrush = Math.Clamp(value, 1, 10);

    public void TogglePlanMode() => PlanMode = !PlanMode;

    /// <summary>The last copied area (Ctrl+C), kept for the whole session so it can be pasted into any game.</summary>
    public static Layout Clipboard { get; private set; }
    /// <summary>The layout following the mouse while pasting (Ctrl+V or picked from the Layout Book), or null.</summary>
    public Layout Pasting { get; private set; }

    /// <summary>
    /// Ctrl+C: with a building selected, copies just that building; otherwise picks the copy tool,
    /// which copies everything built in the box you drag (or the building you click).
    /// </summary>
    public void CopySelected()
    {
        var b = SelectedBuilding;
        if (b != null && Simulation.Copyable(b))
        {
            CopyArea(b.X, b.Y, b.X + b.W - 1, b.Y + b.H - 1, b.Def.Layer == BuildLayer.Pipe);
            return;
        }
        if (CurrentTool != Tool.Copy) SetTool(Tool.Copy);
    }

    /// <summary>Copies everything in the box and picks it up, ready to paste.</summary>
    private void CopyArea(int x0, int y0, int x1, int y1, bool pipes = true)
    {
        var l = Sim.CopyLayout(x0, y0, x1, y1, pipes);
        if (l.IsEmpty) { _hud.Toast("Nothing to copy there", true); return; }
        Clipboard = l;
        _hud.Toast($"Copied {l.Summary()}. Click to paste, R to turn, right-click to put it away.");
        BeginPaste(l);
    }

    /// <summary>Ctrl+V: picks up the last copy again.</summary>
    public void PasteCopied()
    {
        if (Clipboard == null) { _hud.Toast("Nothing copied yet: Ctrl+C, then drag over what you want to copy", true); return; }
        BeginPaste(Clipboard);
    }

    /// <summary>Starts pasting a layout: it follows the mouse until placed or put away.</summary>
    public void BeginPaste(Layout layout)
    {
        if (layout == null || layout.IsEmpty) return;
        if (BuildType != null) CancelBuild();
        CurrentTool = Tool.Select;
        Marqueeing = false;
        FarmTiles.Clear();
        SelectedBuilding = null;
        SelectedColonists.Clear(); SelectedMech = null;
        Pasting = layout.Clone();
    }

    public void CancelPaste() => Pasting = null;

    // Dev flags (--copy, --paste): copy a box and hold the paste at a fixed tile for screenshots.
    private (int x, int y)? _devPasteAt;
    public void DevCopy(int x0, int y0, int x1, int y1) => CopyArea(x0, y0, x1, y1);
    public void DevPasteAt(int x, int y) => _devPasteAt = (x, y);
    public void DevPlacePaste() { if (Pasting != null) PlacePaste(); }
    public void DevLayoutBook() => _hud.ToggleLayoutBook();

    /// <summary>Top-left tile of the pasted layout, centred on the mouse.</summary>
    public (int x, int y) PasteOrigin()
    {
        if (_devPasteAt is { } at) return at;
        var (mx, my) = MouseTile();
        return Pasting == null ? (mx, my) : (mx - (Pasting.W - 1) / 2, my - (Pasting.H - 1) / 2);
    }

    private void PlacePaste()
    {
        var (ox, oy) = PasteOrigin();
        var (placed, skipped) = Sim.PasteLayout(Pasting, ox, oy, PlanMode);
        if (placed == 0) { _hud.Toast("Nothing fits there", true); return; }
        string what = PlanMode ? "planned" : "placed";
        _hud.Toast(skipped > 0 ? $"Pasted: {placed} {what}, {skipped} didn't fit or aren't researched" : $"Pasted: {placed} {what}");
    }

    public void BeginFarmPaint()
    {
        if (BuildType != null) CancelBuild();
        Pasting = null;
        CurrentTool = Tool.FarmPaint;
        SelectedBuilding = null;
        SelectedColonists.Clear(); SelectedMech = null;
    }

    public void ClearFarmTiles() => FarmTiles.Clear();

    /// <summary>Builds (or plans) a farm on the painted tiles with the chosen crop.</summary>
    public void AcceptFarm()
    {
        if (FarmTiles.Count == 0) return;
        var b = Sim.PlaceFarm(FarmTiles, FarmCrop, PlanMode);
        if (b != null) FarmTiles.Clear();
    }

    public void StartAllPlans()
    {
        int n = Sim.StartAllPlans();
        if (n > 0) Sim.AddEvent(EventLevel.Info, $"Started {n} planned building{(n == 1 ? "" : "s")}.");
    }

    public void SelectBuilding(Building b)
    {
        SelectedBuilding = b;
        SelectedColonists.Clear(); SelectedMech = null;
    }

    public void ClearSelection()
    {
        SelectedBuilding = null;
        SelectedColonists.Clear(); SelectedMech = null;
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
            else if (mb.ButtonIndex == MouseButton.Right)
            {
                // A quick right-click acts as before; holding it inspects the tile under the mouse.
                if (mb.Pressed) { _rightHeld = true; _rightDownAt = Time.GetTicksMsec(); }
                else if (_rightHeld)
                {
                    _rightHeld = false;
                    bool wasInspecting = InspectTile != null;
                    InspectTile = null;
                    if (!wasInspecting) OnRight();
                }
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseMotion && _leftDown && IsMarkTool)
        {
            Marqueeing = true;
            MarqueeTiles = TileRect(TileOf(_pressWorld), MouseTile());
        }
        else if (e is InputEventMouseMotion && _leftDown && BuildType == null && Pasting == null)
        {
            var now = GetGlobalMousePosition();
            if (BoxSelecting || now.DistanceTo(_pressWorld) * _camera.Zoom.X > 6)
            {
                BoxSelecting = true;
                BoxRect = new Rect2(_pressWorld, now - _pressWorld).Abs();
            }
        }
    }

    private bool IsMarkTool => CurrentTool is Tool.Gather or Tool.Ungather or Tool.Priority or Tool.StartJob or Tool.Repair or Tool.FarmPaint or Tool.Harvest or Tool.Cancel or Tool.ClearBelt or Tool.Copy;

    private bool HandleKey(InputEventKey key)
    {
        if (key.Keycode == Key.F5) { QuickSave(); return true; }
        if (key.Keycode == Key.F9) { QuickLoad(); return true; }
        if (key.Keycode == Key.F12 && DevSandbox.Available) { _hud.ToggleSandbox(); return true; }
        // With the priority brush active, number keys pick the brush value (0 = 10), like Oxygen Not Included.
        if (CurrentTool == Tool.Priority && key.Keycode >= Key.Key0 && key.Keycode <= Key.Key9)
        {
            int v = (int)(key.Keycode - Key.Key0);
            SetPriorityBrush(v == 0 ? 10 : v);
            return true;
        }
        // Ctrl+C copies the selected building's type (and a farm's crop); Ctrl+V starts placing it.
        if (key.CtrlPressed && key.Keycode == Key.C) { CopySelected(); return true; }
        if (key.CtrlPressed && key.Keycode == Key.V) { PasteCopied(); return true; }
        switch (key.Keycode)
        {
            case Key.G: SetTool(Tool.Gather); return true;
            case Key.C: SetTool(Tool.Ungather); return true;
            case Key.Q: SetTool(Tool.Priority); return true;
            case Key.J: SetTool(Tool.StartJob); return true;
            case Key.M: SetTool(Tool.Harvest); return true;
            case Key.Z: SetTool(Tool.Cancel); return true;
            case Key.B: SetTool(Tool.ClearBelt); return true;
            case Key.L: _hud.ToggleLayoutBook(); return true;
            case Key.Tab: ToggleStaffOverlay(); return true;
            case Key.F: ToggleDraft(); return true;
            case Key.Y:
                if (CurrentTool == Tool.FarmPaint) { FarmTiles.Clear(); CurrentTool = Tool.Select; } else BeginFarmPaint();
                return true;
            case Key.Enter:
            case Key.KpEnter:
                if (CurrentTool == Tool.FarmPaint) { AcceptFarm(); return true; }
                return false;
            case Key.Backspace:
                if (CurrentTool == Tool.FarmPaint) { ClearFarmTiles(); return true; }
                return false;
            case Key.E: SetTool(Tool.Repair); return true;
            case Key.V: TogglePlanMode(); return true;
            case Key.N: StartAllPlans(); return true;
            case Key.Equal:
            case Key.KpAdd:
                SetPriorityBrush(PriorityBrush + 1); return true;
            case Key.Minus:
            case Key.KpSubtract:
                SetPriorityBrush(PriorityBrush - 1); return true;
            case Key.Space: TogglePause(); return true;
            case Key.Key1: SetSpeed(1); return true;
            case Key.Key2: SetSpeed(2); return true;
            case Key.Key3: SetSpeed(3); return true;
            // Overlays live on the function keys: F1 power, F2 pipes, F3 belts, F4 staffing.
            case Key.F1: TogglePowerOverlay(); return true;
            case Key.F2: TogglePipeOverlay(); return true;
            case Key.F3: ToggleBeltOverlay(); return true;
            case Key.F4: ToggleStaffOverlay(); return true;
            case Key.F10: _hud.ToggleHelp(); return true;
            case Key.U: _hud.ToggleRules(); return true;
            case Key.T: _hud.ToggleResearch(); return true;
            case Key.K: _hud.ToggleEarth(); return true;
            case Key.R: Rotate(key.ShiftPressed); return true;
            case Key.P: _hud.ToggleBuildMenu(); return true;
            case Key.Delete:
            case Key.X:
                DeconstructSelected();
                return true;
            case Key.Escape:
                // Open windows close one at a time, newest first; only then does Esc cancel tools,
                // clear the selection, and finally open the pause menu.
                if (_hud.CloseTopPanel()) return true;
                if (Pasting != null) CancelPaste();
                else if (CurrentTool == Tool.FarmPaint) { FarmTiles.Clear(); CurrentTool = Tool.Select; }
                else if (BuildType != null) CancelBuild();
                else if (CurrentTool != Tool.Select) CurrentTool = Tool.Select;
                else if (SelectedBuilding != null || SelectedColonists.Count > 0 || SelectedMech != null) ClearSelection();
                else _hud.OnEscape();
                return true;
            case Key.Home:
            case Key.H:
                JumpTo(Sim.Map.CenterX, Sim.Map.CenterY);
                return true;
        }
        return false;
    }

    private (int x, int y) MouseTile() => TileOf(GetGlobalMousePosition());

    private static (int x, int y) TileOf(Vector2 world)
    {
        var p = world / Palette.TileSize;
        return ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
    }

    private static Rect2I TileRect((int x, int y) a, (int x, int y) b)
    {
        int x0 = Math.Min(a.x, b.x), y0 = Math.Min(a.y, b.y);
        return new Rect2I(x0, y0, Math.Abs(a.x - b.x) + 1, Math.Abs(a.y - b.y) + 1);
    }

    /// <summary>
    /// Applies a gather or priority tool. A drag paints every tile in the box;
    /// a click on a building covers its whole footprint (and its pipe, if any).
    /// </summary>
    private void ApplyMarkTool()
    {
        var start = TileOf(_pressWorld);
        var end = MouseTile();
        var rect = TileRect(start, end);
        if (CurrentTool == Tool.FarmPaint)
        {
            Marqueeing = false;
            for (int y = rect.Position.Y; y < rect.End.Y; y++)
            for (int x = rect.Position.X; x < rect.End.X; x++)
            {
                if (!Sim.Map.InBounds(x, y)) continue;
                int i = Sim.Map.Idx(x, y);
                if (FarmErasing) FarmTiles.Remove(i);
                else if (FarmTiles.Count < Crops.MaxTiles && Sim.CanFarmTile(x, y, out _)) FarmTiles.Add(i);
            }
            return;
        }
        Building clicked = null;
        if ((!Marqueeing || rect.Size == Vector2I.One) && CurrentTool is not (Tool.Harvest or Tool.Cancel or Tool.ClearBelt))
            clicked = Sim.BuildingAtTile(end.x, end.y) ?? (PipesVisible ? Sim.PipeAtTile(end.x, end.y) : null);
        Marqueeing = false;
        if (clicked != null)
            rect = new Rect2I(clicked.X, clicked.Y, clicked.W, clicked.H);
        int x1 = rect.Position.X + rect.Size.X - 1, y1 = rect.Position.Y + rect.Size.Y - 1;
        switch (CurrentTool)
        {
            case Tool.Gather: Sim.SetGatherMark(rect.Position.X, rect.Position.Y, x1, y1, true); break;
            case Tool.Ungather: Sim.SetGatherMark(rect.Position.X, rect.Position.Y, x1, y1, false); break;
            case Tool.Priority: Sim.PaintPriority(rect.Position.X, rect.Position.Y, x1, y1, PriorityBrush); break;
            case Tool.StartJob: Sim.StartPlans(rect.Position.X, rect.Position.Y, x1, y1); break;
            case Tool.Repair: Sim.OrderRepair(rect.Position.X, rect.Position.Y, x1, y1, true); break;
            case Tool.Cancel: Sim.CancelOrders(rect.Position.X, rect.Position.Y, x1, y1); break;
            case Tool.Copy: CopyArea(rect.Position.X, rect.Position.Y, x1, y1, pipes: clicked == null || clicked.Def.Layer == BuildLayer.Pipe); break;
            case Tool.ClearBelt:
            {
                int n = Sim.ClearBelts(rect.Position.X, rect.Position.Y, x1, y1);
                if (n > 0) Sim.AddEvent(EventLevel.Info, $"Cleared {n} item{(n == 1 ? "" : "s")} off the belts. Haulers will take them to storage.");
                break;
            }
            case Tool.Harvest:
            {
                var zone = Sim.OrderHarvest(rect.Position.X, rect.Position.Y, x1, y1);
                // A click on an existing zone selects it so its workers can be adjusted.
                if (zone == null && Sim.ZoneAtTile(end.x, end.y) is { } existing) { CurrentTool = Tool.Select; SelectBuilding(existing); }
                break;
            }
        }
    }

    private void OnLeft(bool pressed)
    {
        if (pressed)
        {
            _leftDown = true;
            _pressWorld = GetGlobalMousePosition();
            FarmErasing = Input.IsKeyPressed(Key.Shift);
            MarqueeTiles = TileRect(MouseTile(), MouseTile());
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
        if (IsMarkTool) { ApplyMarkTool(); return; }
        if (Pasting != null) { PlacePaste(); return; }
        if (BuildType is BType bt)
        {
            bool rotates = BuildingDefs.Get(bt).Rotates;
            for (int i = 0; i < _ghost.Count; i++)
            {
                var (x, y) = _ghost[i];
                if (rotates) Sim.Place(bt, x, y, PlanMode, _ghostDirs[i]);
                else Sim.Place(bt, x, y, PlanMode);
            }
            // The next piece keeps facing the way the line ended.
            if (rotates && _ghostDirs.Count > 0) PlaceDir = _ghostDirs[^1];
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
        if (Pasting != null) { CancelPaste(); return; }
        if (BuildType != null) { CancelBuild(); return; }
        if (IsMarkTool) { CurrentTool = Tool.Select; Marqueeing = false; FarmTiles.Clear(); return; }
        if (SelectedMech != null && SelectedMech.Alive)
        {
            OrderSelectedMech();
            return;
        }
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

    /// <summary>
    /// Right-click with a mech selected. Battle mechs: move there and guard that spot every night.
    /// Worker mechs: run the building clicked (or its harvest zone), or go back to logistics on open ground.
    /// </summary>
    private void OrderSelectedMech()
    {
        var m = SelectedMech;
        var p = GetGlobalMousePosition() / Palette.TileSize;
        LastOrderPos = GetGlobalMousePosition();
        LastOrderTime = _fx.Now;
        if (m.Kind == MechKind.Battle)
        {
            Sim.OrderMechMove(m, p.X, p.Y);
            return;
        }
        var (tx, ty) = MouseTile();
        var b = Sim.BuildingAtTile(tx, ty) ?? Sim.ZoneAtTile(tx, ty);
        if (b == null || b.Def.IsMechBay)
        {
            if (m.Assigned >= 0) { Sim.AssignMech(m, null); Sim.AddEvent(EventLevel.Info, $"{m.Name} is back on logistics: hauling, building and repairs."); }
            return;
        }
        if (Sim.AssignMech(m, b))
            Sim.AddEvent(EventLevel.Info, $"{m.Name} will run the {b.Def.Name.ToLowerInvariant()} by day.", b.CenterX, b.CenterY);
        else
            Sim.AddEvent(EventLevel.Warning, b.Def.ColonistsOnly ? "Mechs can't do research." : $"A worker mech can't run the {b.Def.Name.ToLowerInvariant()}.", b.CenterX, b.CenterY);
    }

    private void ClickSelect()
    {
        var p = GetGlobalMousePosition() / Palette.TileSize;
        // Mechs first: they're big and few.
        Mech mech = null;
        float mechD = 1.0f;
        foreach (var m in Sim.Mechs)
        {
            if (!m.Alive || m.Docked) continue;
            float d = (m.X - p.X) * (m.X - p.X) + (m.Y - p.Y) * (m.Y - p.Y);
            if (d < mechD) { mechD = d; mech = m; }
        }
        if (mech != null) { SelectMech(mech); return; }
        Colonist best = null;
        float bestD = 0.7f * 0.7f;
        foreach (var c in Sim.Colonists)
        {
            if (!c.Alive || c.Indoors) continue;
            float d = (c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y);
            if (d < bestD) { bestD = d; best = c; }
        }
        SelectedColonists.Clear(); SelectedMech = null;
        SelectedBuilding = null;
        if (best != null)
        {
            SelectedColonists.Add(best);
            return;
        }
        var (tx, ty) = MouseTile();
        SelectedBuilding = Sim.BuildingAtTile(tx, ty) ?? Sim.PileAtTile(tx, ty) ?? Sim.ZoneAtTile(tx, ty) ?? (PipesVisible ? Sim.PipeAtTile(tx, ty) : null);
    }

    private void SelectInBox(Rect2 worldRect)
    {
        SelectedBuilding = null;
        SelectedColonists.Clear(); SelectedMech = null;
        const float T = Palette.TileSize;
        foreach (var c in Sim.Colonists)
            if (c.Alive && !c.Indoors && worldRect.HasPoint(new Vector2(c.X * T, c.Y * T))) SelectedColonists.Add(c);
    }

    // ------------------------------------------------------------------ build cursor

    private (int x, int y) GhostOrigin((int x, int y) tile)
    {
        var def = BuildingDefs.Get(BuildType!.Value);
        return (tile.x - (def.W - 1) / 2, tile.y - (def.H - 1) / 2);
    }

    /// <summary>Walls, roads and pipes drag out a straight line; power poles drag out a line spaced to stay connected.
    /// Belts drag out an L that follows the mouse, each piece facing along the drag.</summary>
    private void UpdateGhost()
    {
        _ghost.Clear();
        _ghostDirs.Clear();
        if (BuildType is not BType bt) return;
        var def = BuildingDefs.Get(bt);
        var end = GhostOrigin(MouseTile());
        if (bt == BType.Belt && _leftDown && end != _dragStartTile)
        {
            GhostSingle = false;
            BeltPath(_dragStartTile, end);
            return;
        }
        bool draggable = bt is BType.Wall or BType.PowerPole or BType.Transformer or BType.Road or BType.Pipe or BType.Landmine;
        if (!_leftDown || !draggable)
        {
            _ghost.Add(end);
            _ghostDirs.Add(PlaceDir);
            GhostSingle = true;
            return;
        }
        GhostSingle = false;
        var start = _dragStartTile;
        int dx = end.x - start.x, dy = end.y - start.y;
        bool horizontal = Math.Abs(dx) >= Math.Abs(dy);
        int len = horizontal ? Math.Abs(dx) : Math.Abs(dy);
        int dir = Math.Sign(horizontal ? dx : dy);
        bool pole = bt is BType.PowerPole or BType.Transformer;
        int step = pole ? (int)def.WireReach - 1 : 1;
        for (int k = 0; k <= len; k += step)
            _ghost.Add(horizontal ? (start.x + k * dir, start.y) : (start.x, start.y + k * dir));
        if (pole && len % step != 0)
            _ghost.Add(horizontal ? (start.x + len * dir, start.y) : (start.x, start.y + len * dir));
    }

    /// <summary>An L from start to end: along the longer axis first, then the other. Each tile faces the way the line goes next.</summary>
    private void BeltPath((int x, int y) start, (int x, int y) end)
    {
        int dx = end.x - start.x, dy = end.y - start.y;
        bool xFirst = Math.Abs(dx) >= Math.Abs(dy);
        int firstDir = xFirst ? (dx >= 0 ? 0 : 2) : (dy >= 0 ? 1 : 3);
        int secondDir = xFirst ? (dy >= 0 ? 1 : 3) : (dx >= 0 ? 0 : 2);
        int firstLen = xFirst ? Math.Abs(dx) : Math.Abs(dy);
        int secondLen = xFirst ? Math.Abs(dy) : Math.Abs(dx);
        int x = start.x, y = start.y;
        for (int k = 0; k < firstLen; k++)
        {
            _ghost.Add((x, y)); _ghostDirs.Add(firstDir);
            x += Simulation.DirX[firstDir]; y += Simulation.DirY[firstDir];
        }
        // The corner (or the last tile of a straight line) turns into the second leg.
        for (int k = 0; k <= secondLen; k++)
        {
            _ghost.Add((x, y)); _ghostDirs.Add(secondLen > 0 ? secondDir : firstDir);
            x += Simulation.DirX[secondDir]; y += Simulation.DirY[secondDir];
        }
    }

    public IReadOnlyList<(int x, int y)> GhostPositions() => _ghost;
    /// <summary>Facing of each ghost piece (conveyor parts only).</summary>
    public IReadOnlyList<int> GhostDirs() => _ghostDirs;
}
