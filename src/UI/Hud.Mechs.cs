using System;
using Biosphere.Sim;
using Biosphere.View;
using Godot;

namespace Biosphere.UI;

/// <summary>Info panels for mechs and mech bays.</summary>
public partial class Hud
{
    private static readonly MechWeapon[] AllWeapons = { MechWeapon.MachineGun, MechWeapon.Rockets, MechWeapon.Laser };
    private static readonly MechModule[] AllModules = { MechModule.None, MechModule.HeavyArmor, MechModule.Hotshot, MechModule.GreasedAndTuned };

    private static string WeaponLine(MechWeapon w)
    {
        var g = Simulation.Gun(w);
        return $"{g.Name}: range {g.Range:0}, {g.Damage / g.Cooldown:0} damage/s" + (g.Splash > 0 ? $", {g.Splash:0.#}-tile blast" : "");
    }

    private Label Wrapped(string text, Color? color = null)
    {
        var l = Ui.Label(text, Ui.SmallFont, color ?? Palette.TextDim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(320, 0);
        return l;
    }

    private string PilotText(Mech m, Building bay)
    {
        if (!Simulation.NeedsPilot(m)) return "Pilot: none needed (runs on its own)";
        var p = Sim.PilotOf(m);
        if (p != null) return $"Pilot: {p.Name} (on board)";
        foreach (var c in Sim.Colonists)
            if (c.Alive && c.Workplace == bay?.Id) return $"Pilot: {c.Name} (not on board)";
        return "Pilot: none assigned yet";
    }

    private void BuildMechInfo(Mech m)
    {
        var accent = m.Kind == MechKind.Battle ? Palette.BattleMech : Palette.WorkerMech;
        string kind = m.Kind == MechKind.Battle ? "Battle mech: fights at night" : "Worker mech: works by day";
        _info.AddChild(Ui.Label($"{m.Name}  (level {m.Level})", Ui.TitleFont, accent));
        _info.AddChild(Ui.Label(kind, Ui.SmallFont, Palette.TextDim));
        var activity = Ui.Label("", Ui.FontSize);
        _info.AddChild(activity);
        var hp = Ui.Bar(Palette.Good, 300);
        _info.AddChild(hp);
        var details = Wrapped("", Ui.Text);
        _info.AddChild(details);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var stand = new CheckBox { Text = "Stand down", FocusMode = Control.FocusModeEnum.None, ButtonPressed = m.StandDown,
            TooltipText = "Keep the mech parked in its bay even on its shift." };
        stand.Toggled += on => Sim.SetStandDown(m, on);
        row.AddChild(stand);
        Button clear;
        if (m.Kind == MechKind.Worker)
            clear = Ui.Button("Back to logistics", () => Sim.AssignMech(m, null), "Stop running a building: haul, build and repair instead.");
        else
            clear = Ui.Button("Clear guard post", () => Sim.ClearGuardPost(m), "Guard the bay instead of a set spot.");
        row.AddChild(clear);
        row.AddChild(Ui.Button("Bay", () => { if (Sim.GetBuilding(m.Bay) is { } bay) _game.SelectBuilding(bay); }, "Select this mech's bay"));
        _info.AddChild(row);

        _info.AddChild(Wrapped(m.Kind == MechKind.Worker
            ? "Right-click a building to have the mech run it by day (it counts as 10 colonists; not research). Right-click a harvest zone to drill it, 100 a load. Right-click open ground to put it back on logistics: hauling 100 at a time, building and repairs."
            : "Right-click the map to set its guard post: it goes there each dusk, even outside the shield, and fights aliens in range on its own. It docks at dawn to be repaired."));

        _infoUpdate = () =>
        {
            if (!m.Alive) return;
            var bay = Sim.GetBuilding(m.Bay);
            Ui.Set(activity, m.Docked && m.Down == null ? $"In its bay: {m.Activity}" : m.Activity);
            Ui.SetColor(activity, m.Down != null ? Palette.Bad : m.Docked ? Palette.Warn : Palette.Good);
            hp.Value = m.Hp / Math.Max(1f, m.MaxHp);
            hp.TooltipText = $"Health {m.Hp:0}/{m.MaxHp:0}";
            var sb = new System.Text.StringBuilder();
            sb.Append($"Health {m.Hp:0}/{m.MaxHp:0} · {PilotText(m, bay)}");
            if (m.Kind == MechKind.Worker)
            {
                string job = m.Assigned >= 0 && Sim.GetBuilding(m.Assigned) is { } w ? $"Runs: {w.Def.Name}" : "Logistics: hauling, building, repairs";
                sb.Append($"\n{job}");
                if (m.CarryAmount > 0) sb.Append($"\nCarrying {m.CarryAmount} {ResInfo.Name(m.CarryRes).ToLowerInvariant()}");
                if (m.Level >= 2) sb.Append(m.Level >= 3 ? "\nWork Horse: 1.5x speed, half the power" : "\n1.5x work and move speed");
            }
            else
            {
                var g = Sim.GunOf(m);
                sb.Append($"\n{WeaponLine(m.Weapon)}\nModule: {Simulation.ModuleName(m.Module)}");
                if (m.Module != MechModule.None) sb.Append($" ({Simulation.ModuleBlurb(m.Module).ToLowerInvariant().TrimEnd('.')})");
                sb.Append(m.HasGuard ? $"\nGuard post at {m.GuardX:0}, {m.GuardY:0}" : "\nGuard post: its bay");
                _ = g;
            }
            Ui.Set(details, sb.ToString());
            stand.SetPressedNoSignal(m.StandDown);
            clear.Disabled = m.Kind == MechKind.Worker ? m.Assigned < 0 : !m.HasGuard;
        };
    }

    /// <summary>Extra controls in a bay's panel: its mech, pilot, spare parts, and (battle bays) loadouts and refits.</summary>
    private void BuildBayInfo(Building b)
    {
        var kind = b.Def.MechBay ?? MechKind.Worker;
        var accent = kind == MechKind.Battle ? Palette.BattleMech : Palette.WorkerMech;
        var mechLine = Ui.Label("", Ui.FontSize, accent);
        _info.AddChild(mechLine);
        var mechHp = Ui.Bar(accent, 300);
        _info.AddChild(mechHp);
        var mechInfo = Wrapped("", Ui.Text);
        _info.AddChild(mechInfo);
        var selectRow = new HBoxContainer();
        selectRow.AddThemeConstantOverride("separation", 6);
        var select = Ui.Button("Select mech", () => { if (Sim.MechOf(b) is { } m) _game.SelectMech(m); });
        selectRow.AddChild(select);
        var stand = new CheckBox { Text = "Stand down", FocusMode = Control.FocusModeEnum.None, TooltipText = "Keep the mech parked in its bay even on its shift." };
        stand.Toggled += on => Sim.SetStandDown(Sim.MechOf(b), on);
        selectRow.AddChild(stand);
        _info.AddChild(selectRow);

        OptionButton upWeapon = null, upModule = null, refitWeapon = null, refitModule = null;
        Button refit = null;
        Label task = null;
        if (kind == MechKind.Battle)
        {
            OptionButton Picker(Action<int> onPick, bool weapons)
            {
                var o = new OptionButton { FocusMode = Control.FocusModeEnum.None };
                if (weapons) foreach (var w in AllWeapons) o.AddItem(Simulation.WeaponName(w));
                else foreach (var md in AllModules) o.AddItem(Simulation.ModuleName(md));
                if (!weapons)
                    for (int i = 0; i < AllModules.Length; i++) o.SetItemTooltip(i, Simulation.ModuleBlurb(AllModules[i]));
                else
                    for (int i = 0; i < AllWeapons.Length; i++) o.SetItemTooltip(i, WeaponLine(AllWeapons[i]));
                o.ItemSelected += idx => onPick((int)idx);
                return o;
            }
            if (b.Level < b.Def.MaxLevel)
            {
                _info.AddChild(Ui.Label("Loadout after the next upgrade (free):", Ui.SmallFont, Palette.TextDim));
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 6);
                upWeapon = Picker(i => Sim.SetUpgradeLoadout(b, AllWeapons[i], b.UpgradeModule), true);
                upModule = Picker(i => Sim.SetUpgradeLoadout(b, b.UpgradeWeapon, AllModules[i]), false);
                row.AddChild(upWeapon);
                row.AddChild(upModule);
                _info.AddChild(row);
            }
            _info.AddChild(Ui.Label($"Refit now ({CostText(Simulation.RefitCost)}, {Simulation.RefitSeconds:0} s in the bay):", Ui.SmallFont, Palette.TextDim));
            var rrow = new HBoxContainer();
            rrow.AddThemeConstantOverride("separation", 6);
            refitWeapon = Picker(_ => { }, true);
            refitModule = Picker(_ => { }, false);
            refit = Ui.Button("Refit", () =>
            {
                if (b.BayTask == BayTask.Refit) Sim.CancelRefit(b);
                else Sim.RequestRefit(b, AllWeapons[Math.Max(0, refitWeapon.Selected)], AllModules[Math.Max(0, refitModule.Selected)]);
            }, "Swap the weapon or module: haulers bring the parts, then the bay works on the docked mech.");
            rrow.AddChild(refitWeapon);
            rrow.AddChild(refitModule);
            rrow.AddChild(refit);
            _info.AddChild(rrow);
            if (Sim.MechOf(b) is { } cur)
            {
                refitWeapon.Selected = (int)cur.Weapon;
                refitModule.Selected = (int)cur.Module;
            }
        }
        task = Wrapped("", Palette.Warn);
        _info.AddChild(task);

        _infoUpdate += () =>
        {
            if (!b.Alive) return;
            var m = Sim.MechOf(b);
            select.Disabled = m == null;
            stand.Disabled = m == null;
            if (m != null) stand.SetPressedNoSignal(m.StandDown);
            if (m == null)
            {
                Ui.Set(mechLine, "No mech");
                mechHp.Value = 0;
                Ui.Set(mechInfo, "");
            }
            else
            {
                Ui.Set(mechLine, $"{m.Name}: {(m.Docked ? "in the bay" : "out")} · {m.Activity}");
                mechHp.Value = m.Hp / Math.Max(1f, m.MaxHp);
                mechHp.TooltipText = $"Mech health {m.Hp:0}/{m.MaxHp:0}";
                var sb = new System.Text.StringBuilder();
                sb.Append($"Mech health {m.Hp:0}/{m.MaxHp:0} · {PilotText(m, b)}");
                if (m.Kind == MechKind.Battle) sb.Append($"\n{WeaponLine(m.Weapon)} · {Simulation.ModuleName(m.Module)}");
                sb.Append($"\nSpare parts: {b.Input.Whole(Res.RefIron)} refined iron ({Simulation.MechServiceParts} per shift, 1 per {Simulation.MechRepairPerPart:0} health repaired). " +
                          $"Power: {Simulation.BayPower(b):0} kW, day and night.");
                Ui.Set(mechInfo, sb.ToString());
            }
            if (upWeapon != null)
            {
                int next = Math.Min(b.Level + 1, b.Def.MaxLevel);
                for (int i = 0; i < AllWeapons.Length; i++) upWeapon.SetItemDisabled(i, i > next - 1);
                upWeapon.Selected = (int)b.UpgradeWeapon;
                upModule.Selected = (int)b.UpgradeModule;
            }
            if (refit != null)
            {
                for (int i = 0; i < AllWeapons.Length; i++) refitWeapon.SetItemDisabled(i, i > b.Level - 1);
                string text = b.BayTask == BayTask.Refit ? "Cancel refit" : "Refit";
                if (refit.Text != text) refit.Text = text;
                refit.Disabled = b.BayTask != BayTask.Refit && !Sim.CanRefit(b);
            }
            string t = b.BayTask switch
            {
                BayTask.Refit => Simulation.HasAll(b.Materials, Simulation.RefitCost)
                    ? $"Refitting to {Simulation.WeaponName(b.RefitWeapon).ToLowerInvariant()}, {Simulation.ModuleName(b.RefitModule).ToLowerInvariant()}: {b.BayTaskProgress / Simulation.RefitSeconds * 100:0}%" + (m is { Docked: false } ? " (when the mech is back in the bay)" : "")
                    : $"Refit waiting for parts: {CostText(Simulation.RefitCost)}",
                BayTask.Rebuild => Simulation.HasAll(b.Materials, Simulation.RebuildCost(kind))
                    ? $"Building a replacement mech: {b.BayTaskProgress / Simulation.RebuildSeconds * 100:0}%"
                    : $"The mech was destroyed. A replacement needs {CostText(Simulation.RebuildCost(kind))} hauled here.",
                _ => "",
            };
            Ui.Set(task, t);
            task.Visible = t != "";
        };
    }
}
