using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere;

/// <summary>
/// Optional command-line switches for testing, passed after "--":
///   --autostart            skip the menu with default settings
///   --seed=TEXT            seed for --autostart
///   --overlay              turn on the power overlay
///   --select=TYPE          select the first building of a type (e.g. Smelter)
///   --zoom=F               camera zoom (1 = 16 px per tile)
///   --speed=N              start at speed N (0-3)
///   --skip-to=FRACTION     jump the clock to a time of day (0.69 = just before night)
///   --day=N                set the day counter (raids start on day 2 on Standard)
///   --screenshot=PATH      save a PNG after --shot-delay seconds, then quit
///   --shot-delay=SECONDS   default 3
///   --menu-shot            take the screenshot on the menu instead
/// </summary>
public static class DevFlags
{
    public static void Apply(Main main)
    {
        var args = new Dictionary<string, string>();
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            string s = a.TrimStart('-');
            int eq = s.IndexOf('=');
            if (eq < 0) args[s] = "";
            else args[s[..eq]] = s[(eq + 1)..];
        }
        if (args.Count == 0) return;

        if (args.ContainsKey("autostart") && !args.ContainsKey("menu-shot"))
        {
            var settings = MapSettings.FromPreset(Difficulty.Standard, args.TryGetValue("seed", out var seed) ? seed : "suits");
            var game = main.StartGameNow(settings);
            if (args.TryGetValue("skip-to", out var t)) game.Sim.Day.TimeOfDay = float.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
            if (args.TryGetValue("day", out var day)) game.Sim.Day.Day = int.Parse(day);
            if (args.TryGetValue("speed", out var sp)) game.SetSpeed(int.Parse(sp));
            if (args.ContainsKey("demo")) DemoBase(game.Sim);
            if (args.ContainsKey("overlay")) game.CallDeferred(View.GameScreen.MethodName.TogglePowerOverlay);
            if (args.TryGetValue("select", out var sel) && Enum.TryParse<BType>(sel, true, out var selType))
                foreach (var b in game.Sim.Buildings)
                    if (b != null && b.Type == selType) { game.SelectBuilding(b); break; }
            if (args.TryGetValue("zoom", out var z))
            {
                var cam = game.GetNode<Godot.Camera2D>("Camera");
                float zf = float.Parse(z, System.Globalization.CultureInfo.InvariantCulture);
                cam.Zoom = new Vector2(zf, zf);
            }
        }

        if (args.TryGetValue("screenshot", out var path))
        {
            float delay = args.TryGetValue("shot-delay", out var d) ? float.Parse(d, System.Globalization.CultureInfo.InvariantCulture) : 3f;
            var timer = main.GetTree().CreateTimer(delay);
            timer.Timeout += () =>
            {
                var img = main.GetViewport().GetTexture().GetImage();
                img.SavePng(path);
                if (main.GetNodeOrNull<View.GameScreen>("Game") is { } g)
                    foreach (var a in g.Sim.Aliens) GD.Print($"alien {a.Kind} at {a.X:0.0},{a.Y:0.0} hp {a.Hp:0}");
                GD.Print($"Saved screenshot to {path}");
                main.GetTree().Quit();
            };
        }
    }

    /// <summary>Places a few buildings around the start so screenshots show something.</summary>
    private static void DemoBase(Simulation sim)
    {
        void Near(BType type, float minR)
        {
            for (float r = minR; r < 40; r += 1)
            for (float a = 0; a < MathF.Tau; a += 0.2f)
            {
                int x = (int)(sim.Map.CenterX + MathF.Cos(a) * r), y = (int)(sim.Map.CenterY + MathF.Sin(a) * r);
                if (sim.Place(type, x, y) != null) return;
            }
        }
        Near(BType.Habitat, 6);
        Near(BType.Farm, 8);
        Near(BType.Well, 5);
        Near(BType.Mine, 5);
        Near(BType.Smelter, 4);
        Near(BType.ResinHarvester, 5);
        for (int i = 0; i < 6; i++) Near(BType.Wall, 9);
    }
}
