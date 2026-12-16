using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// The Load Game and Save Game lists, used by the title screen and the pause
/// menu. Every row can be deleted (after a confirm). In Save mode, a name box
/// at the top writes a new save; clicking a row fills the box to overwrite it.
/// </summary>
public partial class SaveLoadPanel : PanelContainer
{
    public enum PanelMode { Load, Save }

    /// <summary>A save was read successfully and should be started.</summary>
    public event Action<Simulation, SaveInfo> Loaded;
    public event Action Closed;

    private PanelMode _mode;
    private Func<Simulation> _current;          // Save mode: the game to save
    private Func<string, SaveInfo> _save;       // Save mode: writes the game under a name
    private Node _modalParent;
    private VBoxContainer _rows;
    private LineEdit _name;
    private Label _title, _status;
    private Button _saveButton;
    private HBoxContainer _nameRow;

    /// <param name="modalParent">Where confirm boxes go (a full-screen control).</param>
    public void Init(Node modalParent, Func<Simulation> current = null, Func<string, SaveInfo> save = null)
    {
        _modalParent = modalParent;
        _current = current;
        _save = save;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(640, 0) };
        v.AddThemeConstantOverride("separation", 8);
        AddChild(v);

        var head = new HBoxContainer();
        _title = Ui.Label("", Ui.TitleFont, Palette.Accent);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_title);
        head.AddChild(Ui.Button("Back", Close, "Back (Esc)"));
        v.AddChild(head);

        var nameRow = _nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 8);
        _name = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill, PlaceholderText = "Save name", MaxLength = 60 };
        _name.TextSubmitted += _ => SaveClicked();
        _name.TextChanged += _ => RefreshSaveButton();
        nameRow.AddChild(_name);
        _saveButton = Ui.Button("Save", SaveClicked);
        _saveButton.CustomMinimumSize = new Vector2(110, 0);
        nameRow.AddChild(_saveButton);
        v.AddChild(nameRow);

        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 380),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_rows);
        v.AddChild(scroll);

        _status = Ui.Label("", Ui.SmallFont, Palette.Warn);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_status);
        var where = Ui.Label("Saves folder: " + GameSettings.Saves.Folder, Ui.SmallFont, Palette.TextDim);
        where.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        v.AddChild(where);
        Visible = false;
    }

    public void Open(PanelMode mode)
    {
        _mode = mode;
        _title.Text = mode == PanelMode.Save ? "Save game" : "Load game";
        _nameRow.Visible = mode == PanelMode.Save;
        _status.Text = "";
        if (mode == PanelMode.Save)
        {
            var sim = _current?.Invoke();
            _name.Text = sim == null ? "" : $"{sim.Settings.Seed} - day {sim.Day.Day}";
        }
        Rebuild();
        Visible = true;
        if (mode == PanelMode.Save) { _name.GrabFocus(); _name.SelectAll(); }
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _name.ReleaseFocus();
        Closed?.Invoke();
    }

    private void Rebuild()
    {
        foreach (var c in _rows.GetChildren()) c.QueueFree();
        List<SaveInfo> saves = GameSettings.Saves.List();
        if (saves.Count == 0)
            _rows.AddChild(Ui.Label(_mode == PanelMode.Save ? "No saves yet. Type a name and press Save." : "No saves yet.", Ui.FontSize, Palette.TextDim));
        foreach (var s in saves) _rows.AddChild(Row(s));
        RefreshSaveButton();
    }

    private Control Row(SaveInfo s)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(Ui.Label(s.Name + (s.Autosave ? "  (autosave)" : ""), Ui.FontSize, s.Error != null ? Palette.Bad : (Color?)null));
        string detail = s.Error ?? $"Day {s.Day}, {s.Clock} · {s.Population} colonists · {s.Difficulty} · seed {s.Seed}" + (s.GameOver ? " · fallen" : "");
        text.AddChild(Ui.Label(detail, Ui.SmallFont, Palette.TextDim));
        row.AddChild(text);
        row.AddChild(Ui.Label(Ui.Ago(s.SavedUtc), Ui.SmallFont, Palette.TextDim));

        if (_mode == PanelMode.Load)
        {
            var load = Ui.Button("Load", () => LoadClicked(s));
            load.Disabled = s.Error != null;
            row.AddChild(load);
        }
        else
        {
            row.AddChild(Ui.Button("Overwrite", () => { _name.Text = s.Name; SaveClicked(); }, "Save over this one"));
        }
        var del = Ui.Button("Delete", () => Ui.Confirm(_modalParent, $"Delete \"{s.Name}\"? This can't be undone.", "Delete", () =>
        {
            try
            {
                GameSettings.Saves.Delete(s.Path);
                _status.Text = $"Deleted \"{s.Name}\".";
            }
            catch (Exception e) { _status.Text = "Couldn't delete: " + e.Message; }
            Rebuild();
        }, danger: true));
        del.AddThemeColorOverride("font_color", Palette.Bad.Lerp(Ui.Text, 0.35f));
        row.AddChild(del);

        var panel = Ui.Panel(row);
        return panel;
    }

    private void RefreshSaveButton()
    {
        if (_saveButton == null) return;
        bool exists = GameSettings.Saves.Exists(_name.Text);
        _saveButton.Text = exists ? "Overwrite" : "Save";
        _saveButton.Disabled = string.IsNullOrWhiteSpace(_name.Text);
    }

    private void SaveClicked()
    {
        if (_mode != PanelMode.Save || string.IsNullOrWhiteSpace(_name.Text)) return;
        string name = _name.Text.Trim();
        if (GameSettings.Saves.Exists(name))
            Ui.Confirm(_modalParent, $"Overwrite \"{name}\"?", "Overwrite", () => DoSave(name));
        else DoSave(name);
    }

    private void DoSave(string name)
    {
        if (_save == null) return;
        try
        {
            var info = _save(name);
            Rebuild();
            _status.Text = $"Saved \"{info.Name}\".";
        }
        catch (Exception e)
        {
            _status.Text = "Save failed: " + e.Message;
        }
    }

    private void LoadClicked(SaveInfo s)
    {
        void Go()
        {
            try
            {
                var (sim, info) = GameSettings.Saves.Load(s.Path);
                Visible = false;
                Loaded?.Invoke(sim, info);
            }
            catch (Exception e)
            {
                _status.Text = $"Couldn't load \"{s.Name}\": {SaveGames.Friendly(e)}";
            }
        }
        // From inside a game, loading throws away anything unsaved.
        if (_current?.Invoke() != null)
            Ui.Confirm(_modalParent, $"Load \"{s.Name}\"? Anything you haven't saved in this game will be lost.", "Load", Go);
        else Go();
    }

    /// <summary>Dev flag: press Delete on the first row to show the confirm box.</summary>
    public void DevPressFirstDelete()
    {
        foreach (var row in _rows.GetChildren())
            foreach (var b in row.FindChildren("*", "Button", true, false))
                if (b is Button { Text: "Delete" } del) { del.EmitSignal(BaseButton.SignalName.Pressed); return; }
    }
}
