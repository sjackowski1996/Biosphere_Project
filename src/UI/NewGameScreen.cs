using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// "New Biosphere" screen: seed, presets, Factorio-style sliders, a live map
/// preview and a shareable map exchange string.
/// </summary>
public partial class NewGameScreen : Control
{
    public event Action<MapSettings> StartRequested;
    public event Action BackRequested;

    private MapSettings _settings;
    private LineEdit _seed;
    private OptionButton _preset;
    private readonly List<(MapSettings.SliderDef def, HSlider slider, Label value)> _rows = new();
    private TextureRect _preview;
    private Label _stats, _status;
    private LineEdit _exchange;
    private bool _refreshing;
    private float _regenTimer = -1;

    public void Init(MapSettings initial)
    {
        _settings = initial?.Clone() ?? MapSettings.FromPreset(Difficulty.Standard, RandomSeed());
    }

    public override void _Ready()
    {
        _settings ??= MapSettings.FromPreset(Difficulty.Standard, RandomSeed());
        Theme = Ui.Theme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var bg = new ColorRect { Color = new Color(0.04f, 0.05f, 0.06f) };
        AddChild(bg);
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 24);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 20);
        margin.AddChild(columns);

        columns.AddChild(BuildSettingsColumn());
        columns.AddChild(BuildPreviewColumn());

        RefreshControls();
        Regenerate();
    }

    private Control BuildSettingsColumn()
    {
        var col = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        col.AddThemeConstantOverride("separation", 10);
        col.AddChild(Ui.Label("THE BIOSPHERE PROJECT", 28, Palette.Accent));
        col.AddChild(Ui.Label("New Biosphere: tune the world, then land.", Ui.FontSize, Palette.TextDim));

        var presetRow = new HBoxContainer();
        var presetLabel = Ui.Label("Preset");
        presetLabel.CustomMinimumSize = new Vector2(90, 0);
        presetRow.AddChild(presetLabel);
        _preset = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        foreach (string n in MapSettings.PresetNames) _preset.AddItem(n);
        _preset.TooltipText = "Starting difficulty. Sets weak spots, grace days, raid size and starting resources, and resets the sliders.";
        _preset.ItemSelected += idx =>
        {
            if (_refreshing) return;
            _settings = MapSettings.FromPreset((Difficulty)(int)idx, _settings.Seed);
            RefreshControls();
            QueueRegen();
        };
        presetRow.AddChild(_preset);
        col.AddChild(presetRow);

        var seedRow = new HBoxContainer();
        var seedLabel = Ui.Label("Seed");
        seedLabel.CustomMinimumSize = new Vector2(90, 0);
        seedRow.AddChild(seedLabel);
        _seed = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill, PlaceholderText = "Any text or number" };
        _seed.TextChanged += text =>
        {
            if (_refreshing) return;
            _settings.Seed = text;
            QueueRegen();
        };
        seedRow.AddChild(_seed);
        seedRow.AddChild(Ui.Button("Random", () =>
        {
            _settings.Seed = RandomSeed();
            RefreshControls();
            QueueRegen();
        }, "Roll a new random seed"));
        col.AddChild(seedRow);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var panel = Ui.Panel(scroll);
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(list);

        string group = null;
        GridContainer grid = null;
        foreach (var def in MapSettings.SliderDefs)
        {
            if (def.Group != group)
            {
                group = def.Group;
                var header = Ui.Label(group.ToUpperInvariant(), Ui.SmallFont, Palette.Accent);
                header.CustomMinimumSize = new Vector2(0, 26);
                header.VerticalAlignment = VerticalAlignment.Bottom;
                list.AddChild(header);
                grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
                grid.AddThemeConstantOverride("h_separation", 12);
                list.AddChild(grid);
            }
            var label = Ui.Label(def.Label, Ui.SmallFont);
            label.CustomMinimumSize = new Vector2(190, 0);
            label.TooltipText = def.Tooltip;
            label.MouseFilter = MouseFilterEnum.Pass;
            var slider = new HSlider
            {
                MinValue = def.Min, MaxValue = def.Max, Step = def.Step,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
                TooltipText = def.Tooltip, FocusMode = FocusModeEnum.None,
            };
            var value = Ui.Label("", Ui.SmallFont, Palette.TextDim);
            value.CustomMinimumSize = new Vector2(84, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            var captured = def;
            slider.ValueChanged += v =>
            {
                Ui.Set(value, captured.Format((float)v));
                if (_refreshing) return;
                captured.Set(_settings, (float)v);
                QueueRegen();
            };
            grid!.AddChild(label);
            grid.AddChild(slider);
            grid.AddChild(value);
            _rows.Add((def, slider, value));
        }
        col.AddChild(panel);
        return col;
    }

    private Control BuildPreviewColumn()
    {
        var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 10);

        _preview = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextureFilter = TextureFilterEnum.Nearest,
        };
        var previewPanel = Ui.Panel(_preview);
        previewPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(previewPanel);

        var legend = new HFlowContainer();
        legend.AddThemeConstantOverride("h_separation", 14);
        void Key(Color c, string text)
        {
            var row = new HBoxContainer();
            row.AddChild(Ui.Swatch(c, 12));
            row.AddChild(Ui.Label(text, Ui.SmallFont));
            legend.AddChild(row);
        }
        Key(Palette.Shield, "Shield");
        Key(Palette.WeakSpot, "Weak spot");
        Key(Palette.Hive, "Hive");
        Key(Palette.Stone, "Stone");
        Key(Palette.Iron, "Iron");
        Key(Palette.Copper, "Copper");
        Key(Palette.Xeno, "Xeno-crystal");
        Key(Palette.Resin, "Bio-resin");
        Key(Palette.Water, "Water");
        Key(Palette.Fertile, "Fertile soil");
        Key(Palette.Rock, "Rock");
        col.AddChild(legend);

        _stats = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        _stats.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_stats);

        var exRow = new HBoxContainer();
        exRow.AddChild(Ui.Label("Map string", Ui.SmallFont));
        _exchange = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Seed and every slider in one string. Share it so others get the same map." };
        exRow.AddChild(_exchange);
        exRow.AddChild(Ui.Button("Copy", () => DisplayServer.ClipboardSet(_exchange.Text), "Copy the map string"));
        exRow.AddChild(Ui.Button("Import", ImportExchange, "Load settings from the map string in the box (paste one first)"));
        col.AddChild(exRow);

        _status = Ui.Label("", Ui.SmallFont, Palette.Warn);
        col.AddChild(_status);

        var bottom = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        bottom.AddThemeConstantOverride("separation", 10);
        bottom.AddChild(Ui.Button("Back", () => BackRequested?.Invoke(), "Back to the title screen (Esc)"));
        var start = Ui.Button("   Land in this Biosphere   ", () => StartRequested?.Invoke(_settings.Clone()));
        start.AddThemeFontSizeOverride("font_size", Ui.TitleFont);
        start.AddThemeColorOverride("font_color", Palette.Accent);
        bottom.AddChild(start);
        col.AddChild(bottom);
        return col;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            BackRequested?.Invoke();
            GetViewport().SetInputAsHandled();
        }
    }

    private void ImportExchange()
    {
        if (MapSettings.TryParseExchangeString(_exchange.Text, out var s))
        {
            _settings = s;
            RefreshControls();
            QueueRegen();
            _status.Text = "Map string imported.";
        }
        else
        {
            _status.Text = "That doesn't look like a valid map string (they start with BIO1-).";
        }
    }

    private void RefreshControls()
    {
        _refreshing = true;
        _seed.Text = _settings.Seed;
        _preset.Selected = (int)_settings.Difficulty;
        foreach (var (def, slider, value) in _rows)
        {
            float v = def.Get(_settings);
            slider.Value = v;
            Ui.Set(value, def.Format(v));
        }
        _refreshing = false;
    }

    private void QueueRegen() => _regenTimer = 0.2f;

    public override void _Process(double delta)
    {
        if (_regenTimer < 0) return;
        _regenTimer -= (float)delta;
        if (_regenTimer < 0) Regenerate();
    }

    private void Regenerate()
    {
        var start = Time.GetTicksMsec();
        var map = MapGenerator.Generate(_settings);
        _preview.Texture = ImageTexture.CreateFromImage(MapImage.Build(map, markers: true));
        var deposits = MapGenerator.CountDepositsInDome(map);
        string Amount(Deposit d) => deposits.TryGetValue(d, out long v) ? $"{v / 1000.0:0.#}k" : "none";
        var rules = DifficultyRules.For(_settings.Difficulty);
        _stats.Text =
            $"Dome radius {map.DomeRadius:0} tiles · {map.WeakSpots.Count} weak spots · {map.Hives.Count} hives · " +
            (rules.Raids ? $"first raid on night {Math.Max(rules.GraceDays, 1)}" : "no raids") + "\n" +
            $"Inside the dome: stone {Amount(Deposit.Stone)}, iron {Amount(Deposit.Iron)}, copper {Amount(Deposit.Copper)}, " +
            $"xeno-crystal {Amount(Deposit.Xeno)}, bio-resin {Amount(Deposit.Resin)}, geothermal vent tiles {MapGenerator.CountVentTilesInDome(map)}" +
            $"  ·  generated in {Time.GetTicksMsec() - start} ms";
        _exchange.Text = _settings.ToExchangeString();
        _status.Text = "";
    }

    private static string RandomSeed() => ((uint)(Time.GetTicksUsec() * 2654435761UL ^ (ulong)DateTime.Now.Ticks)).ToString();
}
