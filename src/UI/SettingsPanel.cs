using System;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Options screen, shared by the title screen and the pause menu. Changes apply and save at once.</summary>
public partial class SettingsPanel : PanelContainer
{
    public event Action Closed;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        var s = GameSettings.Current;
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(480, 0) };
        v.AddThemeConstantOverride("separation", 10);
        AddChild(v);

        var head = new HBoxContainer();
        var title = Ui.Label("Settings", Ui.TitleFont, Palette.Accent);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(Ui.Button("Back", Close, "Back (Esc)"));
        v.AddChild(head);

        v.AddChild(Section("DISPLAY"));
        v.AddChild(Toggle("Fullscreen", "Fill the screen instead of a window.", s.Fullscreen, on => s.Fullscreen = on));
        v.AddChild(Toggle("VSync", "Match the monitor's refresh rate. Turn off for uncapped frames.", s.VSync, on => s.VSync = on));
        v.AddChild(Slider("Interface scale", "Makes menus, text and the map bigger or smaller. Useful on large or high-DPI screens.",
            0.75f, 1.5f, 0.05f, s.UiScale, x => s.UiScale = x, x => $"{Math.Round(x * 100)}%"));

        v.AddChild(Section("GAME"));
        v.AddChild(Toggle("Autosave every dawn", "Saves at the start of each new day into three rotating autosave slots.", s.Autosave, on => s.Autosave = on));
        v.AddChild(Toggle("Edge scrolling", "Pan the map by pushing the mouse against the screen edge.", s.EdgePan, on => s.EdgePan = on));

        v.AddChild(Section("AUDIO"));
        v.AddChild(Slider("Master volume", "There are no sounds in the prototype yet; this is ready for them.",
            0f, 1f, 0.05f, s.MasterVolume, x => s.MasterVolume = x, x => $"{Math.Round(x * 100)}%"));

        var keys = Ui.Label("Quick save: F5 · Quick load: F9 · Pause menu: Esc", Ui.SmallFont, Palette.TextDim);
        v.AddChild(keys);
        Visible = false;
    }

    public void Open() => Visible = true;

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    private static Label Section(string text)
    {
        var l = Ui.Label(text, Ui.SmallFont, Palette.Accent);
        l.CustomMinimumSize = new Vector2(0, 22);
        l.VerticalAlignment = VerticalAlignment.Bottom;
        return l;
    }

    private void Changed()
    {
        GameSettings.Current.Apply(GetWindow());
        GameSettings.Current.Save();
    }

    private Control Toggle(string label, string tip, bool value, Action<bool> set)
    {
        var c = new CheckButton { Text = label, ButtonPressed = value, TooltipText = tip, FocusMode = FocusModeEnum.None };
        c.Toggled += on => { set(on); Changed(); };
        return c;
    }

    private Control Slider(string label, string tip, float min, float max, float step, float value, Action<float> set, Func<float, string> fmt)
    {
        var row = new HBoxContainer { TooltipText = tip };
        row.AddThemeConstantOverride("separation", 10);
        var l = Ui.Label(label);
        l.CustomMinimumSize = new Vector2(150, 0);
        row.AddChild(l);
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = step, Value = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = tip, FocusMode = FocusModeEnum.None,
        };
        var shown = Ui.Label(fmt(value), Ui.FontSize, Palette.TextDim);
        shown.CustomMinimumSize = new Vector2(56, 0);
        shown.HorizontalAlignment = HorizontalAlignment.Right;
        slider.ValueChanged += x => Ui.Set(shown, fmt((float)x));
        // Apply when the drag ends, so the interface doesn't rescale under the mouse mid-drag.
        slider.DragEnded += _ => { set((float)slider.Value); Changed(); };
        row.AddChild(slider);
        row.AddChild(shown);
        return row;
    }
}
