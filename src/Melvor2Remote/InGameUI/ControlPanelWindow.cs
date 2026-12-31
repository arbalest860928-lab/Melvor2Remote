using Godot;
using Melvor2Remote.Core;
using Melvor2Remote.QrCode;
using Melvor2Remote.Server;

namespace Melvor2Remote.InGameUI;

/// <summary>
/// Dark + gold Godot CanvasLayer window for configuring Melvor2Remote inside the game.
/// Registered with the loader's Mods menu (F1) so players can rebind or disable its hotkey.
/// </summary>
public sealed class ControlPanelWindow
{
    private readonly SceneTree _tree;
    private readonly RemoteConfig _config;
    private readonly AuthManager _auth;
    private readonly RemoteHttpServer _server;
    private readonly DiscordAlertNotifier _discord;
    private readonly Action<string> _log;
    private readonly UpdateChecker? _updates;

    private CanvasLayer? _layer;
    private OptionButton? _networkSelect;
    private Button? _startStopBtn;
    private TextureRect? _qrRect;
    private Label? _urlLabel;
    private Label? _codeLabel;
    private Label? _statusLabel;
    private LinkButton? _updateLink;
    private CheckBox? _allowControlsBox;
    private CheckBox? _autoStartBox;
    private CheckBox? _keepPairedBox;
    private CheckBox? _discordEnableBox;
    private LineEdit? _discordUrlEdit;
    private Button? _discordSaveBtn;
    private Button? _discordHintsBtn;
    private Button? _discordTestBtn;
    private Control? _hintsOverlay;
    private Button? _closeBtn;

    private List<NetworkEndpointOption> _endpoints = new();
    private string _keyLabel = "F4";
    private bool _refreshQueued;
    private volatile string? _pendingDiscordStatus;

    public ControlPanelWindow(
        SceneTree tree,
        RemoteConfig config,
        AuthManager auth,
        RemoteHttpServer server,
        Action<string> log,
        DiscordAlertNotifier? discord = null,
        UpdateChecker? updates = null)
    {
        _tree = tree;
        _config = config;
        _auth = auth;
        _server = server;
        _log = log;
        _discord = discord ?? new DiscordAlertNotifier(config, log: log);
        _updates = updates;
        _server.StateChanged += () => _refreshQueued = true;
        if (_updates != null) _updates.Changed += () => _refreshQueued = true;
    }

    public void SetKeyLabel(string keyLabel)
    {
        _keyLabel = keyLabel ?? "";
        if (_closeBtn != null && GodotObject.IsInstanceValid(_closeBtn))
            _closeBtn.Text = string.IsNullOrEmpty(_keyLabel) ? "Close" : $"Close ({_keyLabel})";
    }

    public void Toggle()
    {
        if (_layer == null || !GodotObject.IsInstanceValid(_layer))
            BuildWindow();

        if (_layer == null) return;
        _layer.Visible = !_layer.Visible;
        if (_layer.Visible)
        {
            PopulateNetworks();
            RefreshUi();
            // Each time, so that setting up HTTPS while the game runs is noticed. The QR code is redrawn if it changes.
            _ = _server.CheckHttpsAddressAsync();
        }
        else if (_hintsOverlay != null && GodotObject.IsInstanceValid(_hintsOverlay))
        {
            _hintsOverlay.Visible = false;
        }
    }

    public void OnMainThreadFrame()
    {
        string? status = _pendingDiscordStatus;
        if (status != null)
        {
            _pendingDiscordStatus = null;
            if (_statusLabel != null && GodotObject.IsInstanceValid(_statusLabel))
                _statusLabel.Text = status;
        }
        if (_refreshQueued)
        {
            _refreshQueued = false;
            if (_layer != null && GodotObject.IsInstanceValid(_layer) && _layer.Visible)
                RefreshUi();
        }
    }

    public void AutoStartIfEnabled()
    {
        var snap = _config.Snapshot();
        if (!snap.AutoStart) return;
        // The window (and its network list) does not exist yet, so look the addresses up directly.
        string ip = NetworkDiscovery.ResolveStartIp(snap.SelectedInterfaceIp, NetworkDiscovery.GetAvailableEndpoints());
        try
        {
            _server.Start(ip, snap.Port);
        }
        catch (Exception ex)
        {
            _log($"Auto-start failed: {ex.Message}");
        }
    }

    private void BuildWindow()
    {
        _layer = new CanvasLayer { Layer = 112, Visible = false, Name = "Melvor2RemotePanel" };

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(center);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(480, 0) };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.067f, 0.075f, 0.094f, 0.98f),
            BorderColor = new Color(0.898f, 0.722f, 0.294f, 0.85f)
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(16);
        style.SetContentMarginAll(20);
        panel.AddThemeStyleboxOverride("panel", style);
        center.AddChild(panel);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        panel.AddChild(root);

        var title = new Label { Text = "Melvor2Remote" };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", new Color(0.898f, 0.722f, 0.294f));
        root.AddChild(title);

        _statusLabel = new Label { Text = "Stopped" };
        _statusLabel.AddThemeFontSizeOverride("font_size", 13);
        _statusLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.84f));
        root.AddChild(_statusLabel);

        _updateLink = new LinkButton { Visible = false };
        _updateLink.AddThemeFontSizeOverride("font_size", 13);
        _updateLink.AddThemeColorOverride("font_color", new Color(0.97f, 0.44f, 0.44f));
        root.AddChild(_updateLink);

        var netRow = new HBoxContainer();
        netRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(netRow);

        _networkSelect = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _networkSelect.ItemSelected += OnNetworkSelected;
        netRow.AddChild(_networkSelect);

        _startStopBtn = new Button { Text = "Start", CustomMinimumSize = new Vector2(90, 0) };
        _startStopBtn.Pressed += OnStartStopPressed;
        netRow.AddChild(_startStopBtn);

        var qrCenter = new CenterContainer();
        root.AddChild(qrCenter);

        var qrBg = new PanelContainer { CustomMinimumSize = new Vector2(216, 216) };
        var qrStyle = new StyleBoxFlat { BgColor = Colors.White };
        qrStyle.SetCornerRadiusAll(12);
        qrStyle.SetContentMarginAll(8);
        qrBg.AddThemeStyleboxOverride("panel", qrStyle);
        qrCenter.AddChild(qrBg);

        _qrRect = new TextureRect
        {
            CustomMinimumSize = new Vector2(200, 200),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        qrBg.AddChild(_qrRect);

        _urlLabel = new Label
        {
            Text = "Press Start to generate pairing URL & QR code",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _urlLabel.AddThemeFontSizeOverride("font_size", 13);
        root.AddChild(_urlLabel);

        _codeLabel = new Label
        {
            Text = "Code: ------",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _codeLabel.AddThemeFontSizeOverride("font_size", 20);
        _codeLabel.AddThemeColorOverride("font_color", new Color(0.898f, 0.722f, 0.294f));
        root.AddChild(_codeLabel);

        var sep = new HSeparator();
        root.AddChild(sep);

        _allowControlsBox = CreateCompactCheckBox("Allow phone controls / 允許手機控制");
        _allowControlsBox.Toggled += on =>
        {
            _config.Update(c => c.AllowControls = on);
            RefreshUi();
        };
        root.AddChild(_allowControlsBox);

        _autoStartBox = CreateCompactCheckBox("Auto-start when game launches / 開啟遊戲時自動啟動");
        _autoStartBox.Toggled += on => _config.Update(c => c.AutoStart = on);
        root.AddChild(_autoStartBox);

        _keepPairedBox = CreateCompactCheckBox("Keep controls & paired phones on restart / 重開保留權限與配對");
        _keepPairedBox.Toggled += on =>
        {
            _config.Update(c => c.KeepPairedAndControlsOnRestart = on);
            if (on) _auth.PersistCurrentTokensIfEnabled();
        };
        root.AddChild(_keepPairedBox);

        root.AddChild(new HSeparator());

        var dcRow1 = new HBoxContainer();
        dcRow1.AddThemeConstantOverride("separation", 8);
        root.AddChild(dcRow1);

        _discordEnableBox = CreateCompactCheckBox("Discord background alerts / Discord 背景推播");
        _discordEnableBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _discordEnableBox.Toggled += on =>
        {
            bool hasValid = DiscordAlertNotifier.IsValidDiscordWebhookUrl(_config.Snapshot().DiscordWebhookUrl, out _);
            if (on && !hasValid)
            {
                _discordEnableBox.SetPressedNoSignal(false);
                if (_statusLabel != null) _statusLabel.Text = "Please save a valid Discord webhook URL first.";
                return;
            }
            _config.Update(c => c.DiscordEnabled = on);
            RefreshUi();
        };
        dcRow1.AddChild(_discordEnableBox);

        _discordHintsBtn = new Button { Text = "Hints / 提示" };
        _discordHintsBtn.Pressed += () =>
        {
            if (_hintsOverlay != null && GodotObject.IsInstanceValid(_hintsOverlay))
                _hintsOverlay.Visible = true;
        };
        dcRow1.AddChild(_discordHintsBtn);

        _discordTestBtn = new Button { Text = "Test / 測試" };
        _discordTestBtn.Pressed += () =>
        {
            string? overrideUrl = string.IsNullOrWhiteSpace(_discordUrlEdit?.Text) ? null : _discordUrlEdit!.Text.Trim();
            if (_statusLabel != null) _statusLabel.Text = "Sending Discord test...";
            _ = Task.Run(async () =>
            {
                var res = await _discord.SendTestAsync(overrideUrl, "Melvor2", true).ConfigureAwait(false);
                _pendingDiscordStatus = res.Ok ? (res.Message ?? "Test notification sent!") : (res.Error ?? "Test failed.");
            });
        };
        dcRow1.AddChild(_discordTestBtn);

        var dcRow2 = new HBoxContainer();
        dcRow2.AddThemeConstantOverride("separation", 8);
        root.AddChild(dcRow2);

        _discordUrlEdit = new LineEdit
        {
            PlaceholderText = "https://discord.com/api/webhooks/...",
            Secret = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        dcRow2.AddChild(_discordUrlEdit);

        _discordSaveBtn = new Button { Text = "Save" };
        _discordSaveBtn.Pressed += () =>
        {
            string raw = _discordUrlEdit?.Text.Trim() ?? "";
            if (!DiscordAlertNotifier.IsValidDiscordWebhookUrl(raw, out Uri? normalized) || normalized == null)
            {
                if (_statusLabel != null) _statusLabel.Text = "Invalid Discord webhook URL.";
                return;
            }
            _config.Update(c =>
            {
                c.DiscordWebhookUrl = normalized.ToString();
                c.DiscordEnabled = true;
            });
            if (_discordUrlEdit != null) _discordUrlEdit.Text = "";
            RefreshUi();
            if (_statusLabel != null) _statusLabel.Text = "Discord webhook saved & enabled.";
        };
        dcRow2.AddChild(_discordSaveBtn);

        var btnRow = new HBoxContainer();
        btnRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(btnRow);

        var signOutBtn = new Button { Text = "Sign out all phones / 登出所有手機", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        signOutBtn.Pressed += () =>
        {
            _auth.SignOutAllDevices();
            RefreshUi();
        };
        btnRow.AddChild(signOutBtn);

        _closeBtn = new Button { Text = string.IsNullOrEmpty(_keyLabel) ? "Close" : $"Close ({_keyLabel})" };
        _closeBtn.Pressed += () =>
        {
            if (_hintsOverlay != null && GodotObject.IsInstanceValid(_hintsOverlay))
                _hintsOverlay.Visible = false;
            if (_layer != null) _layer.Visible = false;
        };
        btnRow.AddChild(_closeBtn);

        _hintsOverlay = BuildDiscordHintsOverlay();
        _layer.AddChild(_hintsOverlay);

        _tree.Root.AddChild(_layer);
        PopulateNetworks();
        RefreshUi();
    }

    private Control BuildDiscordHintsOverlay()
    {
        var overlay = new Control { Name = "DiscordHintsOverlay", Visible = false };
        overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        backdrop.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                overlay.Visible = false;
        };
        overlay.AddChild(backdrop);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        overlay.AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(460, 0) };
        var cardStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.067f, 0.075f, 0.094f, 0.99f),
            BorderColor = new Color(0.898f, 0.722f, 0.294f, 0.92f)
        };
        cardStyle.SetBorderWidthAll(1);
        cardStyle.SetCornerRadiusAll(16);
        cardStyle.SetContentMarginAll(20);
        card.AddThemeStyleboxOverride("panel", cardStyle);
        center.AddChild(card);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        card.AddChild(box);

        var heading = new Label { Text = "Discord Setup Hints / Discord 推播設定提示" };
        heading.AddThemeFontSizeOverride("font_size", 18);
        heading.AddThemeColorOverride("font_color", new Color(0.898f, 0.722f, 0.294f));
        box.AddChild(heading);

        box.AddChild(new HSeparator());

        var guide = new Label
        {
            Text =
                "1. 建立 Webhook（請用電腦版 Discord）\n" +
                "   新增私人伺服器 → 點頻道旁齒輪「編輯頻道」→「整合 (Integrations)」→「Webhook」→「新 Webhook」→「複製 Webhook 網址」。\n" +
                "   (Desktop Discord: Private server → Edit Channel → Integrations → Webhooks → New Webhook → Copy Webhook URL.)\n\n" +
                "2. 貼上與測試\n" +
                "   回到本視窗下方欄位按 Ctrl+V 貼上網址 → 按「Save」→ 按「Test / 測試」確認頻道收到測試訊息。\n" +
                "   (Paste URL with Ctrl+V → Save → Test.)\n\n" +
                "3. 手機鎖屏通知（關鍵）\n" +
                "   打開手機 Discord App → 長按該頻道 →「通知設定 (Notifications)」→ 改為「所有訊息 (All Messages)」，關掉網頁或鎖屏才會每則都跳通知！\n" +
                "   (Mobile Discord: Long-press channel → Notifications → All Messages.)\n\n" +
                "4. 進階分類\n" +
                "   可在手機遠端畫面「更多 → Discord 背景通知」勾選要接收的通知項目。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(420, 0)
        };
        guide.AddThemeFontSizeOverride("font_size", 13);
        guide.AddThemeColorOverride("font_color", new Color(0.92f, 0.91f, 0.88f));
        box.AddChild(guide);

        var footer = new HBoxContainer();
        box.AddChild(footer);

        var okBtn = new Button
        {
            Text = "Got it / 知道了",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        okBtn.Pressed += () => overlay.Visible = false;
        footer.AddChild(okBtn);

        return overlay;
    }

    private static CheckBox CreateCompactCheckBox(string text)
    {
        var cb = new CheckBox { Text = text };
        cb.AddThemeFontSizeOverride("font_size", 13);
        return cb;
    }

    private void PopulateNetworks()
    {
        if (_networkSelect == null) return;
        _endpoints = NetworkDiscovery.GetAvailableEndpoints();
        _networkSelect.Clear();

        // Show the address actually in use; while stopped, the one Start would use.
        string currentIp = _server.IsRunning
            ? _server.BoundIp
            : NetworkDiscovery.ResolveStartIp(_config.Snapshot().SelectedInterfaceIp, _endpoints);
        if (!_endpoints.Any(e => e.Ip == currentIp))
            _endpoints.Add(new NetworkEndpointOption(currentIp, $"{currentIp} (not connected / 尚未連線)", false, ""));

        for (int i = 0; i < _endpoints.Count; i++)
            _networkSelect.AddItem(_endpoints[i].Label, i);
        _networkSelect.Select(_endpoints.FindIndex(e => e.Ip == currentIp));
    }

    private void OnNetworkSelected(long index)
    {
        if (index < 0 || index >= _endpoints.Count) return;
        string ip = _endpoints[(int)index].Ip;
        _config.Update(c => c.SelectedInterfaceIp = ip);
    }

    private void OnStartStopPressed()
    {
        if (_server.IsRunning)
        {
            _server.Stop();
            RefreshUi();
            return;
        }

        if (_networkSelect == null || _endpoints.Count == 0) PopulateNetworks();
        int idx = _networkSelect != null ? Math.Clamp(_networkSelect.Selected, 0, Math.Max(0, _endpoints.Count - 1)) : 0;
        string ip = _endpoints.Count > 0 ? _endpoints[idx].Ip : "127.0.0.1";
        _config.Update(c => c.SelectedInterfaceIp = ip);
        try
        {
            _server.Start(ip, _config.Snapshot().Port);
        }
        catch (Exception ex)
        {
            _log($"Failed to start server: {ex.Message}");
            if (_statusLabel != null) _statusLabel.Text = $"Start failed: {ex.Message}";
        }
        RefreshUi();
    }

    private void RefreshUi()
    {
        var snap = _config.Snapshot();
        bool running = _server.IsRunning;

        if (_updateLink != null)
        {
            var update = _updates?.Available;
            _updateLink.Visible = update != null;
            if (update != null)
            {
                _updateLink.Text = $"Important update / 重大修正，請更新：v{ModVersion.Current} → v{update.Latest}";
                _updateLink.Uri = update.Url;
            }
        }

        if (_networkSelect != null) _networkSelect.Disabled = running;
        if (_startStopBtn != null) _startStopBtn.Text = running ? "Stop" : "Start";

        if (_allowControlsBox != null) _allowControlsBox.SetPressedNoSignal(snap.AllowControls);
        if (_autoStartBox != null) _autoStartBox.SetPressedNoSignal(snap.AutoStart);
        if (_keepPairedBox != null) _keepPairedBox.SetPressedNoSignal(snap.KeepPairedAndControlsOnRestart);
        if (_discordEnableBox != null)
        {
            bool hasValidDc = DiscordAlertNotifier.IsValidDiscordWebhookUrl(snap.DiscordWebhookUrl, out _);
            _discordEnableBox.SetPressedNoSignal(hasValidDc && snap.DiscordEnabled);
            if (_discordUrlEdit != null)
                _discordUrlEdit.PlaceholderText = hasValidDc
                    ? DiscordAlertNotifier.MaskWebhookUrl(snap.DiscordWebhookUrl)
                    : "https://discord.com/api/webhooks/...";
        }

        if (_statusLabel != null)
        {
            string modeTxt = snap.AllowControls ? "Controls ON" : "View Only";
            _statusLabel.Text = running
                ? $"Running · {modeTxt} · Paired phones: {_auth.PairedDeviceCount}"
                : $"Stopped · Paired phones: {_auth.PairedDeviceCount}";
        }

        if (running)
        {
            string pairUrl = _server.GetPairingUrl();
            if (_urlLabel != null) _urlLabel.Text = _server.GetBaseUrl();
            if (_codeLabel != null) _codeLabel.Text = $"Code: {_auth.CurrentPairingCode}";
            if (_qrRect != null) _qrRect.Texture = RenderQrTexture(pairUrl);
        }
        else
        {
            if (_urlLabel != null) _urlLabel.Text = "Press Start to generate pairing URL & QR code";
            if (_codeLabel != null) _codeLabel.Text = "Code: ------";
            if (_qrRect != null) _qrRect.Texture = null;
        }
    }

    private static ImageTexture? RenderQrTexture(string content)
    {
        try
        {
            bool[,] matrix = QrEncoder.Encode(content);
            int n = matrix.GetLength(0);
            int quiet = 4;
            int scale = 6;
            int side = (n + quiet * 2) * scale;
            using Image img = Image.CreateEmpty(side, side, false, Image.Format.Rgb8);
            img.Fill(Colors.White);
            var dark = new Color(0.067f, 0.075f, 0.094f);
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++)
                {
                    if (!matrix[r, c]) continue;
                    img.FillRect(new Rect2I((c + quiet) * scale, (r + quiet) * scale, scale, scale), dark);
                }
            }
            return ImageTexture.CreateFromImage(img);
        }
        catch
        {
            return null;
        }
    }
}
