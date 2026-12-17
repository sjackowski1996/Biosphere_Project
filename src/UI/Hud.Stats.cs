using System;
using System.Collections.Generic;
using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// Top bar, the stockpile column on the right (Song of Syx style: icon plus a
/// storage bar per item, grouped by kind), and the small "deep look" windows
/// the top bar and the column open: item history, colonists, mechs, power,
/// pollution, and a warehouse's per-item storage limits.
/// </summary>
public partial class Hud
{
    private const int TopBarHeight = 44;
    private const int ColumnWidth = 252;

    // ---- top bar
    private Button _popButton, _mechButton, _powerStat, _pollutionStat, _earthButton;
    private Label _freeHands, _jobs, _day, _raid;
    private readonly Button[] _speedButtons = new Button[4];

    // ---- stockpile column
    private sealed class ResCell
    {
        public Res Res;
        public Button Button;
        public ProgressBar Bar;
        public Label Count;
        public StyleBoxFlat Fill;
    }
    private readonly List<ResCell> _resCells = new();
    private Label _foodTotal, _foodDays, _waterDays;

    private static readonly (string title, Res[] items)[] ResGroups =
    {
        ("FOOD & WATER", new[] { Res.Water, Res.Food, Res.Grain, Res.Fruit, Res.Vegetables, Res.Meat, Res.Bread, Res.Pie, Res.JarredVeg, Res.Jerky }),
        ("RAW", new[] { Res.Stone, Res.Iron, Res.Copper, Res.Xeno, Res.Resin, Res.AlienRemains }),
        ("REFINED", new[] { Res.RefStone, Res.RefIron, Res.RefCopper, Res.RefXeno }),
        ("EQUIPMENT", new[] { Res.Rifles }),
        ("RESEARCH", new[] { Res.Blueprints, Res.Schematics, Res.DnaSamples, Res.FissionCells, Res.AlienTech }),
    };

    /// <summary>Two-letter placeholder icons until there is art.</summary>
    private static string IconCode(Res r) => r switch
    {
        Res.Food => "Ra", Res.Water => "Wa", Res.Stone => "St", Res.Iron => "Fe", Res.Copper => "Cu", Res.Xeno => "Xe",
        Res.Resin => "Re", Res.RefStone => "St", Res.RefIron => "Fe", Res.RefCopper => "Cu", Res.RefXeno => "Xe",
        Res.AlienRemains => "AR", Res.Grain => "Gr", Res.Fruit => "Fr", Res.Vegetables => "Vg", Res.Meat => "Mt",
        Res.Bread => "Br", Res.Pie => "Pi", Res.JarredVeg => "Ja", Res.Jerky => "Je", Res.Blueprints => "Bp",
        Res.Schematics => "Sc", Res.DnaSamples => "DN", Res.FissionCells => "Fi", Res.AlienTech => "AT", Res.Rifles => "Ri",
        _ => "?",
    };

    private static bool IsRefined(Res r) => r is Res.RefStone or Res.RefIron or Res.RefCopper or Res.RefXeno;

    // ================================================================== top bar

    private void BuildTopBar()
    {
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 5);
        var panel = Ui.Panel(bar);
        panel.AddThemeStyleboxOverride("panel", PanelBox(6));
        _root.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        panel.OffsetLeft = 6;
        panel.OffsetRight = -6;
        panel.OffsetTop = 6;

        _popButton = StatButton(bar, "Colonists alive / beds. Click for colony health, food, water, rest and morale over the last days.", () => ToggleDetail(Detail.Colonists, _popButton));
        _foodDays = Chip(bar, "Days of food in storage: one meal per colonist per day (forbidden food not counted).");
        _waterDays = Chip(bar, "Days of water: two drinks per colonist per day, from water tanks, wells and drink stations.");
        _mechButton = StatButton(bar, "Mechs. Click for the list, their loadouts, and what they cost to keep running.", () => ToggleDetail(Detail.Mechs, _mechButton));
        _freeHands = Chip(bar, "Free hands: colonists who are not at a workplace and not drafted. They haul, build, upgrade and repair.");
        _jobs = Chip(bar, "Open jobs: deliveries to sites and buildings / gathers to storage");
        _powerStat = StatButton(bar, "Power made / wanted across all grids, and battery charge. Click for what every building uses and makes.", () => ToggleDetail(Detail.Power, _powerStat));
        _pollutionStat = StatButton(bar, "Pollution. The higher it is, the bigger the raids. Click for what makes it and what cleans it.", () => ToggleDetail(Detail.Pollution, _pollutionStat));
        _earthButton = StatButton(bar, "Earth standing and reputation, and how much of the current quota is shipped / time left. Click or press K for details.", ToggleEarth);

        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
        bar.AddChild(SmallButton("Rules (U)", ToggleRules, "Colony rules: choose which food and drink colonists may consume."));
        bar.AddChild(SmallButton("Research (T)", ToggleResearch, "Research: pick techs for the A.R.C. to study."));
        _raid = Chip(bar, "Time until the next night. A powered Radar Tower also tells you how big tonight's raid looks.");
        _day = Chip(bar, "Day, phase and time");
        string[] labels = { "II", "1x", "2x", "3x" };
        string[] tips = { "Pause (Space)", "Normal speed (1)", "Double speed (2)", "Triple speed (3)" };
        for (int i = 0; i < 4; i++)
        {
            int speed = i;
            var b = SmallButton(labels[i], () => _game.SetSpeed(speed), tips[i]);
            b.ToggleMode = true;
            b.CustomMinimumSize = new Vector2(32, 0);
            _speedButtons[i] = b;
            bar.AddChild(b);
        }
    }

    private static StyleBoxFlat PanelBox(int pad)
    {
        var s = new StyleBoxFlat { BgColor = Ui.PanelBg, BorderColor = Ui.PanelBorder };
        s.SetBorderWidthAll(1);
        s.SetCornerRadiusAll(4);
        s.SetContentMarginAll(pad);
        return s;
    }

    private static Button SmallButton(string text, Action onPressed, string tip)
    {
        var b = Ui.Button(text, onPressed, tip);
        b.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
        return b;
    }

    /// <summary>A top-bar figure that opens a detail window when clicked.</summary>
    private static Button StatButton(HBoxContainer bar, string tip, Action onPressed)
    {
        var b = SmallButton("", onPressed, tip);
        bar.AddChild(b);
        return b;
    }

    /// <summary>A top-bar figure with no window: same look as a button, no hover.</summary>
    private static Label Chip(HBoxContainer bar, string tip)
    {
        var l = Ui.Label("", Ui.SmallFont);
        var s = new StyleBoxFlat { BgColor = new Color(0.11f, 0.12f, 0.13f), BorderColor = new Color(0.2f, 0.22f, 0.24f) };
        s.SetBorderWidthAll(1);
        s.SetCornerRadiusAll(3);
        s.ContentMarginLeft = s.ContentMarginRight = 6;
        s.ContentMarginTop = s.ContentMarginBottom = 4;
        l.AddThemeStyleboxOverride("normal", s);
        l.TooltipText = tip;
        l.MouseFilter = Control.MouseFilterEnum.Stop;
        l.VerticalAlignment = VerticalAlignment.Center;
        bar.AddChild(l);
        return l;
    }

    private static void SetStat(Button b, string text, Color color)
    {
        if (b.Text != text) b.Text = text;
        b.AddThemeColorOverride("font_color", color);
        b.AddThemeColorOverride("font_hover_color", color.Lightened(0.25f));
    }

    public int FreeHands
    {
        get
        {
            int n = 0;
            foreach (var c in Sim.Colonists) if (c.Alive && !c.Drafted && c.Workplace < 0) n++;
            return n;
        }
    }

    private void RefreshTopBar()
    {
        int beds = Sim.TotalBeds;
        SetStat(_popButton, $"Colonists {Sim.Population}/{beds}", beds < Sim.Population ? Palette.Warn : Ui.Text);
        double fd = Sim.DaysOfFood, wd = Sim.DaysOfWater;
        Ui.Set(_foodDays, $"Food {DaysText(fd)}");
        Ui.SetColor(_foodDays, DaysColor(fd));
        Ui.Set(_waterDays, $"Water {DaysText(wd)}");
        Ui.SetColor(_waterDays, DaysColor(wd));
        int downMechs = 0;
        foreach (var m in Sim.Mechs) if (m.Down != null) downMechs++;
        SetStat(_mechButton, $"Mechs {Sim.Mechs.Count}", downMechs > 0 ? Palette.Warn : Ui.Text);
        Ui.Set(_freeHands, $"Free hands {FreeHands}");
        Ui.Set(_jobs, $"Jobs {Sim.OpenDeliveries} deliver · {Sim.OpenGathers} gather");

        float gen = 0, demand = 0, stored = 0, cap = 0;
        foreach (var n in Sim.Power.Networks) { gen += n.Generation; demand += n.Demand; stored += n.Stored; cap += n.StorageCapacity; }
        SetStat(_powerStat, $"Power {gen:0}/{demand:0} kW" + (cap > 0 ? $" · {stored / cap * 100:0}%" : ""),
            demand > gen + 0.5f && stored <= 1 ? Palette.Bad : Palette.Power);

        double trend = Math.Round(Sim.PollutionMadeOn(0) - Sim.PollutionAbsorbed[0]);
        SetStat(_pollutionStat, $"Pollution {Sim.Pollution:0} ({(trend >= 0 ? "+" : "")}{trend:0} today)",
            Sim.Pollution > 200 ? Palette.Bad : Sim.Pollution > 80 ? Palette.Warn : Ui.Text);

        RefreshEarthStat();

        var d = Sim.Day;
        Ui.Set(_day, $"Day {d.Day} · {d.Phase} · {d.Clock}");
        Ui.SetColor(_day, d.Phase == DayPhase.Night ? new Color(0.6f, 0.7f, 1f) : d.Phase == DayPhase.Dusk ? Palette.Warn : Ui.Text);
        bool radar = Sim.HasRadar;
        if (d.Phase == DayPhase.Night) Ui.Set(_raid, Sim.Aliens.Count > 0 ? $"Raid: {Sim.Aliens.Count} aliens" : "Night");
        else
        {
            int s = (int)d.SecondsUntilNight;
            int next = d.Phase == DayPhase.Dusk ? Sim.NextRaidSize : Sim.PlannedRaidSize();
            Ui.Set(_raid, $"Night in {s / 60}:{s % 60:00}" + (radar && next > 0 ? $" (~{next} aliens)" : ""));
        }
        Ui.SetColor(_raid, Sim.Aliens.Count > 0 ? Palette.Bad : d.Phase == DayPhase.Dusk ? Palette.Warn : Ui.Text);

        for (int i = 0; i < 4; i++) _speedButtons[i].SetPressedNoSignal(_game.Speed == i);
    }

    private static string DaysText(double days) => days >= 99.5 ? "99+ d" : days >= 10 ? $"{days:0} d" : $"{days:0.0} d";
    private static Color DaysColor(double days) => days < 2 ? Palette.Bad : days < 4 ? Palette.Warn : Ui.Text;

    private void RefreshEarthStat()
    {
        var q = Sim.CurrentQuota;
        string quota = q == null ? (Sim.QuotasMet + Sim.QuotasMissed == 0 ? $"first quota day {EarthRules.FirstQuotaDay}" : "next quota at dawn") : q.Reward == QuotaReward.None ? "PICK PAYOUT (K)" : $"quota {(int)(q.Share * 100)}% · {TimeLeft(q.DueTime - Sim.Time)}";
        string text = $"Earth {Sim.Standing} {Sim.Reputation:0} · {quota}";
        if (Sim.ShieldDown) text = "SHIELD POWER CUT · " + text;
        else if (Sim.ShutoffScheduled) text = "Shield cut tonight · " + text;
        SetStat(_earthButton, text, Sim.ShieldDown || Sim.ShutoffScheduled || Sim.Reputation < EarthRules.PunishBelow ? Palette.Bad
            : Sim.AidSuspended || (q != null && q.DueTime - Sim.Time < Sim.Day.DayLengthSeconds * 0.5f) ? Palette.Warn : Ui.Text);
    }

    private static string FormatAmount(int n) => n >= 100000 ? $"{n / 1000}k" : n >= 10000 ? $"{n / 1000.0:0.0}k" : n.ToString();

    // ================================================================== stockpile column

    private void BuildStockColumn()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(ColumnWidth - 14, 0) };
        v.AddThemeConstantOverride("separation", 2);
        var panel = Ui.Panel(v);
        panel.AddThemeStyleboxOverride("panel", PanelBox(7));
        _root.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        panel.GrowHorizontal = Control.GrowDirection.Begin;
        panel.OffsetRight = -6;
        panel.OffsetTop = TopBarHeight + 10;

        foreach (var (title, items) in ResGroups)
        {
            var head = new HBoxContainer();
            var t = Ui.Label(title, 11, Palette.Accent);
            t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            head.AddChild(t);
            if (title.StartsWith("FOOD"))
            {
                _foodTotal = Ui.Label("", 11, Palette.TextDim);
                _foodTotal.TooltipText = "All food in storage (rations, raw and prepared)";
                _foodTotal.MouseFilter = Control.MouseFilterEnum.Stop;
                head.AddChild(_foodTotal);
            }
            v.AddChild(head);
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 8);
            grid.AddThemeConstantOverride("v_separation", 3);
            v.AddChild(grid);
            foreach (var r in items) grid.AddChild(MakeResCell(r));
        }
    }

    private Control MakeResCell(Res r)
    {
        var res = r;
        var button = new Button { Flat = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(112, 20) };
        button.Pressed += () => ToggleResWindow(res);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        button.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        row.AddChild(Icon(r, 18));

        // Stored count, between the icon and the bar.
        var count = Ui.Label("0", 11, Ui.Text);
        count.CustomMinimumSize = new Vector2(30, 0);
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.VerticalAlignment = VerticalAlignment.Center;
        count.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(count);

        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false,
            CustomMinimumSize = new Vector2(52, 8),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var bg = new StyleBoxFlat { BgColor = new Color(0.17f, 0.19f, 0.21f) };
        bg.SetCornerRadiusAll(2);
        bar.AddThemeStyleboxOverride("background", bg);
        var fill = new StyleBoxFlat { BgColor = Palette.ResColor(r) };
        fill.SetCornerRadiusAll(2);
        bar.AddThemeStyleboxOverride("fill", fill);
        row.AddChild(bar);

        _resCells.Add(new ResCell { Res = r, Button = button, Bar = bar, Fill = fill, Count = count });
        return button;
    }

    /// <summary>Placeholder item icon: the item's colour with a two-letter code (refined items get a light frame).</summary>
    private static Control Icon(Res r, int size)
    {
        var box = new Panel { CustomMinimumSize = new Vector2(size, size), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var s = new StyleBoxFlat { BgColor = Palette.ResColor(r) };
        s.SetCornerRadiusAll(3);
        if (IsRefined(r)) { s.BorderColor = new Color(1, 1, 1, 0.85f); s.SetBorderWidthAll(2); }
        box.AddThemeStyleboxOverride("panel", s);
        var t = Ui.Label(IconCode(r), 10, new Color(0.06f, 0.06f, 0.07f));
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.MouseFilter = Control.MouseFilterEnum.Ignore;
        box.AddChild(t);
        t.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return box;
    }

    private void RefreshStockColumn()
    {
        int food = (int)Math.Floor(ResInfo.TotalEdible(Sim.Stock) + 1e-6);
        Ui.Set(_foodTotal, $"food {FormatAmount(food)}");
        Ui.SetColor(_foodTotal, food < Sim.Population * 2 ? Palette.Bad : Palette.TextDim);

        foreach (var cell in _resCells)
        {
            var r = cell.Res;
            int amount = Sim.Stock.Whole(r);
            int cap = (int)Math.Floor(Sim.StockCap[r] + 1e-6);
            double frac = cap > 0 ? Math.Clamp(amount / (double)cap, 0, 1) : amount > 0 ? 1 : 0;
            if (Math.Abs(cell.Bar.Value - frac) > 0.0005) cell.Bar.Value = frac;
            Ui.Set(cell.Count, FormatAmount(amount));
            bool low = r == Res.Water && amount < Sim.Population * 2;
            var color = low ? Palette.Bad : frac >= 0.98 && amount > 0 ? Palette.Warn : Palette.ResColor(r);
            if (cell.Fill.BgColor != color) cell.Fill.BgColor = color;

            int binned = Sim.InBins.Whole(r);
            string where = r == Res.Water ? "room in water tanks" : cap > 0 ? "room in warehouses that take it" : "no warehouse takes it";
            string tip = $"{ResInfo.Name(r)}\n{FormatAmount(amount)} / {FormatAmount(cap)} stored ({where})"
                + (binned > 0 ? $"\n{binned} more in building bins and grocery shelves" : "")
                + (Sim.OnBelts.Whole(r) > 0 ? $"\n{Sim.OnBelts.Whole(r)} more riding conveyor belts" : "")
                + (ResInfo.IsPrepared(r) ? "\nPrepared meal: one day's meal, +10 morale" : ResInfo.IsEdible(r) ? "\nRaw food: one day's meal, no morale bonus" : "")
                + "\nClick: made and spent per day";
            if (cell.Button.TooltipText != tip) cell.Button.TooltipText = tip;
            cell.Button.Modulate = cap == 0 && amount == 0 ? new Color(1, 1, 1, 0.45f) : Colors.White;
        }
    }

    // ================================================================== item history window

    private PanelContainer _resWindow;
    private Res _resShown = Res.Count;
    private Label _resTitle, _resSummary;
    private readonly Label[] _resDayLabels = new Label[3], _resNumbers = new Label[3];
    private readonly ColorRect[] _madeBars = new ColorRect[3], _spentBars = new ColorRect[3];
    private const float HistoryBarWidth = 150;

    private void BuildResWindow()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(310, 0) };
        v.AddThemeConstantOverride("separation", 5);
        _resWindow = Ui.Panel(v);
        _resWindow.Visible = false;
        _root.AddChild(_resWindow);
        _resWindow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _resWindow.GrowHorizontal = Control.GrowDirection.Begin;
        _resWindow.OffsetRight = -(ColumnWidth + 12);
        _resWindow.OffsetTop = TopBarHeight + 10;

        var head = new HBoxContainer();
        _resTitle = Ui.Label("", Ui.FontSize, Palette.Accent);
        _resTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_resTitle);
        head.AddChild(SmallButton("x", () => ToggleResWindow(_resShown), "Close"));
        v.AddChild(head);

        var legend = new HBoxContainer();
        legend.AddThemeConstantOverride("separation", 6);
        legend.AddChild(Ui.Swatch(Palette.Good, 9));
        legend.AddChild(Ui.Label("made", 11, Palette.TextDim));
        legend.AddChild(Ui.Swatch(Palette.Bad, 9));
        legend.AddChild(Ui.Label("spent", 11, Palette.TextDim));
        v.AddChild(legend);

        for (int i = 0; i < 3; i++)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            _resDayLabels[i] = Ui.Label("", Ui.SmallFont, Palette.TextDim);
            _resDayLabels[i].CustomMinimumSize = new Vector2(62, 0);
            row.AddChild(_resDayLabels[i]);
            var bars = new VBoxContainer { CustomMinimumSize = new Vector2(HistoryBarWidth, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            bars.AddThemeConstantOverride("separation", 2);
            _madeBars[i] = new ColorRect { Color = Palette.Good, CustomMinimumSize = new Vector2(0, 8), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
            _spentBars[i] = new ColorRect { Color = Palette.Bad, CustomMinimumSize = new Vector2(0, 8), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
            bars.AddChild(_madeBars[i]);
            bars.AddChild(_spentBars[i]);
            row.AddChild(bars);
            _resNumbers[i] = Ui.Label("", Ui.SmallFont);
            _resNumbers[i].HorizontalAlignment = HorizontalAlignment.Right;
            _resNumbers[i].SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(_resNumbers[i]);
            v.AddChild(row);
        }
        v.AddChild(new HSeparator());
        _resSummary = Ui.Label("", Ui.SmallFont);
        _resSummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _resSummary.CustomMinimumSize = new Vector2(300, 0);
        v.AddChild(_resSummary);
        var note = Ui.Label("Made: production, harvests, deliveries. Spent: eating, recipes, building, upkeep, fuel, shipping, rot. Moving items between buildings counts as neither.",
            11, Palette.TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        note.CustomMinimumSize = new Vector2(300, 0);
        v.AddChild(note);
    }

    public void ToggleResWindow(Res r)
    {
        if (_resWindow.Visible && _resShown == r) { _resWindow.Visible = false; _resShown = Res.Count; return; }
        _resShown = r;
        _resWindow.Visible = true;
        _resWindow.Size = Vector2.Zero;
        RefreshResWindow();
    }

    /// <summary>Day index (0 = today) shown in each row: two days ago, yesterday, today so far.</summary>
    private static readonly int[] HistoryRows = { 2, 1, 0 };

    private bool DayExists(int d) => Sim.HistoryDay - d >= 1;

    private string DayName(int d) => d == 0 ? "Today*" : $"Day {Sim.HistoryDay - d}";

    /// <summary>Share of today already gone (day 1 starts part way in).</summary>
    private float DayElapsed => Math.Max(0.05f, Sim.Day.Day == 1 ? (Sim.Day.TimeOfDay - 0.12f) / 0.88f : Sim.Day.TimeOfDay);

    /// <summary>Net change per day: the average of the last full days, or today's pace on day 1.</summary>
    private double NetPerDay(Res r)
    {
        int full = Math.Min(2, Sim.HistoryDay - 1);
        if (full <= 0) return (Sim.Made[0, (int)r] - Sim.Spent[0, (int)r]) / DayElapsed;
        double sum = 0;
        for (int d = 1; d <= full; d++) sum += Sim.Made[d, (int)r] - Sim.Spent[d, (int)r];
        return sum / full;
    }

    private void RefreshResWindow()
    {
        if (!_resWindow.Visible || _resShown == Res.Count) return;
        var r = _resShown;
        Ui.Set(_resTitle, $"{ResInfo.Name(r).ToUpperInvariant()} · last 3 days");
        double max = 1;
        foreach (int d in HistoryRows) max = Math.Max(max, Math.Max(Sim.Made[d, (int)r], Sim.Spent[d, (int)r]));
        for (int i = 0; i < 3; i++)
        {
            int d = HistoryRows[i];
            bool exists = Sim.HistoryDay - d >= 1;
            double made = Sim.Made[d, (int)r], spent = Sim.Spent[d, (int)r];
            Ui.Set(_resDayLabels[i], exists ? DayName(d) : "—");
            _madeBars[i].CustomMinimumSize = new Vector2((float)(made / max * HistoryBarWidth), 8);
            _spentBars[i].CustomMinimumSize = new Vector2((float)(spent / max * HistoryBarWidth), 8);
            Ui.Set(_resNumbers[i], exists ? $"+{made:0} / -{spent:0}" : "");
        }

        double net = NetPerDay(r);
        int amount = Sim.Stock.Whole(r);
        double cap = Sim.StockCap[r];
        var sb = new StringBuilder();
        sb.Append($"In storage {amount} / {cap:0}. Net {(net >= 0 ? "+" : "")}{net:0.#} per day");
        if (net < -0.05) sb.Append($" · runs out in ~{Math.Max(0, amount / -net):0.#} days");
        else if (net > 0.05 && cap > amount) sb.Append($" · full in ~{(cap - amount) / net:0.#} days");
        else sb.Append(" · steady");
        sb.Append(Sim.HistoryDay > 1 ? "." : " (today's pace so far).");
        sb.Append("\n*today so far");
        Ui.Set(_resSummary, sb.ToString());
        Ui.SetColor(_resSummary, net < -0.05 && amount / -net < 2 ? Palette.Bad : Ui.Text);
    }

    // ================================================================== detail windows

    private enum Detail { None, Colonists, Mechs, Power, Pollution }

    private PanelContainer _detail;
    private VBoxContainer _detailBody, _detailTable;
    private Label _detailTitle;
    private Detail _detailKind;
    private float _detailTimer;
    private string _detailKey;

    private void BuildDetailWindow()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(380, 0) };
        v.AddThemeConstantOverride("separation", 6);
        _detail = Ui.Panel(v);
        _detail.Visible = false;
        _root.AddChild(_detail);

        var head = new HBoxContainer();
        _detailTitle = Ui.Label("", Ui.TitleFont, Palette.Accent);
        _detailTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_detailTitle);
        head.AddChild(SmallButton("x", CloseDetail, "Close"));
        v.AddChild(head);
        _detailBody = new VBoxContainer();
        _detailBody.AddThemeConstantOverride("separation", 6);
        v.AddChild(_detailBody);
        _detailTable = new VBoxContainer();
        _detailTable.AddThemeConstantOverride("separation", 4);
        v.AddChild(_detailTable);
    }

    private void CloseDetail()
    {
        _detail.Visible = false;
        _detailKind = Detail.None;
    }

    private void ToggleDetail(Detail kind, Control under)
    {
        if (_detail.Visible && _detailKind == kind) { CloseDetail(); return; }
        _detailKind = kind;
        _detailKey = null;
        foreach (var c in _detailBody.GetChildren()) c.QueueFree();
        foreach (var c in _detailTable.GetChildren()) c.QueueFree();
        Ui.Set(_detailTitle, kind switch
        {
            Detail.Colonists => "Colonists",
            Detail.Mechs => "Mechs",
            Detail.Power => "Power",
            _ => "Pollution",
        });
        if (kind == Detail.Colonists) BuildColonistsBody();
        _detail.Visible = true;
        _detail.Size = Vector2.Zero;
        // Open just under the figure that was clicked, kept on screen.
        float x = under != null ? under.GlobalPosition.X : 6;
        float maxX = _root.Size.X - ColumnWidth - 420;
        _detail.Position = new Vector2(Math.Clamp(x, 6, Math.Max(6, maxX)), TopBarHeight + 10);
        _detailTimer = 0;
        RefreshDetail(1f);
    }

    private void RefreshDetail(float dt)
    {
        if (!_detail.Visible) return;
        _detailTimer -= dt;
        if (_detailTimer > 0) return;
        _detailTimer = 0.5f;
        // Wrapped labels report a tall size before their width is known: shrink back to content.
        _detail.ResetSize();
        switch (_detailKind)
        {
            case Detail.Colonists: RefreshColonistsDetail(); break;
            case Detail.Mechs: RefreshMechsDetail(); break;
            case Detail.Power: RefreshPowerDetail(); break;
            case Detail.Pollution: RefreshPollutionDetail(); break;
        }
    }

    /// <summary>Replaces the table area with rows of cells, only when the content changed.</summary>
    private void SetTable(string key, Action build)
    {
        if (key == _detailKey) return;
        _detailKey = key;
        foreach (var c in _detailTable.GetChildren()) c.QueueFree();
        build();
        _detail.Size = Vector2.Zero;
    }

    private GridContainer Grid(int columns)
    {
        var g = new GridContainer { Columns = columns };
        g.AddThemeConstantOverride("h_separation", 14);
        g.AddThemeConstantOverride("v_separation", 3);
        _detailTable.AddChild(g);
        return g;
    }

    private static Label Cell(GridContainer g, string text, Color? color = null, bool right = false, int size = Ui.SmallFont)
    {
        var l = Ui.Label(text, size, color);
        if (right) l.HorizontalAlignment = HorizontalAlignment.Right;
        g.AddChild(l);
        return l;
    }

    private void Section(string text)
    {
        var l = Ui.Label(text, Ui.SmallFont, Palette.Accent);
        _detailTable.AddChild(l);
    }

    private void Note(string text, Control parent = null)
    {
        var l = Ui.Label(text, 11, Palette.TextDim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(380, 0);
        (parent ?? _detailTable).AddChild(l);
    }

    private static Color NeedColor(double v) => v < 0 ? Palette.TextDim : v < 0.3 ? Palette.Bad : v < 0.55 ? Palette.Warn : Palette.Good;
    private static string Pct(double v) => v < 0 ? "—" : $"{v * 100:0}%";

    // ------------------------------------------------------------------ colonists

    private Label _crewLabel, _colonySummary;

    private void BuildColonistsBody()
    {
        _colonySummary = Ui.Label("", Ui.SmallFont);
        _colonySummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _colonySummary.CustomMinimumSize = new Vector2(380, 0);
        _detailBody.AddChild(_colonySummary);
        var crew = new HBoxContainer();
        crew.AddThemeConstantOverride("separation", 4);
        _crewLabel = Ui.Label("", Ui.SmallFont);
        _crewLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _crewLabel.TooltipText = "How many colonists are kept out of workplaces so hauling, building, upgrades and repairs always have hands.";
        _crewLabel.MouseFilter = Control.MouseFilterEnum.Stop;
        crew.AddChild(_crewLabel);
        crew.AddChild(SmallButton("-", () => Sim.Crew = Math.Max(0, Sim.Crew - 1), "Smaller crew"));
        crew.AddChild(SmallButton("+", () => Sim.Crew = Math.Min(30, Sim.Crew + 1), "Bigger crew"));
        _detailBody.AddChild(crew);
    }

    private void RefreshColonistsDetail()
    {
        int working = 0, drafted = 0, asleep = 0;
        foreach (var c in Sim.Colonists)
        {
            if (c.Drafted) drafted++;
            else if (c.Workplace >= 0) working++;
            if (c.Indoors) asleep++;
        }
        Ui.Set(_colonySummary, $"{Sim.Population} colonists · {Sim.TotalBeds} beds · {working} at workplaces · {FreeHands} free hands · {drafted} drafted · {asleep} indoors");
        Ui.Set(_crewLabel, $"Keep free for hauling and building: {Sim.Crew}");

        // "Now" column: current colony averages.
        var now = new double[Simulation.NeedCount];
        foreach (var c in Sim.Colonists)
        {
            now[0] += Math.Clamp(c.Hp / 100f, 0f, 1f);
            now[1] += c.Food; now[2] += c.Water; now[3] += c.Rest; now[4] += c.Morale;
        }
        for (int i = 0; i < now.Length; i++) now[i] = Sim.Population > 0 ? now[i] / Sim.Population : -1;

        var key = new StringBuilder();
        foreach (int d in HistoryRows) for (int n = 0; n < Simulation.NeedCount; n++) key.Append(Pct(Sim.NeedAverage(d, n))).Append(',');
        foreach (var v in now) key.Append(Pct(v)).Append(',');
        SetTable(key.ToString(), () =>
        {
            Section("Colony averages");
            var g = Grid(5);
            Cell(g, "");
            foreach (int d in HistoryRows) Cell(g, DayExists(d) ? DayName(d) : "—", Palette.TextDim, true);
            Cell(g, "Now", Palette.TextDim, true);
            for (int n = 0; n < Simulation.NeedCount; n++)
            {
                Cell(g, Simulation.NeedNames[n]);
                foreach (int d in HistoryRows) { double v = Sim.NeedAverage(d, n); Cell(g, Pct(v), NeedColor(v), true); }
                Cell(g, Pct(now[n]), NeedColor(now[n]), true);
            }
            Note("Daily columns average the whole day. *Today so far. Morale is set each morning from yesterday: meal type and where it was eaten, hunger, missed drinks, bed or ground, exhaustion and a varied diet. 70+ works faster; below 30 works slower and refuses drafting.");
        });
    }

    // ------------------------------------------------------------------ mechs

    private void RefreshMechsDetail()
    {
        int workers = 0, battle = 0;
        float power = 0;
        foreach (var m in Sim.Mechs) { if (m.Kind == MechKind.Worker) workers++; else battle++; }
        foreach (var b in Sim.Buildings) if (b != null && b.Def.IsMechBay && b.Operational) power += Simulation.BayPower(b);

        var sb = new StringBuilder();
        foreach (var m in Sim.Mechs)
            sb.Append(m.Id).Append(m.Level).Append(m.Weapon).Append(m.Module).Append(m.Down).Append((int)(m.Hp / Math.Max(1, m.MaxHp) * 20)).Append(m.Docked).Append('|');
        for (int d = 0; d < 3; d++) sb.Append(Sim.MechPartsUsed[HistoryRows[d]].ToString("0")).Append(',');
        sb.Append(power);
        SetTable(sb.ToString(), () =>
        {
            Section($"{workers} worker · {battle} battle");
            var up = Grid(4);
            Cell(up, "Upkeep");
            foreach (int d in HistoryRows) Cell(up, DayExists(d) ? DayName(d) : "—", Palette.TextDim, true);
            Cell(up, "Refined iron");
            foreach (int d in HistoryRows) Cell(up, DayExists(d) ? $"{Sim.MechPartsUsed[d]:0}" : "", null, true);
            Cell(up, "Power (all bays)");
            for (int i = 0; i < 3; i++) Cell(up, i == 2 ? $"{power:0} kW" : "", Palette.Power, true);
            Note($"Each mech uses {Simulation.MechServiceParts} refined iron every time it goes out on shift, plus 1 per {Simulation.MechRepairPerPart:0} health repaired in its bay. Bays draw power day and night.");

            if (Sim.Mechs.Count == 0) { Note("No mechs yet. Research Worker Mechs or Battle Mechs, then build a bay (Mechs tab)."); return; }
            Section("Fleet");
            var g = Grid(4);
            Cell(g, "Mech", Palette.TextDim);
            Cell(g, "Loadout", Palette.TextDim);
            Cell(g, "Health", Palette.TextDim, true);
            Cell(g, "Status", Palette.TextDim);
            foreach (var m in Sim.Mechs)
            {
                var mech = m;
                var name = SmallButton($"{m.Name} · Lv{m.Level}", () => { _game.SelectMech(mech); _game.JumpTo(mech.X, mech.Y); }, "Select and jump to it");
                name.AddThemeColorOverride("font_color", m.Kind == MechKind.Battle ? Palette.BattleMech : Palette.WorkerMech);
                name.Alignment = HorizontalAlignment.Left;
                g.AddChild(name);
                string loadout = m.Kind == MechKind.Battle
                    ? Simulation.WeaponName(m.Weapon)
                    : m.Level >= 3 ? "Work Horse (half power)" : m.Level == 2 ? "Faster work and walking" : "Worker";
                Cell(g, loadout);
                float hp = m.Hp / Math.Max(1, m.MaxHp);
                Cell(g, $"{hp * 100:0}%", hp < 0.3f ? Palette.Bad : hp < 0.6f ? Palette.Warn : Palette.Good, true);
                Cell(g, m.Down ?? (m.Docked ? "In its bay" : m.Activity), m.Down != null ? Palette.Warn : Palette.TextDim);
            }
        });
    }

    // ------------------------------------------------------------------ power

    private void RefreshPowerDetail()
    {
        // Group each grid's buildings by type: what they draw and what they make right now.
        var sb = new StringBuilder();
        var grids = new List<(PowerNetwork net, SortedDictionary<string, (int n, float kw)> uses, SortedDictionary<string, (int n, float kw)> makes, int batteries)>();
        foreach (var net in Sim.Power.Networks)
        {
            var uses = new SortedDictionary<string, (int n, float kw)>();
            var makes = new SortedDictionary<string, (int n, float kw)>();
            int batteries = 0;
            foreach (var b in net.Members)
            {
                if (!b.Operational) continue;
                if (b.Def.IsBattery) batteries++;
                if (b.Def.PowerUse > 0)
                {
                    uses.TryGetValue(b.Def.Name, out var u);
                    uses[b.Def.Name] = (u.n + 1, u.kw + b.PowerDraw);
                }
                if (b.Def.IsGenerator)
                {
                    makes.TryGetValue(b.Def.Name, out var mk);
                    makes[b.Def.Name] = (mk.n + 1, mk.kw + b.PowerMade);
                }
            }
            if (uses.Count == 0 && makes.Count == 0 && batteries == 0) continue;
            grids.Add((net, uses, makes, batteries));
            sb.Append(net.Id).Append(':').Append(net.Generation.ToString("0")).Append('/').Append(net.Demand.ToString("0")).Append('/').Append(net.Stored.ToString("0"));
            foreach (var kv in uses) sb.Append(kv.Key).Append(kv.Value.n).Append(kv.Value.kw.ToString("0"));
            foreach (var kv in makes) sb.Append(kv.Key).Append(kv.Value.n).Append(kv.Value.kw.ToString("0"));
            sb.Append('|');
        }

        SetTable(sb.ToString(), () =>
        {
            if (grids.Count == 0) { Note("Nothing is connected to power yet."); return; }
            int k = 0;
            foreach (var (net, uses, makes, batteries) in grids)
            {
                k++;
                string title = grids.Count > 1 ? $"Grid {k}" : "Grid";
                Section($"{title}: makes {net.Generation:0} kW · uses {net.Demand:0} kW · supplied {net.Satisfaction * 100:0}%");
                var cols = new HBoxContainer();
                cols.AddThemeConstantOverride("separation", 24);
                _detailTable.AddChild(cols);
                cols.AddChild(PowerColumn("Uses", uses, Palette.Bad));
                cols.AddChild(PowerColumn("Makes", makes, Palette.Good));
                string battery = net.StorageCapacity > 0
                    ? $"Batteries: {batteries} · {net.Stored / 1000f:0.#} / {net.StorageCapacity / 1000f:0.#} MJ · {net.Stored / net.StorageCapacity * 100:0}% charged"
                    : "No batteries on this grid.";
                Note(battery);
            }
            Note("Right now, in kW. Burners only light up when other sources can't cover demand and battery charging.");
        });
    }

    private static Control PowerColumn(string title, SortedDictionary<string, (int n, float kw)> rows, Color accent)
    {
        var g = new GridContainer { Columns = 3 };
        g.AddThemeConstantOverride("h_separation", 10);
        g.AddThemeConstantOverride("v_separation", 2);
        g.AddChild(Ui.Label(title, Ui.SmallFont, accent));
        g.AddChild(Ui.Label("", Ui.SmallFont));
        g.AddChild(Ui.Label("kW", Ui.SmallFont, Palette.TextDim));
        if (rows.Count == 0) { g.AddChild(Ui.Label("nothing", Ui.SmallFont, Palette.TextDim)); g.AddChild(new Control()); g.AddChild(new Control()); }
        foreach (var kv in rows)
        {
            g.AddChild(Ui.Label(kv.Key, Ui.SmallFont));
            g.AddChild(Ui.Label($"x{kv.Value.n}", Ui.SmallFont, Palette.TextDim));
            var kw = Ui.Label($"{kv.Value.kw:0}", Ui.SmallFont);
            kw.HorizontalAlignment = HorizontalAlignment.Right;
            g.AddChild(kw);
        }
        return g;
    }

    // ------------------------------------------------------------------ pollution

    private void RefreshPollutionDetail()
    {
        var sources = new List<int>();
        for (int t = 0; t < BuildingDefs.TypeCount; t++)
        {
            bool any = false;
            foreach (int d in HistoryRows) if (Sim.PollutionMade[d, t] > 0.05) any = true;
            if (any) sources.Add(t);
        }
        var sb = new StringBuilder();
        sb.Append(Sim.Pollution.ToString("0"));
        foreach (int t in sources) foreach (int d in HistoryRows) sb.Append(Sim.PollutionMade[d, t].ToString("0")).Append(',');
        foreach (int d in HistoryRows) sb.Append(Sim.PollutionAbsorbed[d].ToString("0")).Append(',');

        SetTable(sb.ToString(), () =>
        {
            Section($"Level {Sim.Pollution:0} · adds about {Sim.Pollution / 40f:0.#} aliens to each raid");
            var g = Grid(4);
            Cell(g, "");
            foreach (int d in HistoryRows) Cell(g, DayExists(d) ? DayName(d) : "—", Palette.TextDim, true);
            if (sources.Count == 0) { Cell(g, "Nothing has polluted yet", Palette.TextDim); for (int i = 0; i < 3; i++) Cell(g, ""); }
            foreach (int t in sources)
            {
                int count = 0;
                foreach (var b in Sim.Buildings) if (b != null && b.Operational && (int)b.Type == t) count++;
                Cell(g, $"{BuildingDefs.Get((BType)t).Name} x{count}");
                foreach (int d in HistoryRows) Cell(g, DayExists(d) ? $"+{Sim.PollutionMade[d, t]:0}" : "", Palette.Warn, true);
            }
            Cell(g, "Absorbed by the planet");
            foreach (int d in HistoryRows) Cell(g, DayExists(d) ? $"-{Sim.PollutionAbsorbed[d]:0}" : "", Palette.Good, true);
            Cell(g, "Scrubbers", Palette.TextDim);
            foreach (int d in HistoryRows) Cell(g, "—", Palette.TextDim, true);
            Cell(g, "Net");
            foreach (int d in HistoryRows)
            {
                double net = Math.Round(Sim.PollutionMadeOn(d) - Sim.PollutionAbsorbed[d]);
                if (!DayExists(d)) { Cell(g, ""); continue; }
                Cell(g, $"{(net >= 0 ? "+" : "")}{net:0}", net > 0 ? Palette.Warn : Palette.Good, true);
            }
            Note("The planet slowly absorbs pollution on its own (faster the higher it is). Air scrubbers come with tier 2 research. *Today so far.");
        });
    }

    // ================================================================== warehouse storage (Song of Syx style)

    private PanelContainer _limits;
    private Building _limitsTarget;
    private Label _limitsTitle, _limitsFree;
    private VBoxContainer _limitsRows;
    private OptionButton _limitsAdd;
    private readonly List<Res> _limitsAddItems = new();
    private readonly Dictionary<Res, (SpinBox spin, Label stored)> _limitSpins = new();
    private string _limitsKey;
    private bool _limitsSyncing;

    /// <summary>Every item a warehouse can hold, in the stockpile column's order.</summary>
    private static IEnumerable<Res> StorableItems()
    {
        foreach (var (_, items) in ResGroups)
            foreach (var r in items)
                if (r != Res.Water) yield return r;
    }

    private void BuildLimitsWindow()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(520, 0) };
        v.AddThemeConstantOverride("separation", 6);
        _limitsTitle = Ui.Label("", Ui.TitleFont, Palette.Accent);
        v.AddChild(_limitsTitle);
        var help = Ui.Label("A new warehouse takes nothing. Add the items it should hold and give each a share of its space; the shares can't add up to more than it holds. " +
                            "Warehouse workers and haulers only bring an item here while its share has room.",
            Ui.SmallFont, Palette.TextDim);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.CustomMinimumSize = new Vector2(500, 0);
        v.AddChild(help);
        _limitsFree = Ui.Label("", Ui.FontSize);
        v.AddChild(_limitsFree);

        var add = new HBoxContainer();
        add.AddThemeConstantOverride("separation", 6);
        _limitsAdd = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(220, 0) };
        _limitsAdd.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
        add.AddChild(_limitsAdd);
        add.AddChild(SmallButton("Add item", AddLimitItem, "Store this item here, with up to 100 of the free space (change it below)"));
        add.AddChild(SmallButton("Share evenly", () =>
        {
            if (_limitsTarget == null) return;
            var have = new List<Res>();
            foreach (var r in StorableItems()) if (_limitsTarget.Limit[(int)r] > 0) have.Add(r);
            Sim.AllocateEvenly(_limitsTarget, have);
            SyncLimits();
        }, "Split all the space evenly between the items already here"));
        add.AddChild(SmallButton("Remove all", () =>
        {
            if (_limitsTarget == null) return;
            foreach (var r in StorableItems()) Sim.SetLimit(_limitsTarget, r, 0);
            SyncLimits();
        }, "Take every item off this warehouse (what's stored stays until it's used)"));
        v.AddChild(add);

        _limitsRows = new VBoxContainer();
        _limitsRows.AddThemeConstantOverride("separation", 3);
        v.AddChild(_limitsRows);
        v.AddChild(Ui.Button("Close", CloseLimits));
        _limits = CenterPanel(v);
    }

    private void AddLimitItem()
    {
        var b = _limitsTarget;
        int idx = _limitsAdd.Selected;
        if (b == null || idx < 0 || idx >= _limitsAddItems.Count) return;
        int free = Sim.UnallocatedSpace(b);
        if (free <= 0) { Toast("No free space left: lower another item's share first.", true); return; }
        Sim.SetLimit(b, _limitsAddItems[idx], Math.Min(100, free));
        SyncLimits();
    }

    public void OpenLimits(Building b)
    {
        _limitsTarget = b;
        _limitsKey = null;
        _limits.Visible = true;
        SyncLimits();
    }

    private void CloseLimits()
    {
        _limits.Visible = false;
        _limitsTarget = null;
        _game.GetViewport().GuiReleaseFocus();
    }

    /// <summary>Rebuilds the rows when the set of items changes; otherwise just updates the numbers.</summary>
    private void SyncLimits()
    {
        var b = _limitsTarget;
        if (b == null) return;
        _limitsSyncing = true;
        var key = new System.Text.StringBuilder();
        foreach (var r in StorableItems()) if (b.Limit[(int)r] > 0) key.Append((int)r).Append(',');
        if (key.ToString() != _limitsKey)
        {
            _limitsKey = key.ToString();
            foreach (var child in _limitsRows.GetChildren()) child.QueueFree();
            _limitSpins.Clear();
            _limitsAdd.Clear();
            _limitsAddItems.Clear();
            foreach (var r in StorableItems())
            {
                if (b.Limit[(int)r] <= 0)
                {
                    _limitsAdd.AddItem(ResInfo.Name(r));
                    _limitsAddItems.Add(r);
                    continue;
                }
                var res = r;
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 6);
                row.AddChild(Icon(r, 16));
                var name = Ui.Label(ResInfo.Name(r), Ui.SmallFont);
                name.CustomMinimumSize = new Vector2(150, 0);
                row.AddChild(name);
                var stored = Ui.Label("", Ui.SmallFont, Palette.TextDim);
                stored.CustomMinimumSize = new Vector2(90, 0);
                row.AddChild(stored);
                var spin = new SpinBox { MinValue = 0, Step = 10, Rounded = true, CustomMinimumSize = new Vector2(110, 0), SelectAllOnFocus = true };
                spin.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
                spin.ValueChanged += val =>
                {
                    if (_limitsTarget == null || _limitsSyncing) return;
                    // 0 would drop the row mid-edit; keep at least 10 until Remove is pressed.
                    Sim.SetLimit(_limitsTarget, res, Math.Max(10, (int)val));
                    Callable.From(SyncLimits).CallDeferred();
                };
                row.AddChild(spin);
                row.AddChild(SmallButton("Remove", () => { Sim.SetLimit(_limitsTarget, res, 0); SyncLimits(); }, "Stop storing this item here"));
                _limitsRows.AddChild(row);
                _limitSpins[r] = (spin, stored);
            }
            if (_limitSpins.Count == 0)
                _limitsRows.AddChild(Ui.Label("Takes nothing yet. Pick an item above and press Add item.", Ui.SmallFont, Palette.Warn));
            _limitsAdd.Disabled = _limitsAddItems.Count == 0;
        }
        int free = Sim.UnallocatedSpace(b);
        Ui.Set(_limitsTitle, $"{b.Def.Name} · storage");
        Ui.Set(_limitsFree, $"Allocated {Sim.AllocatedSpace(b)} of {b.Capacity} · {free} free to share out");
        foreach (var (r, (spin, stored)) in _limitSpins)
        {
            int lim = b.Limit[(int)r];
            spin.MaxValue = lim + free;
            if ((int)spin.Value != lim) spin.SetValueNoSignal(lim);
            Ui.Set(stored, $"{b.Store.Whole(r)} stored");
        }
        _limitsSyncing = false;
    }


    private void RefreshLimits()
    {
        if (!_limits.Visible) return;
        if (_limitsTarget == null || !_limitsTarget.Alive) { CloseLimits(); return; }
        // Keep the boxes honest if the shares changed elsewhere (but not while one is being typed in).
        if (_game.GetViewport().GuiGetFocusOwner() is not LineEdit) SyncLimits();
    }

    /// <summary>One line for the warehouse's info panel.</summary>
    private string LimitSummary(Building b)
    {
        if (b.Def.TakeOnly) return "Landing supplies: take only. Earth's payouts land here.";
        int items = 0;
        foreach (var r in StorableItems()) if (b.Limit[(int)r] > 0) items++;
        return items == 0 ? "Takes nothing yet: open Storage to add items."
            : $"Holds {items} item{(items == 1 ? "" : "s")} · {Sim.AllocatedSpace(b)}/{b.Capacity} space allocated";
    }

    /// <summary>Dev flag: open one of these windows for a screenshot.</summary>
    public void DevOpenStat(string which)
    {
        switch (which)
        {
            case "colonists": ToggleDetail(Detail.Colonists, _popButton); break;
            case "mechs": ToggleDetail(Detail.Mechs, _mechButton); break;
            case "power": ToggleDetail(Detail.Power, _powerStat); break;
            case "pollution": ToggleDetail(Detail.Pollution, _pollutionStat); break;
            case "limits":
                foreach (var b in Sim.Buildings) if (b != null && b.Def.IsWarehouse && !b.Def.TakeOnly) { OpenLimits(b); break; }
                break;
            default:
                if (which.StartsWith("res:") && Enum.TryParse<Res>(which[4..], true, out var r)) ToggleResWindow(r);
                break;
        }
    }
}
