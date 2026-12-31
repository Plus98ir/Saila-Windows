using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using ReactiveUI;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using ServiceLib.Services;
using ServiceLib.ViewModels;

namespace v2rayN.Views;

public partial class SailaHomeView : UserControl
{
    private static Config _config => AppManager.Instance.Config;
    private readonly DispatcherTimer _timer;
    private DateTime? _connectedSince;
    private long _sessionBytes;
    // Remaining and total as the panel last reported them (Utils.HumanFy units = KB, -1 = unlimited, null = no info).
    private long? _subRemaining;
    private long? _subTotal;
    private DateTime _usageSavedAt;
    private IDisposable? _statsSubscription;
    private IDisposable? _proxyChangeSubscription;
    private bool _isConnected;
    private SpeedtestService? _pingService;
    private bool _pingRunning;
    private string _pingIndexId = string.Empty;
    private DateTime _pingAt;
    private ProfileItem? _currentServer;
    private int _lastDelay;
    private Window? _hostWindow;
    private SolidColorBrush _cachedAccentBrush = CreateFrozenBrush(Color.FromRgb(0xEF, 0x44, 0x44));

    private static readonly Color GreenGood = Color.FromRgb(0x22, 0xC5, 0x5E);
    private static readonly Color RedBad = Color.FromRgb(0xEF, 0x44, 0x44);
    private static readonly Color SlateMuted = Color.FromRgb(0x94, 0xA3, 0xB8);
    private static readonly SolidColorBrush GreenBrush = CreateFrozenBrush(GreenGood);
    private static readonly SolidColorBrush RedBrush = CreateFrozenBrush(RedBad);
    private static readonly SolidColorBrush SlateBrush = CreateFrozenBrush(SlateMuted);
    private static readonly SolidColorBrush LightMutedBrush = CreateFrozenBrush(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly SolidColorBrush GreenPillBg = CreateFrozenBrush(Color.FromArgb(0x22, GreenGood.R, GreenGood.G, GreenGood.B));
    private static readonly SolidColorBrush GreenPillBorder = CreateFrozenBrush(Color.FromArgb(0x48, GreenGood.R, GreenGood.G, GreenGood.B));
    private static readonly SolidColorBrush RedPillBg = CreateFrozenBrush(Color.FromArgb(0x22, RedBad.R, RedBad.G, RedBad.B));
    private static readonly SolidColorBrush RedPillBorder = CreateFrozenBrush(Color.FromArgb(0x48, RedBad.R, RedBad.G, RedBad.B));
    private static readonly SolidColorBrush SecurePillBg = CreateFrozenBrush(Color.FromArgb(0x20, GreenGood.R, GreenGood.G, GreenGood.B));
    private static readonly SolidColorBrush SecurePillBorder = CreateFrozenBrush(Color.FromArgb(0x55, GreenGood.R, GreenGood.G, GreenGood.B));
    private static readonly SolidColorBrush WhiteDiscPillBg = CreateFrozenBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly SolidColorBrush WhiteDiscPillBorder = CreateFrozenBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
    private static readonly SolidColorBrush DarkDiscPillBg = CreateFrozenBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkDiscPillBorder = CreateFrozenBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private bool IsActivelyDisplayed() =>
        IsLoaded && IsVisible && (_hostWindow == null || _hostWindow.WindowState != WindowState.Minimized);

    private void UpdateTimerRunning()
    {
        if (IsActivelyDisplayed())
        {
            if (!_timer.IsEnabled) _timer.Start();
            trafficGraph.InvalidateVisual();
        }
        else
        {
            if (_timer.IsEnabled) _timer.Stop();
        }
    }

    public SailaHomeView()
    {
        InitializeComponent();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += Timer_Tick;

        gridUsageBar.SizeChanged += (_, _) => UpdateUsageBarWidth();
        gridOrbHost.SizeChanged += (_, _) => UpdateOrbSize();

        Loaded += SailaHomeView_Loaded;
        Unloaded += SailaHomeView_Unloaded;
        IsVisibleChanged += SailaHomeView_IsVisibleChanged;
    }

    private void SailaHomeView_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyThemeStyle();
        RefreshState();

        _statsSubscription?.Dispose();
        _statsSubscription = AppEvents.DispatcherStatisticsRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(UpdateSpeedStatistics);

        _proxyChangeSubscription?.Dispose();
        _proxyChangeSubscription = AppEvents.SysProxyChangeRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => RefreshState());

        // Tray / Settings mode changes connect or disconnect too; keep the home state in step.
        SailaConnection.Changed -= OnConnectionChanged;
        SailaConnection.Changed += OnConnectionChanged;

        if (_hostWindow != null)
        {
            _hostWindow.StateChanged -= HostWindow_StateChanged;
        }
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow != null)
        {
            _hostWindow.StateChanged += HostWindow_StateChanged;
        }

        UpdateTimerRunning();
    }

    private void HostWindow_StateChanged(object? sender, EventArgs e)
    {
        UpdateTimerRunning();
    }

    private void OnConnectionChanged() => Dispatcher.Invoke(RefreshState);

    private void SailaHomeView_Unloaded(object sender, RoutedEventArgs e)
    {
        SailaConnection.Changed -= OnConnectionChanged;
        if (_hostWindow != null)
        {
            _hostWindow.StateChanged -= HostWindow_StateChanged;
            _hostWindow = null;
        }
        _timer.Stop();
        _statsSubscription?.Dispose();
        _proxyChangeSubscription?.Dispose();
    }

    private void SailaHomeView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            ApplyThemeStyle();
            RefreshState();
        }
        UpdateTimerRunning();
    }

    private void ShowPing(int delay)
    {
        _lastDelay = delay;
        if (delay > 0)
        {
            var text = $"{delay} ms";
            txtTilePing.Text = text;
            txtTilePing.Foreground = GreenBrush;
            iconMetricPing.Foreground = GreenBrush;

            txtServerPing.Text = text;
            txtServerPing.Foreground = GreenBrush;
            borderServerPing.Background = GreenPillBg;
            borderServerPing.BorderBrush = GreenPillBorder;
            borderServerPing.Visibility = Visibility.Visible;
        }
        else if (delay < 0)
        {
            txtTilePing.Text = "✕";
            txtTilePing.Foreground = RedBrush;
            iconMetricPing.Foreground = RedBrush;

            txtServerPing.Text = "✕";
            txtServerPing.Foreground = RedBrush;
            borderServerPing.Background = RedPillBg;
            borderServerPing.BorderBrush = RedPillBorder;
            borderServerPing.Visibility = Visibility.Visible;
        }
        else
        {
            txtTilePing.Text = "-";
            txtTilePing.Foreground = lblTilePing.Foreground;
            iconMetricPing.Foreground = lblTilePing.Foreground;
            borderServerPing.Visibility = Visibility.Collapsed;
        }
    }

    private void TxtServerPing_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_currentServer is { } server && !_pingRunning)
        {
            txtTilePing.Text = "…";
            txtServerPing.Text = "…";
            _ = MeasurePingAsync(server, force: true);
        }
    }

    private async Task MeasurePingAsync(ProfileItem server, bool force = false)
    {
        if (_pingRunning || (!force && server.IndexId == _pingIndexId && DateTime.UtcNow - _pingAt < TimeSpan.FromSeconds(30)))
        {
            return;
        }
        _pingRunning = true;
        for (var i = 0; i < 60 && !CoreManager.Instance.IsReady; i++)
        {
            await Task.Delay(250);
        }
        _pingIndexId = server.IndexId;
        _pingAt = DateTime.UtcNow;
        try
        {
            _pingService ??= new SpeedtestService(_config, result =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (result.IndexId == _currentServer?.IndexId && int.TryParse(result.Delay, out var ms))
                    {
                        ShowPing(ms);
                    }
                });
                return Task.CompletedTask;
            });
            await _pingService.RunLoop(ESpeedActionType.Realping, [server]);
        }
        finally
        {
            _pingRunning = false;
        }
    }

    public void RefreshState()
    {
        CheckConnectionState();
        _ = RefreshServerInfoAsync();
    }

    private void CheckConnectionState()
    {
        _isConnected = SailaConnection.IsConnected;
        orbControl.IsConnected = _isConnected;
        trafficGraph.IsConnected = _isConnected;

        if (_isConnected)
        {
            if (_connectedSince == null)
            {
                _connectedSince = DateTime.Now;
            }

            txtConnectionStatus.Text = ResUI.saila_connected;
            iconShield.Kind = PackIconKind.ShieldCheck;
            iconShield.Foreground = GreenBrush;

            dotStatusPill.Fill = GreenBrush;
            txtStatusPill.Text = ResUI.saila_secure;
            txtStatusPill.Foreground = GreenBrush;
            borderStatusPill.Background = SecurePillBg;
            borderStatusPill.BorderBrush = SecurePillBorder;

            dotLiveTraffic.Fill = GreenBrush;

            panelOrbDisconnected.Visibility = Visibility.Collapsed;
            panelOrbConnected.Visibility = Visibility.Visible;
        }
        else
        {
            _connectedSince = null;
            txtConnectionStatus.Text = ResUI.saila_not_connected;
            iconShield.Kind = PackIconKind.ShieldOutline;
            iconShield.Foreground = SlateBrush;

            bool whiteLook = (_config.UiItem.SailaLook ?? "Nexus") == "White";
            var mutedBrush = whiteLook ? LightMutedBrush : SlateBrush;
            dotStatusPill.Fill = mutedBrush;
            txtStatusPill.Text = ResUI.saila_disconnected;
            txtStatusPill.Foreground = mutedBrush;
            borderStatusPill.Background = whiteLook ? WhiteDiscPillBg : DarkDiscPillBg;
            borderStatusPill.BorderBrush = whiteLook ? WhiteDiscPillBorder : DarkDiscPillBorder;

            dotLiveTraffic.Fill = mutedBrush;
            txtSpeedDownload.Text = "↓ 0 B/s";
            txtSpeedUpload.Text = "↑ 0 B/s";
            trafficGraph.Clear();

            panelOrbDisconnected.Visibility = Visibility.Visible;
            panelOrbConnected.Visibility = Visibility.Collapsed;
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_isConnected && _connectedSince != null)
        {
            var diff = DateTime.Now - _connectedSince.Value;
            txtTimer.Text = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)diff.TotalHours, diff.Minutes, diff.Seconds);
        }
    }

    public async Task RefreshServerInfoAsync(ProfileItem? profile = null)
    {
        try
        {
            if (profile != null)
            {
                _currentServer = profile;
            }
            else
            {
                _currentServer = await ConfigHandler.GetDefaultServer(_config);
            }

            if (_currentServer != null)
            {
                var remarks = _currentServer.Remarks.IsNullOrEmpty() ? _currentServer.Address : _currentServer.Remarks;
                var (countryCode, initials, cleanRemarks) = SailaFlagHelper.ParseName(remarks);

                txtAvatar.Text = initials;
                txtServerRemarks.Text = cleanRemarks;

                // Protocol tag badge (e.g. "VLESS · Reality", "MASQUE", "XDRIVE")
                var protoTag = FormatProtocolTag(_currentServer);
                if (!string.IsNullOrEmpty(protoTag))
                {
                    txtProtocolTag.Text = protoTag;
                    borderProtocolTag.Visibility = Visibility.Visible;
                }
                else
                {
                    borderProtocolTag.Visibility = Visibility.Collapsed;
                }

                // Load flag image asynchronously
                var server = _currentServer;
                countryCode = await SailaFlagHelper.ResolveCountryAsync(countryCode, server.Address);
                var flag = await SailaFlagHelper.GetFlagAsync(countryCode);
                if (server != _currentServer)
                {
                    return;
                }
                if (flag != null)
                {
                    imgFlag.Source = flag;
                    imgFlag.Visibility = Visibility.Visible;
                    txtAvatar.Visibility = Visibility.Collapsed;
                }
                else
                {
                    imgFlag.Source = null;
                    imgFlag.Visibility = Visibility.Collapsed;
                    txtAvatar.Visibility = Visibility.Visible;
                }

                // Subtitle (subscription name or server address)
                string subtitle = _currentServer.Address;
                if (!_currentServer.Subid.IsNullOrEmpty())
                {
                    var subs = await AppManager.Instance.SubItems();
                    var sub = subs?.FirstOrDefault(s => s.Id == _currentServer.Subid);
                    if (sub != null && !sub.Remarks.IsNullOrEmpty())
                    {
                        subtitle = sub.Remarks;
                    }
                    UpdateUsageStrip(sub);
                }
                else
                {
                    UpdateUsageStrip(null);
                }

                txtServerSubtitle.Text = subtitle;
                var profileExs = await ProfileExManager.Instance.GetProfileExs();
                var lastDelay = profileExs.FirstOrDefault(x => x.IndexId == server.IndexId)?.Delay ?? 0;
                var healthy = profileExs.Count(x => x.Delay > 0);
                txtStatusLabel.Text = string.Format(ResUI.saila_healthy_count, healthy);
                panelHealthy.Visibility = healthy > 0 ? Visibility.Visible : Visibility.Collapsed;
                ShowPing(lastDelay);
                _ = MeasurePingAsync(server);
            }
            else
            {
                ShowPing(0);
                borderProtocolTag.Visibility = Visibility.Collapsed;
                imgFlag.Source = null;
                imgFlag.Visibility = Visibility.Collapsed;
                txtAvatar.Visibility = Visibility.Visible;
                txtAvatar.Text = "SL";
                txtServerRemarks.Text = ResUI.saila_no_server;
                txtServerSubtitle.Text = ResUI.saila_add_first;
                UpdateUsageStrip(null);
            }
        }
        catch
        {
        }
    }

    private static string FormatProtocolTag(ProfileItem item)
    {
        if (item.ConfigType == EConfigType.Outbound)
        {
            try
            {
                var outbound = JsonUtils.ParseJson(File.ReadAllText(Utils.GetConfigPath(item.Address)));
                if (outbound?["protocol"]?.ToString() == "masque") return "MASQUE";
                if (outbound?["streamSettings"]?["network"]?.ToString() == "xdrive") return "XDRIVE";
                return outbound?["protocol"]?.ToString()?.ToUpperInvariant() ?? "Custom";
            }
            catch
            {
                return "Custom";
            }
        }

        string proto = item.ConfigType.ToString().ToUpperInvariant();
        string sec = item.StreamSecurity;
        if (!string.IsNullOrWhiteSpace(sec) && !sec.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            string niceSec = sec.Equals("reality", StringComparison.OrdinalIgnoreCase) ? "Reality"
                : sec.Equals("tls", StringComparison.OrdinalIgnoreCase) ? "TLS"
                : sec;
            return $"{proto} · {niceSec}";
        }
        string net = item.Network;
        if (!string.IsNullOrWhiteSpace(net) && !net.Equals("tcp", StringComparison.OrdinalIgnoreCase))
        {
            return $"{proto} · {net.ToUpperInvariant()}";
        }
        return proto;
    }

    private void UpdateUsageStrip(SubItem? sub)
    {
        if (sub != null)
        {
            var (remaining, totalKb, days, hasInfo, usageKey) = GetSubscriptionUsage(sub);
            if (hasInfo)
            {
                if (_config.UiItem.SailaUsageKey != usageKey)
                {
                    _config.UiItem.SailaUsageKey = usageKey;
                    _config.UiItem.SailaUsedSinceSub = 0;
                    _ = ConfigHandler.SaveConfig(_config);
                }
                _subRemaining = remaining;
                _subTotal = totalKb;
                colDiv1.Width = GridLength.Auto;
                colRemaining.Width = new GridLength(1.25, GridUnitType.Star);
                colDiv2.Width = GridLength.Auto;
                colDays.Width = new GridLength(1, GridUnitType.Star);
                divMetric1.Visibility = Visibility.Visible;
                divMetric2.Visibility = Visibility.Visible;
                panelRemaining.Visibility = Visibility.Visible;
                panelDays.Visibility = Visibility.Visible;
                ShowRemaining();
                txtDaysVal.Text = days;
                return;
            }
        }

        _subRemaining = null;
        _subTotal = null;
        colDiv1.Width = new GridLength(0);
        colRemaining.Width = new GridLength(0);
        colDiv2.Width = new GridLength(0);
        colDays.Width = new GridLength(0);
        divMetric1.Visibility = Visibility.Collapsed;
        divMetric2.Visibility = Visibility.Collapsed;
        panelRemaining.Visibility = Visibility.Collapsed;
        panelDays.Visibility = Visibility.Collapsed;
        gridUsageBar.Visibility = Visibility.Collapsed;
    }

    private void UpdateSpeedStatistics(ServerSpeedItem item)
    {
        if (item == null) return;

        bool visible = IsActivelyDisplayed();
        if (visible)
        {
            txtSpeedDownload.Text = "↓ " + Utils.HumanFy(item.ProxyDown) + "/s";
            txtSpeedUpload.Text = "↑ " + Utils.HumanFy(item.ProxyUp) + "/s";
        }

        var used = Math.Max(0, item.ProxyUp + item.ProxyDown);
        if (_isConnected)
        {
            trafficGraph.AddSample(used, redraw: visible);
        }

        _sessionBytes += used;

        if (used > 0)
        {
            _config.UiItem.SailaUsedSinceSub += used;
            if (visible)
            {
                ShowRemaining();
            }
            if (DateTime.Now - _usageSavedAt > TimeSpan.FromSeconds(30))
            {
                _usageSavedAt = DateTime.Now;
                _ = ConfigHandler.SaveConfig(_config);
            }
        }
    }

    private void ShowRemaining()
    {
        if (_subRemaining == null)
        {
            return;
        }
        if (_subRemaining < 0)
        {
            txtRemainingVal.Text = ResUI.saila_unlimited;
            gridUsageBar.Visibility = Visibility.Collapsed;
            return;
        }

        long left = Math.Max(0, _subRemaining.Value - _config.UiItem.SailaUsedSinceSub);
        if (_subTotal is > 0)
        {
            txtRemainingVal.Text = $"{FormatShortTraffic(left)} / {FormatShortTraffic(_subTotal.Value)}";
            gridUsageBar.Visibility = Visibility.Visible;
            UpdateUsageBarWidth();
        }
        else
        {
            txtRemainingVal.Text = Utils.HumanFy(left);
            gridUsageBar.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateOrbSize()
    {
        double avail = Math.Min(gridOrbHost.ActualWidth, gridOrbHost.ActualHeight);
        if (avail <= 40) return;
        double haloSize = Math.Floor(Math.Clamp(avail, 180, 320));
        orbControl.Width = haloSize;
        orbControl.Height = haloSize;
        // Keep the orb sphere crisp at 172px natively; only shrink on very short windows (<230px)
        double inner = avail < 230 ? Math.Floor(Math.Clamp(avail * 0.72, 136, 172)) : 172;
        double outer = inner + 24;
        btnMainConnect.Width = inner;
        btnMainConnect.Height = inner;
        borderOrbOuterRing.Width = outer;
        borderOrbOuterRing.Height = outer;
        borderOrbOuterRing.CornerRadius = new CornerRadius(outer / 2.0);
        if (SailaTemplate.Part<Border>(btnMainConnect, "borderInnerBtn") is { } innerBorder)
        {
            innerBorder.CornerRadius = new CornerRadius(inner / 2.0);
        }
    }

    private void UpdateUsageBarWidth()
    {
        if (_subRemaining is not >= 0 || _subTotal is not > 0 || gridUsageBar.ActualWidth <= 0)
        {
            return;
        }
        long left = Math.Max(0, _subRemaining.Value - _config.UiItem.SailaUsedSinceSub);
        double ratio = Math.Clamp((double)left / _subTotal.Value, 0.0, 1.0);
        barUsageFill.Width = Math.Max(ratio > 0 ? 4 : 0, gridUsageBar.ActualWidth * ratio);
        barUsageFill.Background = ratio < 0.10 ? RedBrush : _cachedAccentBrush;
    }

    private static string FormatShortTraffic(long kb)
    {
        if (kb >= 1024L * 1024L)
        {
            double gb = kb / (1024.0 * 1024.0);
            return gb >= 100 ? $"{gb:0} GB" : $"{gb:0.#} GB";
        }
        if (kb >= 1024L)
        {
            double mb = kb / 1024.0;
            return $"{mb:0.#} MB";
        }
        return $"{kb} KB";
    }

    private async void BtnToggleConnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_currentServer == null)
            {
                (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Add);
                return;
            }

            if (_isConnected)
            {
                await SailaConnection.DisconnectAsync();
            }
            else
            {
                await SailaConnection.ConnectAsync();
            }

            CheckConnectionState();
        }
        catch
        {
        }
    }

    private void RowServerHeader_Click(object sender, MouseButtonEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Servers);
    }

    public void ApplyThemeStyle()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#EF4444";
        Color accentColor = ParseColor(accentHex);
        Color deeperAccent = Deeper(accentColor, 0.45f);
        Color darkestAccent = Deeper(accentColor, 0.78f);
        Color lighterAccent = Lighter(accentColor, 0.22f);

        bool whiteLook = look == "White";

        orbControl.AccentColor = accentColor;
        orbControl.IsLightTheme = whiteLook;
        orbControl.InvalidateVisual();

        trafficGraph.AccentColor = accentColor;
        trafficGraph.IsLightTheme = whiteLook;
        trafficGraph.InvalidateVisual();

        var accentBrush = CreateFrozenBrush(accentColor);
        _cachedAccentBrush = accentBrush;

        // Outer neon ring (bloom halo is baked into SailaOrbControl's cached glow layer)
        borderOrbOuterRing.BorderBrush = CreateFrozenBrush(Color.FromArgb(0x99, accentColor.R, accentColor.G, accentColor.B));
        borderOrbOuterRing.Background = CreateFrozenBrush(whiteLook
            ? Color.FromArgb(0x16, accentColor.R, accentColor.G, accentColor.B)
            : Color.FromArgb(0x40, 0x00, 0x00, 0x00));

        // Inner glowing sphere: deep radial accent gradient + bright accent ring border
        var orbSphereBrush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.32),
            GradientOrigin = new Point(0.5, 0.28),
            RadiusX = 0.75,
            RadiusY = 0.75
        };
        orbSphereBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xE8, accentColor.R, accentColor.G, accentColor.B), 0.0));
        orbSphereBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xEC, deeperAccent.R, deeperAccent.G, deeperAccent.B), 0.62));
        orbSphereBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xF5, darkestAccent.R, darkestAccent.G, darkestAccent.B), 1.0));
        orbSphereBrush.Freeze();

        btnMainConnect.Background = orbSphereBrush;
        btnMainConnect.BorderBrush = new SolidColorBrush(Color.FromArgb(0xE5, lighterAccent.R, lighterAccent.G, lighterAccent.B));

        // Inner orb pills
        var orbPillBg = new SolidColorBrush(Color.FromArgb(0x55, darkestAccent.R, darkestAccent.G, darkestAccent.B));
        var orbPillBorder = new SolidColorBrush(Color.FromArgb(0x66, lighterAccent.R, lighterAccent.G, lighterAccent.B));
        orbPillBg.Freeze();
        orbPillBorder.Freeze();
        pillOrbDisconnect.Background = orbPillBg;
        pillOrbDisconnect.BorderBrush = orbPillBorder;
        pillOrbConnect.Background = orbPillBg;
        pillOrbConnect.BorderBrush = orbPillBorder;

        // Accent-tinted metric highlights
        txtDaysVal.Foreground = accentBrush;
        iconTrafficPulse.Foreground = accentBrush;
        txtSpeedUpload.Foreground = accentBrush;
        barUsageFill.Background = accentBrush;
        UpdateUsageBarWidth();

        // Card surfaces per Look
        Brush cardBg;
        Brush cardBorder;
        Brush textPrimary;
        Brush textSecondary;
        Brush dividerBrush;
        Brush subtlePillBg;
        Brush subtlePillBorder;

        switch (look)
        {
            case "Glass":
                cardBg = new SolidColorBrush(Color.FromArgb(0xC4, 0x12, 0x12, 0x1A));
                cardBorder = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
                dividerBrush = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                subtlePillBg = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
                subtlePillBorder = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                break;

            case "Black":
                cardBg = new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x15));
                cardBorder = new SolidColorBrush(Color.FromRgb(0x22, 0x24, 0x2C));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                dividerBrush = new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x2A));
                subtlePillBg = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22));
                subtlePillBorder = new SolidColorBrush(Color.FromRgb(0x2C, 0x2F, 0x38));
                break;

            case "White":
                cardBg = new SolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF));
                cardBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                textPrimary = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                textSecondary = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
                dividerBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                subtlePillBg = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                subtlePillBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                break;

            case "Nexus":
            default:
                var nexusGrad = new LinearGradientBrush(
                    Color.FromArgb(0xD6, 0x14, 0x15, 0x21),
                    Color.FromArgb(0xD6, 0x0C, 0x0D, 0x16),
                    new Point(0, 0), new Point(0, 1));
                nexusGrad.Freeze();
                cardBg = nexusGrad;
                cardBorder = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                dividerBrush = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                subtlePillBg = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                subtlePillBorder = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
                break;
        }

        cardBg.Freeze();
        cardBorder.Freeze();
        dividerBrush.Freeze();
        subtlePillBg.Freeze();
        subtlePillBorder.Freeze();

        cardMetrics.Background = cardBg;
        cardMetrics.BorderBrush = cardBorder;
        cardLiveTraffic.Background = cardBg;
        cardLiveTraffic.BorderBrush = cardBorder;
        cardServer.Background = cardBg;
        cardServer.BorderBrush = cardBorder;

        divMetric1.Background = dividerBrush;
        divMetric2.Background = dividerBrush;
        barUsageTrack.Background = whiteLook
            ? new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0))
            : new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

        borderShield.Background = subtlePillBg;
        borderShield.BorderBrush = subtlePillBorder;
        borderProtocolTag.Background = subtlePillBg;
        borderProtocolTag.BorderBrush = subtlePillBorder;
        txtProtocolTag.Foreground = textSecondary;

        txtConnectionStatus.Foreground = textPrimary;
        txtStatusLabel.Foreground = textSecondary;
        lblTilePing.Foreground = textSecondary;
        lblRemaining.Foreground = textSecondary;
        lblDays.Foreground = textSecondary;
        txtRemainingVal.Foreground = textPrimary;
        iconMetricData.Foreground = whiteLook ? textPrimary : new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
        iconMetricDays.Foreground = whiteLook ? textPrimary : new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));

        txtLiveTrafficTitle.Foreground = textPrimary;
        txtServerRemarks.Foreground = textPrimary;
        txtServerSubtitle.Foreground = textSecondary;
        iconServerChevron.Foreground = textSecondary;
        txtAvatar.Foreground = textPrimary;
        borderAvatar.Background = subtlePillBg;
        borderAvatar.BorderBrush = subtlePillBorder;

        ShowPing(_lastDelay);
        CheckConnectionState();
    }

    public static Color ParseColor(string hex)
    {
        try
        {
            if (hex.StartsWith("#"))
            {
                hex = hex.Substring(1);
            }
            if (hex.Length == 6)
            {
                byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                return Color.FromRgb(r, g, b);
            }
        }
        catch
        {
        }
        return Color.FromRgb(0xEF, 0x44, 0x44);
    }

    public static Color Deeper(Color c, float factor)
    {
        byte r = (byte)Math.Max(0, c.R * (1 - factor));
        byte g = (byte)Math.Max(0, c.G * (1 - factor));
        byte b = (byte)Math.Max(0, c.B * (1 - factor));
        return Color.FromRgb(r, g, b);
    }

    public static Color Lighter(Color c, float factor)
    {
        byte r = (byte)Math.Min(255, c.R + (255 - c.R) * factor);
        byte g = (byte)Math.Min(255, c.G + (255 - c.G) * factor);
        byte b = (byte)Math.Min(255, c.B + (255 - c.B) * factor);
        return Color.FromRgb(r, g, b);
    }

    public static (string avatarText, bool isFlag, string cleanRemarks) ParseServerAvatar(string remarks)
    {
        if (string.IsNullOrWhiteSpace(remarks))
        {
            return ("SL", false, ResUI.saila_no_server);
        }

        var match = Regex.Match(remarks, @"\uD83C[\uDDE6-\uDDFF]\uD83C[\uDDE6-\uDDFF]");
        if (match.Success)
        {
            string flag = match.Value;
            string clean = remarks.Replace(flag, "").Trim();
            return (flag, true, clean.Length > 0 ? clean : remarks);
        }

        var parts = remarks.Split(new[] { ' ', '-', '_', '|', '@', ':', '.' }, StringSplitOptions.RemoveEmptyEntries);
        string initials = "SL";
        if (parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0)
        {
            initials = $"{char.ToUpper(parts[0][0])}{char.ToUpper(parts[1][0])}";
        }
        else if (remarks.Length >= 2)
        {
            initials = remarks.Substring(0, 2).ToUpper();
        }
        else
        {
            initials = remarks.ToUpper();
        }
        return (initials, false, remarks);
    }

    /// <returns>remaining and total in Utils.HumanFy units (KB, -1 = unlimited); usageKey changes with every new panel report.</returns>
    public static (long remaining, long total, string daysLeft, bool hasInfo, string usageKey) GetSubscriptionUsage(SubItem? sub)
    {
        if (sub == null) return (0, -1, string.Empty, false, string.Empty);

        string raw = $"{sub.Memo} {sub.RequestHeaders}";
        if (string.IsNullOrWhiteSpace(raw)) return (0, -1, string.Empty, false, string.Empty);

        long upload = 0, download = 0, total = 0, expire = 0;
        foreach (var part in raw.Split(new[] { ';', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=');
            if (kv.Length == 2)
            {
                var key = kv[0].Trim().ToLowerInvariant();
                if (long.TryParse(kv[1].Trim(), out var val))
                {
                    if (key == "upload") upload = val;
                    else if (key == "download") download = val;
                    else if (key == "total") total = val;
                    else if (key == "expire") expire = val;
                }
            }
        }

        if (total <= 0 && expire <= 0) return (0, -1, string.Empty, false, string.Empty);

        long totalKb = total > 0 ? total / 1024 : -1;
        long remaining = total > 0 ? Math.Max(0, total - (upload + download)) / 1024 : -1;
        string days = ResUI.saila_unlimited;
        if (expire > 0)
        {
            var expireTime = DateTimeOffset.FromUnixTimeSeconds(expire).LocalDateTime;
            var diff = expireTime - DateTime.Now;
            if (diff.TotalSeconds <= 0)
                days = ResUI.saila_expired;
            else
                days = Math.Ceiling(diff.TotalDays).ToString("0");
        }
        return (remaining, totalKb, days, true, $"{sub.Id}|{upload}|{download}|{total}");
    }
}

/// <summary>
/// Dynamic backdrop rendering with accent-tinted flowing silk wave ribbons for Glass, Nexus, Black, White.
/// Pre-rendered to a DPI-aware frozen RenderTargetBitmap so resizing/theme changes draw once and repaints cost ~0 CPU.
/// </summary>
public class SailaBackdropControl : FrameworkElement
{
    public string Look { get; set; } = "Nexus";
    public Color AccentColor { get; set; } = Color.FromRgb(0xEF, 0x44, 0x44);

    private RenderTargetBitmap? _cachedBitmap;
    private double _cacheW;
    private double _cacheH;
    private double _cacheDpiX;
    private double _cacheDpiY;
    private string _cacheLook = string.Empty;
    private Color _cacheAccent;

    public SailaBackdropControl()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        if (_cachedBitmap == null ||
            Math.Abs(_cacheW - w) > 0.5 ||
            Math.Abs(_cacheH - h) > 0.5 ||
            Math.Abs(_cacheDpiX - dpi.DpiScaleX) > 0.01 ||
            Math.Abs(_cacheDpiY - dpi.DpiScaleY) > 0.01 ||
            _cacheLook != Look ||
            _cacheAccent != AccentColor)
        {
            _cacheW = w;
            _cacheH = h;
            _cacheDpiX = dpi.DpiScaleX;
            _cacheDpiY = dpi.DpiScaleY;
            _cacheLook = Look;
            _cacheAccent = AccentColor;
            _cachedBitmap = RenderBackdropBitmap(w, h, dpi);
        }

        if (_cachedBitmap != null)
        {
            dc.DrawImage(_cachedBitmap, new Rect(0, 0, w, h));
        }
    }

    private RenderTargetBitmap RenderBackdropBitmap(double w, double h, DpiScale dpi)
    {
        int pxW = Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX));
        int pxH = Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double maxDim = Math.Max(w, h);
            Color deep = Deeper(AccentColor, 0.45f);
            Color bright = Lighter(AccentColor, 0.15f);

            switch (Look)
            {
                case "Glass":
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x07, 0x07, 0x0A)), null, new Rect(0, 0, w, h));
                    DrawSilkWaves(dc, w, h, AccentColor, deep, bright, 1.0);
                    DrawRadialGlow(dc, AccentColor, 72, new Point(w * 0.04, h * 0.06), maxDim * 0.48);
                    DrawRadialGlow(dc, deep, 68, new Point(w * 0.96, h * 0.36), maxDim * 0.46);
                    DrawRadialGlow(dc, deep, 58, new Point(w * 0.06, h * 0.92), maxDim * 0.44);
                    DrawRadialGlow(dc, AccentColor, 62, new Point(w * 0.96, h * 0.94), maxDim * 0.44);
                    break;

                case "Black":
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00)), null, new Rect(0, 0, w, h));
                    DrawSilkWaves(dc, w, h, AccentColor, deep, bright, 0.32);
                    DrawRadialGlow(dc, AccentColor, 26, new Point(w * 0.5, h * 0.25), maxDim * 0.48);
                    break;

                case "White":
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFB)), null, new Rect(0, 0, w, h));
                    DrawSilkWaves(dc, w, h, AccentColor, deep, bright, 0.24);
                    DrawRadialGlow(dc, AccentColor, 24, new Point(w * 0.08, h * 0.08), maxDim * 0.52);
                    DrawRadialGlow(dc, AccentColor, 20, new Point(w * 0.92, h * 0.92), maxDim * 0.52);
                    break;

                case "Nexus":
                default:
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x07, 0x07, 0x0C)), null, new Rect(0, 0, w, h));
                    DrawSilkWaves(dc, w, h, AccentColor, deep, bright, 0.88);
                    DrawRadialGlow(dc, AccentColor, 64, new Point(w * 0.05, h * 0.06), maxDim * 0.46);
                    DrawRadialGlow(dc, deep, 60, new Point(w * 0.95, h * 0.35), maxDim * 0.45);
                    DrawRadialGlow(dc, deep, 52, new Point(w * 0.94, h * 0.94), maxDim * 0.42);

                    // Subtle 32px Nexus grid blended gently beneath the cards
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(9, 0xFF, 0xFF, 0xFF)), 1.0);
                    pen.Freeze();
                    for (double x = 0; x < w; x += 32.0)
                    {
                        dc.DrawLine(pen, new Point(x, 0), new Point(x, h));
                    }
                    for (double y = 0; y < h; y += 32.0)
                    {
                        dc.DrawLine(pen, new Point(0, y), new Point(w, y));
                    }
                    break;
            }
        }

        var bmp = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// Draws layered, smoothly feathered translucent silk-wave ribbons along the window edges in the user's accent hue.
    /// </summary>
    private static void DrawSilkWaves(DrawingContext dc, double w, double h, Color accent, Color deep, Color bright, double intensity)
    {
        byte A(double v) => (byte)Math.Clamp(v * intensity, 0, 255);

        // Top-left sweeping wave (feathered smoothly to transparent at inner edge)
        var topLeft = new PathGeometry();
        var f1 = new PathFigure { StartPoint = new Point(-20, -20), IsClosed = true };
        f1.Segments.Add(new LineSegment(new Point(w * 0.48, -20), false));
        f1.Segments.Add(new BezierSegment(
            new Point(w * 0.28, h * 0.12),
            new Point(w * 0.16, h * 0.22),
            new Point(-20, h * 0.28), false));
        topLeft.Figures.Add(f1);
        topLeft.Freeze();
        var b1 = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.85, 0.85) };
        b1.GradientStops.Add(new GradientStop(Color.FromArgb(A(110), accent.R, accent.G, accent.B), 0.0));
        b1.GradientStops.Add(new GradientStop(Color.FromArgb(A(45), deep.R, deep.G, deep.B), 0.55));
        b1.GradientStops.Add(new GradientStop(Color.FromArgb(0, deep.R, deep.G, deep.B), 1.0));
        b1.Freeze();
        dc.DrawGeometry(b1, null, topLeft);

        // Right-side outer silk ribbon (soft feathered gradient, no hard vector border)
        var rightRibbon = new PathGeometry();
        var f2 = new PathFigure { StartPoint = new Point(w + 20, h * 0.08), IsClosed = true };
        f2.Segments.Add(new BezierSegment(
            new Point(w * 0.68, h * 0.20),
            new Point(w * 0.74, h * 0.44),
            new Point(w + 20, h * 0.60), false));
        rightRibbon.Figures.Add(f2);
        rightRibbon.Freeze();
        var b2 = new LinearGradientBrush { StartPoint = new Point(1, 0.25), EndPoint = new Point(0.05, 0.65) };
        b2.GradientStops.Add(new GradientStop(Color.FromArgb(A(115), accent.R, accent.G, accent.B), 0.0));
        b2.GradientStops.Add(new GradientStop(Color.FromArgb(A(50), deep.R, deep.G, deep.B), 0.52));
        b2.GradientStops.Add(new GradientStop(Color.FromArgb(0, deep.R, deep.G, deep.B), 1.0));
        b2.Freeze();
        dc.DrawGeometry(b2, null, rightRibbon);

        // Right-side inner luminous highlight fold
        var rightFold = new PathGeometry();
        var f2b = new PathFigure { StartPoint = new Point(w + 20, h * 0.16), IsClosed = true };
        f2b.Segments.Add(new BezierSegment(
            new Point(w * 0.80, h * 0.27),
            new Point(w * 0.84, h * 0.42),
            new Point(w + 20, h * 0.52), false));
        rightFold.Figures.Add(f2b);
        rightFold.Freeze();
        var b2b = new LinearGradientBrush { StartPoint = new Point(1, 0.2), EndPoint = new Point(0, 0.8) };
        b2b.GradientStops.Add(new GradientStop(Color.FromArgb(A(80), bright.R, bright.G, bright.B), 0.0));
        b2b.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1.0));
        b2b.Freeze();
        dc.DrawGeometry(b2b, null, rightFold);

        // Mid-left soft silk swell
        var leftSwell = new PathGeometry();
        var f3 = new PathFigure { StartPoint = new Point(-20, h * 0.34), IsClosed = true };
        f3.Segments.Add(new BezierSegment(
            new Point(w * 0.22, h * 0.48),
            new Point(w * 0.15, h * 0.66),
            new Point(-20, h * 0.78), false));
        leftSwell.Figures.Add(f3);
        leftSwell.Freeze();
        var b3 = new LinearGradientBrush { StartPoint = new Point(0, 0.45), EndPoint = new Point(0.95, 0.65) };
        b3.GradientStops.Add(new GradientStop(Color.FromArgb(A(95), deep.R, deep.G, deep.B), 0.0));
        b3.GradientStops.Add(new GradientStop(Color.FromArgb(A(35), accent.R, accent.G, accent.B), 0.5));
        b3.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1.0));
        b3.Freeze();
        dc.DrawGeometry(b3, null, leftSwell);

        // Bottom-left silk ribbon
        var botLeft = new PathGeometry();
        var f4 = new PathFigure { StartPoint = new Point(-20, h * 0.78), IsClosed = true };
        f4.Segments.Add(new BezierSegment(
            new Point(w * 0.18, h * 0.85),
            new Point(w * 0.30, h * 0.93),
            new Point(w * 0.44, h + 20), false));
        f4.Segments.Add(new LineSegment(new Point(-20, h + 20), false));
        botLeft.Figures.Add(f4);
        botLeft.Freeze();
        var b4 = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0.85, 0.1) };
        b4.GradientStops.Add(new GradientStop(Color.FromArgb(A(105), accent.R, accent.G, accent.B), 0.0));
        b4.GradientStops.Add(new GradientStop(Color.FromArgb(A(38), deep.R, deep.G, deep.B), 0.55));
        b4.GradientStops.Add(new GradientStop(Color.FromArgb(0, deep.R, deep.G, deep.B), 1.0));
        b4.Freeze();
        dc.DrawGeometry(b4, null, botLeft);

        // Bottom-right silk ribbon
        var botRight = new PathGeometry();
        var f5 = new PathFigure { StartPoint = new Point(w + 20, h * 0.74), IsClosed = true };
        f5.Segments.Add(new BezierSegment(
            new Point(w * 0.80, h * 0.83),
            new Point(w * 0.68, h * 0.92),
            new Point(w * 0.58, h + 20), false));
        f5.Segments.Add(new LineSegment(new Point(w + 20, h + 20), false));
        botRight.Figures.Add(f5);
        botRight.Freeze();
        var b5 = new LinearGradientBrush { StartPoint = new Point(1, 1), EndPoint = new Point(0.1, 0.1) };
        b5.GradientStops.Add(new GradientStop(Color.FromArgb(A(115), accent.R, accent.G, accent.B), 0.0));
        b5.GradientStops.Add(new GradientStop(Color.FromArgb(A(45), deep.R, deep.G, deep.B), 0.55));
        b5.GradientStops.Add(new GradientStop(Color.FromArgb(0, deep.R, deep.G, deep.B), 1.0));
        b5.Freeze();
        dc.DrawGeometry(b5, null, botRight);
    }

    private static void DrawRadialGlow(DrawingContext dc, Color color, byte alpha, Point center, double radius)
    {
        if (radius <= 0) return;
        var grad = new RadialGradientBrush(
            Color.FromArgb(alpha, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B))
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = radius,
            RadiusY = radius,
            MappingMode = BrushMappingMode.Absolute
        };
        grad.Freeze();
        dc.DrawRectangle(grad, null, new Rect(0, 0, Math.Max(1, center.X + radius), Math.Max(1, center.Y + radius)));
    }

    public static Color Deeper(Color c, float factor)
    {
        byte r = (byte)Math.Max(0, c.R * (1 - factor));
        byte g = (byte)Math.Max(0, c.G * (1 - factor));
        byte b = (byte)Math.Max(0, c.B * (1 - factor));
        return Color.FromRgb(r, g, b);
    }

    public static Color Lighter(Color c, float factor)
    {
        byte r = (byte)Math.Min(255, c.R + (255 - c.R) * factor);
        byte g = (byte)Math.Min(255, c.G + (255 - c.G) * factor);
        byte b = (byte)Math.Min(255, c.B + (255 - c.B) * factor);
        return Color.FromRgb(r, g, b);
    }
}

/// <summary>
/// Concentric radial dot-matrix halo with soft accent bloom around the glowing connect orb.
/// Pre-renders the ambient glow and even/odd dot rings into frozen DPI-aware bitmaps and smoothly
/// counter-rotates them — zero per-frame ellipse tessellation, pauses automatically on minimize/hide.
/// </summary>
public class SailaOrbControl : FrameworkElement
{
    private readonly DispatcherTimer _timer;
    private readonly RotateTransform _evenTransform = new();
    private readonly RotateTransform _oddTransform = new();
    private Window? _hostWindow;
    private double _angleEven;
    private double _angleOdd;

    private RenderTargetBitmap? _glowBitmap;
    private RenderTargetBitmap? _evenDotsBitmap;
    private RenderTargetBitmap? _oddDotsBitmap;
    private double _cacheW;
    private double _cacheH;
    private double _cacheDpiX;
    private double _cacheDpiY;
    private Color _lastAccentColor;
    private bool _lastLightTheme;
    private bool _isConnected;

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (_isConnected == value) return;
            _isConnected = value;
            _timer.Interval = TimeSpan.FromMilliseconds(value ? 50 : 100);
        }
    }

    public bool IsLightTheme { get; set; }
    public Color AccentColor { get; set; } = Color.FromRgb(0xEF, 0x44, 0x44);

    public SailaOrbControl()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _timer.Tick += (_, _) =>
        {
            double step = _isConnected ? 0.30 : 0.14;
            _angleEven = (_angleEven + step) % 360.0;
            _angleOdd = (_angleOdd - step * 0.58 + 360.0) % 360.0;
            InvalidateVisual();
        };

        Loaded += (_, _) =>
        {
            if (_hostWindow != null) _hostWindow.StateChanged -= HostWindow_StateChanged;
            _hostWindow = Window.GetWindow(this);
            if (_hostWindow != null) _hostWindow.StateChanged += HostWindow_StateChanged;
            UpdateTimerState();
        };
        Unloaded += (_, _) =>
        {
            if (_hostWindow != null)
            {
                _hostWindow.StateChanged -= HostWindow_StateChanged;
                _hostWindow = null;
            }
            _timer.Stop();
        };
        IsVisibleChanged += (_, _) => UpdateTimerState();
    }

    private void HostWindow_StateChanged(object? sender, EventArgs e) => UpdateTimerState();

    private void UpdateTimerState()
    {
        bool shouldRun = IsLoaded && IsVisible && (_hostWindow == null || _hostWindow.WindowState != WindowState.Minimized);
        if (shouldRun)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            if (_timer.IsEnabled) _timer.Stop();
        }
    }

    private void EnsureBitmaps(double w, double h, DpiScale dpi)
    {
        if (_glowBitmap != null &&
            Math.Abs(_cacheW - w) <= 0.5 &&
            Math.Abs(_cacheH - h) <= 0.5 &&
            Math.Abs(_cacheDpiX - dpi.DpiScaleX) <= 0.01 &&
            Math.Abs(_cacheDpiY - dpi.DpiScaleY) <= 0.01 &&
            _lastAccentColor == AccentColor &&
            _lastLightTheme == IsLightTheme)
        {
            return;
        }

        _cacheW = w;
        _cacheH = h;
        _cacheDpiX = dpi.DpiScaleX;
        _cacheDpiY = dpi.DpiScaleY;
        _lastAccentColor = AccentColor;
        _lastLightTheme = IsLightTheme;

        int pxW = Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX));
        int pxH = Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY));
        double cx = w / 2.0;
        double cy = h / 2.0;
        double maxR = Math.Min(w, h) / 2.0;

        // 1. Static ambient glow + neon ring bloom (replaces costly per-frame DropShadowEffects)
        var glowVis = new DrawingVisual();
        using (var dc = glowVis.RenderOpen())
        {
            var glow = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(IsLightTheme ? 75 : 155), AccentColor.R, AccentColor.G, AccentColor.B), 0.45));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(IsLightTheme ? 58 : 135), AccentColor.R, AccentColor.G, AccentColor.B), 0.62));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(IsLightTheme ? 22 : 52), AccentColor.R, AccentColor.G, AccentColor.B), 0.78));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, AccentColor.R, AccentColor.G, AccentColor.B), 1.0));
            glow.Freeze();
            dc.DrawEllipse(glow, null, new Point(cx, cy), maxR, maxR);
        }
        var glowBmp = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        glowBmp.Render(glowVis);
        glowBmp.Freeze();
        _glowBitmap = glowBmp;

        // 2. Two pre-rendered concentric dot-matrix layers (even & odd rings)
        _evenDotsBitmap = RenderDotLayer(pxW, pxH, dpi, cx, cy, maxR, evenLayer: true);
        _oddDotsBitmap = RenderDotLayer(pxW, pxH, dpi, cx, cy, maxR, evenLayer: false);
    }

    private RenderTargetBitmap RenderDotLayer(int pxW, int pxH, DpiScale dpi, double cx, double cy, double maxR, bool evenLayer)
    {
        const int rings = 9;
        const int dots = 64;
        var vis = new DrawingVisual();
        using (var dc = vis.RenderOpen())
        {
            for (int i = 0; i < rings; i++)
            {
                if ((i % 2 == 0) != evenLayer) continue;

                double t = (double)i / (rings - 1.0);
                double baseR = maxR * (0.64 + 0.34 * t);
                double dotRadius = 2.15 - 0.95 * t;
                double maxA = IsLightTheme ? 190 : 245;
                byte a = (byte)Math.Clamp((1.0 - t * 0.80) * maxA, 18, 255);
                var brush = new SolidColorBrush(Color.FromArgb(a, AccentColor.R, AccentColor.G, AccentColor.B));
                brush.Freeze();

                double angleOffset = i % 2 == 0 ? 0.0 : Math.PI / dots;
                for (int j = 0; j < dots; j++)
                {
                    double ang = (2.0 * Math.PI * j / dots) + angleOffset;
                    double pulse = 1.0 + 0.018 * Math.Sin(4.0 * ang - i * 0.45);
                    double r = baseR * pulse;
                    dc.DrawEllipse(brush, null, new Point(cx + r * Math.Cos(ang), cy + r * Math.Sin(ang)), dotRadius, dotRadius);
                }
            }
        }
        var bmp = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(vis);
        bmp.Freeze();
        return bmp;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 10 || h <= 10) return;

        EnsureBitmaps(w, h, VisualTreeHelper.GetDpi(this));

        var rect = new Rect(0, 0, w, h);
        double cx = w / 2.0;
        double cy = h / 2.0;

        if (_glowBitmap != null)
        {
            dc.DrawImage(_glowBitmap, rect);
        }

        if (_evenDotsBitmap != null)
        {
            _evenTransform.CenterX = cx;
            _evenTransform.CenterY = cy;
            _evenTransform.Angle = _angleEven;
            dc.PushTransform(_evenTransform);
            dc.DrawImage(_evenDotsBitmap, rect);
            dc.Pop();
        }

        if (_oddDotsBitmap != null)
        {
            _oddTransform.CenterX = cx;
            _oddTransform.CenterY = cy;
            _oddTransform.Angle = _angleOdd;
            dc.PushTransform(_oddTransform);
            dc.DrawImage(_oddDotsBitmap, rect);
            dc.Pop();
        }
    }
}

/// <summary>
/// Smooth live traffic sparkline waveform with glowing accent stroke and vertical area gradient.
/// </summary>
public class SailaTrafficGraph : FrameworkElement
{
    private const int Capacity = 28;
    private readonly double[] _samples = new double[Capacity];
    private int _count;

    public Color AccentColor { get; set; } = Color.FromRgb(0xEF, 0x44, 0x44);
    public bool IsConnected { get; set; }
    public bool IsLightTheme { get; set; }

    public void AddSample(double bytesPerSec, bool redraw = true)
    {
        if (_count < Capacity)
        {
            _samples[_count++] = Math.Max(0, bytesPerSec);
        }
        else
        {
            Array.Copy(_samples, 1, _samples, 0, Capacity - 1);
            _samples[Capacity - 1] = Math.Max(0, bytesPerSec);
        }
        if (redraw)
        {
            InvalidateVisual();
        }
    }

    public void Clear()
    {
        Array.Clear(_samples, 0, Capacity);
        _count = 0;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 8 || h <= 8) return;

        double padTop = 6;
        double padBottom = 4;
        double usableH = Math.Max(4, h - padTop - padBottom);
        double baseY = h - padBottom;

        if (!IsConnected || _count < 2)
        {
            // Quiet flat baseline when disconnected or waiting for first traffic
            var idlePen = new Pen(new SolidColorBrush(Color.FromArgb(IsLightTheme ? (byte)65 : (byte)55, AccentColor.R, AccentColor.G, AccentColor.B)), 1.5);
            idlePen.Freeze();
            dc.DrawLine(idlePen, new Point(0, baseY - 2), new Point(w, baseY - 2));
            return;
        }

        double maxVal = 1024; // minimum 1 KB/s scale so tiny background packets stay gentle
        for (int i = 0; i < _count; i++)
        {
            if (_samples[i] > maxVal) maxVal = _samples[i];
        }

        int n = Capacity;
        var pts = new Point[n];
        double stepX = w / (n - 1);
        int padZeros = n - _count;
        for (int i = 0; i < n; i++)
        {
            double v = i < padZeros ? 0 : _samples[i - padZeros];
            // Soft sqrt scaling so both moderate browsing and bursts look expressive
            double norm = Math.Sqrt(Math.Clamp(v / maxVal, 0.0, 1.0));
            double y = baseY - (norm * usableH);
            pts[i] = new Point(i * stepX, y);
        }

        var lineGeo = new PathGeometry();
        var lineFig = new PathFigure { StartPoint = pts[0], IsClosed = false };
        var areaGeo = new PathGeometry();
        var areaFig = new PathFigure { StartPoint = new Point(pts[0].X, baseY), IsClosed = true };
        areaFig.Segments.Add(new LineSegment(pts[0], false));

        for (int i = 0; i < n - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(n - 1, i + 2)];

            var cp1 = new Point(p1.X + (p2.X - p0.X) / 6.0, Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6.0, padTop, baseY));
            var cp2 = new Point(p2.X - (p3.X - p1.X) / 6.0, Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6.0, padTop, baseY));

            lineFig.Segments.Add(new BezierSegment(cp1, cp2, p2, true));
            areaFig.Segments.Add(new BezierSegment(cp1, cp2, p2, false));
        }
        areaFig.Segments.Add(new LineSegment(new Point(w, baseY), false));
        lineGeo.Figures.Add(lineFig);
        areaGeo.Figures.Add(areaFig);
        lineGeo.Freeze();
        areaGeo.Freeze();

        // Area fill fading downward
        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(IsLightTheme ? (byte)70 : (byte)110, AccentColor.R, AccentColor.G, AccentColor.B),
            Color.FromArgb(0, AccentColor.R, AccentColor.G, AccentColor.B),
            new Point(0, 0), new Point(0, 1));
        fillBrush.Freeze();
        dc.DrawGeometry(fillBrush, null, areaGeo);

        // Soft outer glow stroke
        var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(65, AccentColor.R, AccentColor.G, AccentColor.B)), 4.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        glowPen.Freeze();
        dc.DrawGeometry(null, glowPen, lineGeo);

        // Crisp neon line fading in gently from left
        var strokeBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(30, AccentColor.R, AccentColor.G, AccentColor.B), 0.0));
        strokeBrush.GradientStops.Add(new GradientStop(AccentColor, 0.25));
        strokeBrush.GradientStops.Add(new GradientStop(SailaHomeView.Lighter(AccentColor, 0.20f), 1.0));
        strokeBrush.Freeze();

        var linePen = new Pen(strokeBrush, 2.0)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        linePen.Freeze();
        dc.DrawGeometry(null, linePen, lineGeo);
    }
}
