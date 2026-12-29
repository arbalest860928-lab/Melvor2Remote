using System.Diagnostics;

namespace Melvor2Remote.Core;

/// <summary>
/// Adds up the main-thread time this mod takes from launch until shortly after a save is open,
/// so a slow start can be told apart from the game's own loading. Reports once, then does nothing.
/// </summary>
public sealed class StartupCost(Action<string> log, double inGameSeconds = 30)
{
    private double _loadMs;
    private double _menuMs;
    private double _gameMs;
    private double _longestMs;
    private long _gameSince;

    public bool Done { get; private set; }

    public void AddLoad(double ms) => _loadMs += ms;

    public void AddFrame(double ms, bool inGame) => AddFrame(ms, inGame, Stopwatch.GetTimestamp());

    public void AddFrame(double ms, bool inGame, long now)
    {
        if (Done) return;
        if (_gameSince == 0)
        {
            if (!inGame)
            {
                _menuMs += ms;
                return;
            }
            _gameSince = now;
        }

        _gameMs += ms;
        _longestMs = Math.Max(_longestMs, ms);
        if (Stopwatch.GetElapsedTime(_gameSince, now).TotalSeconds < inGameSeconds) return;

        Done = true;
        log(FormattableString.Invariant(
            $"Startup cost on the game's main thread: load {_loadMs:0} ms, menus {_menuMs:0} ms, first {inGameSeconds:0} s in game {_gameMs:0} ms (longest frame {_longestMs:0} ms)."));
    }
}
