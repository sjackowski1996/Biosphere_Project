using System;
using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Selection panel extras for conveyor parts: facing, rotate, loader item and mode, smart splitter rules, what's on it.</summary>
public partial class Hud
{
    private void BuildConveyorInfo(Building b)
    {
        var def = b.Def;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var facing = Ui.Label("", Ui.FontSize);
        facing.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        facing.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        facing.CustomMinimumSize = new Vector2(220, 0);
        row.AddChild(facing);
        if (b.Type is BType.Splitter or BType.SmartSplitter or BType.Merger)
        {
            var pause = Ui.Button(b.Paused ? "Resume" : "Pause", null, "Stop this junction (and so the lines through it) while you sort out a jam.");
            pause.Pressed += () => { Sim.SetBeltPaused(b, !b.Paused); pause.Text = b.Paused ? "Resume" : "Pause"; };
            row.AddChild(pause);
        }
        if (def.Rotates)
            row.AddChild(Ui.Button("Rotate (R)", () => Sim.Rotate(b, 1), "Turn it a quarter turn clockwise (Shift+R: the other way)."));
        _info.AddChild(row);

        OptionButton pick = null;
        if (b.Type == BType.Loader)
        {
            pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, TooltipText = "Pass only this item, or any item." };
            pick.AddItem("Item: any", (int)Res.Count);
            for (int i = 0; i < (int)Res.Count; i++)
                if ((Res)i != Res.Water) pick.AddItem("Item: " + ResInfo.Name((Res)i), i);
            pick.Selected = pick.GetItemIndex((int)b.Filter);
            pick.ItemSelected += idx => Sim.SetFilter(b, (Res)pick.GetItemId((int)idx));
            _info.AddChild(pick);
        }

        var rulePicks = new OptionButton[3];
        if (b.Type == BType.SmartSplitter)
        {
            for (int o = 0; o < 3; o++)
            {
                int output = o;
                var line = new HBoxContainer();
                line.AddThemeConstantOverride("separation", 6);
                var name = Ui.Label(Simulation.SideNames[o], Ui.FontSize);
                name.CustomMinimumSize = new Vector2(52, 0);
                line.AddChild(name);
                var p = new OptionButton { FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                    TooltipText = "Any item: takes its turn with everything. Everything else: items no other output names. Overflow: only when the others are blocked. Nothing: closed." };
                foreach (int rule in new[] { SplitRules.Any, SplitRules.Rest, SplitRules.Overflow, SplitRules.None })
                    p.AddItem(SplitRules.Name(rule), rule + 100);
                for (int i = 0; i < (int)Res.Count; i++)
                    if ((Res)i != Res.Water) p.AddItem(ResInfo.Name((Res)i), i + 100);
                p.Selected = p.GetItemIndex(b.Rules[o] + 100);
                p.ItemSelected += idx => Sim.SetRule(b, output, p.GetItemId((int)idx) - 100);
                line.AddChild(p);
                rulePicks[o] = p;
                _info.AddChild(line);
            }
        }

        _infoUpdate += () =>
        {
            if (!b.Alive) return;
            var sb = new StringBuilder();
            if (def.Rotates) sb.Append($"Facing {Simulation.DirNames[b.Dir]}");
            if (b.Type is BType.Belt or BType.Loader) sb.Append($" · {Simulation.BeltRate(b.Level):0} items/s");
            if (b.Type == BType.Loader) sb.Append('\n').Append(Sim.LoaderMode(b));
            if (b.Type == BType.Tunnel)
                sb.Append('\n').Append(Sim.TunnelExitOf(b) is { } exit ? $"Entrance: comes up {Math.Abs(exit.X - b.X) + Math.Abs(exit.Y - b.Y)} tiles ahead"
                    : Sim.IsTunnelExit(b) ? "Exit" : $"No exit yet: place another facing the same way within {Simulation.TunnelReach - 1} tiles");
            if (b.Paused) sb.Append("\nPAUSED");
            sb.Append(b.Type == BType.Loader ? "\n" : " · ");
            if (b.BeltItems.Count == 0) sb.Append("empty");
            else
            {
                sb.Append("carrying ");
                var counts = new int[(int)Res.Count];
                foreach (var it in b.BeltItems) counts[(int)it.Res]++;
                bool first = true;
                for (int r = 0; r < counts.Length; r++)
                {
                    if (counts[r] == 0) continue;
                    sb.Append(first ? "" : ", ").Append(counts[r]).Append(' ').Append(ResInfo.Short[r]);
                    first = false;
                }
            }
            Ui.Set(facing, sb.ToString());
            if (pick != null && pick.GetSelectedId() != (int)b.Filter) pick.Selected = pick.GetItemIndex((int)b.Filter);
            for (int o = 0; o < 3; o++)
                if (rulePicks[o] != null && rulePicks[o].GetSelectedId() != b.Rules[o] + 100) rulePicks[o].Selected = rulePicks[o].GetItemIndex(b.Rules[o] + 100);
        };
    }
}
