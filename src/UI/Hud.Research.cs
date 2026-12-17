using System.Collections.Generic;
using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Research panel (T): tiers top to bottom, branches as columns of buttons.</summary>
public partial class Hud
{
    private PanelContainer _research;
    private Label _researchStatus;
    private ProgressBar _researchBar;
    private Label _researchQueueLabel;
    private readonly List<(TechDef tech, Button button)> _techButtons = new();
    private readonly List<(int tier, Label label)> _tierLabels = new();

    private void BuildResearch()
    {
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(860, 0) };
        v.AddThemeConstantOverride("separation", 6);
        v.AddChild(Ui.Label("Research", Ui.TitleFont, Palette.Accent));
        var help = Ui.Label(
            "Click techs to queue up to 5 (click again to take one out, Shift+click to research it now). Research isn't bought: haulers, or belts through a Loader, feed the tech's research items into the A.R.C., " +
            "which uses one up every few seconds while powered; the tech unlocks when its bar fills. Switching keeps the progress. Upgrading the A.R.C. makes it study faster. " +
            "A tier opens once every tech in the tier before it is done. The Research Facility makes Blueprints (tier 1) and the Prototype Facility turns them into Schematics (tier 2); only colonists can do research. " +
            "Research carries over to every Biosphere of the run.",
            Ui.SmallFont, Palette.TextDim);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.CustomMinimumSize = new Vector2(840, 0);
        v.AddChild(help);

        _researchStatus = Ui.Label("", Ui.FontSize);
        v.AddChild(_researchStatus);
        _researchBar = Ui.Bar(Palette.Accent, 840);
        v.AddChild(_researchBar);
        _researchQueueLabel = Ui.Label("", Ui.SmallFont, Palette.TextDim);
        _researchQueueLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _researchQueueLabel.CustomMinimumSize = new Vector2(840, 0);
        v.AddChild(_researchQueueLabel);

        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(850, 470), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);
        v.AddChild(scroll);

        for (int tier = 1; tier <= Techs.TierCount; tier++)
        {
            var header = Ui.Label("", Ui.FontSize, Palette.Accent);
            list.AddChild(header);
            _tierLabels.Add((tier, header));
            var grid = new GridContainer { Columns = 4 };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            foreach (var t in Techs.InTier(tier))
            {
                var tech = t;
                var b = new Button
                {
                    CustomMinimumSize = new Vector2(204, 58),
                    FocusMode = Control.FocusModeEnum.None,
                    ToggleMode = true,
                    ActionMode = BaseButton.ActionModeEnum.Press,
                };
                b.AddThemeFontSizeOverride("font_size", Ui.SmallFont);
                b.Pressed += () => ClickTech(tech);
                grid.AddChild(b);
                _techButtons.Add((tech, b));
            }
            list.AddChild(grid);
        }

        // Where each research item comes from.
        list.AddChild(Ui.Label("Research items", Ui.FontSize, Palette.Accent));
        var items = new GridContainer { Columns = 4 };
        items.AddThemeConstantOverride("h_separation", 14);
        foreach (var info in Techs.Items)
        {
            var name = new HBoxContainer();
            name.AddChild(Ui.Swatch(Palette.ResColor(info.Item), 10));
            name.AddChild(Ui.Label($"T{info.Tier} {ResInfo.Name(info.Item)}", Ui.SmallFont));
            items.AddChild(name);
            items.AddChild(Ui.Label(info.Building + (info.Built ? "" : " (later)"), Ui.SmallFont, info.Built ? Ui.Text : Palette.TextDim));
            items.AddChild(Ui.Label(info.Inputs, Ui.SmallFont, Palette.TextDim));
            items.AddChild(Ui.Label(info.Power, Ui.SmallFont, Palette.TextDim));
        }
        list.AddChild(items);

        v.AddChild(Ui.Button("Close (T)", ToggleResearch));
        _research = CenterPanel(v);
    }

    /// <summary>Click: add to / take out of the queue. Shift+click: research it now.</summary>
    private void ClickTech(TechDef tech)
    {
        if (Input.IsKeyPressed(Key.Shift)) { Sim.ResearchNow(tech.Id); RefreshResearch(); return; }
        if (Sim.QueuePosition(tech.Id) > 0) Sim.UnqueueResearch(tech.Id);
        else if (!Sim.CanQueue(tech, out string why)) Toast(why == null ? "Can't queue that" : $"{tech.Name}: {why}");
        else Sim.QueueResearch(tech.Id);
        RefreshResearch();
    }

    public void ToggleResearch()
    {
        _research.Visible = !_research.Visible;
        if (_research.Visible) { _rules.Visible = false; _earth.Visible = false; RefreshResearch(); }
    }

    private void RefreshResearch()
    {
        var arc = Sim.Arc;
        var cur = Techs.Get(Sim.CurrentResearch);
        string status;
        if (arc == null) status = "Build The A.R.C. (Research tab of the build menu) to start researching.";
        else if (arc.UnderConstruction) status = "The A.R.C. is under construction.";
        else if (cur == null) status = "The A.R.C. is idle. Pick a tech below.";
        else
        {
            int have = arc.Input.Whole(cur.Item);
            status = $"Researching {cur.Name}: {ResInfo.Name(cur.Item)} {Sim.TechProgress(cur.Id)}/{cur.Cost} · {have} waiting at the A.R.C. · {Sim.Stock.Whole(cur.Item)} in warehouses · " +
                $"A.R.C. level {arc.Level}: {Simulation.ArcSecondsPerItem(arc):0.#} s per item";
            if (arc.Status == BuildingStatus.NoPower) status += " · NO POWER";
            else if (arc.Status == BuildingStatus.MissingInput) status += $" · waiting for {ResInfo.Name(cur.Item).ToLowerInvariant()}";
        }
        Ui.Set(_researchStatus, status);
        Ui.SetColor(_researchStatus, arc == null || arc.Status is BuildingStatus.NoPower or BuildingStatus.MissingInput ? Palette.Warn : Ui.Text);
        _researchBar.Value = cur == null ? 0 : Sim.TechProgress(cur.Id) / (float)cur.Cost;
        var q = new StringBuilder($"Queue ({Sim.ResearchQueueCount}/{Techs.QueueLength}): ");
        int pos = 0;
        foreach (var id in Sim.ResearchQueue)
        {
            var t = Techs.Get(id);
            if (t == null) continue;
            if (pos > 0) q.Append("  ·  ");
            q.Append($"{++pos}. {t.Name} ({Sim.TechProgress(t.Id)}/{t.Cost})");
        }
        if (pos == 0) q.Append("empty. Click techs below to line them up.");
        Ui.Set(_researchQueueLabel, q.ToString());

        foreach (var (tier, label) in _tierLabels)
        {
            int done = 0, total = 0;
            foreach (var t in Techs.InTier(tier)) { total++; if (Sim.IsResearched(t.Id)) done++; }
            var item = Techs.TierItem(tier);
            string state = Sim.TierUnlocked(tier) ? $"{done}/{total} done" : $"locked: max out tier {tier - 1}";
            Ui.Set(label, $"{Techs.TierName(tier)} · {ResInfo.Name(item)} · {state}");
            Ui.SetColor(label, Sim.TierUnlocked(tier) ? Palette.Accent : Palette.TextDim);
        }

        foreach (var (t, b) in _techButtons)
        {
            bool done = Sim.IsResearched(t.Id);
            int place = Sim.QueuePosition(t.Id);
            bool can = Sim.CanQueue(t, out string why);
            bool active = Sim.CurrentResearch == t.Id;
            string line2 = done ? "DONE" : active ? $"Researching {Sim.TechProgress(t.Id)}/{t.Cost}"
                : place > 0 ? $"#{place} in queue · {Sim.TechProgress(t.Id)}/{t.Cost}"
                : can ? $"{t.Cost} {ResInfo.Short[(int)t.Item]}" + (Sim.TechProgress(t.Id) > 0 ? $" ({Sim.TechProgress(t.Id)} in)" : "") : why;
            string text = $"{t.Name}\n{t.Branch} · {line2}";
            if (b.Text != text) b.Text = text;
            b.SetPressedNoSignal(place > 0);
            b.Disabled = !can && place == 0 && !(why != null && why.StartsWith("Queue full") && Sim.CanResearch(t, out _));
            b.Modulate = done ? new Color(0.6f, 1f, 0.6f) : can || place > 0 ? Colors.White : new Color(1, 1, 1, t.Implemented ? 0.55f : 0.35f);
            var tip = new StringBuilder();
            tip.AppendLine(t.Name).AppendLine(t.Description);
            tip.Append($"Cost: {t.Cost} {ResInfo.Name(t.Item).ToLowerInvariant()}");
            if (t.Requires.Length > 0)
            {
                tip.Append("\nNeeds:");
                foreach (var r in t.Requires) tip.Append(' ').Append(Techs.Get(r)?.Name);
            }
            if (!t.Implemented) tip.Append("\nListed so you can see the tree; not in the prototype yet.");
            string ts = tip.ToString();
            if (b.TooltipText != ts) b.TooltipText = ts;
        }
    }
}
