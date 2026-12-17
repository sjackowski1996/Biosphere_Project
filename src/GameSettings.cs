using Biosphere.Sim;
using Godot;

namespace Biosphere;

/// <summary>
/// Player options, kept in user://settings.cfg and applied at startup.
/// Saves live in user://saves (on Windows: %APPDATA%\Godot\app_userdata\The Biosphere Project).
/// </summary>
public sealed class GameSettings
{
    private const string FilePath = "user://settings.cfg";
    public const string SavesFolder = "user://saves";

    public bool Fullscreen;
    public bool VSync = true;
    public float UiScale = 1f;
    public bool Autosave = true;
    public float MasterVolume = 0.8f;
    public bool EdgePan;

    private static GameSettings _current;
    public static GameSettings Current => _current ??= Load();

    private static SaveGames _saves;
    /// <summary>The save slots folder, shared by the title screen and the pause menu.</summary>
    public static SaveGames Saves => _saves ??= new SaveGames(ProjectSettings.GlobalizePath(SavesFolder));

    public const string LayoutBookFile = "user://layout_book.json";
    private static LayoutBook _layouts;
    /// <summary>The Layout Book: saved copy-paste layouts, shared by every game (not part of any save).</summary>
    public static LayoutBook Layouts => _layouts ??= LayoutBook.Load(ProjectSettings.GlobalizePath(LayoutBookFile));

    public static GameSettings Load()
    {
        var s = new GameSettings();
        var cfg = new ConfigFile();
        if (cfg.Load(FilePath) != Error.Ok) return s;
        s.Fullscreen = (bool)cfg.GetValue("display", "fullscreen", s.Fullscreen);
        s.VSync = (bool)cfg.GetValue("display", "vsync", s.VSync);
        s.UiScale = Mathf.Clamp((float)cfg.GetValue("display", "ui_scale", s.UiScale), 0.75f, 1.5f);
        s.Autosave = (bool)cfg.GetValue("game", "autosave", s.Autosave);
        s.EdgePan = (bool)cfg.GetValue("game", "edge_pan", s.EdgePan);
        s.MasterVolume = Mathf.Clamp((float)cfg.GetValue("audio", "master", s.MasterVolume), 0f, 1f);
        return s;
    }

    public void Save()
    {
        var cfg = new ConfigFile();
        cfg.SetValue("display", "fullscreen", Fullscreen);
        cfg.SetValue("display", "vsync", VSync);
        cfg.SetValue("display", "ui_scale", UiScale);
        cfg.SetValue("game", "autosave", Autosave);
        cfg.SetValue("game", "edge_pan", EdgePan);
        cfg.SetValue("audio", "master", MasterVolume);
        cfg.Save(FilePath);
    }

    /// <summary>Pushes the options to the window and audio.</summary>
    public void Apply(Window window)
    {
        if (DisplayServer.GetName() != "headless")
        {
            var mode = Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
            if (DisplayServer.WindowGetMode() != mode) DisplayServer.WindowSetMode(mode);
            DisplayServer.WindowSetVsyncMode(VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        }
        window.ContentScaleFactor = UiScale;
        int bus = AudioServer.GetBusIndex("Master");
        AudioServer.SetBusVolumeDb(bus, MasterVolume <= 0.001f ? -80f : Mathf.LinearToDb(MasterVolume));
        AudioServer.SetBusMute(bus, MasterVolume <= 0.001f);
    }
}
