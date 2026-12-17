using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Biosphere.Sim;

/// <summary>Kinds of resource deposit placed on the map.</summary>
public enum Deposit : byte
{
    None,
    Stone,
    Iron,
    Copper,
    Xeno,
    Resin,
    // Wild food: already grown at landfall, harvested by hand once, never regrows. No sliders.
    WildGrain,
    WildFruit,
    WildVeg,
    // Geothermal vents: never run out, can't be harvested; a Geothermal Plant sits on top.
    Vent,
    Count,
}

public enum Difficulty
{
    Peaceful,
    Homestead,
    Standard,
    Frontier,
    Deathworld,
}

public sealed class DepositSettings
{
    public float Frequency = 1f;
    public float Size = 1f;
    public float Richness = 1f;

    public DepositSettings Clone() => new() { Frequency = Frequency, Size = Size, Richness = Richness };
}

/// <summary>
/// Everything the "New Biosphere" screen can tune. Same seed + same settings
/// always produce the same map. Add a new slider by adding a field here and one
/// entry in <see cref="SliderDefs"/>; the UI and the exchange string pick it up.
/// </summary>
public sealed class MapSettings
{
    public string Seed = "suits";
    public int MapSize = 256;
    public float DomeSize = 1f;
    public float Roughness = 1f;
    public float Water = 1f;
    public float Fertility = 1f;
    public DepositSettings[] Deposits = NewDeposits();
    public float StartingRichness = 1f;
    public float HiveDensity = 1f;
    public float HiveDistance = 1f;
    public Difficulty Difficulty = Difficulty.Standard;
    public int StartingCrew = 12;
    public float DayLengthMinutes = 12f;

    private static DepositSettings[] NewDeposits()
    {
        var d = new DepositSettings[(int)Deposit.Count];
        for (int i = 0; i < d.Length; i++) d[i] = new DepositSettings();
        return d;
    }

    public DepositSettings Dep(Deposit d) => Deposits[(int)d];

    public ulong SeedValue => Rng.SeedFromText(Seed);

    public MapSettings Clone()
    {
        var c = (MapSettings)MemberwiseClone();
        c.Deposits = new DepositSettings[Deposits.Length];
        for (int i = 0; i < Deposits.Length; i++) c.Deposits[i] = Deposits[i].Clone();
        return c;
    }

    // ---------------------------------------------------------------- sliders

    public sealed record SliderDef(
        string Key,
        string Group,
        string Label,
        string Tooltip,
        float Min,
        float Max,
        float Step,
        Func<MapSettings, float> Get,
        Action<MapSettings, float> Set,
        Func<float, string> Format);

    private static string Pct(float v) => v <= 0.001f ? "None" : $"{Math.Round(v * 100)}%";

    private static readonly int[] MapSizes = { 128, 192, 256, 320, 384, 512 };

    /// <summary>All generator sliders, in display order.</summary>
    public static readonly List<SliderDef> SliderDefs = BuildSliderDefs();

    private static List<SliderDef> BuildSliderDefs()
    {
        var list = new List<SliderDef>
        {
            new("map_size", "World", "Map size", "Width and height of the map in tiles.",
                0, MapSizes.Length - 1, 1,
                s => Array.IndexOf(MapSizes, s.MapSize) < 0 ? 2 : Array.IndexOf(MapSizes, s.MapSize),
                (s, v) => s.MapSize = MapSizes[Math.Clamp((int)Math.Round(v), 0, MapSizes.Length - 1)],
                v => $"{MapSizes[Math.Clamp((int)Math.Round(v), 0, MapSizes.Length - 1)]} x {MapSizes[Math.Clamp((int)Math.Round(v), 0, MapSizes.Length - 1)]}"),
            new("dome", "World", "Dome size", "How much safe land the shield covers.",
                0.6f, 1.4f, 0.05f, s => s.DomeSize, (s, v) => s.DomeSize = v, Pct),
            new("rough", "World", "Terrain roughness", "Flat plains versus rock outcrops that make chokepoints.",
                0f, 2f, 0.05f, s => s.Roughness, (s, v) => s.Roughness = v, Pct),
            new("water", "World", "Water", "Lakes inside and around the dome.",
                0f, 2f, 0.05f, s => s.Water, (s, v) => s.Water = v, Pct),
            new("fertile", "World", "Fertile soil", "Dark soil that farms need. Thickest along lakeshores.",
                0f, 2f, 0.05f, s => s.Fertility, (s, v) => s.Fertility = v, Pct),
        };

        void AddDeposit(Deposit d, string name)
        {
            int i = (int)d;
            list.Add(new($"{name.ToLowerInvariant()}_freq", "Resources", $"{name}: frequency",
                $"How many {name.ToLowerInvariant()} deposits there are.",
                0f, 2f, 0.05f, s => s.Deposits[i].Frequency, (s, v) => s.Deposits[i].Frequency = v, Pct));
            list.Add(new($"{name.ToLowerInvariant()}_size", "Resources", $"{name}: patch size",
                $"How big each {name.ToLowerInvariant()} deposit is.",
                0.3f, 2f, 0.05f, s => s.Deposits[i].Size, (s, v) => s.Deposits[i].Size = v, Pct));
            list.Add(new($"{name.ToLowerInvariant()}_rich", "Resources", $"{name}: richness",
                $"How much each {name.ToLowerInvariant()} tile holds.",
                0.3f, 3f, 0.05f, s => s.Deposits[i].Richness, (s, v) => s.Deposits[i].Richness = v, Pct));
        }

        AddDeposit(Deposit.Stone, "Stone");
        AddDeposit(Deposit.Iron, "Iron");
        AddDeposit(Deposit.Copper, "Copper");
        AddDeposit(Deposit.Xeno, "Xeno-crystal");
        AddDeposit(Deposit.Resin, "Bio-resin");
        int vi = (int)Deposit.Vent;
        list.Add(new("vent_freq", "Resources", "Geothermal vents",
            "How many geothermal vents there are inside the dome. Geothermal Plants (tier 2) sit on them.",
            0f, 3f, 0.05f, s => s.Deposits[vi].Frequency, (s, v) => s.Deposits[vi].Frequency = v, Pct));

        list.Add(new("start_rich", "Resources", "Starting area richness",
            "Size and richness of the guaranteed deposits near the shield generator.",
            0.3f, 3f, 0.05f, s => s.StartingRichness, (s, v) => s.StartingRichness = v, Pct));

        list.Add(new("hive_density", "Aliens", "Hive density", "How many nests sit around the dome.",
            0f, 3f, 0.05f, s => s.HiveDensity, (s, v) => s.HiveDensity = v, Pct));
        list.Add(new("hive_distance", "Aliens", "Hive distance", "How far the nearest nests start from the shield.",
            0.3f, 3f, 0.05f, s => s.HiveDistance, (s, v) => s.HiveDistance = v, Pct));

        list.Add(new("crew", "Colony", "Starting crew", "Number of founding colonists.",
            4, 40, 1, s => s.StartingCrew, (s, v) => s.StartingCrew = (int)Math.Round(v), v => $"{Math.Round(v)}"));
        list.Add(new("day_len", "Colony", "Day length", "Real minutes per in-game day at 1x speed.",
            2, 30, 1, s => s.DayLengthMinutes, (s, v) => s.DayLengthMinutes = v, v => $"{Math.Round(v)} min"));

        return list;
    }

    // ---------------------------------------------------------------- presets

    public static readonly string[] PresetNames = { "Peaceful", "Homestead", "Standard", "Frontier", "Deathworld" };

    public static MapSettings FromPreset(Difficulty d, string seed)
    {
        var s = new MapSettings { Seed = seed, Difficulty = d };
        switch (d)
        {
            case Difficulty.Peaceful:
                s.HiveDensity = 0.5f;
                s.StartingRichness = 1.5f;
                break;
            case Difficulty.Homestead:
                s.HiveDensity = 0.7f;
                s.HiveDistance = 1.5f;
                s.StartingRichness = 1.4f;
                s.StartingCrew = 14;
                break;
            case Difficulty.Frontier:
                s.HiveDensity = 1.5f;
                s.HiveDistance = 0.7f;
                s.StartingRichness = 0.8f;
                s.StartingCrew = 10;
                break;
            case Difficulty.Deathworld:
                s.HiveDensity = 2.5f;
                s.HiveDistance = 0.4f;
                s.StartingRichness = 0.6f;
                s.StartingCrew = 8;
                foreach (var dep in s.Deposits) dep.Richness = 0.7f;
                break;
        }
        return s;
    }

    // ---------------------------------------------------------------- exchange string

    private const string ExchangePrefix = "BIO1-";

    /// <summary>One string holding the seed and every slider, for sharing maps.</summary>
    public string ToExchangeString()
    {
        var sb = new StringBuilder();
        sb.Append("seed=").Append(Seed.Replace(";", "").Replace("=", "")).Append(';');
        sb.Append("diff=").Append((int)Difficulty).Append(';');
        foreach (var def in SliderDefs)
            sb.Append(def.Key).Append('=').Append(def.Get(this).ToString("0.###", CultureInfo.InvariantCulture)).Append(';');
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(sb.ToString()));
        return ExchangePrefix + b64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryParseExchangeString(string text, out MapSettings settings)
    {
        settings = null;
        try
        {
            text = (text ?? "").Trim();
            if (!text.StartsWith(ExchangePrefix)) return false;
            string b64 = text[ExchangePrefix.Length..].Replace('-', '+').Replace('_', '/');
            while (b64.Length % 4 != 0) b64 += "=";
            string body = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            var s = new MapSettings();
            foreach (string part in body.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq < 0) continue;
                string key = part[..eq], val = part[(eq + 1)..];
                if (key == "seed") { s.Seed = val; continue; }
                if (key == "diff") { s.Difficulty = (Difficulty)Math.Clamp(int.Parse(val), 0, 4); continue; }
                var def = SliderDefs.Find(d => d.Key == key);
                if (def != null) def.Set(s, Math.Clamp(float.Parse(val, CultureInfo.InvariantCulture), def.Min, def.Max));
            }
            settings = s;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
