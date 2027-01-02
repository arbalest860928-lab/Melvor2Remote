using System.Text.Json;
using System.Text.Json.Serialization;

namespace Melvor2Remote.Core;

public sealed class PairedDeviceEntry
{
    public string TokenHash { get; set; } = "";
    public string Label { get; set; } = "";
    public long PairedAtUnixMs { get; set; }
}

public sealed class RemoteConfigData
{
    public int Port { get; set; } = 17842;
    public string SelectedInterfaceIp { get; set; } = "";
    public bool AllowControls { get; set; } = false;
    public bool AutoStart { get; set; } = false;
    public bool KeepPairedAndControlsOnRestart { get; set; } = false;
    public string AutoEatMode { get; set; } = "default";
    public int CustomAutoEatPercent { get; set; } = 25;
    /// <summary>The eating strategy to return to when the level allows it again. Empty: none was switched off.</summary>
    public string PausedAutoEatMode { get; set; } = "";
    /// <summary>Kept while the level is too low for it; see <see cref="ExtraContent.PicksStance"/>.</summary>
    public bool AutoStance { get; set; }
    /// <summary>Shared by everything that uses food; see <see cref="ExtraContent.ManagesFood"/>.</summary>
    public bool OptimalFood { get; set; }
    /// <summary>Test builds had two switches for what <see cref="OptimalFood"/> does. Only read while loading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AutoNextFood { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? StopWithoutFood { get; set; }
    public int GainsWindowMinutes { get; set; } = 60;
    /// <summary>See <see cref="ExtraContent"/>. Null only while loading a file from before levels existed.</summary>
    public int? ExtraContentLevel { get; set; }
    public bool DiscordEnabled { get; set; } = false;
    public string DiscordWebhookUrl { get; set; } = "";
    public bool DiscordNotifyCombat { get; set; } = true;
    public bool DiscordNotifyIdle { get; set; } = true;
    public bool DiscordNotifyBankFull { get; set; } = true;
    public bool DiscordNotifyFarming { get; set; } = true;
    public List<PairedDeviceEntry> PairedDevices { get; set; } = new();
}

/// <summary>
/// Stores mod settings solely in mods/Melvor2Remote/remote-config.json.
/// Never touches the game's save files.
/// </summary>
public sealed class RemoteConfig
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private RemoteConfigData _data;

    public RemoteConfig(string directory)
    {
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "remote-config.json");
        _data = LoadInternal();
    }

    private RemoteConfigData LoadInternal()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                string json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<RemoteConfigData>(json, RemoteJson.IndentedOptions);
                if (loaded != null)
                {
                    if (!loaded.KeepPairedAndControlsOnRestart)
                    {
                        loaded.AllowControls = false;
                        loaded.PairedDevices = new List<PairedDeviceEntry>();
                    }
                    if (loaded.Port is <= 0 or > 65535) loaded.Port = 17842;
                    loaded.CustomAutoEatPercent = Math.Clamp(loaded.CustomAutoEatPercent, 5, 95);
                    // Anything but an explicit choice of the mod's own modes means the game's own eating rules.
                    if (loaded.AutoEatMode is not ("optimal" or "custom")) loaded.AutoEatMode = "default";
                    if (loaded.PausedAutoEatMode is not ("optimal" or "custom")) loaded.PausedAutoEatMode = "";
                    loaded.OptimalFood |= loaded.AutoNextFood == true || loaded.StopWithoutFood == true;
                    loaded.AutoNextFood = loaded.StopWithoutFood = null;
                    loaded.GainsWindowMinutes = Math.Clamp(loaded.GainsWindowMinutes, 1, 1440);
                    loaded.DiscordWebhookUrl ??= "";
                    loaded.ExtraContentLevel = Math.Clamp(loaded.ExtraContentLevel ?? ExtraContent.LevelBeforeLevelsExisted, ExtraContent.GameOnly, ExtraContent.Features);
                    ApplyExtraContentLevel(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to safe defaults if file is missing or malformed.
        }
        return new RemoteConfigData { ExtraContentLevel = ExtraContent.DefaultLevel };
    }

    /// <summary>
    /// The mod's own eating strategies only exist on the level that has features. Below it the game decides, and the
    /// strategy is kept aside until the level is back.
    /// </summary>
    private static void ApplyExtraContentLevel(RemoteConfigData data)
    {
        int level = data.ExtraContentLevel ?? ExtraContent.DefaultLevel;
        if (ExtraContent.StopsEatingStrategy(data, level))
        {
            data.PausedAutoEatMode = data.AutoEatMode;
            data.AutoEatMode = "default";
        }
        else if (level >= ExtraContent.Features && data.PausedAutoEatMode != "")
        {
            if (data.AutoEatMode == "default") data.AutoEatMode = data.PausedAutoEatMode;
            data.PausedAutoEatMode = "";
        }
    }

    public RemoteConfigData Snapshot()
    {
        lock (_lock)
        {
            return new RemoteConfigData
            {
                Port = _data.Port,
                SelectedInterfaceIp = _data.SelectedInterfaceIp,
                AllowControls = _data.AllowControls,
                AutoStart = _data.AutoStart,
                KeepPairedAndControlsOnRestart = _data.KeepPairedAndControlsOnRestart,
                AutoEatMode = _data.AutoEatMode,
                CustomAutoEatPercent = _data.CustomAutoEatPercent,
                PausedAutoEatMode = _data.PausedAutoEatMode,
                AutoStance = _data.AutoStance,
                OptimalFood = _data.OptimalFood,
                GainsWindowMinutes = _data.GainsWindowMinutes,
                ExtraContentLevel = _data.ExtraContentLevel,
                DiscordEnabled = _data.DiscordEnabled,
                DiscordWebhookUrl = _data.DiscordWebhookUrl,
                DiscordNotifyCombat = _data.DiscordNotifyCombat,
                DiscordNotifyIdle = _data.DiscordNotifyIdle,
                DiscordNotifyBankFull = _data.DiscordNotifyBankFull,
                DiscordNotifyFarming = _data.DiscordNotifyFarming,
                PairedDevices = _data.PairedDevices.Select(d => new PairedDeviceEntry
                {
                    TokenHash = d.TokenHash,
                    Label = d.Label,
                    PairedAtUnixMs = d.PairedAtUnixMs
                }).ToList()
            };
        }
    }

    /// <summary>Reads a few settings without copying all of them, for code that runs on every tick of the game.</summary>
    public T Read<T>(Func<RemoteConfigData, T> read)
    {
        lock (_lock) return read(_data);
    }

    public void Update(Action<RemoteConfigData> mutate)
    {
        lock (_lock)
        {
            mutate(_data);
            _data.CustomAutoEatPercent = Math.Clamp(_data.CustomAutoEatPercent, 5, 95);
            _data.GainsWindowMinutes = Math.Clamp(_data.GainsWindowMinutes, 1, 1440);
            _data.DiscordWebhookUrl ??= "";
            ApplyExtraContentLevel(_data);
            SaveInternal();
        }
    }

    private void SaveInternal()
    {
        var copy = new RemoteConfigData
        {
            Port = _data.Port,
            SelectedInterfaceIp = _data.SelectedInterfaceIp,
            AllowControls = _data.KeepPairedAndControlsOnRestart && _data.AllowControls,
            AutoStart = _data.AutoStart,
            KeepPairedAndControlsOnRestart = _data.KeepPairedAndControlsOnRestart,
            AutoEatMode = _data.AutoEatMode,
            CustomAutoEatPercent = _data.CustomAutoEatPercent,
            PausedAutoEatMode = _data.PausedAutoEatMode,
            AutoStance = _data.AutoStance,
            OptimalFood = _data.OptimalFood,
            GainsWindowMinutes = _data.GainsWindowMinutes,
            ExtraContentLevel = _data.ExtraContentLevel,
            DiscordEnabled = _data.DiscordEnabled,
            DiscordWebhookUrl = _data.DiscordWebhookUrl,
            DiscordNotifyCombat = _data.DiscordNotifyCombat,
            DiscordNotifyIdle = _data.DiscordNotifyIdle,
            DiscordNotifyBankFull = _data.DiscordNotifyBankFull,
            DiscordNotifyFarming = _data.DiscordNotifyFarming,
            PairedDevices = _data.KeepPairedAndControlsOnRestart
                ? _data.PairedDevices
                : new List<PairedDeviceEntry>()
        };

        string tmpPath = _filePath + ".tmp";
        File.WriteAllText(tmpPath, JsonSerializer.Serialize(copy, RemoteJson.IndentedOptions));
        File.Move(tmpPath, _filePath, overwrite: true);
    }
}
