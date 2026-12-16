using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// Shared theme and small widget helpers. All UI is built in code from these,
/// so the look stays consistent and can be restyled in one place.
/// </summary>
public static class Ui
{
    public const int FontSize = 15;
    public const int SmallFont = 13;
    public const int TitleFont = 20;

    public static readonly Color PanelBg = new(0.07f, 0.08f, 0.09f, 0.93f);
    public static readonly Color PanelBorder = new(0.25f, 0.28f, 0.30f);
    public static readonly Color ButtonBg = new(0.15f, 0.17f, 0.19f);
    public static readonly Color ButtonHover = new(0.22f, 0.25f, 0.28f);
    public static readonly Color ButtonPressed = new(0.38f, 0.27f, 0.10f);
    public static readonly Color Text = new(0.90f, 0.91f, 0.90f);

    private static Theme _theme;

    public static Theme Theme => _theme ??= BuildTheme();

    private static StyleBoxFlat Box(Color bg, Color border, int borderWidth = 1, int radius = 3, int pad = 6)
    {
        var s = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = pad,
            ContentMarginRight = pad,
            ContentMarginTop = pad * 0.66f,
            ContentMarginBottom = pad * 0.66f,
        };
        s.SetBorderWidthAll(borderWidth);
        return s;
    }

    private static Theme BuildTheme()
    {
        var t = new Theme { DefaultFontSize = FontSize };
        t.SetStylebox("panel", "PanelContainer", Box(PanelBg, PanelBorder, 1, 4, 10));
        t.SetStylebox("panel", "Panel", Box(PanelBg, PanelBorder, 1, 4, 10));

        t.SetStylebox("normal", "Button", Box(ButtonBg, PanelBorder));
        t.SetStylebox("hover", "Button", Box(ButtonHover, Palette.Accent.Darkened(0.3f)));
        t.SetStylebox("pressed", "Button", Box(ButtonPressed, Palette.Accent));
        t.SetStylebox("hover_pressed", "Button", Box(ButtonPressed, Palette.Accent));
        t.SetStylebox("disabled", "Button", Box(new Color(0.10f, 0.11f, 0.12f), new Color(0.18f, 0.19f, 0.2f)));
        t.SetStylebox("focus", "Button", new StyleBoxEmpty());
        t.SetColor("font_color", "Button", Text);
        t.SetColor("font_hover_color", "Button", Colors.White);
        t.SetColor("font_pressed_color", "Button", Palette.Accent);
        t.SetColor("font_hover_pressed_color", "Button", Palette.Accent);
        t.SetColor("font_disabled_color", "Button", new Color(0.45f, 0.46f, 0.47f));

        t.SetColor("font_color", "Label", Text);
        t.SetStylebox("normal", "LineEdit", Box(new Color(0.04f, 0.05f, 0.05f), PanelBorder));
        t.SetStylebox("focus", "LineEdit", Box(new Color(0.04f, 0.05f, 0.05f), Palette.Accent));

        t.SetStylebox("background", "ProgressBar", Box(new Color(0.03f, 0.03f, 0.03f), new Color(0.2f, 0.2f, 0.2f), 1, 2, 0));
        t.SetStylebox("fill", "ProgressBar", Box(Palette.Good, Palette.Good, 0, 2, 0));

        t.SetStylebox("slider", "HSlider", Box(new Color(0.03f, 0.03f, 0.03f), PanelBorder, 1, 2, 2));
        t.SetStylebox("grabber_area", "HSlider", Box(Palette.Accent.Darkened(0.35f), Palette.Accent.Darkened(0.35f), 0, 2, 2));
        t.SetStylebox("grabber_area_highlight", "HSlider", Box(Palette.Accent.Darkened(0.2f), Palette.Accent.Darkened(0.2f), 0, 2, 2));

        t.SetStylebox("panel", "TooltipPanel", Box(new Color(0.05f, 0.05f, 0.06f, 0.97f), Palette.Accent.Darkened(0.4f), 1, 3, 8));
        t.SetColor("font_color", "TooltipLabel", Text);
        t.SetFontSize("font_size", "TooltipLabel", SmallFont);
        return t;
    }

    public static Label Label(string text, int size = FontSize, Color? color = null)
    {
        var l = new Label { Text = text };
        if (size != FontSize) l.AddThemeFontSizeOverride("font_size", size);
        if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        return l;
    }

    public static Button Button(string text, System.Action onPressed, string tooltip = null)
    {
        var b = new Button { Text = text, TooltipText = tooltip ?? "", FocusMode = Control.FocusModeEnum.None };
        if (onPressed != null) b.Pressed += onPressed;
        return b;
    }

    public static PanelContainer Panel(Control content)
    {
        var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        p.AddChild(content);
        return p;
    }

    public static ProgressBar Bar(Color fill, float minWidth = 120)
    {
        var bar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.001,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(minWidth, 10),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        var s = new StyleBoxFlat { BgColor = fill };
        s.SetCornerRadiusAll(2);
        bar.AddThemeStyleboxOverride("fill", s);
        return bar;
    }

    /// <summary>Sets label text only if it changed, which avoids needless relayout.</summary>
    public static void Set(Label l, string text)
    {
        if (l.Text != text) l.Text = text;
    }

    public static void SetColor(Label l, Color c) => l.AddThemeColorOverride("font_color", c);

    public static ColorRect Swatch(Color c, int size = 10) =>
        new() { Color = c, CustomMinimumSize = new Vector2(size, size), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };

    /// <summary>A modal yes/cancel box over everything in <paramref name="parent"/>. Frees itself when answered.</summary>
    public static Control Confirm(Node parent, string text, string yesText, System.Action onYes, bool danger = false)
    {
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        parent.AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer();
        dim.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(380, 0) };
        v.AddThemeConstantOverride("separation", 12);
        var label = Label(text);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(label);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(Button("Cancel", () => dim.QueueFree()));
        var yes = Button(yesText, () => { dim.QueueFree(); onYes?.Invoke(); });
        if (danger) yes.AddThemeColorOverride("font_color", Palette.Bad);
        row.AddChild(yes);
        v.AddChild(row);
        center.AddChild(Panel(v));
        return dim;
    }

    /// <summary>"2 min ago", "yesterday 14:05", or a date, for save lists.</summary>
    public static string Ago(System.DateTime utc)
    {
        var local = utc.ToLocalTime();
        var span = System.DateTime.Now - local;
        if (span.TotalSeconds < 60) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (local.Date == System.DateTime.Today) return $"today {local:HH:mm}";
        if (local.Date == System.DateTime.Today.AddDays(-1)) return $"yesterday {local:HH:mm}";
        return local.ToString("yyyy-MM-dd HH:mm");
    }
}
