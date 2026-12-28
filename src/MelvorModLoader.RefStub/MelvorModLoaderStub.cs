// Compile-time-only public API contract stub for building against MelvorModLoader
// without bundling its binary. Never shipped in releases; at runtime the real
// MelvorModLoader.dll installed by the player is loaded.

using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.GameMenus;
using Godot;

namespace MelvorModLoader;

public interface IMod
{
    void OnLoad(ModContext ctx);
}

public readonly record struct KeyChord(Key Key, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    public static readonly KeyChord None = new(Key.None);
    public bool IsNone => Key == Key.None;
    public override string ToString() => IsNone ? "" :
        (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + OS.GetKeycodeString(Key);
}

public sealed class ModWindow
{
    internal ModWindow(string id, string mod, string title, KeyChord defaultKey)
    {
        Id = id;
        Mod = mod;
        Title = title;
        DefaultKey = defaultKey;
        Key = defaultKey;
    }

    public string Id { get; }
    public string Mod { get; }
    public string Title { get; }
    public KeyChord DefaultKey { get; }
    public KeyChord Key { get; internal set; }
    public string KeyLabel => Key.ToString();
    public event Action? Changed { add { } remove { } }
    public void Press() => throw new NotSupportedException("Compile-time stub only.");
}

public sealed class ModContext
{
    public string Name { get; } = string.Empty;
    public string Directory { get; } = string.Empty;
    public SceneTree Tree { get; } = null!;
    public void Log(string message) => throw new NotSupportedException("Compile-time stub only.");
    public ModWindow AddWindow(string title, Action toggle, Key defaultKey = Key.None) =>
        throw new NotSupportedException("Compile-time stub only.");
    public event Action Frame { add { } remove { } }
}

public static class GameAccess
{
    public static Game? CurrentGame => throw new NotSupportedException("Compile-time stub only.");
    public static GameView? FindGameView() => throw new NotSupportedException("Compile-time stub only.");
    public static T? FindNode<T>(Node? root = null) where T : Node =>
        throw new NotSupportedException("Compile-time stub only.");
    public static bool IsComputingOffline => throw new NotSupportedException("Compile-time stub only.");
}

public static class Loader
{
    public static string Version => "0.3.2";
    public static IReadOnlyList<string> LoadedMods => Array.Empty<string>();
    public static IReadOnlyList<string> FailedMods => Array.Empty<string>();
    public static IReadOnlyList<string> StoppedMods => Array.Empty<string>();
}
