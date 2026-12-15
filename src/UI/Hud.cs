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

    // Top bar
    private readonly Dictionary<Res, Label> _resLabels = new();
    private readonly double[] _resHistory = new double[(int)Res.Count];
    private float _rateTimer;
    private readonly double[] _resRates = new double[(int)Res.Count];
    private Label _pop, _power, _battery, _pollution, _day, _raid, _builders;
    private readonly Button[] _speedButtons = new Button[4];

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
    private Button _powerButton, _draftButton;

    public void Init(GameScreen game) => _game = game;

    public override void _Ready()
    {
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = Ui.Theme };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        BuildTopBar();
        BuildBuildMenu();
        BuildInfoPanel();
        BuildLog();
        BuildRaidBanner();
        BuildHints();
        BuildHelp();
        BuildPauseMenu();
        BuildGameOver();
        for (int i = 0; i < _resHistory.Length; i++) _resHistory[i] = Sim.Inv[(Res)i];
        Refresh(RefreshInterval);
    }

    // ================================================================== top bar

    private void BuildTopBar()
    {
        // Row 1: stockpile on the left, clock and speed on the right.
        // Row 2: colony vitals. Two short rows read faster than one long one.
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 4);
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 12);
        var vitals = new HBoxContainer();
        vitals.AddThemeConstantOverride("separation", 16);
        rows.AddChild(bar);
        rows.AddChild(vitals);
        var panel = Ui.Panel(rows);
        _root.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        panel.OffsetLeft = 6;
        panel.OffsetRight = -6;
        panel.OffsetTop = 6;

        // Resources, grouped raw | refined | remains so the bar reads like the production chain.
        Res[] order = { Res.Food, Res.Water, Res.Stone, Res.Iron, Res.Copper, Res.Xeno, Res.Resin, Res.RefStone, Res.RefIron, Res.RefCopper, Res.RefXeno, Res.AlienRemains };
        foreach (var r in order)
        {
            if (r == Res.RefStone || r == Res.AlienRemains) bar.AddChild(new VSeparator());
            var chip = new HBoxContainer { TooltipText = ResInfo.Name(r), MouseFilter = Control.MouseFilterEnum.Stop };
            chip.AddThemeConstantOverride("separation", 4);
            chip.AddChild(Ui.Swatch(Palette.ResColor(r), 10));
            var name = Ui.Label(ResInfo.Short[(int)r], Ui.SmallFont, Palette.TextDim);
            name.MouseFilter = Control.MouseFilterEnum.Pass;
            chip.AddChild(name);
            var value = Ui.Label("0", Ui.FontSize);
            value.MouseFilter = Control.MouseFilterEnum.Pass;
            chip.AddChild(value);
            _resLabels[r] = value;
            bar.AddChild(chip);
        }

        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
        _day = Stat(bar, "Day, phase and time");
        string[] labels = { "II", "1x", "2x", "3x" };
        string[] tips = { "Pause (Space)", "Normal speed (1)", "Double speed (2)", "Triple speed (3)" };
        for (int i = 0; i < 4; i++)
        {
            int speed = i;
            var b = Ui.Button(labels[i], () => _game.SetSpeed(speed), tips[i]);
            b.ToggleMode = true;
            b.CustomMinimumSize = new Vector2(36, 0);
            _speedButtons[i] = b;
            bar.AddChild(b);
        }

        _pop = Stat(vitals, "Colonists alive / beds");
        var crew = new HBoxContainer();
        crew.AddThemeConstantOverride("separation", 2);
        _builders = Stat(crew, "Builder crew: colonists kept free to build whenever there are construction sites");
        var bMinus = Ui.Button("-", () => Sim.BuildCrew = Math.Max(0, Sim.BuildCrew - 1), "Fewer builders");
        var bPlus = Ui.Button("+", () => Sim.BuildCrew = Math.Min(20, Sim.BuildCrew + 1), "More builders");
        bMinus.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
        bPlus.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
        crew.AddChild(bMinus);
        crew.AddChild(bPlus);
        vitals.AddChild(crew);
        _power = Stat(vitals, "Power: generated / wanted across all grids");
        _battery = Stat(vitals, "Battery charge across all grids");
        _pollution = Stat(vitals, "Pollution. The higher it is, the bigger the raids.");
        _raid = Stat(vitals, "Time until the next night, and how big tonight's raid looks");
    }

    private static Label Stat(HBoxContainer bar, string tooltip)
    {
        var l = Ui.Label("", Ui.FontSize);
        l.TooltipText = tooltip;
        l.MouseFilter = Control.MouseFilterEnum.Stop;
        bar.AddChild(l);
        return l;
    }

    private void RefreshTopBar(float dt)
    {
        _rateTimer -= dt;
        if (_rateTimer <= 0)
        {
            // Net change per minute, sampled every 10 seconds of real time.
            const float window = 10f;
            for (int i = 0; i < _resHistory.Length; i++)
            {
                double now = Sim.Inv[(Res)i];
                _resRates[i] = (now - _resHistory[i]) * (60f / window) / Math.Max(1, _game.Speed);
                _resHistory[i] = now;
            }
            _rateTimer = window;
        }

        foreach (var (r, label) in _resLabels)
        {
            int amount = Sim.Inv.Whole(r);
            Ui.Set(label, FormatAmount(amount));
            double rate = _resRates[(int)r];
            var chip = (Control)label.GetParent();
            string tip = $"{ResInfo.Name(r)}: {amount}\nChange: {(rate >= 0 ? "+" : "")}{rate:0}/min (at 1x)";
            if (chip.TooltipText != tip) chip.TooltipText = tip;
            bool low = (r == Res.Food || r == Res.Water) && amount < Sim.Population * 2;
            Ui.SetColor(label, low ? Palette.Bad : Ui.Text);
        }

        int beds = Sim.TotalBeds;
        Ui.Set(_pop, $"Colonists {Sim.Population}/{beds}");
        Ui.SetColor(_pop, beds < Sim.Population ? Palette.Warn : Ui.Text);
        Ui.Set(_builders, $"Builders {Sim.BuildCrew}");

        float gen = 0, demand = 0, stored = 0, cap = 0;
        foreach (var n in Sim.Power.Networks) { gen += n.Generation; demand += n.Demand; stored += n.Stored; cap += n.StorageCapacity; }
        Ui.Set(_power, $"Power {gen:0}/{demand:0} kW");
        Ui.SetColor(_power, demand > gen + 0.5f && stored <= 1 ? Palette.Bad : Palette.Power);
        Ui.Set(_battery, cap > 0 ? $"Battery {stored / cap * 100:0}%" : "No battery");
        Ui.Set(_pollution, $"Pollution {Sim.Pollution:0}");
        Ui.SetColor(_pollution, Sim.Pollution > 200 ? Palette.Bad : Sim.Pollution > 80 ? Palette.Warn : Ui.Text);

        var d = Sim.Day;
        Ui.Set(_day, $"Day {d.Day} · {d.Phase} · {d.Clock}");
        Ui.SetColor(_day, d.Phase == DayPhase.Night ? new Color(0.6f, 0.7f, 1f) : d.Phase == DayPhase.Dusk ? Palette.Warn : Ui.Text);
        if (d.Phase == DayPhase.Night) Ui.Set(_raid, Sim.Aliens.Count > 0 ? $"Raid: {Sim.Aliens.Count} aliens" : "Night");
        else
        {
            int s = (int)d.SecondsUntilNight;
            int next = d.Phase == DayPhase.Dusk ? Sim.NextRaidSize : Sim.PlannedRaidSize();
            Ui.Set(_raid, $"Night in {s / 60}:{s % 60:00}" + (next > 0 ? $" (~{next} aliens)" : ""));
        }
        Ui.SetColor(_raid, Sim.Aliens.Count > 0 ? Palette.Bad : d.Phase == DayPhase.Dusk ? Palette.Warn : Ui.Text);

        for (int i = 0; i < 4; i++) _speedButtons[i].SetPressedNoSignal(_game.Speed == i);
    }

    private static string FormatAmount(int n) => n >= 100000 ? $"{n / 1000}k" : n >= 10000 ? $"{n / 1000.0:0.0}k" : n.ToString();

    // ================================================================== build menu

    private void BuildBuildMenu()
    {
        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        _buildPanel = Ui.Panel(vbox);
        _buildPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _buildPanel.GrowVertical = Control.GrowDirection.Begin;
        _buildPanel.OffsetLeft = 6;
        _buildPanel.OffsetBottom = -34;
        _root.AddChild(_buildPanel);

        var header = new HBoxContainer();
        header.AddChild(Ui.Label("BUILD", Ui.SmallFont, Palette.Accent));
        header.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        _powerButton = Ui.Button("Power overlay (P)", _game.TogglePowerOverlay, "Show pole coverage and unpowered buildings");
        _powerButton.ToggleMode = true;
        header.AddChild(_powerButton);
        _draftButton = Ui.Button("Draft (R)", _game.ToggleDraft, "Draft the selected colonists, or everyone if none are selected. Drafted colonists stop working and fight.");
        header.AddChild(_draftButton);
        vbox.AddChild(header);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        vbox.AddChild(tabs);
        foreach (string cat in BuildingDefs.Categories)
        {
            string c = cat;
            var tb = Ui.Button(cat, () => SetTab(c));
            tb.ToggleMode = true;
            tb.CustomMinimumSize = new Vector2(110, 0);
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
                CustomMinimumSize = new Vector2(128, 54),
                FocusMode = Control.FocusModeEnum.None,
                TooltipText = BuildTooltip(def),
            };
            btn.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
            btn.Pressed += () => _game.BeginBuild(d.Type);
            _tabPages[def.Category].AddChild(btn);
            _buildButtons.Add((def, btn));
        }
        SetTab(_tab);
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
        if (d.Type == BType.Wall || d.Type == BType.PowerPole) sb.Append("\nClick and drag to place a line.");
        return sb.ToString();
    }

    private void RefreshBuildMenu()
    {
        foreach (var (def, button) in _buildButtons)
        {
            bool afford = Sim.Inv.Has(def.Cost);
            button.Modulate = afford ? Colors.White : new Color(1, 1, 1, 0.45f);
            bool active = _game.BuildType == def.Type;
            if (button.ButtonPressed != active) { button.ToggleMode = true; button.SetPressedNoSignal(active); }
        }
        _powerButton.SetPressedNoSignal(_game.PowerOverlayOn);
        bool anyDrafted = Sim.Colonists.Exists(c => c.Drafted);
        string draftText = _game.SelectedColonists.Count > 0
            ? (_game.SelectedColonists.Exists(c => !c.Drafted) ? "Draft selected (R)" : "Release selected (R)")
            : anyDrafted ? "Release all (R)" : "Draft all (R)";
        if (_draftButton.Text != draftText) _draftButton.Text = draftText;
    }

    // ================================================================== info panel

    private void BuildInfoPanel()
    {
        _info = new VBoxContainer { CustomMinimumSize = new Vector2(330, 0) };
        _info.AddThemeConstantOverride("separation", 6);
        _infoPanel = Ui.Panel(_info);
        _infoPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _infoPanel.GrowHorizontal = Control.GrowDirection.Begin;
        _infoPanel.OffsetRight = -6;
        _infoPanel.OffsetTop = 92;
        _infoPanel.Visible = false;
        _root.AddChild(_infoPanel);
    }

    private void RefreshInfoPanel()
    {
        // The key includes construction state and level so the panel rebuilds when those change.
        var sb = _game.SelectedBuilding;
        object target = sb != null ? (sb.Id, sb.UnderConstruction, sb.Level)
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
            else if (_game.SelectedColonists.Count == 1) BuildColonistInfo(_game.SelectedColonists[0]);
            else if (_game.SelectedColonists.Count > 1) BuildGroupInfo();
            // Shrink back to content.
            _infoPanel.Size = Vector2.Zero;
        }
        _infoPanel.Visible = target != null;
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
        if (def.Workers > 0)
        {
            var row = new HBoxContainer();
            workersLabel = Ui.Label("", Ui.FontSize);
            workersLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(workersLabel);
            row.AddChild(Ui.Button("-", () => Sim.SetDesiredWorkers(b, b.DesiredWorkers - 1), "Fewer workers"));
            row.AddChild(Ui.Button("+", () => Sim.SetDesiredWorkers(b, b.DesiredWorkers + 1), "More workers"));
            var pause = Ui.Button(b.Paused ? "Resume" : "Pause", null, "Stop this building and free its workers");
            pause.Pressed += () => { Sim.SetPaused(b, !b.Paused); pause.Text = b.Paused ? "Resume" : "Pause"; };
            row.AddChild(pause);
            _info.AddChild(row);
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

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 6);
        Button upgrade = null;
        if (def.UpgradeCost != null)
        {
            upgrade = Ui.Button("Upgrade", () => Sim.Upgrade(b));
            actions.AddChild(upgrade);
        }
        if (def.Buildable)
            actions.AddChild(Ui.Button(b.UnderConstruction ? "Cancel (Del)" : "Deconstruct (Del)", _game.DeconstructSelected,
                b.UnderConstruction ? "Cancel and refund everything" : "Remove and refund half the cost"));
        if (actions.GetChildCount() > 0) _info.AddChild(actions);

        _infoUpdate += () =>
        {
            if (!b.Alive) return;
            Ui.Set(status, Palette.StatusText(b));
            Ui.SetColor(status, Palette.StatusColor(b.Status));
            hpBar.Value = b.Hp / def.MaxHp;
            hpBar.TooltipText = $"Health {b.Hp:0}/{def.MaxHp:0}";
            Ui.Set(details, BuildingDetails(b));
            if (progress != null) progress.Value = b.Progress;
            if (workersLabel != null)
                Ui.Set(workersLabel, $"Workers {b.WorkersPresent} here / {Sim.WorkersAssigned(b)} assigned / {b.DesiredWorkers} wanted (max {def.Workers})");
            if (upgrade != null)
            {
                bool can = Sim.CanUpgrade(b, out var cost);
                upgrade.Disabled = !can;
                string text = b.Level >= def.MaxLevel ? "Max level" : $"Upgrade: {CostText(def.UpgradeCost[b.Level - 1])}";
                if (upgrade.Text != text) upgrade.Text = text;
                upgrade.TooltipText = "Level 2: 1.5x speed. Level 3: 2x speed and unlocks xeno-crystal refining.";
            }
        };
    }

    private string BuildingDetails(Building b)
    {
        var sb = new StringBuilder();
        var def = b.Def;
        sb.Append($"Health {b.Hp:0}/{def.MaxHp:0}");
        if (b.UnderConstruction)
            sb.Append($"\nBuilt {b.BuildProgress / def.BuildWork * 100:0}% · {Sim.BuildersAssigned(b)} builders assigned");
        if (def.Beds > 0) sb.Append($"\nBeds: {def.Beds}");
        if (def.PowerUse > 0) sb.Append($"\nPower use: {def.PowerUse:0} kW");
        if (def.IsGenerator)
        {
            float output = def.Solar ? def.PowerGen * Sim.Day.Daylight : def.PowerGen;
            sb.Append($"\nPower output: up to {output:0} kW" + (def.Solar ? " (follows daylight)" : ""));
            if (def.BurnsFuel) sb.Append($"\nFuel: 1 bio-resin per 15 s while burning · {Sim.Inv.Whole(Res.Resin)} in stock");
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
        if (def.IsTurret) sb.Append($"\nRange {def.TurretRange:0} tiles · {def.TurretDamage / def.TurretCooldown:0} damage per second at full power");
        var (kind, amount) = Sim.DepositUnder(b);
        if (def.NeedsDeposit != null) sb.Append(kind == Deposit.None ? "\nNo deposit left underneath." : $"\nDeposit: {amount} {ResInfo.Name(Simulation.DepositToRes(kind)).ToLowerInvariant()} left");
        if (def.Recipes != null && b.CurrentRecipe is { } r)
        {
            sb.Append($"\nRecipe: {r.Name}");
            if (r.In.Length > 0 || r.Out.Length > 0) sb.Append($" ({CostText(r.In)} -> {CostText(r.Out)} every {r.Time / b.SpeedMultiplier:0.#} s)");
        }
        return sb.ToString();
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
        _info.AddChild(grid);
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
            string work = c.Workplace >= 0 && Sim.GetBuilding(c.Workplace) is { } w ? w.Def.Name : "none";
            string bed = c.Bed >= 0 && Sim.GetBuilding(c.Bed) is { } bd ? bd.Def.Name : "none (sleeps rough)";
            Ui.Set(job, $"Job: {work} · Bed: {bed}");
            string text = c.Drafted ? "Release to work (R)" : "Draft (R)";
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
            float hp = 0, rest = 0;
            foreach (var c in _game.SelectedColonists) { if (c.Drafted) drafted++; hp += c.Hp; rest += c.Rest; }
            int n = Math.Max(1, _game.SelectedColonists.Count);
            Ui.Set(title, $"{_game.SelectedColonists.Count} colonists");
            Ui.Set(summary, $"{drafted} drafted · average health {hp / n:0} · average rest {rest / n * 100:0}%");
        };
    }

    // ================================================================== event log & banner

    private void BuildLog()
    {
        _log = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(460, 0) };
        _log.AddThemeConstantOverride("separation", 2);
        _log.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        _log.OffsetLeft = 10;
        _log.OffsetTop = 92;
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
        Ui.Set(_raidText, $"RAID: {aliens} aliens ({inside} inside the dome) · Shield generator {g.Hp / g.Def.MaxHp * 100:0}%");
    }

    // ================================================================== hints, help, menus

    private void BuildHints()
    {
        var l = Ui.Label("LMB select / place · drag to box-select · RMB send selected (drafts them) / cancel · R draft · B build menu · P power · Space pause · 1-3 speed · H home · F1 help",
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
            "Day: colonists build, farm, pump water, mine and smelt. Place buildings from the build menu (bottom left). " +
            "Mines go on ore, resin harvesters on purple flora. Smelters, wells, turrets and solar need power: " +
            "place power poles (yellow squares show coverage) linked back to the lander or a generator.\n\n" +
            "Dusk: the top bar warns how many aliens are coming. Colonists head to bed.\n\n" +
            "Night: the shield's weak spots (orange) open and aliens pour through toward the shield generator. " +
            "Turrets fire on their own. Press R to draft colonists, select them (drag a box) and right-click to place them. " +
            "They shoot anything within 7 tiles. Walls make aliens stop and chew.\n\n" +
            "Dawn: the weak spots seal and aliens outside retreat. Release your soldiers (R) so they get back to work.\n\n" +
            "Pollution from mines, smelters and burners makes raids bigger.\n\n" +
            "Camera: WASD/arrows to pan (Shift for fast), mouse wheel to zoom, middle mouse to drag, H to jump home.",
            Ui.FontSize);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.CustomMinimumSize = new Vector2(600, 0);
        v.AddChild(text);
        v.AddChild(Ui.Button("Close (F1)", ToggleHelp));
        _help = CenterPanel(v);
    }

    public void ToggleHelp() => _help.Visible = !_help.Visible;

    private void BuildPauseMenu()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(280, 0) };
        v.AddThemeConstantOverride("separation", 8);
        v.AddChild(Ui.Label("Paused", Ui.TitleFont, Palette.Accent));
        v.AddChild(Ui.Button("Resume", TogglePauseMenu));
        v.AddChild(Ui.Button("Help (F1)", () => { TogglePauseMenu(); ToggleHelp(); }));
        v.AddChild(Ui.Button("Restart this Biosphere", _game.RequestRestart));
        v.AddChild(Ui.Button("New Biosphere (map settings)", _game.RequestExitToMenu));
        v.AddChild(Ui.Button("Quit to desktop", () => GetTree().Quit()));
        _pauseMenu = CenterPanel(v);
    }

    private int _speedBeforeMenu = 1;

    public void TogglePauseMenu()
    {
        _pauseMenu.Visible = !_pauseMenu.Visible;
        if (_pauseMenu.Visible) { _speedBeforeMenu = Math.Max(1, _game.Speed); _game.SetSpeed(0); }
        else _game.SetSpeed(_speedBeforeMenu);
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
        v.AddChild(Ui.Button("New Biosphere", _game.RequestExitToMenu));
        _gameOver = CenterPanel(v);
    }

    // ================================================================== refresh

    public void Refresh(float dt)
    {
        _timer -= dt;
        if (_timer > 0) return;
        float elapsed = RefreshInterval - _timer;
        _timer = RefreshInterval;

        RefreshTopBar(elapsed);
        RefreshBuildMenu();
        RefreshInfoPanel();
        RefreshLog();
        RefreshRaidBanner();

        if (Sim.IsGameOver && !_gameOver.Visible)
        {
            _gameOver.Visible = true;
            _gameOverText.Text = $"{Sim.GameOverReason}\n\nSurvived to day {Sim.Day.Day} · {Sim.AliensKilled} aliens killed · {Sim.Population} colonists left.";
        }
    }
}
