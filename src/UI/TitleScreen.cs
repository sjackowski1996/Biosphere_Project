using System;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// First screen when the game starts: Continue, New Game, Load Game, Settings, Quit.
/// The backdrop is a real generated Biosphere, dimmed.
/// </summary>
public partial class TitleScreen : Control
{
    public event Action NewGameRequested;
    public event Action<Simulation, SaveInfo> LoadRequested;

    private VBoxContainer _menu;
    private Button _continue;
    private Label _continueInfo, _status;
    private SaveLoadPanel _load;
    private SettingsPanel _settings;
    private SaveInfo _latest;

    public override void _Ready()
    {
        Theme = Ui.Theme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var bg = new ColorRect { Color = new Color(0.03f, 0.04f, 0.05f) };
        AddChild(bg);
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var map = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.Nearest,
            Modulate = new Color(0.55f, 0.55f, 0.58f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(map);
        map.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        try
        {
            var backdrop = MapGenerator.Generate(new MapSettings { Seed = "suits", MapSize = 192 });
            map.Texture = ImageTexture.CreateFromImage(MapImage.Build(backdrop, markers: true));
        }
        catch (Exception) { /* a plain background is fine */ }
        var shade = new ColorRect { Color = new Color(0.02f, 0.03f, 0.04f, 0.62f), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // Menu column on the left, like a dossier over the map.
        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.AddThemeConstantOverride("margin_left", 90);
        margin.AddThemeConstantOverride("margin_top", 110);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        margin.OffsetRight = 560;

        _menu = new VBoxContainer();
        _menu.AddThemeConstantOverride("separation", 10);
        margin.AddChild(_menu);
        _menu.AddChild(Ui.Label("THE BIOSPHERE PROJECT", 44, Palette.Accent));
        _menu.AddChild(Ui.Label("Hold the dome. Feed the contract. Reach the next Biosphere.", Ui.FontSize, Palette.TextDim));
        _menu.AddChild(new Control { CustomMinimumSize = new Vector2(0, 30) });

        _continue = MenuButton("Continue", ContinueClicked);
        _menu.AddChild(_continue);
        _continueInfo = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        _menu.AddChild(_continueInfo);
        _menu.AddChild(MenuButton("New Game", () => NewGameRequested?.Invoke()));
        _menu.AddChild(MenuButton("Load Game", () => ShowPanel(_load, () => _load.Open(SaveLoadPanel.PanelMode.Load))));
        _menu.AddChild(MenuButton("Settings", () => ShowPanel(_settings, _settings.Open)));
        _menu.AddChild(MenuButton("Quit", () => GetTree().Quit()));
        _status = Ui.Label("", Ui.SmallFont, Palette.Bad);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(380, 0);
        _menu.AddChild(_status);

        var version = Ui.Label("Prototype build · placeholder art", Ui.SmallFont, Palette.TextDim);
        AddChild(version);
        version.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        version.GrowHorizontal = GrowDirection.Begin;
        version.GrowVertical = GrowDirection.Begin;
        version.OffsetRight = -16;
        version.OffsetBottom = -12;

        // Sub-panels sit centred over the right side of the screen.
        _load = new SaveLoadPanel();
        _load.Init(this);
        _load.Loaded += (sim, info) => LoadRequested?.Invoke(sim, info);
        _load.Closed += BackToMenu;
        AddCentered(_load);
        _settings = new SettingsPanel();
        _settings.Closed += BackToMenu;
        AddCentered(_settings);

        RefreshContinue();
    }

    private void AddCentered(Control panel)
    {
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        center.OffsetLeft = 480;
        center.AddChild(panel);
    }

    private static Button MenuButton(string text, Action onPressed)
    {
        var b = Ui.Button(text, onPressed);
        b.CustomMinimumSize = new Vector2(320, 46);
        b.AddThemeFontSizeOverride("font_size", 22);
        b.Alignment = HorizontalAlignment.Left;
        return b;
    }

    private void ShowPanel(Control panel, Action open)
    {
        _load.Visible = false;
        _settings.Visible = false;
        open();
    }

    private void BackToMenu() => RefreshContinue();

    private void RefreshContinue()
    {
        _latest = GameSettings.Saves.Latest();
        _continue.Disabled = _latest == null;
        _continueInfo.Text = _latest == null
            ? "No saves yet."
            : $"{_latest.Name} · day {_latest.Day} · {_latest.Population} colonists · {Ui.Ago(_latest.SavedUtc)}";
    }

    private void ContinueClicked()
    {
        if (_latest == null) return;
        try
        {
            var (sim, info) = GameSettings.Saves.Load(_latest.Path);
            LoadRequested?.Invoke(sim, info);
        }
        catch (Exception e)
        {
            _status.Text = $"Couldn't load \"{_latest.Name}\": {SaveGames.Friendly(e)}";
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            if (_load.Visible) _load.Close();
            else if (_settings.Visible) _settings.Close();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Dev flag: open a sub-panel for screenshots.</summary>
    public void DevOpen(string which)
    {
        if (which == "load") ShowPanel(_load, () => _load.Open(SaveLoadPanel.PanelMode.Load));
        else if (which == "settings") ShowPanel(_settings, _settings.Open);
        else if (which == "delete")
        {
            ShowPanel(_load, () => _load.Open(SaveLoadPanel.PanelMode.Load));
            _load.DevPressFirstDelete();
        }
    }
}
