using System.Text;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Selection panel extras for conveyor parts: facing, rotate, the item a filter or unloader picks, what's on the belt.</summary>
public partial class Hud
{
    private void BuildConveyorInfo(Building b)
    {
        var def = b.Def;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var facing = Ui.Label("", Ui.FontSize);
        facing.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(facing);
        if (def.Rotates)
        {
            row.AddChild(Ui.Button("Rotate (R)", () => Sim.Rotate(b, 1), "Turn it a quarter turn clockwise (Shift+R: the other way)."));
        }
        _info.AddChild(row);

        OptionButton pick = null;
        if (b.Type is BType.FilterSplitter or BType.Unloader)
        {
            pick = new OptionButton { FocusMode = Control.FocusModeEnum.None,
                TooltipText = b.Type == BType.Unloader ? "The item it pulls out of the warehouse behind it." : "The item that goes straight on; everything else goes out the sides." };
            pick.AddItem(b.Type == BType.Unloader ? "Pull: nothing (idle)" : "Filter: nothing (acts as a splitter)", (int)Res.Count);
            for (int i = 0; i < (int)Res.Count; i++)
            {
                if ((Res)i == Res.Water) continue;
                pick.AddItem((b.Type == BType.Unloader ? "Pull: " : "Filter: ") + ResInfo.Name((Res)i), i);
            }
            pick.Selected = pick.GetItemIndex((int)b.Filter);
            pick.ItemSelected += idx => Sim.SetFilter(b, (Res)pick.GetItemId((int)idx));
            _info.AddChild(pick);
        }

        _infoUpdate += () =>
        {
            if (!b.Alive) return;
            var sb = new StringBuilder();
            if (def.Rotates) sb.Append($"Facing {Simulation.DirNames[b.Dir]}");
            if (b.Type == BType.Belt || b.Type == BType.Unloader) sb.Append($"{(sb.Length > 0 ? " · " : "")}{Simulation.BeltRate(b.Level):0} items/s");
            if (def.Carries)
            {
                sb.Append(sb.Length > 0 ? " · " : "");
                if (b.BeltItems.Count == 0) sb.Append("empty");
                else
                {
                    sb.Append("carrying ");
                    for (int i = 0; i < b.BeltItems.Count; i++)
                        sb.Append(i == 0 ? "" : ", ").Append(ResInfo.Short[(int)b.BeltItems[i].Res]);
                }
            }
            Ui.Set(facing, sb.ToString());
            if (pick != null && pick.GetSelectedId() != (int)b.Filter) pick.Selected = pick.GetItemIndex((int)b.Filter);
        };
    }
}
