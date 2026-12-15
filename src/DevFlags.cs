using System;
using System.Collections.Generic;
using Biosphere.Sim;
using Godot;

namespace Biosphere;

/// <summary>
/// Optional command-line switches for testing, passed after "--":
///   --autostart            skip the menu with default settings
///   --seed=TEXT            seed for --autostart
///   --speed=N              start at speed N (0-3)
///   --skip-to=FRACTION     jump the clock to a time of day (0.75 = night)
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
            if (args.TryGetValue("speed", out var sp)) game.SetSpeed(int.Parse(sp));
            if (args.ContainsKey("demo")) DemoBase(game.Sim);
        }

        if (args.TryGetValue("screenshot", out var path))
        {
            float delay = args.TryGetValue("shot-delay", out var d) ? float.Parse(d, System.Globalization.CultureInfo.InvariantCulture) : 3f;
            var timer = main.GetTree().CreateTimer(delay);
            timer.Timeout += () =>
            {
                var img = main.GetViewport().GetTexture().GetImage();
                img.SavePng(path);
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
