using Godot;

namespace Biosphere;

/// <summary>
/// Developer sandbox for playtesting: free and instant building, unlock all
/// research, fill storage, skip to night and send raids. Toggled with F12 or the
/// --sandbox launch flag.
///
/// It only exists when the game runs on the Godot editor binary (pressing Play in
/// the editor, or running the editor exe with the project). Exported builds, debug
/// or release, don't have the "editor" feature, so F12 does nothing and the
/// --sandbox flag is ignored there.
/// </summary>
public static class DevSandbox
{
    /// <summary>True only when running from the Godot editor.</summary>
    public static bool Available => OS.HasFeature("editor");

    /// <summary>
    /// Free build stays on for the rest of the session once switched on, so it
    /// carries over when you load a save or restart. It is never written to saves.
    /// </summary>
    public static bool FreeBuild;

    /// <summary>Open the sandbox panel when the next game starts (--sandbox).</summary>
    public static bool OpenPanelOnStart;

    /// <summary>Unlock all research and fill storage when the next new game starts (--sandbox=full).</summary>
    public static bool FullOnStart;
}
