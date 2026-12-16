using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Biosphere.Sim;

/// <summary>What a save slot shows in the Load Game list, plus where the camera was.</summary>
public sealed class SaveInfo
{
    public string Path;
    public string Name;
    public DateTime SavedUtc;
    public int Day;
    public string Clock;
    public int Population;
    public string Seed;
    public Difficulty Difficulty;
    public bool Autosave;
    public bool GameOver;
    // View state, restored on load. Not part of the simulation.
    public float CameraX = -1, CameraY = -1, Zoom = 1;
    /// <summary>Set when the file can't be read; the list still shows it so it can be deleted.</summary>
    public string Error;
}

/// <summary>
/// Save slots on disk. Each file is a small readable header (for the Load Game
/// list) followed by the gzipped simulation. Pure C#: the game passes in the
/// folder, and SimCheck tests it with a temp folder.
/// </summary>
public sealed class SaveGames
{
    public const string Extension = ".biosave";
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("BIOSAVE");
    private const int HeaderVersion = 1;
    public const string AutosavePrefix = "Autosave";
    public const int AutosaveSlots = 3;

    public readonly string Folder;

    public SaveGames(string folder)
    {
        Folder = folder;
    }

    /// <summary>Every save, newest first.</summary>
    public List<SaveInfo> List()
    {
        var list = new List<SaveInfo>();
        if (!Directory.Exists(Folder)) return list;
        foreach (string path in Directory.GetFiles(Folder, "*" + Extension))
        {
            SaveInfo info;
            try
            {
                using var f = File.OpenRead(path);
                using var r = new BinaryReader(f, Encoding.UTF8);
                info = ReadHeader(r);
            }
            catch (Exception e)
            {
                info = new SaveInfo { Name = System.IO.Path.GetFileNameWithoutExtension(path), SavedUtc = File.GetLastWriteTimeUtc(path), Error = Friendly(e) };
            }
            info.Path = path;
            list.Add(info);
        }
        list.Sort((a, b) => b.SavedUtc.CompareTo(a.SavedUtc));
        return list;
    }

    /// <summary>The newest save that can be read, for Continue.</summary>
    public SaveInfo Latest()
    {
        foreach (var s in List()) if (s.Error == null) return s;
        return null;
    }

    public bool Exists(string name) => File.Exists(PathFor(name));

    public string PathFor(string name) => System.IO.Path.Combine(Folder, FileNameFor(name) + Extension);

    /// <summary>Turns a save name into a safe file name.</summary>
    public static string FileNameFor(string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in (name ?? "").Trim())
            sb.Append(char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_');
        string s = sb.ToString().Trim();
        if (s.Length == 0) s = "Save";
        return s.Length > 60 ? s[..60] : s;
    }

    /// <summary>Writes a save. Goes through a temp file so a crash mid-write never ruins the old one.</summary>
    public SaveInfo Save(Simulation sim, string name, float cameraX = -1, float cameraY = -1, float zoom = 1, bool autosave = false)
    {
        Directory.CreateDirectory(Folder);
        var info = new SaveInfo
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Save" : name.Trim(),
            SavedUtc = DateTime.UtcNow,
            Day = sim.Day.Day,
            Clock = sim.Day.Clock,
            Population = sim.Population,
            Seed = sim.Settings.Seed,
            Difficulty = sim.Settings.Difficulty,
            Autosave = autosave,
            GameOver = sim.IsGameOver,
            CameraX = cameraX,
            CameraY = cameraY,
            Zoom = zoom,
        };
        string path = PathFor(info.Name);
        string tmp = path + ".tmp";
        using (var f = File.Create(tmp))
        {
            using (var w = new BinaryWriter(f, Encoding.UTF8, leaveOpen: true)) WriteHeader(w, info);
            using var gz = new GZipStream(f, CompressionLevel.Fastest);
            using var bw = new BinaryWriter(gz, Encoding.UTF8);
            sim.WriteState(bw);
        }
        File.Move(tmp, path, overwrite: true);
        info.Path = path;
        return info;
    }

    /// <summary>Saves into the oldest of the rotating autosave slots.</summary>
    public SaveInfo Autosave(Simulation sim, float cameraX = -1, float cameraY = -1, float zoom = 1)
    {
        string oldest = null;
        DateTime oldestTime = DateTime.MaxValue;
        for (int i = 1; i <= AutosaveSlots; i++)
        {
            string n = $"{AutosavePrefix} {i}";
            string p = PathFor(n);
            if (!File.Exists(p)) { oldest = n; break; }
            var t = File.GetLastWriteTimeUtc(p);
            if (t < oldestTime) { oldestTime = t; oldest = n; }
        }
        return Save(sim, oldest, cameraX, cameraY, zoom, autosave: true);
    }

    public (Simulation sim, SaveInfo info) Load(string path)
    {
        using var f = File.OpenRead(path);
        using var r = new BinaryReader(f, Encoding.UTF8, leaveOpen: true);
        var info = ReadHeader(r);
        info.Path = path;
        using var gz = new GZipStream(f, CompressionMode.Decompress);
        using var br = new BinaryReader(gz, Encoding.UTF8);
        var sim = Simulation.ReadState(br);
        return (sim, info);
    }

    public void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void WriteHeader(BinaryWriter w, SaveInfo s)
    {
        w.Write(Magic);
        w.Write(HeaderVersion);
        w.Write(s.Name);
        w.Write(s.SavedUtc.Ticks);
        w.Write(s.Day);
        w.Write(s.Clock ?? "");
        w.Write(s.Population);
        w.Write(s.Seed ?? "");
        w.Write((int)s.Difficulty);
        w.Write(s.Autosave);
        w.Write(s.GameOver);
        w.Write(s.CameraX);
        w.Write(s.CameraY);
        w.Write(s.Zoom);
    }

    private static SaveInfo ReadHeader(BinaryReader r)
    {
        var magic = r.ReadBytes(Magic.Length);
        if (magic.Length != Magic.Length || !magic.AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException("Not a Biosphere save.");
        int version = r.ReadInt32();
        if (version > HeaderVersion) throw new InvalidDataException("This save was made by a newer version of the game.");
        return new SaveInfo
        {
            Name = r.ReadString(),
            SavedUtc = new DateTime(r.ReadInt64(), DateTimeKind.Utc),
            Day = r.ReadInt32(),
            Clock = r.ReadString(),
            Population = r.ReadInt32(),
            Seed = r.ReadString(),
            Difficulty = (Difficulty)r.ReadInt32(),
            Autosave = r.ReadBoolean(),
            GameOver = r.ReadBoolean(),
            CameraX = r.ReadSingle(),
            CameraY = r.ReadSingle(),
            Zoom = r.ReadSingle(),
        };
    }

    /// <summary>A short message for the Load Game list.</summary>
    public static string Friendly(Exception e) => e switch
    {
        InvalidDataException => e.Message,
        EndOfStreamException => "This save file is incomplete or damaged.",
        IOException => "Couldn't read this file: " + e.Message,
        _ => "Couldn't read this save (" + e.GetType().Name + ").",
    };
}
