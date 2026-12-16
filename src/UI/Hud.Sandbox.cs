using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>
/// The F12 developer sandbox panel. Only built when <see cref="DevSandbox.Available"/>
/// (running from the Godot editor), so exported builds never have it.
/// </summary>
public partial class Hud
{
    private PanelContainer _sandbox;
    private PanelContainer _sandboxBadge;
    private CheckButton _freeBuildToggle;
    private Label _sandboxStatus;
    private SpinBox _raidSize;
    private Button _endNightButton;

    public bool SandboxOpen => _sandbox?.Visible == true;

    private void BuildSandbox()
    {
        if (!DevSandbox.Available) return;

        var v = new VBoxContainer { CustomMinimumSize = new Vector2(300, 0) };
        v.AddThemeConstantOverride("separation", 6);
        var head = new HBoxContainer();
        var title = Ui.Label("DEV SANDBOX", Ui.TitleFont, Palette.Accent);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(SmallButton("Close (F12)", ToggleSandbox, null));
        v.AddChild(head);
        v.AddChild(Ui.Label("Editor only. Not in exported builds.", Ui.SmallFont, Palette.TextDim));

        _freeBuildToggle = new CheckButton
        {
            Text = "Free build",
            FocusMode = Control.FocusModeEnum.None,
            ButtonPressed = Sim.FreeBuild,
            TooltipText = "Build and upgrade anything, finished at once, with no materials and no research needed.\nOrdered repairs heal at once. Plans stay plans until you start them (N or J).\nStays on when you load a save or restart, until you switch it off.",
        };
        _freeBuildToggle.Toggled += on => SetFreeBuild(on);
        v.AddChild(_freeBuildToggle);

        v.AddChild(Ui.Button("Unlock all research", () =>
        {
            int n = Sim.SandboxUnlockAllResearch();
            Toast(n > 0 ? $"Unlocked {n} techs" : "Everything is already researched");
        }, "Marks every tech in every tier as done, so every building and upgrade opens."));
        v.AddChild(Ui.Button("Fill warehouses and tanks", () =>
        {
            long n = Sim.SandboxFillWarehouses();
            Toast(n > 0 ? $"Added {n:N0} items to storage" : "Storage is already full", n == 0);
        }, "Fills every warehouse with every item it accepts (its per-item limits still count), and every water tank.\nBuild more warehouses first if you want more."));

        var time = new HBoxContainer();
        time.AddThemeConstantOverride("separation", 6);
        var night = Ui.Button("Skip to night", () => { Sim.SandboxSkipToNight(); Toast("Night falls in a moment"); },
            "Jumps the clock to the end of dusk. Tonight's normal raid (if any) comes at nightfall.");
        night.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        time.AddChild(night);
        _endNightButton = Ui.Button("End the night", () => { Sim.SandboxSkipToDawn(); Toast("Dawn comes in a moment"); },
            "Jumps the clock to just before dawn. Aliens outside the dome retreat and the weak spots seal.");
        _endNightButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        time.AddChild(_endNightButton);
        v.AddChild(time);

        var raid = new HBoxContainer();
        raid.AddThemeConstantOverride("separation", 6);
        var raidBtn = Ui.Button("Raid now", () =>
        {
            bool night = Sim.Day.Phase == DayPhase.Night;
            Sim.SandboxRaid((int)_raidSize.Value);
            Toast(night ? $"{(int)_raidSize.Value} more aliens are coming" : $"Skipping to night: {(int)_raidSize.Value} aliens come at nightfall");
        }, "At night: sends this many aliens now, on top of tonight's raid.\nBy day: skips to nightfall and tonight's raid is this size instead.");
        raidBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        raid.AddChild(raidBtn);
        raid.AddChild(Ui.Label("aliens", Ui.SmallFont));
        _raidSize = new SpinBox { MinValue = 1, MaxValue = 500, Step = 1, Value = 20, CustomMinimumSize = new Vector2(90, 0) };
        _raidSize.GetLineEdit().FocusMode = Control.FocusModeEnum.Click;
        raid.AddChild(_raidSize);
        v.AddChild(raid);

        _sandboxStatus = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        v.AddChild(_sandboxStatus);

        _sandbox = Ui.Panel(v);
        // Middle of the left edge: clear of the event log above and the stock column on the right.
        _sandbox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterLeft);
        _sandbox.GrowHorizontal = Control.GrowDirection.End;
        _sandbox.GrowVertical = Control.GrowDirection.Both;
        _sandbox.OffsetLeft = 12;
        _sandbox.Visible = DevSandbox.OpenPanelOnStart;
        _root.AddChild(_sandbox);

        // A small reminder under the top bar while free build is on and the panel is closed.
        var badge = Ui.Label("SANDBOX · FREE BUILD (F12)", Ui.SmallFont, Palette.Accent);
        _sandboxBadge = Ui.Panel(badge);
        _sandboxBadge.MouseFilter = Control.MouseFilterEnum.Ignore;
        _sandboxBadge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _sandboxBadge.GrowHorizontal = Control.GrowDirection.Both;
        _sandboxBadge.OffsetTop = 62;
        _root.AddChild(_sandboxBadge);
        RefreshSandbox();
    }

    public void ToggleSandbox()
    {
        if (_sandbox == null) return;
        _sandbox.Visible = !_sandbox.Visible;
        RefreshSandbox();
    }

    private void SetFreeBuild(bool on)
    {
        DevSandbox.FreeBuild = on;
        Sim.FreeBuild = on;
        if (on) Sim.SandboxFinishSites();
        Toast(on ? "Free build on: everything builds at once, for free" : "Free build off");
        RefreshSandbox();
    }

    private void RefreshSandbox()
    {
        if (_sandbox == null) return;
        _sandboxBadge.Visible = Sim.FreeBuild && !_sandbox.Visible;
        if (!_sandbox.Visible) return;
        if (_freeBuildToggle.ButtonPressed != Sim.FreeBuild) _freeBuildToggle.SetPressedNoSignal(Sim.FreeBuild);
        bool night = Sim.Day.Phase == DayPhase.Night;
        _endNightButton.Disabled = !night;
        string raid = night
            ? (Sim.Aliens.Count > 0 || Sim.RaidLeftToSpawn > 0 ? $"{Sim.Aliens.Count} aliens out, {Sim.RaidLeftToSpawn} still to come" : "no aliens out")
            : Sim.Day.Phase == DayPhase.Dusk ? $"raid tonight: {Sim.NextRaidSize}" : $"night in {Sim.Day.SecondsUntilNight / 60f:0.0} min";
        Ui.Set(_sandboxStatus, $"Day {Sim.Day.Day}, {Sim.Day.Clock} ({Sim.Day.Phase.ToString().ToLowerInvariant()}) · {raid}\nResearched {Sim.ResearchedCount} of {Techs.All.Count} techs");
    }
}
