using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MaterialDesignColors.ColorManipulation;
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
    // Remaining as the panel last reported it (Utils.HumanFy units, -1 = unlimited, null = no info).
    private long? _subRemaining;
    private DateTime _usageSavedAt;
    private IDisposable? _statsSubscription;
    private IDisposable? _proxyChangeSubscription;
    private bool _isConnected;
    private SpeedtestService? _pingService;
    private bool _pingRunning;
    private string _pingIndexId = string.Empty;
    private DateTime _pingAt;
    private ProfileItem? _currentServer;

    public SailaHomeView()
    {
        InitializeComponent();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += Timer_Tick;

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

        _timer.Start();
    }

    private void OnConnectionChanged() => Dispatcher.Invoke(RefreshState);

    private void SailaHomeView_Unloaded(object sender, RoutedEventArgs e)
    {
        SailaConnection.Changed -= OnConnectionChanged;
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
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    // Saila: the server card shows the current server's ping under its name, like the Android home.
    private void ShowPing(int delay)
    {
        // Look 3: the ping tile shows the same value.
        txtTilePing.Text = delay > 0 ? $"{delay} ms" : delay < 0 ? "✕" : "-";
        txtTilePing.Foreground = delay > 0 ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
            : delay < 0 ? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)) : lblTilePing.Foreground;
        if (delay == 0)
        {
            txtServerPing.Visibility = Visibility.Collapsed;
            txtServerSubtitle.Visibility = Visibility.Visible;
            return;
        }
        txtServerPing.Text = delay > 0 ? $"{delay} ms" : "✕";
        txtServerPing.Foreground = new SolidColorBrush(delay > 0 ? Color.FromRgb(0x22, 0xC5, 0x5E) : Color.FromRgb(0xEF, 0x44, 0x44));
        txtServerPing.Visibility = Visibility.Visible;
        txtServerSubtitle.Visibility = Visibility.Collapsed;
    }

    // Saila: a click on the ping measures the current server again, as on Android.
    private void TxtServerPing_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // the header row behind it opens the Servers page
        if (_currentServer is { } server && !_pingRunning)
        {
            txtServerPing.Text = "…";
            _ = MeasurePingAsync(server, force: true);
        }
    }

    private async Task MeasurePingAsync(ProfileItem server, bool force = false)
    {
        // Home refreshes on every page change; one automatic measurement per server every 30 s is enough.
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

        if (_isConnected)
        {
            if (_connectedSince == null)
            {
                _connectedSince = DateTime.Now;
            }

            txtConnectionStatus.Text = ResUI.saila_connected;
            txtOrbStatus.Text = ResUI.saila_connected;
            txtOrbStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
            iconShield.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)); // Green

            iconPower.Visibility = Visibility.Collapsed;
            txtTimer.Visibility = Visibility.Visible;

            UpdatePillButton(true);
        }
        else
        {
            _connectedSince = null;
            txtConnectionStatus.Text = ResUI.saila_not_connected;
            txtOrbStatus.Text = ResUI.saila_connect;
            txtOrbStatus.Foreground = lblTilePing.Foreground;
            iconShield.Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

            iconPower.Visibility = Visibility.Visible;
            txtTimer.Visibility = Visibility.Collapsed;

            UpdatePillButton(false);
        }
    }

    private void UpdatePillButton(bool isConnected)
    {
        var accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        var accentColor = ParseColor(accentHex);
        var deeperColor = Deeper(accentColor, 0.25f);

        if (isConnected)
        {
            btnPillConnect.Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255));
            btnPillConnect.BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
            btnPillConnect.BorderThickness = new Thickness(1);
            if (btnPillConnect.Template?.FindName("txtPillLabel", btnPillConnect) is TextBlock tb)
            {
                tb.Text = ResUI.saila_disconnect;
            }
        }
        else
        {
            var grad = new LinearGradientBrush(accentColor, deeperColor, new Point(0, 0), new Point(1, 0));
            grad.Freeze();
            btnPillConnect.Background = grad;
            btnPillConnect.BorderThickness = new Thickness(0);
            if (btnPillConnect.Template?.FindName("txtPillLabel", btnPillConnect) is TextBlock tb)
            {
                tb.Text = ResUI.saila_connect;
            }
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

                // Load flag image asynchronously
                var server = _currentServer;
                countryCode = await SailaFlagHelper.ResolveCountryAsync(countryCode, server.Address);
                var flag = await SailaFlagHelper.GetFlagAsync(countryCode);
                if (server != _currentServer)
                {
                    return; // another server was picked while this one was looked up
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

                // Subtitle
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
                // Look 3: "n servers working" under the status, from the last test.
                var healthy = profileExs.Count(x => x.Delay > 0);
                txtStatusLabel.Text = string.Format(ResUI.saila_healthy_count, healthy);
                panelHealthy.Visibility = healthy > 0 ? Visibility.Visible : Visibility.Collapsed;
                ShowPing(lastDelay);
                _ = MeasurePingAsync(server);
            }
            else
            {
                ShowPing(0);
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

    private void UpdateUsageStrip(SubItem? sub)
    {
        if (sub != null)
        {
            var (remaining, days, hasInfo, usageKey) = GetSubscriptionUsage(sub);
            if (hasInfo)
            {
                // A new panel report (sub update) already includes what we counted so far: start again from 0.
                if (_config.UiItem.SailaUsageKey != usageKey)
                {
                    _config.UiItem.SailaUsageKey = usageKey;
                    _config.UiItem.SailaUsedSinceSub = 0;
                    _ = ConfigHandler.SaveConfig(_config);
                }
                _subRemaining = remaining;
                colRemaining.Width = new GridLength(1, GridUnitType.Star);
                colDays.Width = new GridLength(1, GridUnitType.Star);
                panelRemaining.Visibility = Visibility.Visible;
                panelDays.Visibility = Visibility.Visible;
                ShowRemaining();
                txtDaysVal.Text = days;
                return;
            }
        }

        _subRemaining = null;
        colRemaining.Width = new GridLength(0);
        colDays.Width = new GridLength(0);
        panelRemaining.Visibility = Visibility.Collapsed;
        panelDays.Visibility = Visibility.Collapsed;
    }

    private void UpdateSpeedStatistics(ServerSpeedItem item)
    {
        if (item == null) return;

        txtSpeedUpload.Text = Utils.HumanFy(item.ProxyUp) + "/s";
        txtSpeedDownload.Text = Utils.HumanFy(item.ProxyDown) + "/s";

        // Count all traffic through Xray, also apps using the local port while proxy and TUN are off.
        var used = Math.Max(0, item.ProxyUp + item.ProxyDown);
        _sessionBytes += used;
        txtSessionVal.Text = Utils.HumanFy(_sessionBytes);

        // Remaining goes down live by the same amount; saved now and then so a restart doesn't undo it.
        if (used > 0)
        {
            _config.UiItem.SailaUsedSinceSub += used;
            ShowRemaining();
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
        txtRemainingVal.Text = _subRemaining < 0
            ? ResUI.saila_unlimited
            : Utils.HumanFy(Math.Max(0, _subRemaining.Value - _config.UiItem.SailaUsedSinceSub));
    }

    private async void BtnToggleConnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_currentServer == null)
            {
                // Rule 5: If no server: the Connect button goes to the Add page instead of doing nothing
                (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Add);
                return;
            }

            // Saila: connect / disconnect in the saved mode (proxy or TUN); the mode itself stays.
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
        // Rule 5: Server card click -> Servers page
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Servers);
    }

    private void BtnAddServer_Click(object sender, RoutedEventArgs e)
    {
        // Rule 5: "+ Add" -> Add page
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Add);
    }

    public void ApplyThemeStyle()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = ParseColor(accentHex);
        Color deeperAccent = Deeper(accentColor, 0.25f);

        orbControl.AccentColor = accentColor;
        orbControl.InvalidateVisual();

        // Accent brushes
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();
        var deeperBrush = new SolidColorBrush(deeperAccent);
        deeperBrush.Freeze();
        var accentGrad = new LinearGradientBrush(accentColor, deeperAccent, new Point(0, 0), new Point(1, 1));
        accentGrad.Freeze();

        // + Add button background
        btnAddServer.Tag = accentGrad;

        // Big Connect Button gradient
        btnMainConnect.Background = accentGrad;

        // Speed card icons
        iconUpload.Foreground = accentBrush;
        iconDownload.Foreground = accentBrush;

        // Info strip numbers
        txtSessionVal.Foreground = accentBrush;
        txtRemainingVal.Foreground = accentBrush;
        txtDaysVal.Foreground = accentBrush;

        // Apply Look card styling
        Brush cardBg;
        Brush cardBorder;
        Brush textPrimary;
        Brush textSecondary;

        switch (look)
        {
            case "Glass":
                cardBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                cardBorder = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
                break;

            case "Black":
                cardBg = new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x19));
                cardBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                break;

            case "White":
                cardBg = Brushes.White;
                cardBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                textPrimary = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                textSecondary = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
                break;

            case "Nexus":
            default:
                var nexusGrad = new LinearGradientBrush(
                    Color.FromArgb(192, 0x16, 0x20, 0x3E),
                    Color.FromArgb(176, 0x0A, 0x10, 0x22),
                    new Point(0, 0), new Point(0, 1));
                nexusGrad.Freeze();
                cardBg = nexusGrad;
                cardBorder = new SolidColorBrush(Color.FromArgb(53, 0x82, 0xA0, 0xFF));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                break;
        }

        cardBg.Freeze();
        cardBorder.Freeze();

        cardServer.Background = cardBg;
        cardServer.BorderBrush = cardBorder;

        cardUpload.Background = cardBg;
        cardUpload.BorderBrush = cardBorder;

        cardDownload.Background = cardBg;
        cardDownload.BorderBrush = cardBorder;

        cardInfoStrip.Background = cardBg;
        cardInfoStrip.BorderBrush = cardBorder;

        foreach (var tile in new[] { tilePing, panelRemaining, panelDays })
        {
            tile.Background = cardBg;
            tile.BorderBrush = cardBorder;
        }
        lblTilePing.Foreground = textSecondary;
        lblRemaining.Foreground = textSecondary;
        lblDays.Foreground = textSecondary;
        if (!_isConnected)
        {
            txtOrbStatus.Foreground = textSecondary;
        }

        txtServerRemarks.Foreground = textPrimary;
        // The avatar's initials were fixed white, invisible on the White look.
        txtAvatar.Foreground = textPrimary;
        borderAvatar.Background = new SolidColorBrush(look == "White" ? Color.FromRgb(0xF1, 0xF5, 0xF9) : Color.FromArgb(0x25, 0xFF, 0xFF, 0xFF));
        borderAvatar.BorderBrush = new SolidColorBrush(look == "White" ? Color.FromRgb(0xE2, 0xE7, 0xF0) : Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF));
        txtSpeedUpload.Foreground = textPrimary;
        txtSpeedDownload.Foreground = textPrimary;

        txtConnectionStatus.Foreground = textPrimary;
        txtStatusLabel.Foreground = textSecondary;
        txtServerSubtitle.Foreground = textSecondary;

        UpdatePillButton(_isConnected);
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
        return Color.FromRgb(0x7A, 0xB0, 0xFF);
    }

    public static Color Deeper(Color c, float factor)
    {
        byte r = (byte)Math.Max(0, c.R * (1 - factor));
        byte g = (byte)Math.Max(0, c.G * (1 - factor));
        byte b = (byte)Math.Max(0, c.B * (1 - factor));
        return Color.FromRgb(r, g, b);
    }

    public static (string avatarText, bool isFlag, string cleanRemarks) ParseServerAvatar(string remarks)
    {
        if (string.IsNullOrWhiteSpace(remarks))
        {
            return ("SL", false, ResUI.saila_no_server);
        }

        // Check for country flag emoji: pair of regional indicator symbols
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

    /// <returns>remaining in Utils.HumanFy units (-1 = unlimited); usageKey changes with every new panel report.</returns>
    public static (long remaining, string daysLeft, bool hasInfo, string usageKey) GetSubscriptionUsage(SubItem? sub)
    {
        if (sub == null) return (0, string.Empty, false, string.Empty);

        string raw = $"{sub.Memo} {sub.RequestHeaders}";
        if (string.IsNullOrWhiteSpace(raw)) return (0, string.Empty, false, string.Empty);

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

        if (total <= 0 && expire <= 0) return (0, string.Empty, false, string.Empty);

        // subscription-userinfo is in bytes but Utils.HumanFy takes KB (as Xray's stats are); 45 GB showed as 45 TB.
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
        return (remaining, days, true, $"{sub.Id}|{upload}|{download}|{total}");
    }
}

/// <summary>
/// Dynamic backdrop rendering for Nexus, Glass, Black, White.
/// </summary>
public class SailaBackdropControl : FrameworkElement
{
    public string Look { get; set; } = "Nexus";
    public Color AccentColor { get; set; } = Color.FromRgb(0x7A, 0xB0, 0xFF);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        double maxDim = Math.Max(w, h);

        switch (Look)
        {
            case "Glass":
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x08, 0x0B, 0x16)), null, new Rect(0, 0, w, h));
                DrawRadialGlow(dc, AccentColor, 110, new Point(0, 0), maxDim * 0.72, w, h);
                DrawRadialGlow(dc, Deeper(AccentColor, 0.35f), 90, new Point(w * 1.05, h * 0.40), maxDim * 0.62, w, h);
                DrawRadialGlow(dc, Lighter(AccentColor, 0.25f), 50, new Point(w * 0.15, h * 0.72), maxDim * 0.45, w, h);
                DrawRadialGlow(dc, Deeper(AccentColor, 0.20f), 70, new Point(w * 0.95, h * 1.02), maxDim * 0.62, w, h);
                break;

            case "Black":
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0, 0, 0)), null, new Rect(0, 0, w, h));
                DrawRadialGlow(dc, AccentColor, 30, new Point(w * 0.5, 0), maxDim * 0.6, w, h);
                break;

            case "White":
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFB)), null, new Rect(0, 0, w, h));
                DrawRadialGlow(dc, AccentColor, 25, new Point(w * 0.5, 0), maxDim * 0.6, w, h);
                break;

            case "Nexus":
            default:
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x06, 0x0A, 0x17)), null, new Rect(0, 0, w, h));
                DrawRadialGlow(dc, AccentColor, 90, new Point(w * 0.9, h * 0.05), maxDim * 0.75, w, h);
                DrawRadialGlow(dc, Color.FromRgb(0x7C, 0x3A, 0xED), 70, new Point(w * 0.1, h * 0.95), maxDim * 0.65, w, h);

                // 32px grid
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(14, 0x78, 0x96, 0xFF)), 1.0);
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

    private static void DrawRadialGlow(DrawingContext dc, Color color, byte alpha, Point center, double radius, double w, double h)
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
        dc.DrawRectangle(grad, null, new Rect(0, 0, w, h));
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
/// Smooth dot ring particle orb animation around the connect button.
/// Runs at <= 30 fps (33ms timer) with 0 memory allocation during ticks.
/// </summary>
public class SailaOrbControl : FrameworkElement
{
    private readonly DispatcherTimer _timer;
    private double _phase;
    private SolidColorBrush[]? _cachedBrushes;
    private Color _lastAccentColor;

    public bool IsConnected { get; set; }
    public Color AccentColor { get; set; } = Color.FromRgb(0x7A, 0xB0, 0xFF);

    public SailaOrbControl()
    {
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 fps
        };
        _timer.Tick += (s, e) =>
        {
            _phase += IsConnected ? 0.055 : 0.018;
            InvalidateVisual();
        };

        Loaded += (s, e) => _timer.Start();
        Unloaded += (s, e) => _timer.Stop();
        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible) _timer.Start();
            else _timer.Stop();
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 10 || h <= 10) return;

        double cx = w / 2.0;
        double cy = h / 2.0;
        double maxR = Math.Min(w, h) / 2.0;

        int rings = 14;
        int dots = 72;

        if (_cachedBrushes == null || _lastAccentColor != AccentColor)
        {
            _lastAccentColor = AccentColor;
            _cachedBrushes = new SolidColorBrush[rings];
            for (int i = 0; i < rings; i++)
            {
                double t = (double)i / (rings - 1.0);
                byte a = (byte)Math.Max(20, Math.Min(240, (1.0 - t * 0.55) * 240));
                var b = new SolidColorBrush(Color.FromArgb(a, AccentColor.R, AccentColor.G, AccentColor.B));
                b.Freeze();
                _cachedBrushes[i] = b;
            }
        }

        for (int i = 0; i < rings; i++)
        {
            double t = (double)i / (rings - 1.0);
            double baseR = maxR * (0.50 + 0.46 * t);
            double dotRadius = 1.5 + 1.1 * (1.0 - t);
            Brush brush = _cachedBrushes[i];

            for (int j = 0; j < dots; j++)
            {
                double a = 2.0 * Math.PI * j / dots;
                double wave = 1.0 +
                    0.07 * Math.Sin(3.0 * a + _phase + i * 0.35) +
                    0.04 * Math.Sin(5.0 * a - _phase * 1.4 + i * 0.2);
                double r = baseR * wave;

                double x = cx + r * Math.Cos(a);
                double y = cy + r * Math.Sin(a);

                dc.DrawEllipse(brush, null, new Point(x, y), dotRadius, dotRadius);
            }
        }
    }
}
