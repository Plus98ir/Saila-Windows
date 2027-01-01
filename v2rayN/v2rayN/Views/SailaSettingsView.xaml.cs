using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using ServiceLib.ViewModels;

namespace v2rayN.Views;

public partial class SailaSettingsView : UserControl
{
    private static Config _config => AppManager.Instance.Config;
    private Border borderBack => SailaTemplate.Part<Border>(btnBack, "borderBack");
    private MaterialDesignThemes.Wpf.PackIcon iconBack => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnBack, "iconBack");
    private bool _initializing = true;

    private static readonly (string name, string hex, Color color)[] AccentList =
    [
        // Vivid colours (Sadeq 2026-12-03: the old pastel ones looked washed out); any other via the last circle.
        ("Red", "#EF4444", Color.FromRgb(0xEF, 0x44, 0x44)),
        ("Pink", "#EC4899", Color.FromRgb(0xEC, 0x48, 0x99)),
        ("Orange", "#F97316", Color.FromRgb(0xF9, 0x73, 0x16)),
        ("Yellow", "#EAB308", Color.FromRgb(0xEA, 0xB3, 0x08)),
        ("Green", "#22C55E", Color.FromRgb(0x22, 0xC5, 0x5E)),
        ("Blue", "#3B82F6", Color.FromRgb(0x3B, 0x82, 0xF6)),
        ("Purple", "#A855F7", Color.FromRgb(0xA8, 0x55, 0xF7))
    ];

    // Wide window: the cards in two columns; narrow: one column, in the order of the Android settings.
    public void SetWide(bool wide)
    {
        _wide = wide;
        rootPage.Margin = wide ? new Thickness(20, 8, 20, 12) : new Thickness(16, 14, 16, 104);
        gridHeader.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        ArrangeCards();
    }

    private bool _wide;

    private void ArrangeCards()
    {
        var two = _wide && ActualWidth >= 680;
        colRight.Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PlaceCard(cardConnection, 1, 0, two);
        PlaceCard(cardAppearance, two ? 1 : 3, two ? 1 : 0, two);
        PlaceCard(cardSubscription, 2, 0, two);
        PlaceCard(cardMore, two ? 2 : 4, two ? 1 : 0, two);
    }

    private static void PlaceCard(Border card, int row, int column, bool wide)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        card.Margin = !wide ? new Thickness(0, 0, 0, 12) : column == 0 ? new Thickness(0, 0, 6, 12) : new Thickness(6, 0, 0, 12);
    }

    public SailaSettingsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ArrangeCards();

        Loaded += SailaSettingsView_Loaded;
        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible)
            {
                ApplyThemeStyle();
                _ = LoadSettingsUIAsync();
            }
        };
    }

    private void SailaSettingsView_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyThemeStyle();
        _ = LoadSettingsUIAsync();
    }

    private async Task LoadSettingsUIAsync()
    {
        _initializing = true;

        // RTL check
        bool isFa = (_config.UiItem.CurrentLanguage ?? string.Empty).StartsWith("fa");
        FlowDirection = isFa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        // 1. Connection Mode
        UpdateModeButtons(SailaConnection.Mode);

        // Routing: select the item that is actually active in config/DB
        var routings = await AppManager.Instance.RoutingItems();
        if (routings != null && routings.Count > 0)
        {
            cmbRouting.ItemsSource = routings;
            var active = routings.FirstOrDefault(t => t.IsActive == true)
                      ?? routings.FirstOrDefault(t => t.Remarks.Contains("Iran direct"))
                      ?? routings.FirstOrDefault();
            if (active != null)
            {
                cmbRouting.SelectedItem = routings.FirstOrDefault(t => t.Id == active.Id);
                StatusBarViewModel.Instance.SelectedRouting = active;
            }
        }

        togAutoSwitch.IsChecked = _config.UiItem.SailaAutoSwitch;

        // Auto routing
        togAutoRouting.IsChecked = _config.UiItem.SailaAutoRouting;
        UpdateAutoRoutingStatus();

        // Fake DNS
        togFakeDns.IsChecked = _config.SimpleDNSItem.FakeIP == true;

        // Bootstrap DNS
        LoadBootstrapDnsUI();

        // Auto Run
        togAutoRun.IsChecked = _config.GuiItem.AutoRun;

        togShowAll.IsChecked = _config.UiItem.SailaShowAllChip;
        togSendHwid.IsChecked = _config.UiItem.SailaSendHwid;

        // Local Port
        int port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        txtLocalPort.Text = port.ToString();

        // 2. Appearance
        UpdateLookButtons(_config.UiItem.SailaLook ?? "Nexus");
        BuildAccentCircles();

        // Language
        cmbLanguage.ItemsSource = Global.LanguageOptions;
        cmbLanguage.SelectedValue = _config.UiItem.CurrentLanguage;

        // 3. User-Agent
        string ua = _config.CoreBasicItem.DefUserAgent ?? string.Empty;
        if (ua.StartsWith("Saila", StringComparison.OrdinalIgnoreCase) || ua.IsNullOrEmpty())
        {
            cmbUserAgent.SelectedIndex = 0;
            txtCustomUA.Visibility = Visibility.Collapsed;
        }
        else if (ua.StartsWith("v2rayN", StringComparison.OrdinalIgnoreCase))
        {
            cmbUserAgent.SelectedIndex = 1;
            txtCustomUA.Visibility = Visibility.Collapsed;
        }
        else if (ua.IndexOf("Hiddify", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            cmbUserAgent.SelectedIndex = 2;
            txtCustomUA.Visibility = Visibility.Collapsed;
        }
        else
        {
            cmbUserAgent.SelectedIndex = 3;
            txtCustomUA.Text = ua;
            txtCustomUA.Visibility = Visibility.Visible;
        }

        // 4. About
        txtAbout.Text = string.Format(ResUI.saila_about_text, Utils.GetVersionInfo());

        _initializing = false;
    }

    private void UpdateModeButtons(string mode)
    {
        txtModeSub.Text = mode == SailaConnection.ModeTun ? ResUI.saila_mode_tun : ResUI.saila_mode_proxy;

        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();

        Brush inactiveText = look == "White"
            ? new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))
            : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));

        // The pill parts live inside each button's template, so look them up there.
        SetModePill(btnModeTun, "borderModeTun", "txtModeTun", mode == SailaConnection.ModeTun, accentBrush, inactiveText);
        SetModePill(btnModeProxy, "borderModeProxy", "txtModeProxy", mode == SailaConnection.ModeProxy, accentBrush, inactiveText);    }

    private static void SetModePill(Button button, string borderName, string textName, bool active, Brush accent, Brush inactiveText)
    {
        button.ApplyTemplate();
        if (button.Template?.FindName(borderName, button) is Border border)
        {
            border.Background = active ? accent : Brushes.Transparent;
        }
        if (button.Template?.FindName(textName, button) is TextBlock text)
        {
            text.Foreground = active ? Brushes.White : inactiveText;
        }
    }

    // Saila: picking a mode only saves it; it is applied right away only while connected.
    private async void BtnModeProxy_Click(object sender, RoutedEventArgs e) => await PickModeAsync(SailaConnection.ModeProxy);

    private async void BtnModeTun_Click(object sender, RoutedEventArgs e) => await PickModeAsync(SailaConnection.ModeTun);

    private async Task PickModeAsync(string mode)
    {
        UpdateModeButtons(mode);
        await SailaConnection.SetModeAsync(mode);
    }

    private async void BtnCustomRules_Click(object sender, RoutedEventArgs e)
    {
        await MaterialDesignThemes.Wpf.DialogHost.Show(new SailaCustomRulesView(), "RootDialog");
    }

    private async void CmbRouting_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (cmbRouting.SelectedItem is RoutingItem item)
        {
            StatusBarViewModel.Instance.SelectedRouting = item;
            await ConfigHandler.SetDefaultRouting(_config, item);
        }
    }

    private void UpdateAutoRoutingStatus()
    {
        var country = SailaAutoRouting.CountryName(_config);
        txtAutoRoutingStatus.Text = _config.UiItem.SailaAutoRouting && country != null
            ? string.Format(ResUI.saila_auto_routing_country, country)
            : ResUI.saila_auto_routing_summary;
    }

    private async void TogAutoRouting_Click(object sender, RoutedEventArgs e)
    {
        bool on = togAutoRouting.IsChecked == true;
        _config.UiItem.SailaAutoRouting = on;
        // Forget the last country so turning it on re-applies the routing now.
        _config.UiItem.SailaRoutingCountry = null;
        await ConfigHandler.SaveConfig(_config);
        UpdateAutoRoutingStatus();
        if (!on)
        {
            return;
        }

        var target = await SailaAutoRouting.PickAsync(_config);
        if (target != null && cmbRouting.ItemsSource is IEnumerable<RoutingItem> routings)
        {
            // Selecting it in the combo goes through CmbRouting_SelectionChanged, which activates and reloads.
            cmbRouting.SelectedItem = routings.FirstOrDefault(t => t.Id == target.Id);
        }
        UpdateAutoRoutingStatus();
    }

    private async void TogAutoSwitch_Click(object sender, RoutedEventArgs e)
    {
        _config.UiItem.SailaAutoSwitch = togAutoSwitch.IsChecked == true;
        await ConfigHandler.SaveConfig(_config);
    }

    private async void TogFakeDns_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }
        bool on = togFakeDns.IsChecked == true;
        if ((_config.SimpleDNSItem.FakeIP == true) == on)
        {
            return;
        }
        _config.SimpleDNSItem.FakeIP = on;
        if (on && _config.SimpleDNSItem.FakeIPRange.IsNullOrEmpty())
        {
            _config.SimpleDNSItem.FakeIPRange = Global.FakeIPRanges.First();
        }
        await ConfigHandler.SaveConfig(_config);
        if (Application.Current.MainWindow is MainWindow { ViewModel: { } vm })
        {
            await vm.Reload();
        }
    }

    private void LoadBootstrapDnsUI()
    {
        var current = (_config.SimpleDNSItem.BootstrapDNS ?? Global.DomainPureIPDNSAddress.First()).Trim();
        ComboBoxItem? matched = null;
        ComboBoxItem? customItem = null;
        foreach (var obj in cmbBootstrapDns.Items)
        {
            if (obj is ComboBoxItem cbi && cbi.Tag is string tag)
            {
                if (string.Equals(tag, "Custom", StringComparison.Ordinal))
                {
                    customItem = cbi;
                }
                else if (string.Equals(tag, current, StringComparison.OrdinalIgnoreCase))
                {
                    matched = cbi;
                }
            }
        }
        if (matched != null)
        {
            cmbBootstrapDns.SelectedItem = matched;
            txtCustomBootstrapDns.Visibility = Visibility.Collapsed;
        }
        else
        {
            cmbBootstrapDns.SelectedItem = customItem;
            txtCustomBootstrapDns.Text = current;
            txtCustomBootstrapDns.Visibility = Visibility.Visible;
        }
    }

    private async void CmbBootstrapDns_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }
        if (cmbBootstrapDns.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            if (string.Equals(tag, "Custom", StringComparison.Ordinal))
            {
                txtCustomBootstrapDns.Text = (_config.SimpleDNSItem.BootstrapDNS ?? string.Empty).Trim();
                txtCustomBootstrapDns.Visibility = Visibility.Visible;
                txtCustomBootstrapDns.Focus();
                return;
            }
            txtCustomBootstrapDns.Visibility = Visibility.Collapsed;
            await SaveBootstrapDnsAsync(tag);
        }
    }

    private void TxtCustomBootstrapDns_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            _ = SaveBootstrapDnsAsync(txtCustomBootstrapDns.Text.Trim());
        }
    }

    private void TxtCustomBootstrapDns_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_initializing || txtCustomBootstrapDns.Visibility != Visibility.Visible)
        {
            return;
        }
        _ = SaveBootstrapDnsAsync(txtCustomBootstrapDns.Text.Trim());
    }

    private async Task SaveBootstrapDnsAsync(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            value = Global.DomainPureIPDNSAddress.First();
        }
        if (string.Equals(_config.SimpleDNSItem.BootstrapDNS?.Trim(), value, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        _config.SimpleDNSItem.BootstrapDNS = value;
        await ConfigHandler.SaveConfig(_config);
        if (Application.Current.MainWindow is MainWindow { ViewModel: { } vm })
        {
            await vm.Reload();
        }
    }

    private async void TogAutoRun_Click(object sender, RoutedEventArgs e)
    {
        bool isRun = togAutoRun.IsChecked == true;
        _config.GuiItem.AutoRun = isRun;
        await AutoStartupHandler.UpdateTask(_config);
        await ConfigHandler.SaveConfig(_config);
    }

    // Checked/Unchecked (not Click) so it also reacts to UI automation; setting it at load changes nothing.
    private async void TogShowAll_Changed(object sender, RoutedEventArgs e)
    {
        var on = togShowAll.IsChecked == true;
        if (_config.UiItem.SailaShowAllChip == on)
        {
            return;
        }
        _config.UiItem.SailaShowAllChip = on;
        await ConfigHandler.SaveConfig(_config);
        if (Application.Current.MainWindow is MainWindow mw)
        {
            await mw.viewServers.LoadServersAsync();
        }
    }

    private async void TogSendHwid_Changed(object sender, RoutedEventArgs e)
    {
        var on = togSendHwid.IsChecked == true;
        if (_config.UiItem.SailaSendHwid == on)
        {
            return;
        }
        _config.UiItem.SailaSendHwid = on;
        await ConfigHandler.SaveConfig(_config);
    }

    private void LinkAboutSite_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        ProcUtils.ProcessStart(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void UpdateLookButtons(string activeLook)
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();

        Brush inactiveText = look == "White"
            ? new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))
            : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));

        void StyleBtn(Button btn, string lookName)
        {
            bool sel = string.Equals(activeLook, lookName, StringComparison.OrdinalIgnoreCase);
            btn.Background = sel ? accentBrush : Brushes.Transparent;
            btn.Foreground = sel ? Brushes.White : inactiveText;
        }

        StyleBtn(btnLookNexus, "Nexus");
        StyleBtn(btnLookGlass, "Glass");
        StyleBtn(btnLookBlack, "Black");
        StyleBtn(btnLookWhite, "White");
    }

    private async void BtnLook_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string look)
        {
            _config.UiItem.SailaLook = look;
            await ConfigHandler.SaveConfig(_config);
            UpdateLookButtons(look);
            (Application.Current.MainWindow as MainWindow)?.ApplyThemeStyle();
        }
    }

    private void BuildAccentCircles()
    {
        panelAccents.Children.Clear();
        string currentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";

        foreach (var (name, hex, col) in AccentList)
        {
            bool isSelected = string.Equals(currentHex, hex, StringComparison.OrdinalIgnoreCase);

            var border = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(col),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = name
            };

            if (isSelected)
            {
                border.BorderBrush = Brushes.White;
                border.BorderThickness = new Thickness(2.5);
                border.Child = new MaterialDesignThemes.Wpf.PackIcon
                {
                    Kind = MaterialDesignThemes.Wpf.PackIconKind.Check,
                    Width = 16,
                    Height = 16,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                border.BorderThickness = new Thickness(0);
            }

            border.MouseLeftButtonUp += async (s, e) =>
            {
                _config.UiItem.SailaAccent = hex;
                await ConfigHandler.SaveConfig(_config);
                BuildAccentCircles();
                (Application.Current.MainWindow as MainWindow)?.ApplyThemeStyle();
            };

            panelAccents.Children.Add(border);
        }
        panelAccents.Children.Add(BuildCustomAccentCircle(currentHex));
    }

    private static readonly string[] CustomAccents =
    [
        "#DC2626", "#B91C1C", "#F43F5E", "#E11D48", "#D946EF", "#8B5CF6", "#6366F1", "#0EA5E9",
        "#06B6D4", "#14B8A6", "#10B981", "#84CC16", "#FACC15", "#F59E0B", "#EA580C", "#FFFFFF"
    ];

    /// <summary>Rainbow circle: any colour, from a palette or typed as #RRGGBB.</summary>
    private Border BuildCustomAccentCircle(string currentHex)
    {
        bool isCustom = !AccentList.Any(a => string.Equals(a.hex, currentHex, StringComparison.OrdinalIgnoreCase));
        var rainbow = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromRgb(0xEF, 0x44, 0x44), 0), new(Color.FromRgb(0xEA, 0xB3, 0x08), 0.33),
            new(Color.FromRgb(0x22, 0xC5, 0x5E), 0.5), new(Color.FromRgb(0x3B, 0x82, 0xF6), 0.75),
            new(Color.FromRgb(0xA8, 0x55, 0xF7), 1)
        }, new Point(0, 0), new Point(1, 1));
        var circle = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = isCustom ? new SolidColorBrush(SailaHomeView.ParseColor(currentHex)) : rainbow,
            BorderBrush = isCustom ? Brushes.White : null,
            BorderThickness = new Thickness(isCustom ? 2.5 : 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "#RRGGBB",
            Child = new MaterialDesignThemes.Wpf.PackIcon
            {
                Kind = isCustom ? MaterialDesignThemes.Wpf.PackIconKind.Check : MaterialDesignThemes.Wpf.PackIconKind.Plus,
                Width = 16,
                Height = 16,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var grid = new WrapPanel { Width = 8 * 30, Margin = new Thickness(0, 0, 0, 8) };
        var box = new TextBox { Text = currentHex, Width = 110, FontSize = 14, Foreground = Brushes.White, CaretBrush = Brushes.White };
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = circle,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true
        };
        async Task Pick(string hex)
        {
            popup.IsOpen = false;
            _config.UiItem.SailaAccent = hex.ToUpperInvariant();
            await ConfigHandler.SaveConfig(_config);
            BuildAccentCircles();
            (Application.Current.MainWindow as MainWindow)?.ApplyThemeStyle();
        }
        foreach (var hex in CustomAccents)
        {
            var dot = new Border
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(SailaHomeView.ParseColor(hex)),
                Cursor = Cursors.Hand,
                ToolTip = hex
            };
            dot.MouseLeftButtonUp += async (_, _) => await Pick(hex);
            grid.Children.Add(dot);
        }
        var ok = new Button { Content = "OK", Margin = new Thickness(8, 0, 0, 0), Height = 30, Padding = new Thickness(12, 0, 12, 0) };
        ok.Click += async (_, _) =>
        {
            var hex = box.Text.Trim();
            if (!hex.StartsWith('#'))
            {
                hex = "#" + hex;
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$"))
            {
                await Pick(hex);
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        row.Children.Add(box);
        row.Children.Add(ok);
        var content = new StackPanel();
        content.Children.Add(grid);
        content.Children.Add(row);
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1C)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10),
            Child = content
        };
        circle.MouseLeftButtonUp += (_, _) => popup.IsOpen = true;
        return circle;
    }

    private async void CmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (cmbLanguage.SelectedValue is string lang)
        {
            _config.UiItem.CurrentLanguage = lang;
            await ConfigHandler.SaveConfig(_config);

            bool isFa = lang.StartsWith("fa");
            FlowDirection = isFa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }

    private async void CmbUserAgent_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (cmbUserAgent.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            switch (tag)
            {
                case "Saila":
                    _config.CoreBasicItem.DefUserAgent = $"Saila/{Utils.GetVersion(false)}";
                    txtCustomUA.Visibility = Visibility.Collapsed;
                    break;
                case "v2rayN":
                    _config.CoreBasicItem.DefUserAgent = $"v2rayN/{Utils.GetVersion(false)}";
                    txtCustomUA.Visibility = Visibility.Collapsed;
                    break;
                case "Hiddify":
                    _config.CoreBasicItem.DefUserAgent = "HiddifyNext/Android";
                    txtCustomUA.Visibility = Visibility.Collapsed;
                    break;
                case "Custom":
                    txtCustomUA.Visibility = Visibility.Visible;
                    break;
            }
            await ConfigHandler.SaveConfig(_config);
        }
    }

    private async void TxtCustomUA_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing) return;
        _config.CoreBasicItem.DefUserAgent = txtCustomUA.Text.Trim();
        await ConfigHandler.SaveConfig(_config);
    }

    private void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.MenuCheckUpdate_Click(null, null);
    }

    private void TxtLocalPort_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            _ = SaveLocalPortAsync();
        }
    }

    private void TxtLocalPort_LostFocus(object sender, RoutedEventArgs e) => _ = SaveLocalPortAsync();

    // Saila: the local mixed port is user-set. Reload restarts the core on the new port and the system
    // proxy follows it; the other inbounds (API, speed test) are offsets of this one.
    private async Task SaveLocalPortAsync()
    {
        var current = _config.Inbound.First().LocalPort;
        if (!int.TryParse(txtLocalPort.Text.Trim(), out var port) || port < 1024 || port > 65535)
        {
            txtLocalPort.Text = current.ToString();
            return;
        }
        if (port == current)
        {
            return;
        }
        _config.Inbound.First().LocalPort = port;
        await ConfigHandler.SaveConfig(_config);
        if (Application.Current.MainWindow is MainWindow { ViewModel: { } vm })
        {
            await vm.Reload();
        }
    }

    private void BtnBackupRestore_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.MenuBackupAndRestore_Click(null, null);
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Home);
    }

    public void ApplyThemeStyle()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();

        txtLocalPort.Foreground = accentBrush;
        UpdateLookButtons(look);
        BuildAccentCircles();
        UpdateModeButtons(SailaConnection.Mode);

        Brush cardBg;
        Brush cardBorder;
        Brush textPrimary;
        Brush textSecondary;
        Brush sepBrush;
        Brush containerBg;

        switch (look)
        {
            case "White":
                cardBg = Brushes.White;
                cardBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                textPrimary = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                textSecondary = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
                sepBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                containerBg = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                iconBack.Foreground = textPrimary;
                txtTitle.Foreground = textPrimary;
                break;

            case "Glass":
                cardBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                cardBorder = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
                sepBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                containerBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;
                break;

            case "Black":
                cardBg = new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x19));
                cardBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                sepBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                containerBg = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;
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
                sepBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                containerBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;
                break;
        }

        cardBg.Freeze();
        cardBorder.Freeze();

        cardConnection.Background = cardBg;
        cardConnection.BorderBrush = cardBorder;
        cardAppearance.Background = cardBg;
        cardAppearance.BorderBrush = cardBorder;
        cardSubscription.Background = cardBg;
        cardSubscription.BorderBrush = cardBorder;
        cardMore.Background = cardBg;
        cardMore.BorderBrush = cardBorder;

        txtConnectionTitle.Foreground = textPrimary;
        txtAppearanceTitle.Foreground = textPrimary;
        txtSubscriptionTitle.Foreground = textPrimary;
        txtMoreTitle.Foreground = textPrimary;

        txtModeLabel.Foreground = textPrimary;
        txtRoutingLabel.Foreground = textPrimary;
        txtCustomRulesLabel.Foreground = textPrimary;
        txtCustomRulesHint.Foreground = textSecondary;
        iconCustomRulesChev.Foreground = textSecondary;
        txtFakeDnsLabel.Foreground = textPrimary;
        txtFakeDnsHint.Foreground = textSecondary;
        txtBootstrapDnsLabel.Foreground = textPrimary;
        txtBootstrapDnsHint.Foreground = textSecondary;
        txtAutoRunLabel.Foreground = textPrimary;
        txtShowAllLabel.Foreground = textPrimary;
        txtShowAllHint.Foreground = textSecondary;
        txtSendHwidLabel.Foreground = textPrimary;
        txtSendHwidHint.Foreground = textSecondary;
        txtAutoSwitchLabel.Foreground = textPrimary;
        txtAutoSwitchHint.Foreground = textSecondary;
        txtAutoRoutingLabel.Foreground = textPrimary;
        txtAutoRoutingStatus.Foreground = textSecondary;
        txtLocalPortLabel.Foreground = textPrimary;
        txtLocalPortHint.Foreground = textSecondary;
        txtLocalPort.CaretBrush = textPrimary;

        txtLookTitle.Foreground = textSecondary;
        txtAccentTitle.Foreground = textSecondary;
        txtLangLabel.Foreground = textPrimary;
        txtUALabel.Foreground = textPrimary;

        borderModeContainer.Background = containerBg;
        borderLookContainer.Background = containerBg;

        cmbRouting.Foreground = textPrimary;
        cmbBootstrapDns.Foreground = textPrimary;
        cmbLanguage.Foreground = textPrimary;
        cmbUserAgent.Foreground = textPrimary;

        txtCustomUA.Foreground = textPrimary;
        txtCustomBootstrapDns.Foreground = textPrimary;
        txtCustomBootstrapDns.CaretBrush = textPrimary;
        if (look == "White")
        {
            txtCustomUA.Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
            txtCustomBootstrapDns.Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
        }
        else
        {
            txtCustomUA.Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
            txtCustomBootstrapDns.Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        }

        txtCheckUpdate.Foreground = textPrimary;
        txtBackupRestore.Foreground = textPrimary;
        iconChev1.Foreground = textSecondary;
        iconChev2.Foreground = textSecondary;

        sep1.Background = sepBrush;
        sepFakeDns.Background = sepBrush;
        sepBootstrapDns.Background = sepBrush;
        sep2.Background = sepBrush;
        sepAutoSwitch.Background = sepBrush;
        sepAutoRouting.Background = sepBrush;
        sep3.Background = sepBrush;
        sepSendHwid.Background = sepBrush;
        sepShowAll.Background = sepBrush;
        sep4.Background = sepBrush;
        sep5.Background = sepBrush;
        sep7.Background = sepBrush;

        txtAboutDev.Foreground = textSecondary;
        linkAboutSite.Foreground = accentBrush;
        txtAbout.Foreground = textSecondary;
    }
}
