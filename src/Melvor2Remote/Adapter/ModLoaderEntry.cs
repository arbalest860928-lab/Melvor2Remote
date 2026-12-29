using Godot;
using Melvor2Remote.Core;
using Melvor2Remote.GameBridge;
using Melvor2Remote.InGameUI;
using Melvor2Remote.Server;
using MelvorModLoader;

namespace Melvor2Remote.Adapter;

/// <summary>
/// Thin Melvor Mod Loader entry adapter. This is the ONLY file in the repository
/// that references MelvorModLoader so the core remote engine remains loader-agnostic.
/// </summary>
public sealed class ModLoaderEntry : IMod
{
    private MainThreadDispatcher? _dispatcher;
    private MelvorGameBridge? _bridge;
    private RemoteHttpServer? _server;
    private ControlPanelWindow? _panel;

    public void OnLoad(ModContext ctx)
    {
        var config = new RemoteConfig(ctx.Directory);
        var auth = new AuthManager(config);
        var discord = new DiscordAlertNotifier(config, log: ctx.Log);
        _dispatcher = new MainThreadDispatcher(ctx.Log);

        _bridge = new MelvorGameBridge(
            _dispatcher,
            config,
            () => GameAccess.CurrentGame,
            () => GameAccess.IsComputingOffline,
            ctx.Log,
            discord);

        _server = new RemoteHttpServer(_bridge, auth, config, ctx.Log, discord);
        _panel = new ControlPanelWindow(ctx.Tree, config, auth, _server, ctx.Log, discord);

        try
        {
            var win = ctx.AddWindow("Melvor2Remote", _panel.Toggle, Key.F4);
            _panel.SetKeyLabel(win.KeyLabel);
            win.Changed += () => _panel.SetKeyLabel(win.KeyLabel);
        }
        catch (MissingMethodException)
        {
            ctx.Log("Older loader detected without Mods menu hotkey API; press F4 fallback.");
        }

        ctx.Frame += () =>
        {
            _bridge?.OnMainThreadFrame();
            _panel?.OnMainThreadFrame();
        };

        ctx.Tree.Root.TreeExiting += () =>
        {
            _bridge?.Shutdown();
            _server?.Dispose();
        };

        _panel.AutoStartIfEnabled();
        ctx.Log($"Melvor2Remote v1.0.0 ready (loader {Loader.Version}).");
    }
}
