using System.Diagnostics;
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
    private sealed record Services(MelvorGameBridge Bridge, RemoteHttpServer Server, ControlPanelWindow Panel, UpdateChecker Updates);

    private Task<Services>? _setup;

    public void OnLoad(ModContext ctx)
    {
        long began = Stopwatch.GetTimestamp();
        var cost = new StartupCost(ctx.Log);

        // Reading the settings and opening the port need nothing from the game, so they must not hold up its
        // main thread, which is still starting the game here. Nothing in Setup may touch the scene tree.
        string directory = ctx.Directory;
        SceneTree tree = ctx.Tree;
        _setup = Task.Run(() => Setup(directory, tree, ctx.Log));

        Func<string>? keyLabel = null;
        try
        {
            // F4 in the instant before setup is done waits for it, rather than losing the key press.
            var win = ctx.AddWindow("Melvor2Remote", () => Ready().Panel.Toggle(), Key.F4);
            keyLabel = () => win.KeyLabel;
            win.Changed += () => Ready().Panel.SetKeyLabel(win.KeyLabel);
        }
        catch (MissingMethodException)
        {
            ctx.Log("Older loader detected without Mods menu hotkey API; press F4 fallback.");
        }

        ctx.Frame += () =>
        {
            if (!_setup.IsCompleted) return;
            long frameBegan = Stopwatch.GetTimestamp();
            // Rethrows a failed setup, which the loader reports to the player as a stopped mod.
            Services s = Ready();
            if (keyLabel != null)
            {
                s.Panel.SetKeyLabel(keyLabel());
                keyLabel = null;
            }
            s.Bridge.OnMainThreadFrame();
            s.Panel.OnMainThreadFrame();
            if (!cost.Done) cost.AddFrame(Stopwatch.GetElapsedTime(frameBegan).TotalMilliseconds, s.Bridge.IsGameOpen);
        };

        ctx.Tree.Root.TreeExiting += () =>
        {
            try { _setup.Wait(); } catch (AggregateException) { return; }
            Ready().Bridge.Shutdown();
            Ready().Server.Dispose();
            Ready().Updates.Dispose();
        };

        cost.AddLoad(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
    }

    private Services Ready() => _setup!.GetAwaiter().GetResult();

    private static Services Setup(string directory, SceneTree tree, Action<string> log)
    {
        long began = Stopwatch.GetTimestamp();
        var config = new RemoteConfig(directory);
        var auth = new AuthManager(config);
        var discord = new DiscordAlertNotifier(config, log: log);
        var updates = new UpdateChecker(ModVersion.Current, log);

        var bridge = new MelvorGameBridge(
            new MainThreadDispatcher(log),
            config,
            () => GameAccess.CurrentGame,
            () => GameAccess.IsComputingOffline,
            log,
            discord,
            updates);

        var server = new RemoteHttpServer(bridge, auth, config, log, discord, updates);
        var panel = new ControlPanelWindow(tree, config, auth, server, log, discord, updates);
        panel.AutoStartIfEnabled();
        updates.Start();

        using var process = Process.GetCurrentProcess();
        double sinceLaunch = (DateTime.Now - process.StartTime).TotalSeconds;
        log(FormattableString.Invariant(
            $"Melvor2Remote v{ModVersion.Current} ready (loader {Loader.Version}), {sinceLaunch:0.0} s after the game was launched; set up in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms in the background."));
        return new Services(bridge, server, panel, updates);
    }
}
