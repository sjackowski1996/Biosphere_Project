using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Biosphere.Sim;

/// <summary>
/// One piece of a copied layout: what it is and where it sits, relative to the
/// layout's top-left corner. Conveyor parts keep their facing and settings;
/// painted farms keep their shape and crop.
/// </summary>
public sealed class LayoutPart
{
    public BType Type;
    public int Dx, Dy;
    /// <summary>Footprint (painted farms: their bounding box).</summary>
    public int W = 1, H = 1;
    public int Dir;
    /// <summary>Loader filter (Res.Count = any).</summary>
    public Res Filter = Res.Count;
    /// <summary>Smart splitter rules: left, front, right.</summary>
    public int[] Rules;
    public Crop Crop;
    /// <summary>Painted farms only: which tiles of the W x H box are farmland.</summary>
    public bool[] Mask;
    /// <summary>Warehouses: space allocated to each item (by Res index).</summary>
    public int[] Storage;

    public LayoutPart Clone() => new()
    {
        Type = Type, Dx = Dx, Dy = Dy, W = W, H = H, Dir = Dir, Filter = Filter, Crop = Crop,
        Rules = Rules == null ? null : (int[])Rules.Clone(),
        Mask = Mask == null ? null : (bool[])Mask.Clone(),
        Storage = Storage == null ? null : (int[])Storage.Clone(),
    };
}

/// <summary>
/// A copied area: buildings, conveyor parts, power poles (their wires come back
/// by themselves, since poles link to every pole in reach) and pipes. Pasting
/// it places ordinary construction sites (or plans), so costs and research
/// apply as for anything else the player builds.
/// </summary>
public sealed class Layout
{
    public string Name = "";
    public int W, H;
    public readonly List<LayoutPart> Parts = new();

    public bool IsEmpty => Parts.Count == 0;

    public Layout Clone()
    {
        var l = new Layout { Name = Name, W = W, H = H };
        foreach (var p in Parts) l.Parts.Add(p.Clone());
        return l;
    }

    /// <summary>A copy turned a quarter turn clockwise. Conveyor parts turn with it; buildings keep their shape.</summary>
    public Layout RotatedClockwise()
    {
        var l = new Layout { Name = Name, W = H, H = W };
        foreach (var p in Parts)
        {
            var q = p.Clone();
            // A footprint at (dx, dy, w, h) lands at (H - dy - h, dx) with its sides swapped.
            q.Dx = H - p.Dy - p.H;
            q.Dy = p.Dx;
            q.W = p.H;
            q.H = p.W;
            if (BuildingDefs.Get(p.Type).Rotates) q.Dir = Simulation.RotateDir(p.Dir, 1);
            if (p.Mask != null)
            {
                q.Mask = new bool[q.W * q.H];
                for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                    q.Mask[x * q.W + (p.H - 1 - y)] = p.Mask[y * p.W + x];
            }
            l.Parts.Add(q);
        }
        return l;
    }

    /// <summary>Total build cost of every part (farms scale with their area).</summary>
    public Inventory TotalCost()
    {
        var inv = new Inventory();
        foreach (var p in Parts)
        {
            if (p.Mask != null)
            {
                int area = 0;
                foreach (bool m in p.Mask) if (m) area++;
                inv.Add(Res.Resin, Crops.Cost(area));
                continue;
            }
            foreach (var c in BuildingDefs.Get(p.Type).Cost ?? Array.Empty<Cost>()) inv.Add(c.Res, c.Amount);
        }
        return inv;
    }

    /// <summary>A short "3 buildings, 12 belts, 2 poles" summary.</summary>
    public string Summary()
    {
        var counts = new SortedDictionary<string, int>();
        foreach (var p in Parts)
        {
            var def = BuildingDefs.Get(p.Type);
            string kind = def.Rotates ? "conveyor part" : def.IsPole ? "power pole" : def.Layer == BuildLayer.Pipe ? "pipe" : def.PaintedZone ? "farm" : "building";
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
        }
        var bits = new List<string>();
        foreach (var kv in counts) bits.Add($"{kv.Value} {kv.Key}{(kv.Value == 1 ? "" : "s")}");
        return bits.Count == 0 ? "empty" : string.Join(", ", bits);
    }
}

public sealed partial class Simulation
{
    /// <summary>Whether a building can go into a layout: anything the player can build, not zones, piles or the lander.</summary>
    public static bool Copyable(Building b) =>
        b != null && b.Alive && b.Def.Buildable && !b.Def.IsPile && b.Def.Layer != BuildLayer.Zone;

    /// <summary>
    /// Copies everything the player built that touches the box (x0..x1, y0..y1, inclusive):
    /// buildings, belts and other conveyor parts with their facing and settings, power poles,
    /// farms, and pipes if <paramref name="pipes"/> is on. Plans and sites count too.
    /// Returns an empty layout if there was nothing to copy.
    /// </summary>
    public Layout CopyLayout(int x0, int y0, int x1, int y1, bool pipes = true)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        if (y1 < y0) (y0, y1) = (y1, y0);
        var found = new List<Building>();
        foreach (var b in Buildings)
        {
            if (!Copyable(b)) continue;
            if (b.Def.Layer == BuildLayer.Pipe && !pipes) continue;
            if (b.X > x1 || b.Y > y1 || b.X + b.W - 1 < x0 || b.Y + b.H - 1 < y0) continue;
            if (b.Mask != null && !MaskTouches(b, x0, y0, x1, y1)) continue;
            found.Add(b);
        }
        var l = new Layout();
        if (found.Count == 0) return l;
        int ox = int.MaxValue, oy = int.MaxValue, ex = int.MinValue, ey = int.MinValue;
        foreach (var b in found)
        {
            ox = Math.Min(ox, b.X); oy = Math.Min(oy, b.Y);
            ex = Math.Max(ex, b.X + b.W); ey = Math.Max(ey, b.Y + b.H);
        }
        l.W = ex - ox;
        l.H = ey - oy;
        foreach (var b in found)
        {
            var p = new LayoutPart
            {
                Type = b.Type, Dx = b.X - ox, Dy = b.Y - oy, W = b.W, H = b.H,
                Dir = b.Dir, Filter = b.Filter, Crop = b.Crop,
            };
            if (b.Type == BType.SmartSplitter) p.Rules = (int[])b.Rules.Clone();
            if (b.Mask != null) p.Mask = (bool[])b.Mask.Clone();
            if (b.Def.IsWarehouse && !b.Def.TakeOnly) p.Storage = (int[])b.Limit.Clone();
            l.Parts.Add(p);
        }
        return l;
    }

    private static bool MaskTouches(Building b, int x0, int y0, int x1, int y1)
    {
        for (int y = 0; y < b.H; y++)
        for (int x = 0; x < b.W; x++)
            if (b.Mask[y * b.W + x] && b.X + x >= x0 && b.X + x <= x1 && b.Y + y >= y0 && b.Y + y <= y1) return true;
        return false;
    }

    /// <summary>Whether one part of a layout fits with the layout's corner at (ox, oy).</summary>
    public bool CanPastePart(LayoutPart p, int ox, int oy, out string reason)
    {
        if (p.Mask != null)
        {
            if (!FreeBuild && !IsUnlocked(p.Type)) { reason = "Needs research"; return false; }
            for (int y = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++)
                if (p.Mask[y * p.W + x] && !CanFarmTile(ox + p.Dx + x, oy + p.Dy + y, out reason)) return false;
            reason = null;
            return true;
        }
        return CanPlace(p.Type, ox + p.Dx, oy + p.Dy, out reason);
    }

    /// <summary>
    /// Places a layout with its top-left corner at (ox, oy): every part that fits becomes a
    /// construction site (or a plan), with its facing and settings. Parts that don't fit
    /// (taken, off the shield, not researched, one-of-a-kind) are skipped.
    /// </summary>
    public (int placed, int skipped) PasteLayout(Layout layout, int ox, int oy, bool plan)
    {
        int placed = 0, skipped = 0;
        if (layout == null) return (0, 0);
        // Pipes first, then the rest: nothing on the main layer blocks a pipe, and roads
        // (which pipes over water need) are placed before pipes would look for them.
        foreach (var p in Ordered(layout))
        {
            if (!CanPastePart(p, ox, oy, out _)) { skipped++; continue; }
            Building b;
            if (p.Mask != null)
            {
                var tiles = new List<int>();
                for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                    if (p.Mask[y * p.W + x]) tiles.Add(Map.Idx(ox + p.Dx + x, oy + p.Dy + y));
                b = PlaceFarm(tiles, p.Crop, plan);
            }
            else b = Place(p.Type, ox + p.Dx, oy + p.Dy, plan, p.Dir);
            if (b == null) { skipped++; continue; }
            if (b.Type == BType.Loader) SetFilter(b, p.Filter);
            if (b.Def.IsWarehouse && p.Storage != null)
                for (int k = 0; k < p.Storage.Length && k < (int)Res.Count; k++)
                    if (p.Storage[k] > 0) SetLimit(b, (Res)k, p.Storage[k]);
            if (b.Type == BType.SmartSplitter && p.Rules != null)
                for (int k = 0; k < 3 && k < p.Rules.Length; k++) SetRule(b, k, p.Rules[k]);
            placed++;
        }
        if (placed > 0 && FreeBuild && !plan) SandboxFinishSites();
        return (placed, skipped);
    }

    /// <summary>Roads first (pipes and pumps over water need them), then everything else.</summary>
    private static IEnumerable<LayoutPart> Ordered(Layout l)
    {
        foreach (var p in l.Parts) if (p.Type == BType.Road) yield return p;
        foreach (var p in l.Parts) if (p.Type != BType.Road) yield return p;
    }
}

/// <summary>
/// The Layout Book: copied layouts the player chose to keep, shared by every game
/// (it lives next to the settings, not in a save). Pure C#: the game passes in the
/// file path, and SimCheck tests it with a temp file. Types and items are stored by
/// name, so new buildings or items never break an old book; unknown names are dropped.
/// </summary>
public sealed class LayoutBook
{
    public const int FileVersion = 1;
    public const int MaxNameLength = 40;
    public readonly string Path;
    public readonly List<Layout> Layouts = new();
    /// <summary>Set when the file couldn't be read (the book starts empty and isn't overwritten until the player saves).</summary>
    public string LoadError;

    public LayoutBook(string path)
    {
        Path = path;
    }

    public static string CleanName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
        return name.Length == 0 ? "Layout" : name;
    }

    /// <summary>A name not used yet: "Smelter line", "Smelter line 2", ...</summary>
    public string UniqueName(string name, Layout except = null)
    {
        name = CleanName(name);
        string candidate = name;
        for (int k = 2; Layouts.Exists(l => l != except && string.Equals(l.Name, candidate, StringComparison.OrdinalIgnoreCase)); k++)
            candidate = $"{name} {k}";
        return candidate;
    }

    /// <summary>Adds a copy of the layout under a unique name and writes the book.</summary>
    public Layout Add(Layout layout, string name)
    {
        var l = layout.Clone();
        l.Name = UniqueName(name);
        Layouts.Add(l);
        Save();
        return l;
    }

    public void Rename(Layout layout, string name)
    {
        if (!Layouts.Contains(layout)) return;
        layout.Name = UniqueName(name, layout);
        Save();
    }

    public void Delete(Layout layout)
    {
        if (Layouts.Remove(layout)) Save();
    }

    // ------------------------------------------------------------------ file

    private sealed class FileDto
    {
        public int Version { get; set; }
        public List<LayoutDto> Layouts { get; set; } = new();
    }

    private sealed class LayoutDto
    {
        public string Name { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public List<PartDto> Parts { get; set; } = new();
    }

    private sealed class PartDto
    {
        public string Type { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int W { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int H { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Dir { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Filter { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string> Rules { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Crop { get; set; }
        /// <summary>Farm shape, one string per row: '#' farmland, '.' not.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string> Mask { get; set; }
        /// <summary>Warehouses: item name to space allocated.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int> Storage { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public void Save()
    {
        var dto = new FileDto { Version = FileVersion };
        foreach (var l in Layouts) dto.Layouts.Add(ToDto(l));
        string dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(dto, Json));
        File.Move(tmp, Path, true);
        LoadError = null;
    }

    public static LayoutBook Load(string path)
    {
        var book = new LayoutBook(path);
        if (!File.Exists(path)) return book;
        try
        {
            var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), Json);
            if (dto?.Layouts != null)
                foreach (var ld in dto.Layouts)
                    if (FromDto(ld) is { IsEmpty: false } l) book.Layouts.Add(l);
        }
        catch (Exception e) { book.LoadError = e.Message; }
        return book;
    }

    private static LayoutDto ToDto(Layout l)
    {
        var d = new LayoutDto { Name = l.Name, W = l.W, H = l.H };
        foreach (var p in l.Parts)
        {
            var def = BuildingDefs.Get(p.Type);
            var pd = new PartDto { Type = p.Type.ToString(), X = p.Dx, Y = p.Dy, Dir = def.Rotates ? p.Dir : 0 };
            if (p.Type == BType.Loader && p.Filter != Res.Count) pd.Filter = p.Filter.ToString();
            if (p.Storage != null)
                for (int k = 0; k < p.Storage.Length && k < (int)Res.Count; k++)
                    if (p.Storage[k] > 0) (pd.Storage ??= new Dictionary<string, int>())[((Res)k).ToString()] = p.Storage[k];
            if (p.Type == BType.SmartSplitter && p.Rules != null)
            {
                pd.Rules = new List<string>();
                foreach (int r in p.Rules) pd.Rules.Add(RuleName(r));
            }
            if (p.Mask != null)
            {
                pd.W = p.W; pd.H = p.H;
                pd.Crop = p.Crop.ToString();
                pd.Mask = new List<string>();
                for (int y = 0; y < p.H; y++)
                {
                    var row = new char[p.W];
                    for (int x = 0; x < p.W; x++) row[x] = p.Mask[y * p.W + x] ? '#' : '.';
                    pd.Mask.Add(new string(row));
                }
            }
            d.Parts.Add(pd);
        }
        return d;
    }

    private static Layout FromDto(LayoutDto d)
    {
        var l = new Layout { Name = CleanName(d.Name) };
        foreach (var pd in d.Parts ?? new List<PartDto>())
        {
            if (!Enum.TryParse(pd.Type, out BType type) || !Enum.IsDefined(type)) continue;
            var def = BuildingDefs.Get(type);
            if (def == null || !def.Buildable) continue;
            var p = new LayoutPart { Type = type, Dx = pd.X, Dy = pd.Y, W = def.W, H = def.H, Dir = pd.Dir & 3 };
            if (pd.Filter != null && Enum.TryParse(pd.Filter, out Res f) && f != Res.Water) p.Filter = f;
            if (pd.Storage != null && def.IsWarehouse)
            {
                p.Storage = new int[(int)Res.Count];
                foreach (var kv in pd.Storage)
                    if (Enum.TryParse(kv.Key, out Res sr) && Enum.IsDefined(sr) && sr != Res.Water) p.Storage[(int)sr] = Math.Max(0, kv.Value);
            }
            if (type == BType.SmartSplitter)
            {
                p.Rules = new[] { SplitRules.Any, SplitRules.Any, SplitRules.Any };
                for (int k = 0; k < 3 && pd.Rules != null && k < pd.Rules.Count; k++) p.Rules[k] = ParseRule(pd.Rules[k]);
            }
            if (def.PaintedZone)
            {
                if (pd.Mask == null || pd.W <= 0 || pd.H <= 0 || pd.Mask.Count != pd.H) continue;
                p.W = pd.W; p.H = pd.H;
                p.Mask = new bool[p.W * p.H];
                for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W && x < pd.Mask[y].Length; x++)
                    p.Mask[y * p.W + x] = pd.Mask[y][x] == '#';
                p.Crop = Enum.TryParse(pd.Crop, out Crop c) ? c : Crop.Vegetables;
            }
            l.Parts.Add(p);
        }
        // Recompute the size from the parts, in case the file was edited by hand.
        int ex = 0, ey = 0;
        foreach (var p in l.Parts) { ex = Math.Max(ex, p.Dx + p.W); ey = Math.Max(ey, p.Dy + p.H); }
        l.W = ex; l.H = ey;
        return l;
    }

    private static string RuleName(int r) => r switch
    {
        SplitRules.Any => "Any",
        SplitRules.Rest => "Rest",
        SplitRules.Overflow => "Overflow",
        SplitRules.None => "Nothing",
        _ => r >= 0 && r < (int)Res.Count ? ((Res)r).ToString() : "Any",
    };

    private static int ParseRule(string s) => s switch
    {
        "Any" => SplitRules.Any,
        "Rest" => SplitRules.Rest,
        "Overflow" => SplitRules.Overflow,
        "Nothing" => SplitRules.None,
        _ => Enum.TryParse(s, out Res r) && r != Res.Water && r != Res.Count ? (int)r : SplitRules.Any,
    };
}
