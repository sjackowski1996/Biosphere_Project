using System;
using System.Collections.Generic;
using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// In-game HUD: top resource bar, speed controls, build menu, info panel,
/// event log, raid banner, help and menus. It polls the simulation a few
/// times a second (not every frame) and only touches labels whose text changed,
/// so a growing number of panels stays cheap.
/// </summary>
public partial class Hud : CanvasLayer
{
    private const float RefreshInterval = 0.2f;

    private GameScreen _game;
    private Simulation Sim => _game.Sim;
    private Control _root;
    private float _timer;

    // Build menu
    private PanelContainer _buildPanel;
    private readonly List<(BuildingDef def, Button button)> _buildButtons = new();
    private readonly Dictionary<string, Button> _tabButtons = new();
    private readonly Dictionary<string, Control> _tabPages = new();
    private string _tab = "Production";

    // Info panel
    private PanelContainer _infoPanel;
    private VBoxContainer _info;
    private object _infoTarget;
    private Action _infoUpdate;

    // Log, banner, overlays
    private VBoxContainer _log;
    private int _logSeen = -1;
    private PanelContainer _raidBanner;
    private Label _raidText;
    private PanelContainer _help, _pauseMenu, _gameOver;
    private Label _gameOverText;
    private Button _beltButton;
    private Button _powerButton, _pipeButton, _staffButton, _draftButton, _planButton, _startAllButton;
    private readonly List<(Tool tool, Button button)> _toolButtons = new();
    private Label _brushLabel;

    public void Init(GameScreen game) => _game = game;

    public override void _Ready()
    {
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = Ui.Theme };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        BuildTopBar();
        BuildStockColumn();
        BuildDock();
        BuildFarmPanel();
        BuildInfoPanel();
        BuildLog();
        BuildRaidBanner();
        BuildHints();
        BuildInspector();
        BuildRules();
        BuildResearch();
        BuildEarth();
        BuildResWindow();
        BuildDetailWindow();
        BuildLimitsWindow();
        BuildHelp();
        BuildPauseMenu();
        BuildGameOver();
        BuildSandbox();
        BuildLayoutBook();
        RegisterWindows();
        Refresh(RefreshInterval);
    }

    // ================================================================== windows: Esc and right-click close them

    private readonly List<(Control panel, Action close)> _windows = new();
    private readonly Dictionary<Control, long> _openedAt = new();
    private long _openSeq;

    /// <summary>Every pop-up window, with how to close it. Esc and right-click close the newest one first.</summary>
    private void RegisterWindows()
    {
        void Reg(Control p, Action close)
        {
            if (p == null) return;
            _windows.Add((p, close));
            p.VisibilityChanged += () => { if (p.Visible) _openedAt[p] = ++_openSeq; };
            if (p.Visible) _openedAt[p] = ++_openSeq;
        }
        Reg(_pauseMenu, TogglePauseMenu);
        Reg(_help, ToggleHelp);
        Reg(_rules, ToggleRules);
        Reg(_research, ToggleResearch);
        Reg(_earth, ToggleEarth);
        Reg(_resWindow, () => { _resWindow.Visible = false; _resShown = Res.Count; });
        Reg(_detail, CloseDetail);
        Reg(_limits, CloseLimits);
        Reg(_layoutBook, ToggleLayoutBook);
        Reg(_sandbox, ToggleSandbox);
        Reg(_settingsPanel, _settingsPanel.Close);
        Reg(_saveLoad, _saveLoad.Close);
    }

    /// <summary>Whether any pop-up window is open.</summary>
    public bool AnyWindowOpen()
    {
        foreach (var (p, _) in _windows) if (p.Visible) return true;
        return false;
    }

    /// <summary>
    /// Right-click anywhere closes the newest open window, the same as Esc. With no window
    /// open, a right-click on the selection panel closes that panel.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) return;
        if (Sim.IsGameOver && _gameOver != null && _gameOver.Visible) return;
        if (CloseTopPanel()) { GetViewport().SetInputAsHandled(); return; }
        if (_infoPanel.Visible && _infoPanel.GetGlobalRect().HasPoint(_infoPanel.GetGlobalMousePosition()))
        {
            _game.ClearSelection();
            GetViewport().SetInputAsHandled();
        }
    }

    // ================================================================== build menu

    private void BuildDock()
    {
        // One bottom dock: build tabs and buildings on the left, every order on the right.
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        _buildPanel = Ui.Panel(row);
        _buildPanel.AddThemeStyleboxOverride("panel", PanelBox(8));
        _root.AddChild(_buildPanel);
        _buildPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        _buildPanel.GrowHorizontal = Control.GrowDirection.Both;
        _buildPanel.GrowVertical = Control.GrowDirection.Begin;
        _buildPanel.OffsetBottom = -28;

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        row.AddChild(vbox);
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        var buildLabel = Ui.Label("BUILD", Ui.SmallFont, Palette.Accent);
        buildLabel.CustomMinimumSize = new Vector2(44, 0);
        tabs.AddChild(buildLabel);
        vbox.AddChild(tabs);
        foreach (string cat in BuildingDefs.Categories)
        {
            string c = cat;
            var tb = SmallButton(cat, () => SetTab(c), null);
            tb.ToggleMode = true;
            tb.CustomMinimumSize = new Vector2(82, 0);
            tabs.AddChild(tb);
            _tabButtons[cat] = tb;

            var page = new HBoxContainer { Visible = false };
            page.AddThemeConstantOverride("separation", 6);
            vbox.AddChild(page);
            _tabPages[cat] = page;
        }

        foreach (var def in BuildingDefs.All)
        {
            if (!def.Buildable) continue;
            var d = def;
            var btn = new Button
            {
                Text = $"{def.Name}\n{CostText(def.Cost)}",
                CustomMinimumSize = new Vector2(118, 50),
                FocusMode = Control.FocusModeEnum.None,
                TooltipText = BuildTooltip(def),
            };
            btn.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
            if (def.PaintedZone)
            {
                btn.Text = $"{def.Name}\npaint fields";
                btn.Pressed += _game.BeginFarmPaint;
            }
            else btn.Pressed += () => _game.BeginBuild(d.Type);
            _tabPages[def.Category].AddChild(btn);
            _buildButtons.Add((def, btn));
        }
        SetTab(_tab);

        row.AddChild(new VSeparator());
        BuildOrders(row);
    }

    /// <summary>
    /// Every player order in one compact grid: gather, priority, planning and
    /// Start Job, repair, harvest, cancel, plus drafting. Overlays sit in their own
    /// column on F1-F4; copy (Ctrl+C), layouts (L) and clear belt (B) are hotkeys.
    /// </summary>
    private void BuildOrders(HBoxContainer dock)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 4);
        dock.AddChild(v);
        var head = new HBoxContainer();
        var title = Ui.Label("ORDERS", Ui.SmallFont, Palette.Accent);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        _draftButton = SmallButton("Draft (F)", _game.ToggleDraft, "Draft the selected colonists, or everyone if none are selected. Drafted colonists stop working and fight.");
        head.AddChild(_draftButton);
        v.AddChild(head);

        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 4);
        v.AddChild(grid);
        Button Add(Button b)
        {
            b.CustomMinimumSize = new Vector2(98, 0);
            grid.AddChild(b);
            return b;
        }
        void ToolButton(Tool tool, string text, string tip)
        {
            var b = Add(SmallButton(text, () => _game.SetTool(tool), tip));
            b.ToggleMode = true;
            _toolButtons.Add((tool, b));
        }
        ToolButton(Tool.Gather, "Gather (G)",
            "Drag over tiles or click a building: items in its output bin get hauled to the nearest warehouse with space. Standing order. (A building's own workers never haul its output.)");
        ToolButton(Tool.Ungather, "Clear (C)", "Clear gather marks: drag or click to remove them.");
        ToolButton(Tool.Harvest, "Harvest (M)",
            "Harvest by hand: drag over bio-resin, stone, iron or copper deposits (or water to fish). Each tile gets one colonist who picks it by hand, carries up to 10 " +
            "and takes them to the nearest warehouse that accepts them. Six colonists keep up with one drill. Click the zone to add or remove workers.");
        ToolButton(Tool.Cancel, "Cancel (Z)",
            "Drag over tiles to cancel every order there: harvest zones, gather marks, plans and construction (full refund), upgrades and repairs.");
        ToolButton(Tool.Repair, "Repair (E)",
            "Drag over or click damaged buildings. The crew hauls repair materials and restores 25% health per step. Nothing repairs itself.");
        _planButton = Add(SmallButton("Plan (V)", _game.TogglePlanMode,
            "Planning mode: while on, buildings you place are only outlined on the ground. Nothing is hauled or built until you use Start Job on them."));
        _planButton.ToggleMode = true;
        ToolButton(Tool.StartJob, "Start (J)", "Start job: drag over or click plans to have them built.");
        _startAllButton = Add(SmallButton("Start all (N)", _game.StartAllPlans, "Turn every plan into a construction site."));

        var prio = new HBoxContainer();
        prio.AddThemeConstantOverride("separation", 2);
        var prioButton = SmallButton("Prio (Q)", () => _game.SetTool(Tool.Priority),
            "Paint job priority 1-10 on tiles. Colonists take higher-priority jobs first. Number keys pick the value (0 = 10).");
        prioButton.ToggleMode = true;
        prioButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _toolButtons.Add((Tool.Priority, prioButton));
        prio.AddChild(prioButton);
        prio.AddChild(SmallButton("-", () => _game.SetPriorityBrush(_game.PriorityBrush - 1), "Lower brush priority (-)"));
        _brushLabel = Ui.Label("", Ui.SmallFont);
        _brushLabel.CustomMinimumSize = new Vector2(18, 0);
        _brushLabel.HorizontalAlignment = HorizontalAlignment.Center;
        prio.AddChild(_brushLabel);
        prio.AddChild(SmallButton("+", () => _game.SetPriorityBrush(_game.PriorityBrush + 1), "Higher brush priority (+)"));
        prio.CustomMinimumSize = new Vector2(98, 0);
        grid.AddChild(prio);

        // Overlays: their own column, on the function keys.
        dock.AddChild(new VSeparator());
        var view = new VBoxContainer();
        view.AddThemeConstantOverride("separation", 4);
        dock.AddChild(view);
        view.AddChild(Ui.Label("VIEW", Ui.SmallFont, Palette.Accent));
        Button Toggle(string text, Action on, string tip)
        {
            var b = SmallButton(text, on, tip);
            b.ToggleMode = true;
            b.CustomMinimumSize = new Vector2(84, 0);
            view.AddChild(b);
            return b;
        }
        _powerButton = Toggle("Power F1", _game.TogglePowerOverlay, "Power overlay: pole coverage and unpowered buildings.");
        _pipeButton = Toggle("Pipes F2", _game.TogglePipeOverlay, "Show the underground pipe network.");
        _beltButton = Toggle("Belts F3", _game.ToggleBeltOverlay, "Belt overlay: dims the map so conveyor belts, their direction and the items on them stand out.");
        _staffButton = Toggle("Staff F4", _game.ToggleStaffOverlay, "Staffing overlay: workers assigned / maximum on every building (Tab works too).");
    }

    // ================================================================== farm painting

    private PanelContainer _farmPanel;
    private Label _farmStats;
    private readonly List<(Crop crop, Button button)> _cropButtons = new();
    private Button _farmAccept;

    /// <summary>Shown while painting a farm: tile count, scaled costs, crop choice, accept.</summary>
    private void BuildFarmPanel()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        v.AddThemeConstantOverride("separation", 6);
        _farmPanel = Ui.Panel(v);
        _farmPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _farmPanel.GrowHorizontal = Control.GrowDirection.Both;
        _farmPanel.OffsetTop = 92;
        _farmPanel.Visible = false;
        _root.AddChild(_farmPanel);

        v.AddChild(Ui.Label("NEW FARM", Ui.SmallFont, Palette.Accent));
        var help = Ui.Label("Drag over fertile soil (dark loam) to paint tiles. Shift-drag erases. Then pick a crop and build.", Ui.SmallFont, Palette.TextDim);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.CustomMinimumSize = new Vector2(400, 0);
        v.AddChild(help);
        var crops = new HBoxContainer();
        crops.AddThemeConstantOverride("separation", 6);
        foreach (var crop in Crops.All)
        {
            var c = crop;
            var b = Ui.Button(Crops.Name(c), () => _game.FarmCrop = c,
                $"{Crops.Blurb(c)}\n{Crops.BatchPerTile(c):0.#} per tile per harvest at full staff (1 per tile per day). Till, plant, grow for a week, then harvest.");
            b.ToggleMode = true;
            b.CustomMinimumSize = new Vector2(110, 0);
            b.AddThemeColorOverride("font_color", Palette.CropColor(c));
            crops.AddChild(b);
            _cropButtons.Add((c, b));
        }
        v.AddChild(crops);
        _farmStats = Ui.Label("", Ui.FontSize);
        v.AddChild(_farmStats);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _farmAccept = Ui.Button("Build farm (Enter)", _game.AcceptFarm, "Place the farm. Bio-resin is hauled to it, then the crew builds it.");
        row.AddChild(_farmAccept);
        row.AddChild(Ui.Button("Clear (Backspace)", _game.ClearFarmTiles));
        row.AddChild(Ui.Button("Done (Esc)", () => _game.SetTool(Tool.FarmPaint)));
        v.AddChild(row);
    }

    private void RefreshFarmPanel()
    {
        bool show = _game.CurrentTool == Tool.FarmPaint;
        _farmPanel.Visible = show;
        if (!show) return;
        foreach (var (crop, button) in _cropButtons) button.SetPressedNoSignal(_game.FarmCrop == crop);
        int area = _game.FarmTiles.Count;
        var res = Crops.Output(_game.FarmCrop);
        Ui.Set(_farmStats, area == 0
            ? "No tiles painted yet."
            : $"{area} tiles · cost {Crops.Cost(area)} bio-resin · {Crops.Workers(area)} workers\n" +
              $"Upkeep {Crops.UpkeepPerDay(area):0.#} bio-resin a day while growing ({Crops.UpkeepPerCrop(area):0} per crop) · {Crops.Batch(_game.FarmCrop, area):0} {ResInfo.Name(res).ToLowerInvariant()} per weekly harvest at full staff");
        _farmAccept.Disabled = area == 0;
        string text = _game.PlanMode ? "Plan farm (Enter)" : "Build farm (Enter)";
        if (_farmAccept.Text != text) _farmAccept.Text = text;
    }

    private void SetTab(string tab)
    {
        _tab = tab;
        foreach (var (k, b) in _tabButtons) b.SetPressedNoSignal(k == tab);
        foreach (var (k, p) in _tabPages) p.Visible = k == tab;
    }

    public void ToggleBuildMenu() => _buildPanel.Visible = !_buildPanel.Visible;

    private static string CostText(Cost[] costs)
    {
        var sb = new StringBuilder();
        foreach (var c in costs)
        {
            if (sb.Length > 0) sb.Append("  ");
            sb.Append(c.Amount).Append(' ').Append(ResInfo.Short[(int)c.Res]);
        }
        return sb.ToString();
    }

    private static string BuildTooltip(BuildingDef d)
    {
        var sb = new StringBuilder();
        sb.AppendLine(d.Name);
        sb.AppendLine(d.Description);
        sb.AppendLine();
        sb.AppendLine($"Cost: {CostText(d.Cost)}");
        sb.Append($"Size: {d.W}x{d.H}");
        if (d.Workers > 0) sb.Append($"   Workers: {d.Workers}");
        if (d.PowerUse > 0) sb.Append($"   Uses {d.PowerUse:0} kW");
        if (d.PowerGen > 0) sb.Append($"   Makes {d.PowerGen:0} kW");
        if (d.Pollution > 0) sb.Append($"   Pollution {d.Pollution * 60:0.#}/min");
        if (d.StorageCapacity > 0) sb.Append($"\nHolds {d.StorageCapacity}");
        if (d.RequiresTier > 1) sb.Append($"\nOpens with {Techs.TierName(d.RequiresTier)}");
        if (d.RequiresTech != null) sb.Append($"\nNeeds research: {Techs.Get(d.RequiresTech)?.Name}");
        if (d.WaterUse > 0) sb.Append(d.PaintedZone ? $"\nWith Irrigation: a pipe under the field feeds it {d.WaterUse * 60:0.#} water/min per tile" : $"\nDraws {d.WaterUse * 60:0.#} water/min from a pipe under or beside it");
        if (d.ColonistsOnly) sb.Append("\nOnly colonists can work here.");
        if (d.Type is BType.Wall or BType.PowerPole or BType.Transformer or BType.Road or BType.Pipe or BType.Landmine) sb.Append("\nClick and drag to place a line.");
        sb.Append("\nMaterials are hauled from warehouses to the site, then the crew builds it.");
        return sb.ToString();
    }

    private void RefreshBuildMenu()
    {
        foreach (var (def, button) in _buildButtons)
        {
            bool afford = Sim.Stock.Has(def.Cost);
            bool unlocked = Sim.FreeBuild || Sim.IsUnlocked(def.Type);
            // Unresearched buildings don't show at all until their research is done.
            if (button.Visible != unlocked) button.Visible = unlocked;
            if (!unlocked) continue;
            button.Modulate = afford ? Colors.White : new Color(1, 1, 1, 0.45f);
            button.Disabled = false;
            string text = Sim.FreeBuild ? $"{def.Name}\nfree (sandbox)" : def.PaintedZone ? $"{def.Name}\npaint fields" : $"{def.Name}\n{CostText(def.Cost)}";
            if (button.Text != text) button.Text = text;
            bool active = def.PaintedZone ? _game.CurrentTool == Tool.FarmPaint : _game.BuildType == def.Type;
            if (button.ButtonPressed != active) { button.ToggleMode = true; button.SetPressedNoSignal(active); }
        }
        // A tab with nothing researched in it yet stays hidden too.
        foreach (var (cat, tabButton) in _tabButtons)
        {
            bool any = false;
            foreach (var (def, button) in _buildButtons) if (def.Category == cat && button.Visible) { any = true; break; }
            if (tabButton.Visible != any) tabButton.Visible = any;
        }
        _powerButton.SetPressedNoSignal(_game.PowerOverlayOn);
        _pipeButton.SetPressedNoSignal(_game.PipeOverlayOn);
        _beltButton.SetPressedNoSignal(_game.BeltOverlayOn);
        _staffButton.SetPressedNoSignal(_game.StaffOverlay);
        foreach (var (tool, button) in _toolButtons) button.SetPressedNoSignal(_game.CurrentTool == tool);
        _planButton.SetPressedNoSignal(_game.PlanMode);
        Ui.Set(_brushLabel, _game.PriorityBrush.ToString());
        Ui.SetColor(_brushLabel, MarksLayer.PriorityColor(_game.PriorityBrush));
        int plans = Sim.PlanCount;
        string startText = plans > 0 ? $"Start all: {plans} (N)" : "Start all (N)";
        if (_startAllButton.Text != startText) _startAllButton.Text = startText;
        _startAllButton.Disabled = plans == 0;
        bool anyDrafted = Sim.Colonists.Exists(c => c.Drafted);
        string draftText = _game.SelectedColonists.Count > 0
            ? (_game.SelectedColonists.Exists(c => !c.Drafted) ? "Draft selected (F)" : "Release selected (F)")
            : anyDrafted ? "Release all (F)" : "Draft all (F)";
        if (_draftButton.Text != draftText) _draftButton.Text = draftText;
    }

    // ================================================================== info panel

    private void BuildInfoPanel()
    {
        _info = new VBoxContainer { CustomMinimumSize = new Vector2(330, 0) };
        _info.AddThemeConstantOverride("separation", 6);
        _infoPanel = Ui.Panel(_info);
        _infoPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _infoPanel.GrowVertical = Control.GrowDirection.Begin;
        _infoPanel.OffsetLeft = 6;
        _infoPanel.OffsetBottom = -200;
        _infoPanel.Visible = false;
        _root.AddChild(_infoPanel);
    }

    private void RefreshInfoPanel()
    {
        // The key includes construction state and level so the panel rebuilds when those change.
        var sb = _game.SelectedBuilding;
        object target = sb != null ? (sb.Id, sb.UnderConstruction, sb.Level, sb.UpgradePending, sb.Planned)
            : _game.SelectedMech != null ? (object)(_game.SelectedMech, _game.SelectedMech.Level)
            : _game.SelectedColonists.Count == 1 ? _game.SelectedColonists[0]
            : _game.SelectedColonists.Count > 1 ? (object)_game.SelectedColonists
            : null;
        if (target is List<Colonist>) target = $"group{_game.SelectedColonists.Count}";

        if (!Equals(target, _infoTarget))
        {
            _infoTarget = target;
            foreach (var child in _info.GetChildren()) child.QueueFree();
            _infoUpdate = null;
            if (_game.SelectedBuilding != null) BuildBuildingInfo(_game.SelectedBuilding);
            else if (_game.SelectedMech != null) BuildMechInfo(_game.SelectedMech);
            else if (_game.SelectedColonists.Count == 1) BuildColonistInfo(_game.SelectedColonists[0]);
            else if (_game.SelectedColonists.Count > 1) BuildGroupInfo();
            // Shrink back to content.
            _infoPanel.Size = Vector2.Zero;
        }
        _infoPanel.Visible = target != null;
        // Sit just above the bottom dock.
        float bottom = -(28 + (_buildPanel.Visible ? _buildPanel.Size.Y + 8 : 0));
        if (Math.Abs(_infoPanel.OffsetBottom - bottom) > 0.5f) { _infoPanel.OffsetBottom = bottom; _infoPanel.OffsetTop = bottom; }
        _infoUpdate?.Invoke();
    }

    private void BuildBuildingInfo(Building b)
    {
        var def = b.Def;
        _info.AddChild(Ui.Label(def.Name + (def.MaxLevel > 1 ? $"  (level {b.Level}/{def.MaxLevel})" : ""), Ui.TitleFont, Palette.Accent));
        var desc = Ui.Label(def.Description, Ui.SmallFont, Palette.TextDim);
        desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        desc.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(desc);

        var status = Ui.Label("", Ui.FontSize);
        _info.AddChild(status);
        var hpBar = Ui.Bar(Palette.Good, 300);
        _info.AddChild(hpBar);
        var details = Ui.Label("", Ui.SmallFont);
        details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        details.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(details);
        ProgressBar progress = null;
        if (def.Recipes != null)
        {
            progress = Ui.Bar(Palette.Accent, 300);
            _info.AddChild(progress);
        }

        Label workersLabel = null;
        if (b.MaxWorkers > 0)
        {
            var row = new HBoxContainer();
            workersLabel = Ui.Label("", Ui.FontSize);
            workersLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(workersLabel);
            row.AddChild(Ui.Button("-", () => Sim.SetDesiredWorkers(b, b.DesiredWorkers - 1), "Fewer workers"));
            row.AddChild(Ui.Button("+", () => Sim.SetDesiredWorkers(b, b.DesiredWorkers + 1), "More workers"));
            string PauseText() => b.Def.IsPad ? (b.Paused ? "Resume loading" : "Hold cargo") : b.Paused ? "Resume" : "Pause";
            var pause = Ui.Button(PauseText(), null, b.Def.IsPad
                ? "Hold cargo: stop loading and launching so you keep your resources. Nothing already loaded is lost."
                : "Stop this building and free its workers");
            pause.Pressed += () => { Sim.SetPaused(b, !b.Paused); pause.Text = PauseText(); };
            row.AddChild(pause);
            _info.AddChild(row);
        }

        if (b.Def.IsPad && !b.UnderConstruction)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var auto = new CheckBox { Text = "Auto-launch", ButtonPressed = b.AutoLaunch, FocusMode = Control.FocusModeEnum.None,
                TooltipText = "Launch on its own once everything Earth still wants is loaded (or the pad is full)." };
            auto.Toggled += on => Sim.SetAutoLaunch(b, on);
            row.AddChild(auto);
            var launch = Ui.Button("Launch now", () => Sim.Launch(b));
            row.AddChild(launch);
            row.AddChild(Ui.Button("Earth (K)", ToggleEarth));
            _info.AddChild(row);
            _infoUpdate += () =>
            {
                launch.Disabled = !Sim.CanLaunch(b, out string why);
                launch.TooltipText = launch.Disabled ? why : "Send whatever is loaded right away.";
            };
        }
        if (b.Type == BType.Arc && !b.UnderConstruction)
        {
            var label = Ui.Label("", Ui.SmallFont);
            var bar = Ui.Bar(Palette.Accent, 300);
            _info.AddChild(label);
            _info.AddChild(bar);
            _infoUpdate += () =>
            {
                var t = Techs.Get(Sim.CurrentResearch);
                Ui.Set(label, t == null ? "Idle: queue research in the Research panel (T)."
                    : $"{t.Name}: {ResInfo.Name(t.Item)} {Sim.TechProgress(t.Id)}/{t.Cost}" + (Sim.ResearchQueueCount > 1 ? $" · {Sim.ResearchQueueCount - 1} more queued" : ""));
                bar.Value = t == null ? 0 : Sim.TechProgress(t.Id) / (float)t.Cost;
            };
            _info.AddChild(Ui.Button("Open research (T)", ToggleResearch));
        }
        if (def.IsMechBay && !b.UnderConstruction && !b.Planned)
            BuildBayInfo(b);

        if ((def.Rotates || def.Carries) && !b.Planned)
            BuildConveyorInfo(b);

        if (b.Type == BType.Farm)
        {
            var cropPick = new OptionButton { FocusMode = Control.FocusModeEnum.None };
            foreach (var c in Crops.All) cropPick.AddItem($"Crop: {Crops.Name(c)}");
            cropPick.Selected = (int)b.Crop;
            cropPick.ItemSelected += idx => Sim.SetCrop(b, (Crop)(int)idx);
            _info.AddChild(cropPick);
        }

        if (def.Recipes != null && def.Recipes.Length > 1)
        {
            var recipe = new OptionButton { FocusMode = Control.FocusModeEnum.None };
            for (int i = 0; i < def.Recipes.Length; i++)
            {
                var r = def.Recipes[i];
                recipe.AddItem($"{r.Name}: {CostText(r.In)} -> {CostText(r.Out)}" + (r.MinLevel > 1 ? $" (needs level {r.MinLevel})" : ""));
            }
            recipe.Selected = b.RecipeIndex;
            recipe.ItemSelected += idx => { Sim.SetRecipe(b, (int)idx); recipe.Selected = b.RecipeIndex; };
            _info.AddChild(recipe);
            _infoUpdate += () =>
            {
                for (int i = 0; i < def.Recipes.Length; i++) recipe.SetItemDisabled(i, def.Recipes[i].MinLevel > b.Level);
            };
        }

        // Job priority for this building (same as painting its tiles).
        var prioRow = new HBoxContainer();
        prioRow.AddThemeConstantOverride("separation", 4);
        var prioLabel = Ui.Label("", Ui.FontSize);
        prioLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        prioLabel.TooltipText = "Jobs here (deliveries, construction, repair, gathering) are taken in priority order, highest first.";
        prioLabel.MouseFilter = Control.MouseFilterEnum.Stop;
        prioRow.AddChild(prioLabel);
        prioRow.AddChild(Ui.Button("-", () => Sim.SetBuildingPriority(b, Sim.PriorityOf(b) - 1), "Lower priority"));
        prioRow.AddChild(Ui.Button("+", () => Sim.SetBuildingPriority(b, Sim.PriorityOf(b) + 1), "Higher priority"));
        CheckBox gather = null;
        if (def.HasOutputBin)
        {
            gather = new CheckBox { Text = "Gather", FocusMode = Control.FocusModeEnum.None, TooltipText = "Haul this building's output to the nearest warehouse with space (standing order)." };
            gather.Toggled += on => Sim.SetBuildingGather(b, on);
            prioRow.AddChild(gather);
        }
        _info.AddChild(prioRow);

        var contents = Ui.Label("", Ui.SmallFont);
        contents.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        contents.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(contents);

        if (def.IsWarehouse && !def.TakeOnly && !b.UnderConstruction)
        {
            var lim = new HBoxContainer();
            lim.AddThemeConstantOverride("separation", 6);
            var limText = Ui.Label(LimitSummary(b), Ui.SmallFont, Palette.TextDim);
            limText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            lim.AddChild(limText);
            lim.AddChild(SmallButton("Storage", () => OpenLimits(b), "Pick the items this warehouse holds and share its space between them. A new warehouse takes nothing."));
            _info.AddChild(lim);
            _infoUpdate += () => Ui.Set(limText, LimitSummary(b));
        }

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 6);
        Button upgrade = null;
        if (def.UpgradeCost != null && !b.UnderConstruction)
        {
            upgrade = Ui.Button("Upgrade", () =>
            {
                if (b.UpgradePending) Sim.CancelUpgrade(b); else Sim.RequestUpgrade(b);
            });
            actions.AddChild(upgrade);
        }
        if (b.Planned)
            actions.AddChild(Ui.Button("Start job", () => Sim.StartPlans(b.X, b.Y, b.X, b.Y), "Have this plan built: materials get hauled, then the crew builds it."));
        Button repair = null;
        if (!b.UnderConstruction && !b.IsFloorOrder)
        {
            repair = Ui.Button("Repair", () => Sim.SetRepairOrder(b, !b.RepairOrdered), "Order a repair: materials are hauled here, then the crew restores 25% health per step.");
            actions.AddChild(repair);
        }
        if (def.Beds > 0 && !b.UnderConstruction)
            actions.AddChild(Ui.Button("Draft residents", () =>
            {
                var list = new List<Colonist>();
                foreach (var c in Sim.Colonists) if (c.Alive && c.Bed == b.Id && !c.Drafted) list.Add(c);
                Sim.SetDrafted(list, true);
            }, "Wake everyone who sleeps here and draft them. Press F to release them."));
        if (b.Type == BType.HarvestZone)
            actions.AddChild(Ui.Button("Cancel zone (Del)", _game.DeconstructSelected, "Stop harvesting here. Workers drop what they carry at a warehouse."));
        if (def.Buildable)
            actions.AddChild(Ui.Button(b.Planned ? "Remove plan (Del)" : b.UnderConstruction ? "Cancel (Del)" : "Deconstruct (Del)", _game.DeconstructSelected,
                b.Planned ? "Remove the outline" : b.UnderConstruction ? "Cancel and refund everything delivered" : "Remove and refund half the cost"));
        if (actions.GetChildCount() > 0) _info.AddChild(actions);

        _infoUpdate += () =>
        {
            if (!b.Alive) return;
            Ui.Set(status, Palette.StatusText(b));
            Ui.SetColor(status, Palette.StatusColor(b.Status));
            hpBar.Value = b.Hp / def.MaxHp;
            hpBar.TooltipText = $"Health {b.Hp:0}/{def.MaxHp:0}";
            Ui.Set(details, BuildingDetails(b));
            int prio = Sim.PriorityOf(b);
            Ui.Set(prioLabel, $"Priority {prio}");
            Ui.SetColor(prioLabel, MarksLayer.PriorityColor(prio));
            gather?.SetPressedNoSignal(Sim.IsGatherMarked(b));
            Ui.Set(contents, ContentsText(b));
            if (progress != null) progress.Value = b.Progress;
            if (workersLabel != null)
                Ui.Set(workersLabel, $"Workers {b.WorkersPresent} here / {Sim.WorkersAssigned(b)} assigned / {b.DesiredWorkers} wanted (max {b.MaxWorkers})");
            if (repair != null)
            {
                bool damaged = b.Hp < def.MaxHp - 0.5f;
                string rt = b.RepairOrdered ? "Cancel repair" : "Repair";
                if (repair.Text != rt) repair.Text = rt;
                repair.Disabled = !b.RepairOrdered && !damaged;
            }
            if (upgrade != null)
            {
                upgrade.Disabled = !b.UpgradePending && !Sim.CanUpgrade(b);
                var next = Sim.NextUpgradeCost(b);
                string tech = Sim.UpgradeTechFor(b);
                string text = b.UpgradePending ? "Cancel upgrade" : next == null ? "Max level"
                    : Sim.FreeBuild ? "Upgrade (free, sandbox)"
                    : !Sim.IsResearched(tech) ? $"Upgrade needs research: {Techs.Get(tech)?.Name}" : $"Upgrade: {CostText(next)}";
                if (upgrade.Text != text) upgrade.Text = text;
                upgrade.TooltipText = "Orders an upgrade: materials are hauled here, then the crew works on it. It keeps running meanwhile.\n" +
                    (def.MechBay == MechKind.Worker ? "Upgrades the mech too. Level 2: 1.5x work and move speed, carries 150. Level 3: Work Horse, half the power."
                    : def.MechBay == MechKind.Battle ? "Upgrades the mech too, with the weapon picked above. Level 2: 25% faster, rocket pods. Level 3: laser."
                    : "Level 2: 1.5x speed. Level 3: 2x speed (smelter: unlocks xeno-crystal refining).");
            }
        };
    }

    private string BuildingDetails(Building b)
    {
        var sb = new StringBuilder();
        var def = b.Def;
        sb.Append($"Health {b.Hp:0}/{def.MaxHp:0}");
        if (b.UnderConstruction)
            sb.Append($"\nBuilt {b.BuildProgress / b.BuildWork * 100:0}% · {Sim.WorkersOnSite(b)} building now");
        if (def.Beds > 0)
        {
            int residents = 0, inside = 0;
            foreach (var c in Sim.Colonists)
            {
                if (!c.Alive || c.Bed != b.Id) continue;
                residents++;
                if (c.Indoors) inside++;
            }
            sb.Append($"\nBeds: {residents}/{def.Beds} taken · {inside} asleep inside");
        }
        if (b.Type == BType.HarvestZone)
        {
            int fish = Sim.ZoneFishTiles(b);
            if (fish > 0) sb.Append($"\nFishing: {fish} water tiles · never runs out · about 1 fish (raw meat) per worker per in-game hour ({Sim.FishSeconds:0} s)");
            var (zk, za) = Sim.ZoneDeposit(b);
            if (fish < b.Area) sb.Append(zk == Deposit.None ? $"\nHand harvest: {b.Area - fish} tiles · deposit used up" : $"\nHand harvest: {b.Area} tiles · {za} {ResInfo.Name(Simulation.DepositToRes(zk)).ToLowerInvariant()} left");
            sb.Append($"\nEach worker picks about {60f / Simulation.HandHarvestSeconds:0} per minute and carries {(Sim.IsResearched(Techs.CargoHarnesses) ? Simulation.HandCarry * 2 : Simulation.HandCarry)} to the nearest warehouse.");
            sb.Append("\nUse the worker + / - buttons to staff it (one worker per tile at most).");
        }
        if (b.Type == BType.Stable && !b.UnderConstruction)
        {
            sb.Append($"\nEats {Stables.GrainPerDay} grain a day · {b.Input.Whole(Res.Grain)} grain on hand");
            sb.Append($"\nNext batch {b.Progress * 100:0}% of the week · {b.FedGrain:0} grain eaten so far = about {Simulation.StableBatch(b):0} meat (3 per grain; runs slower when short-staffed; most {Stables.MeatBatch})");
        }
        if (def.IsPile) sb.Append("\nLeft on the ground: rots away over time. Gather it or free up warehouse space.");
        if (b.Type == BType.Farm)
        {
            sb.Append($"\nField: {b.Area} tiles · {Crops.Name(b.Crop)}");
            sb.Append($"\nUpkeep {Crops.UpkeepPerDay(b.Area):0.#} bio-resin a day while growing (1 per food)");
            string stage = b.FarmStage switch
            {
                FarmStage.Tilling => "Tilling the soil",
                FarmStage.Planting => "Planting",
                FarmStage.Growing => "Growing",
                _ => "Harvesting",
            };
            sb.Append($"\n{stage}: {b.Progress * 100:0}%");
            if (b.FarmStage == FarmStage.Growing)
                sb.Append($" · {Sim.Day.DayLengthSeconds * Crops.GrowDays * (1 - b.Progress) / 60f:0.#} min left");
            if (b.FarmStage is FarmStage.Growing or FarmStage.Harvesting)
                sb.Append($"\nExpected batch {Crops.Batch(b.Crop, b.Area) * Simulation.FarmQuality(b) * Sim.IrrigationBonus(b):0} of {Crops.Batch(b.Crop, b.Area):0} (short staff while growing shrinks it)");
            if (Sim.IsResearched(Techs.Irrigation))
                sb.Append(b.FluidNetwork < 0 ? "\nIrrigation: no pipe under the field. Run a pipe beneath it for up to +50% yield."
                    : $"\nIrrigated: {def.WaterUse * b.Area * 60:0.#} water/min, {b.WaterSat * 100:0}% supplied · bonus so far +{(Sim.IrrigationBonus(b) - 1) * 100:0}%");
        }
        if (def.PatientBeds > 0 && !b.UnderConstruction)
        {
            sb.Append($"\nCots: {Sim.PatientsOf(b)}/{def.PatientBeds} patients · treatment {Sim.InfirmaryCare(b) * 100:0}%");
            if (b.FluidNetwork < 0) sb.Append("\nNo water: run a pipe under or beside it.");
        }
        if (b.Type == BType.Armory && !b.UnderConstruction)
            sb.Append($"\n{Sim.ArmedColonists} of {Sim.Population} colonists carry a rifle · {Sim.Stock.Whole(Res.Rifles)} in storage");
        if (def.IsMine) sb.Append(b.UnderConstruction ? "\nSpent or not yet armed: builders arm it once materials arrive." : $"\nArmed · {def.MineDamage:0} damage within {def.MineRadius:0.#} tiles");
        if (def.PowerUse > 0) sb.Append($"\nPower use: {def.PowerUse:0} kW");
        if (def.IsGenerator)
        {
            float output = def.Solar ? def.PowerGen * Sim.Day.Daylight : def.PowerGen;
            sb.Append($"\nPower output: up to {output:0} kW" + (def.Solar ? " (follows daylight)" : ""));
            if (def.BurnsFuel) sb.Append($"\nFuel: 1 {ResInfo.Name(def.FuelRes).ToLowerInvariant()} per 15 s while burning · {b.Input.Whole(def.FuelRes)} delivered");
        }
        if (def.IsBattery) sb.Append($"\nCharge: {b.Stored / 1000f:0.0} / {def.BatteryCapacity / 1000f:0} MJ");
        if (def.IsPole || def.PowerUse > 0 || def.IsGenerator || def.IsBattery)
        {
            if (b.Network >= 0 && b.Network < Sim.Power.Networks.Count)
            {
                var n = Sim.Power.Networks[b.Network];
                sb.Append($"\nGrid: {n.Generation:0}/{n.Demand:0} kW, {n.Satisfaction * 100:0}% satisfied");
                if (n.StorageCapacity > 0) sb.Append($", battery {n.Stored / n.StorageCapacity * 100:0}%");
            }
            else if (!def.IsPole) sb.Append("\nNot connected: place a power pole within reach.");
        }
        if (def.IsFluid && b.FluidNetwork >= 0 && b.FluidNetwork < Sim.FluidNetworks.Count)
        {
            var n = Sim.FluidNetworks[b.FluidNetwork];
            sb.Append($"\nPipe network: {n.Members.Count} parts, pumping {n.Pumped:0.#}/s");
            if (n.Capacity > 0) sb.Append($", tanks {n.Stored:0}/{n.Capacity:0}");
            if (n.Users.Count > 0) sb.Append($"\nAlso feeds {n.Users.Count} building{(n.Users.Count > 1 ? "s" : "")} (infirmaries, irrigated farms): {n.UsedByBuildings * 60:0.#} water/min");
        }
        else if (def.IsFluid && !b.UnderConstruction) sb.Append("\nNot on a pipe network.");
        if (def.PumpRate > 0) sb.Append($"\nPumps up to {def.PumpRate:0.#} water/s");
        if (b.RepairOrdered) sb.Append(b.Repairing ? "\nRepairing: materials are hauled in, then the crew restores 25% health per step." : "\nRepair ordered: starts once it hasn't been hit for 3 seconds.");
        if (def.IsTurret) sb.Append($"\nRange {def.TurretRange:0} tiles · {def.TurretDamage / def.TurretCooldown:0} damage per second at full power");
        var (kind, amount) = Sim.DepositUnder(b);
        if (kind == Deposit.Vent) sb.Append("\nSits on a geothermal vent: steady power, never runs out.");
        else if (def.NeedsDeposit != null) sb.Append(kind == Deposit.None ? "\nNo deposit left underneath." : $"\nDeposit: {amount} {ResInfo.Name(Simulation.DepositToRes(kind)).ToLowerInvariant()} left");
        if (def.Recipes != null && b.CurrentRecipe is { } r)
        {
            sb.Append($"\nRecipe: {r.Name}");
            if (r.In.Length > 0 || r.Out.Length > 0) sb.Append($" ({CostText(r.In)} -> {CostText(r.Out)} every {r.Time / b.SpeedMultiplier:0.#} s)");
        }
        return sb.ToString();
    }

    private static string InvText(Inventory inv)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < (int)Res.Count; i++)
        {
            int n = inv.Whole((Res)i);
            if (n <= 0) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(n).Append(' ').Append(ResInfo.Name((Res)i).ToLowerInvariant());
        }
        return sb.Length == 0 ? "empty" : sb.ToString();
    }

    /// <summary>"In 0.5 iron/s · Out 0.25 refined iron/s", now and at full staff and power.</summary>
    private string RatesText(Building b)
    {
        var (ins, outs) = Sim.Rates(b);
        if (ins.Count == 0 && outs.Count == 0) return null;
        static string Part(List<(Res res, float now, float best)> list, bool best)
        {
            var parts = new List<string>();
            foreach (var (res, now, top) in list) parts.Add($"{(best ? top : now):0.##} {ResInfo.Name(res).ToLowerInvariant()}/s");
            return string.Join(", ", parts);
        }
        var sb = new StringBuilder("Now: ");
        if (ins.Count > 0) sb.Append($"in {Part(ins, false)} · ");
        sb.Append($"out {Part(outs, false)}");
        sb.Append("\nFull speed: ");
        if (ins.Count > 0) sb.Append($"in {Part(ins, true)} · ");
        sb.Append($"out {Part(outs, true)}");
        return sb.ToString();
    }

    private string ContentsText(Building b)
    {
        var def = b.Def;
        var sb = new StringBuilder();
        if (def.IsPile) sb.Append($"On the ground: {InvText(b.Store)}");
        else if (b.Capacity > 0)
        {
            string what = def.IsWarehouse ? "Stored" : def.HasOutputBin ? "Output bin" : def.IsShop ? "On the shelves" : "Water";
            sb.Append($"{what} ({b.Store.Total():0}/{b.Capacity}): {InvText(b.Store)}");
        }
        if ((!b.Input.IsEmpty || b.CurrentRecipe is { In.Length: > 0 } || def.BurnsFuel) && !def.IsPad && b.Type != BType.Arc)
            sb.Append(sb.Length > 0 ? "\n" : "").Append($"Inputs on hand: {InvText(b.Input)}");
        if (def.IsPad)
        {
            sb.Append(sb.Length > 0 ? "\n" : "").Append($"Rocket cargo ({b.Input.Total():0}/{EarthRules.PadCapacity}): {InvText(b.Input)}" + (b.Cooldown > 0 ? $"\nRocket back in {b.Cooldown:0} s" : ""));
            if (b.Unload.Total() >= 1) sb.Append($"\nDrop pod to unload: {InvText(b.Unload)}");
        }
        string rates = RatesText(b);
        if (rates != null) sb.Append(sb.Length > 0 ? "\n" : "").Append(rates);
        if (b.Type == BType.Arc)
            sb.Append(sb.Length > 0 ? "\n" : "").Append($"Research items on hand: {InvText(b.Input)}");
        var need = Sim.MaterialsTarget(b);
        if (need != null)
        {
            sb.Append(sb.Length > 0 ? "\n" : "").Append("Materials: ");
            for (int i = 0; i < need.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append($"{b.Materials.Whole(need[i].Res)}/{need[i].Amount} {ResInfo.Short[(int)need[i].Res]}");
            }
            if (b.UpgradePending) sb.Append($" · upgrade work {b.UpgradeProgress / def.UpgradeWork * 100:0}%");
        }
        return sb.ToString();
    }

    private string JobText(Job j)
    {
        var target = Sim.GetBuilding(j.Target);
        string at = target != null ? target.Def.Name : "?";
        return j.Kind switch
        {
            JobKind.Haul when j.Gather => $"gathering {ResInfo.Name(j.Res).ToLowerInvariant()} to {at}",
            JobKind.Haul => $"hauling {j.Amount} {ResInfo.Name(j.Res).ToLowerInvariant()} to {at}",
            JobKind.Build => $"building {at}",
            JobKind.Upgrade => $"upgrading {at}",
            JobKind.Repair => $"repairing {at}",
            JobKind.Eat => $"eating at {at}",
            JobKind.Drink => $"drinking at {at}",
            JobKind.Equip => $"picking up a rifle at {at}",
            _ => j.Kind.ToString(),
        };
    }

    private void BuildColonistInfo(Colonist c)
    {
        _info.AddChild(Ui.Label(c.Name, Ui.TitleFont, Palette.Colonist));
        var story = Ui.Label(c.Backstory, Ui.SmallFont, Palette.TextDim);
        story.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        story.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(story);
        var activity = Ui.Label("", Ui.FontSize);
        _info.AddChild(activity);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 10);
        ProgressBar Need(string name, Color color)
        {
            grid.AddChild(Ui.Label(name, Ui.SmallFont));
            var bar = Ui.Bar(color, 220);
            grid.AddChild(bar);
            return bar;
        }
        var hp = Need("Health", Palette.Good);
        var food = Need("Food", Palette.ResColor(Res.Food));
        var water = Need("Water", Palette.ResColor(Res.Water));
        var rest = Need("Rest", new Color(0.7f, 0.6f, 1f));
        var morale = Need("Morale", Palette.Accent);
        _info.AddChild(grid);
        var status = Ui.Label("", Ui.SmallFont);
        _info.AddChild(status);
        var reasons = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        reasons.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        reasons.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(reasons);
        var job = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        _info.AddChild(job);
        var draft = Ui.Button("", () => Sim.SetDrafted(new[] { c }, !c.Drafted));
        _info.AddChild(draft);
        _info.AddChild(Ui.Label("Right-click the map to send this colonist there (drafts them).", Ui.SmallFont, Palette.TextDim));

        _infoUpdate = () =>
        {
            Ui.Set(activity, c.Drafted ? $"Drafted: {c.Activity}" : c.Activity);
            hp.Value = c.Hp / 100f;
            food.Value = c.Food;
            water.Value = c.Water;
            rest.Value = c.Rest;
            morale.Value = c.Morale;
            morale.TooltipText = $"Morale {c.MoraleScore}: work at {Simulation.MoraleFactor(c) * 100:0}% speed from morale";
            string today = $"Today: {(c.AteToday ? $"ate ({ResInfo.Name(c.MealToday).ToLowerInvariant()})" : "no meal yet")} · drinks {c.DrinksToday}/{Simulation.DrinksPerDay}";
            Ui.Set(status, $"{Sim.NeedsStatus(c)} · work speed {Simulation.ColonistWorkFactor(c) * 100:0}%\n{today}");
            Ui.SetColor(status, Simulation.IsStarving(c) || Simulation.IsDehydrated(c) ? Palette.Bad : Simulation.IsHungry(c) || c.Exhausted ? Palette.Warn : Ui.Text);
            var rs = new StringBuilder($"Morale {c.MoraleScore} (set this morning, base {Simulation.MoraleBase})");
            foreach (var m in c.MoraleReasons) rs.Append($"\n  {(m.Value > 0 ? "+" : "")}{m.Value}  {m.Text}");
            if (c.MoraleScore < Simulation.MoraleLow) rs.Append("\n  Below 30: works slower and refuses to be drafted");
            Ui.Set(reasons, rs.ToString());
            string work = c.Workplace >= 0 && Sim.GetBuilding(c.Workplace) is { } w ? w.Def.Name : "none";
            string bed = c.Bed >= 0 && Sim.GetBuilding(c.Bed) is { } bd ? bd.Def.Name : "none (sleeps rough)";
            string task = c.Job == null ? "" : $"\nTask: {JobText(c.Job)}";
            string carry = c.CarryAmount > 0 ? $"\nCarrying {c.CarryAmount} {ResInfo.Name(c.CarryRes).ToLowerInvariant()}" : "";
            string gear = c.Armed ? $"\nArmed with a rifle ({Simulation.RifleDamage:0} damage, range {Simulation.RifleRange:0})" : "\nNo rifle (an Armory makes them)";
            string cot = c.Patient >= 0 && Sim.GetBuilding(c.Patient) is { } inf ? $"\nPatient at the {inf.Def.Name.ToLowerInvariant()}" : "";
            Ui.Set(job, $"Workplace: {work} · Bed: {bed}{task}{carry}{gear}{cot}");
            string text = c.Drafted ? "Release to work (F)" : "Draft (F)";
            if (draft.Text != text) draft.Text = text;
        };
    }

    private void BuildGroupInfo()
    {
        var title = Ui.Label("", Ui.TitleFont, Palette.Soldier);
        _info.AddChild(title);
        var summary = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        _info.AddChild(summary);
        var row = new HBoxContainer();
        row.AddChild(Ui.Button("Draft all", () => Sim.SetDrafted(_game.SelectedColonists, true)));
        row.AddChild(Ui.Button("Release all", () => Sim.SetDrafted(_game.SelectedColonists, false)));
        _info.AddChild(row);
        var hint = Ui.Label("Right-click the map to move them. Drafted colonists shoot aliens within 7 tiles on their own.", Ui.SmallFont, Palette.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(320, 0);
        _info.AddChild(hint);
        _infoUpdate = () =>
        {
            int drafted = 0;
            float hp = 0;
            int tired = 0, unhappy = 0;
            foreach (var c in _game.SelectedColonists)
            {
                if (c.Drafted) drafted++;
                hp += c.Hp;
                if (c.Exhausted) tired++;
                if (Simulation.RefusesDraft(c)) unhappy++;
            }
            int n = Math.Max(1, _game.SelectedColonists.Count);
            Ui.Set(title, $"{_game.SelectedColonists.Count} colonists");
            Ui.Set(summary, $"{drafted} drafted · average health {hp / n:0} · {tired} exhausted" + (unhappy > 0 ? $" · {unhappy} below 30 morale (won't draft)" : ""));
        };
    }

    // ================================================================== event log & banner

    private void BuildLog()
    {
        _log = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(460, 0) };
        _log.AddThemeConstantOverride("separation", 2);
        _log.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        _log.OffsetLeft = 10;
        _log.OffsetTop = TopBarHeight + 12;
        _root.AddChild(_log);
    }

    private void RefreshLog()
    {
        if (Sim.Events.Count == _logSeen && _logSeen >= 0) { FadeLog(); return; }
        _logSeen = Sim.Events.Count;
        foreach (var child in _log.GetChildren()) child.QueueFree();
        int start = Math.Max(0, Sim.Events.Count - 6);
        for (int i = start; i < Sim.Events.Count; i++)
        {
            var e = Sim.Events[i];
            var color = e.Level switch
            {
                EventLevel.Danger => Palette.Bad,
                EventLevel.Warning => Palette.Warn,
                EventLevel.Good => Palette.Good,
                _ => Ui.Text,
            };
            var btn = new Button
            {
                Text = e.Text,
                Flat = true,
                Alignment = HorizontalAlignment.Left,
                FocusMode = Control.FocusModeEnum.None,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(460, 0),
                TooltipText = e.X >= 0 ? "Click to jump there" : "",
                MouseFilter = e.X >= 0 ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore,
            };
            btn.AddThemeColorOverride("font_color", color);
            btn.AddThemeColorOverride("font_outline_color", Colors.Black);
            btn.AddThemeConstantOverride("outline_size", 4);
            btn.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
            if (e.X >= 0)
            {
                float x = e.X, y = e.Y;
                btn.Pressed += () => _game.JumpTo(x, y);
            }
            btn.SetMeta("time", e.Time);
            _log.AddChild(btn);
        }
        FadeLog();
    }

    private void FadeLog()
    {
        foreach (var child in _log.GetChildren())
        {
            if (child is not Control c || !c.HasMeta("time")) continue;
            float age = Sim.Time - (float)c.GetMeta("time");
            c.Modulate = new Color(1, 1, 1, Mathf.Clamp(1.4f - age / 90f, 0.25f, 1f));
        }
    }

    private void BuildRaidBanner()
    {
        _raidText = Ui.Label("", Ui.TitleFont, Palette.Bad);
        _raidText.HorizontalAlignment = HorizontalAlignment.Center;
        _raidBanner = Ui.Panel(_raidText);
        _raidBanner.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _raidBanner.GrowHorizontal = Control.GrowDirection.Both;
        _raidBanner.OffsetTop = 96;
        _raidBanner.MouseFilter = Control.MouseFilterEnum.Ignore;
        _raidBanner.Visible = false;
        _root.AddChild(_raidBanner);
    }

    private void RefreshRaidBanner()
    {
        int aliens = Sim.Aliens.Count;
        bool show = aliens > 0;
        _raidBanner.Visible = show;
        if (!show) return;
        int inside = 0;
        foreach (var a in Sim.Aliens)
        {
            int t = Sim.TileOf(a.X, a.Y);
            if (t >= 0 && Sim.Map.InDome[t]) inside++;
        }
        var g = Sim.ShieldGenerator;
        Ui.Set(_raidText, $"RAID: {aliens} aliens ({inside} inside the dome) · Shield generator {g.Hp / g.Def.MaxHp * 100:0}%" + (Sim.ShieldDown ? " · EARTH CUT SHIELD POWER" : ""));
    }

    // ================================================================== colony rules

    private PanelContainer _rules;
    private readonly List<(Res res, Button button)> _ruleButtons = new();

    private void BuildRules()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        v.AddThemeConstantOverride("separation", 6);
        v.AddChild(Ui.Label("Colony rules", Ui.TitleFont, Palette.Accent));
        var help = Ui.Label("Lit = colonists may consume it. Click to forbid (greyed out). Forbidden items are still produced and stored, just not eaten or drunk.", Ui.SmallFont, Palette.TextDim);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.CustomMinimumSize = new Vector2(440, 0);
        v.AddChild(help);
        void Group(string title, IEnumerable<Res> items)
        {
            v.AddChild(Ui.Label(title, Ui.SmallFont, Palette.TextDim));
            var grid = new GridContainer { Columns = 3 };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            foreach (var res in items)
            {
                var r = res;
                var b = Ui.Button(r == Res.Food ? "Lander rations" : ResInfo.Name(r), () => Sim.SetForbidden(r, !Sim.IsForbidden(r)));
                b.ToggleMode = true;
                b.CustomMinimumSize = new Vector2(140, 0);
                grid.AddChild(b);
                _ruleButtons.Add((r, b));
            }
            v.AddChild(grid);
        }
        Group("Drink", new[] { Res.Water });
        Group("Rations and raw food (hunger only)", new[] { Res.Food, Res.Grain, Res.Fruit, Res.Vegetables, Res.Meat });
        Group("Prepared food (3x filling, lifts morale)", ResInfo.PreparedFood);
        v.AddChild(Ui.Button("Close (U)", ToggleRules));
        _rules = CenterPanel(v);
        RefreshRules();
    }

    public void ToggleRules()
    {
        _rules.Visible = !_rules.Visible;
        if (_rules.Visible) { _research.Visible = false; _earth.Visible = false; }
        RefreshRules();
    }

    private void RefreshRules()
    {
        foreach (var (r, b) in _ruleButtons)
        {
            bool allowed = !Sim.IsForbidden(r);
            b.SetPressedNoSignal(allowed);
            b.Modulate = allowed ? Colors.White : new Color(1, 1, 1, 0.4f);
            b.TooltipText = allowed ? $"{ResInfo.Name(r)}: allowed. Click to forbid." : $"{ResInfo.Name(r)}: forbidden. Click to allow.";
        }
    }

    // ================================================================== tile inspector (hold right-click)

    private PanelContainer _inspector;
    private Label _inspectorText;
    private (int x, int y)? _inspected;
    private float _inspectorAge;

    private void BuildInspector()
    {
        _inspectorText = Ui.Label("", Ui.SmallFont);
        _inspector = Ui.Panel(_inspectorText);
        _inspector.MouseFilter = Control.MouseFilterEnum.Ignore;
        _inspector.Visible = false;
        _root.AddChild(_inspector);
    }

    public void UpdateInspector((int x, int y)? tile)
    {
        if (tile is not { } t) { _inspector.Visible = false; _inspected = null; return; }
        _inspectorAge -= (float)GetProcessDeltaTime();
        if (_inspected != t || _inspectorAge <= 0)
        {
            _inspected = t;
            _inspectorAge = 0.25f;
            Ui.Set(_inspectorText, Sim.DescribeTile(t.x, t.y));
            _inspector.ResetSize();
        }
        var mouse = GetViewport().GetMousePosition();
        var size = _inspector.Size;
        var screen = GetViewport().GetVisibleRect().Size;
        var pos = mouse + new Vector2(18, 18);
        if (pos.X + size.X > screen.X) pos.X = mouse.X - size.X - 12;
        if (pos.Y + size.Y > screen.Y) pos.Y = mouse.Y - size.Y - 12;
        _inspector.Position = pos;
        _inspector.Visible = true;
    }

    // ================================================================== hints, help, menus

    private void BuildHints()
    {
        var l = Ui.Label("G gather · Q priority · M harvest · Z cancel · V plan · J start · E repair · F draft · Y farm · P build menu · U rules · T research · K Earth · F1 power · F2 pipes · F3 belts · F4 staff · Ctrl+C/V copy · L layouts · B clear belt · R rotate · Esc/RMB close windows · F10 help",
            Ui.SmallFont, Palette.TextDim);
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 4);
        l.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        l.OffsetLeft = 10;
        l.OffsetTop = -26;
        l.OffsetBottom = -6;
        l.MouseFilter = Control.MouseFilterEnum.Ignore;
        _root.AddChild(l);
    }

    private PanelContainer CenterPanel(Control content)
    {
        var p = Ui.Panel(content);
        p.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        p.GrowHorizontal = Control.GrowDirection.Both;
        p.GrowVertical = Control.GrowDirection.Both;
        p.Visible = false;
        _root.AddChild(p);
        return p;
    }

    private void BuildHelp()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(620, 0) };
        v.AddChild(Ui.Label("How to play this prototype", Ui.TitleFont, Palette.Accent));
        var text = Ui.Label(
            "Goal: keep the shield generator and at least one colonist alive.\n\n" +
            "Day: colonists do the work early on: they harvest by hand (M), haul, smelt, farm and build. Place buildings from the build menu (bottom left, P). " +
            "Research Drills (tier 1) to mine ore and bio-resin automatically. Drills, smelters, pumps and turrets need power: " +
            "place power poles (yellow squares show coverage, F1) linked back to the lander or a generator. Buildings you haven't researched don't show in the build menu yet.\n\n" +
            "Workers: colonists assigned to a building fetch the inputs it needs themselves, from storage or another building's bin, whichever is closer. " +
            "They never haul its output away: mark it for Gather (G), staff a warehouse nearby, or unload it onto a belt. When the output bin is full they wait. " +
            "Each building's panel shows its input and output per second. Roads make everyone walk 25% faster, and people take them when they can.\n\n" +
            "Logistics: the stockpile column on the right counts only what is in warehouses (and water tanks): each bar is stored vs. room. Click an item to see how much was made and spent each day. Production buildings fill a small " +
            "output bin. Mark them with Gather (G) so the crew hauls the items to the nearest warehouse with space, " +
            "or staff a warehouse: its workers gather from bins nearby. Construction sites, upgrades and repairs get their " +
            "materials hauled in first, then the crew works on a timer. Paint priority 1-10 with Q to decide what gets done first. " +
            "All orders sit in the Orders grid (bottom dock, right of the build menu). Planning mode (V) lays out outlines only; Start Job (J) has them built. " +
            "Damaged buildings, the shield generator included, only get fixed when you give the Repair order (E).\n\n" +
            "Before you have drills, use Harvest by hand (M) on deposits: one colonist per tile, carrying 10 at a time; six of them keep up with a drill. " +
            "Cancel orders (Z) removes harvest zones, gather marks, plans, sites, upgrades and repairs under the box. F4 (or Tab) shows staffing on every building. " +
            "When warehouses are full, items are dropped on the ground and rot away over time.\n\n" +
            "Food: farms need fertile soil (dark loam, thickest by water). A field is tilled, planted, grows for a week, then gives one big harvest (7 per tile); " +
            "short staff while it grows shrinks the batch. Fish from the shore with Harvest by hand (M) on water: slow, but it never runs out. " +
            "Stables turn grain into a daily batch of meat.\n\n" +
            "Needs: each colonist eats one meal a day at breakfast (any one food item) and drinks twice, at breakfast and after the shift. " +
            "Miss a day's meal and they are Hungry (slower, unhappy); two days and they are Starving and lose health, and die around day 4. " +
            "No water for a day and they start dying of thirst. The top bar shows how many days of food and water are stored. " +
            "They need half the night in a bed (or the whole night on the ground), or they are Exhausted the next day: 75% speed. " +
            "A Kitchen cooks 2 raw into 1 prepared meal (bread, pie, jars, jerky), which lifts morale. Eating from a warehouse hurts morale; " +
            "a Grocery Store's clerks stock it and eating there lifts it, and 3+ kinds of food in a week help too. " +
            "Morale is set each morning from yesterday (the reasons are in a colonist's panel): 70+ works up to 15% faster, below 30 works slower and refuses to be drafted. " +
            "Colony rules (U) forbid any food or drink.\n\n" +
            "Water: colonists can't walk on water. Early on, build a well near water and staff it; colonists drink from it. " +
            "Later, put a pump on the shore (or at the end of a road built out over the water), pipe it to a water tank and to " +
            "drink stations. Colonists walk to drink stations to drink; tank water alone can't be drunk. Pipes run underground: show them with F2.\n\n" +
            "Dusk: tremors warn that a raid is coming. Build a Radar Tower to know how many aliens to expect. Colonists head to bed and sleep inside a Habitat (the lander has no bunks). Draft them with F, or from a habitat's panel.\n\n" +
            "Night: the shield's weak spots (orange) open and aliens come in waves through the first half of the night toward the shield generator. " +
            "Turrets fire on their own. Press F to draft colonists, select them (drag a box) and right-click to place them. " +
            "They shoot anything within 7 tiles. Walls make aliens stop and chew.\n\n" +
            "Dawn: the weak spots seal and aliens outside retreat. Release your soldiers (F) so they get back to work. " +
            "Colonists can never cross the shield.\n\n" +
            "Pollution from mines, smelters and burners makes raids bigger. Click Colonists, Mechs, Power or Pollution in the top bar for a closer look. A warehouse's Storage limits set which items it takes and how many.\n\n" +
            "Earth (K): the director sets quotas, from day 2. Build a Launch Pad (Logistics): it only takes what the quota needs, from its crew or from belts through a Loader, and launches once the quota is loaded. Hold cargo on the pad keeps your resources back. Payouts (supplies or new colonists) arrive at the lander; you can only take things out of the lander. " +
            "Meeting quotas raises reputation and brings supply drops and, now and then, limited-time special offers. Low reputation suspends aid, " +
            "and a missed quota at very low reputation gets the shield's power cut for a night.\n\n" +
            "Research (T): build The A.R.C. and a Research Facility. Colonists turn bio-resin into Blueprints; gather them to a warehouse and haulers " +
            "carry them to the A.R.C. for the tech you picked. Max out a tier to open the next. The Stable, the Transformer and building upgrades need research.\n\n" +
            "Mechs (research Worker Mechs / Battle Mechs): each bay holds one mech and powers it day and night; its parts carrier keeps it stocked with refined iron for upkeep and repairs " +
            "(no power or no parts powers it down). Mechs run themselves; one colonist per bay carries its spare parts until a belt feeds the bay through a Loader. Worker mechs work by day: click one, then right-click a building to run it (10 colonists' worth) " +
            "or a harvest zone to drill it; otherwise they haul 100 at a time, build and repair. Battle mechs fight at night: right-click to set a guard post, even outside the shield.\n\n" +
            "Conveyors (research Conveyors): belts carry one lane of items, 2 a second. Drag to lay a line; it follows the mouse round one corner. " +
            "R rotates a single piece while placing it, or the selected belt part. " +
            "Belts connect to buildings through Loaders, anywhere along a building's edge: arrow into the building loads it from the belt behind, arrow away unloads its output (or a warehouse's stock) onto the belt in front. " +
            "Haulers only gather from a building with an unloading loader once its bin is three-quarters full. A Splitter turns one belt into up to three (left, front, right); a Merger turns up to three into one, taking turns; " +
            "a Smart Splitter has a rule on each output (any item, one item, everything else, overflow, nothing). Underground Belts (two facing the same way, up to 5 tiles apart) let lines cross. " +
            "Jammed? Pause a splitter or merger from its panel to stop the line, and use Clear belt (B) to dump what is on belts for haulers to put away. Belt overlay: F3.\n\n" +
            "Hold right-click on any tile to see what's there: soil, deposits, pipes, items on the ground. Ctrl+C copies: drag a box over buildings, belts, power poles and pipes (or press it with a building selected), then click to paste, R to turn. Ctrl+V picks the copy up again. L opens the Layout Book, which keeps layouts for every game. Esc or right-click closes windows, newest first; with none open, Esc opens the pause menu.\n\n" +
            "Camera: WASD/arrows to pan (Shift for fast), mouse wheel to zoom, middle mouse to drag, H to jump home.",
            Ui.FontSize);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.CustomMinimumSize = new Vector2(600, 0);
        v.AddChild(text);
        v.AddChild(Ui.Button("Close (F10)", ToggleHelp));
        _help = CenterPanel(v);
    }

    public void ToggleHelp() => _help.Visible = !_help.Visible;

    private SaveLoadPanel _saveLoad;
    private SettingsPanel _settingsPanel;
    private Control _pauseCenter;

    private void BuildPauseMenu()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(280, 0) };
        v.AddThemeConstantOverride("separation", 8);
        v.AddChild(Ui.Label("Paused", Ui.TitleFont, Palette.Accent));
        v.AddChild(Ui.Button("Resume", TogglePauseMenu));
        v.AddChild(Ui.Button("Save game", () => OpenSub(_saveLoad, () => _saveLoad.Open(SaveLoadPanel.PanelMode.Save)), "Save to a named slot (F5 quick saves)"));
        v.AddChild(Ui.Button("Load game", () => OpenSub(_saveLoad, () => _saveLoad.Open(SaveLoadPanel.PanelMode.Load)), "Load or delete saves (F9 quick loads)"));
        v.AddChild(Ui.Button("Settings", () => OpenSub(_settingsPanel, _settingsPanel.Open)));
        v.AddChild(Ui.Button("Help (F10)", () => { TogglePauseMenu(); ToggleHelp(); }));
        v.AddChild(new HSeparator());
        v.AddChild(Ui.Button("Restart this Biosphere", () => ConfirmLeave("Restart this Biosphere from landfall?", "Restart", _game.RequestRestart)));
        v.AddChild(Ui.Button("Quit to title", () => ConfirmLeave("Quit to the title screen?", "Quit to title", _game.RequestExitToMenu)));
        v.AddChild(Ui.Button("Quit to desktop", () => ConfirmLeave("Quit the game?", "Quit", () => GetTree().Quit())));
        _pauseMenu = CenterPanel(v);

        // Save/load and settings open in place of the pause menu.
        _pauseCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.AddChild(_pauseCenter);
        _pauseCenter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _saveLoad = new SaveLoadPanel();
        _saveLoad.Init(_root, () => Sim, name => _game.SaveTo(name));
        _saveLoad.Loaded += (sim, info) => _game.RequestLoad(sim, info);
        _saveLoad.Closed += BackToPauseMenu;
        _pauseCenter.AddChild(_saveLoad);
        _settingsPanel = new SettingsPanel();
        _settingsPanel.Closed += BackToPauseMenu;
        _pauseCenter.AddChild(_settingsPanel);
    }

    /// <summary>Asks first when leaving would lose progress since the last save.</summary>
    private void ConfirmLeave(string question, string yes, Action go)
    {
        if (!_game.HasUnsavedProgress) { go(); return; }
        Ui.Confirm(_root, question + " Progress since your last save will be lost.", yes, go, danger: true);
    }

    private void OpenSub(Control panel, Action open)
    {
        if (!_pauseMenu.Visible) TogglePauseMenu();
        _pauseMenu.Visible = false;
        open();
    }

    private void BackToPauseMenu()
    {
        if (Sim.IsGameOver && _gameOver != null) { _gameOver.Visible = true; return; }
        _pauseMenu.Visible = true;
    }

    /// <summary>Esc or right-click with a window open: closes the newest one. Returns false if nothing was open.</summary>
    public bool CloseTopPanel()
    {
        Action close = null;
        long newest = long.MinValue;
        foreach (var (p, c) in _windows)
        {
            if (!p.Visible) continue;
            long at = _openedAt.TryGetValue(p, out long t) ? t : 0;
            if (at > newest) { newest = at; close = c; }
        }
        if (close == null) return false;
        close();
        return true;
    }

    /// <summary>Esc with nothing else to cancel: opens the pause menu.</summary>
    public void OnEscape()
    {
        if (CloseTopPanel() || Sim.IsGameOver) return;
        TogglePauseMenu();
    }

    private int _speedBeforeMenu = 1;

    public void TogglePauseMenu()
    {
        _pauseMenu.Visible = !_pauseMenu.Visible;
        if (_pauseMenu.Visible) { _speedBeforeMenu = Math.Max(1, _game.Speed); _game.SetSpeed(0); }
        else _game.SetSpeed(_speedBeforeMenu);
    }

    /// <summary>Dev flag: open the save or load list for screenshots.</summary>
    public void DevOpenSaveLoad(bool save) => OpenSub(_saveLoad, () => _saveLoad.Open(save ? SaveLoadPanel.PanelMode.Save : SaveLoadPanel.PanelMode.Load));

    public void DevOpenSettings() => OpenSub(_settingsPanel, _settingsPanel.Open);

    // ------------------------------------------------------------------ toast

    private PanelContainer _toast;
    private Label _toastText;
    private double _toastUntil;

    /// <summary>A short message at the bottom of the screen for a few seconds (saves, loads).</summary>
    public void Toast(string text, bool bad = false)
    {
        if (_toast == null)
        {
            _toastText = Ui.Label("");
            _toast = Ui.Panel(_toastText);
            _toast.MouseFilter = Control.MouseFilterEnum.Ignore;
            _root.AddChild(_toast);
            _toast.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
            _toast.GrowHorizontal = Control.GrowDirection.Both;
            _toast.GrowVertical = Control.GrowDirection.Begin;
            _toast.OffsetBottom = -150;
        }
        _toastText.Text = text;
        Ui.SetColor(_toastText, bad ? Palette.Bad : Palette.Good);
        _toast.Visible = true;
        _toastUntil = Godot.Time.GetTicksMsec() / 1000.0 + 3.5;
    }

    public override void _Process(double delta)
    {
        if (_toast != null && _toast.Visible && Godot.Time.GetTicksMsec() / 1000.0 > _toastUntil) _toast.Visible = false;
    }

    private void BuildGameOver()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(440, 0) };
        v.AddThemeConstantOverride("separation", 10);
        v.AddChild(Ui.Label("THE BIOSPHERE HAS FALLEN", 26, Palette.Bad));
        _gameOverText = Ui.Label("", Ui.FontSize);
        _gameOverText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _gameOverText.CustomMinimumSize = new Vector2(420, 0);
        v.AddChild(_gameOverText);
        v.AddChild(Ui.Button("Try this Biosphere again", _game.RequestRestart));
        v.AddChild(Ui.Button("Load a save", () => { _gameOver.Visible = false; _saveLoad.Open(SaveLoadPanel.PanelMode.Load); }));
        v.AddChild(Ui.Button("Quit to title", _game.RequestExitToMenu));
        _gameOver = CenterPanel(v);
    }

    // ================================================================== refresh

    public void Refresh(float dt)
    {
        _timer -= dt;
        if (_timer > 0) return;
        float elapsed = RefreshInterval - _timer;
        _timer = RefreshInterval;
        RefreshLayoutBookLive();

        RefreshTopBar();
        RefreshStockColumn();
        RefreshResWindow();
        RefreshDetail(elapsed);
        RefreshLimits();
        RefreshBuildMenu();
        RefreshFarmPanel();
        RefreshInfoPanel();
        RefreshLog();
        RefreshRaidBanner();
        if (_rules.Visible) RefreshRules();
        if (_research.Visible) RefreshResearch();
        CheckQuotaPopup();
        if (_earth.Visible) RefreshEarth();
        RefreshSandbox();

        if (Sim.IsGameOver && !_gameOver.Visible && !_saveLoad.Visible && !_settingsPanel.Visible)
        {
            _gameOver.Visible = true;
            _gameOverText.Text = $"{Sim.GameOverReason}\n\nSurvived to day {Sim.Day.Day} · {Sim.AliensKilled} aliens killed · {Sim.Population} colonists left.";
        }
    }
}
