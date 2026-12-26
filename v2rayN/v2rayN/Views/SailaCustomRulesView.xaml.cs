using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using ServiceLib.Common;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;

namespace v2rayN.Views;

/// <summary>
/// Saila: simple, sleek custom routing rules dialog (Direct / Proxy / Block for domains, IPs, or apps).
/// Rules are stored at the top of the active RoutingItem so they take highest priority.
/// </summary>
public partial class SailaCustomRulesView : UserControl
{
    private const string CustomPrefix = "SailaCustom";
    private static Config _config => AppManager.Instance.Config;

    private string _selectedAction = Global.DirectTag; // "direct", "proxy", "block"
    private RoutingItem? _routing;
    private List<RulesItem> _allRules = [];

    public SailaCustomRulesView()
    {
        InitializeComponent();
        ApplyLook();
        Loaded += async (_, _) => await LoadRulesAsync();
    }

    private async Task LoadRulesAsync()
    {
        var routings = await AppManager.Instance.RoutingItems() ?? [];
        _routing = routings.FirstOrDefault(t => t.IsActive)
            ?? routings.FirstOrDefault(t => t.Remarks.Contains("Iran direct"))
            ?? routings.FirstOrDefault();

        if (_routing == null)
        {
            txtActiveRouting.Text = string.Empty;
            _allRules = [];
            RenderRules();
            return;
        }

        txtActiveRouting.Text = _routing.Remarks;
        _allRules = JsonUtils.Deserialize<List<RulesItem>>(_routing.RuleSet) ?? [];
        RenderRules();
    }

    private void RenderRules()
    {
        panelRules.Children.Clear();

        var customRules = _allRules
            .Where(r => r.Remarks != null && r.Remarks.StartsWith(CustomPrefix, StringComparison.Ordinal))
            .ToList();

        txtEmpty.Visibility = customRules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        scrollRules.Visibility = customRules.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        Brush rowBg = white ? new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) : new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
        Brush rowBorder = white ? new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0)) : new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
        Brush textPrimary = white ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)) : Brushes.White;
        Brush textMuted = white ? new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)) : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        foreach (var rule in customRules)
        {
            var (targetText, kindLabel) = DescribeRule(rule);
            var (actionLabel, actionColor) = DescribeAction(rule.OutboundTag, accent);

            var rowBorderEl = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Background = rowBg,
                BorderBrush = rowBorder,
                BorderThickness = new Thickness(1)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Colored action pill
            var badge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(40, actionColor.R, actionColor.G, actionColor.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, actionColor.R, actionColor.G, actionColor.B)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = actionLabel,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(actionColor)
                }
            };
            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);

            // Value + type
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = targetText,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = textPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = kindLabel,
                FontSize = 10.5,
                Foreground = textMuted
            });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            // Enable toggle
            var tog = new ToggleButton
            {
                IsChecked = rule.Enabled,
                Margin = new Thickness(8, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(accent),
                Style = (Style)FindResource("SailaSwitch")
            };
            tog.Click += async (_, _) =>
            {
                rule.Enabled = tog.IsChecked == true;
                await SaveAndReloadAsync();
            };
            Grid.SetColumn(tog, 2);
            grid.Children.Add(tog);

            // Delete icon button
            var btnDel = new Button
            {
                Width = 28,
                Height = 28,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource("MaterialDesignFlatButton"),
                Padding = new Thickness(0),
                Content = new PackIcon
                {
                    Kind = PackIconKind.DeleteOutline,
                    Width = 16,
                    Height = 16,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
                }
            };
            btnDel.Click += async (_, _) =>
            {
                _allRules.Remove(rule);
                await SaveAndReloadAsync();
                RenderRules();
            };
            Grid.SetColumn(btnDel, 3);
            grid.Children.Add(btnDel);

            rowBorderEl.Child = grid;
            panelRules.Children.Add(rowBorderEl);
        }
    }

    private static (string Target, string Kind) DescribeRule(RulesItem rule)
    {
        if (rule.Domain is { Count: > 0 })
        {
            return (string.Join(", ", rule.Domain), "Domain");
        }
        if (rule.Ip is { Count: > 0 })
        {
            return (string.Join(", ", rule.Ip), "IP");
        }
        if (rule.Process is { Count: > 0 })
        {
            return (string.Join(", ", rule.Process), "App");
        }
        return (rule.Remarks ?? "-", "Rule");
    }

    private static (string Label, Color Color) DescribeAction(string? tag, Color accent) => tag switch
    {
        Global.DirectTag => (ResUI.saila_rule_direct, Color.FromRgb(0x22, 0xC5, 0x5E)),
        Global.BlockTag => (ResUI.saila_rule_block, Color.FromRgb(0xEF, 0x44, 0x44)),
        _ => (ResUI.saila_rule_proxy, accent),
    };

    private static bool IsIpOrCidr(string value)
    {
        if (value.StartsWith("geoip:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var slash = value.IndexOf('/');
        var ipPart = slash > 0 ? value[..slash] : value;
        return IPAddress.TryParse(ipPart, out _);
    }

    private static string CleanDomain(string raw)
    {
        var s = raw.Trim();
        if (Uri.TryCreate(s, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
        {
            return uri.Host;
        }
        return s;
    }

    private async Task AddRuleFromInputAsync()
    {
        if (_routing == null)
        {
            return;
        }
        var raw = txtRuleInput.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var parts = raw.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var domains = new List<string>();
        var ips = new List<string>();
        var procs = new List<string>();

        foreach (var p in parts)
        {
            if (IsIpOrCidr(p))
            {
                ips.Add(p);
            }
            else if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.StartsWith("process:", StringComparison.OrdinalIgnoreCase))
            {
                procs.Add(p.StartsWith("process:", StringComparison.OrdinalIgnoreCase) ? p[8..].Trim() : p);
            }
            else
            {
                domains.Add(CleanDomain(p));
            }
        }

        var newRule = new RulesItem
        {
            Id = Utils.GetGuid(false),
            OutboundTag = _selectedAction,
            Enabled = true,
            Remarks = CustomPrefix,
            Domain = domains.Count > 0 ? domains : null,
            Ip = ips.Count > 0 ? ips : null,
            Process = procs.Count > 0 ? procs : null,
        };

        // Insert at index 0 so custom rules override built-in Iran/Global rules.
        _allRules.Insert(0, newRule);
        txtRuleInput.Clear();
        await SaveAndReloadAsync();
        RenderRules();
    }

    private async Task SaveAndReloadAsync()
    {
        if (_routing == null)
        {
            return;
        }
        _routing.RuleSet = JsonUtils.Serialize(_allRules, false);
        _routing.RuleNum = _allRules.Count;
        await ConfigHandler.SaveRoutingItem(_config, _routing);
        if (Application.Current.MainWindow is MainWindow mw)
        {
            mw.ViewModel?.Reload();
        }
    }

    private async void BtnAddRule_Click(object sender, RoutedEventArgs e) => await AddRuleFromInputAsync();

    private async void TxtRuleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await AddRuleFromInputAsync();
        }
    }

    private void BtnActDirect_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.DirectTag; ApplyActionPills(); }
    private void BtnActProxy_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.ProxyTag; ApplyActionPills(); }
    private void BtnActBlock_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.BlockTag; ApplyActionPills(); }

    private void BtnAdvanced_Click(object sender, RoutedEventArgs e)
    {
        DialogHost.CloseDialogCommand.Execute(null, this);
        if (Application.Current.MainWindow is MainWindow mw && mw.ViewModel != null)
        {
            mw.ViewModel.RoutingSettingCmd.Execute().Subscribe();
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => DialogHost.CloseDialogCommand.Execute(null, this);

    private void ApplyActionPills()
    {
        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        Brush muted = white ? new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69)) : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        btnActDirect.Background = _selectedAction == Global.DirectTag ? new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)) : Brushes.Transparent;
        btnActDirect.Foreground = _selectedAction == Global.DirectTag ? Brushes.White : muted;

        btnActProxy.Background = _selectedAction == Global.ProxyTag ? new SolidColorBrush(accent) : Brushes.Transparent;
        btnActProxy.Foreground = _selectedAction == Global.ProxyTag ? Brushes.White : muted;

        btnActBlock.Background = _selectedAction == Global.BlockTag ? new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)) : Brushes.Transparent;
        btnActBlock.Foreground = _selectedAction == Global.BlockTag ? Brushes.White : muted;
    }

    private void ApplyLook()
    {
        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        var deeper = SailaHomeView.Deeper(accent, 0.25f);
        var accentGrad = new LinearGradientBrush(accent, deeper, new Point(0, 0), new Point(1, 1));
        accentGrad.Freeze();

        var primary = new SolidColorBrush(white ? Color.FromRgb(0x0F, 0x17, 0x2A) : Colors.White);
        var secondary = new SolidColorBrush(white ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0x94, 0xA3, 0xB8));
        var inputBg = new SolidColorBrush(white ? Color.FromRgb(0xF8, 0xFA, 0xFC) : Color.FromRgb(0x1F, 0x22, 0x2A));
        var inputBorder = new SolidColorBrush(white ? Color.FromRgb(0xE2, 0xE7, 0xF0) : Color.FromRgb(0x2A, 0x2C, 0x33));

        card.Background = new SolidColorBrush(white ? Colors.White : Color.FromRgb(0x14, 0x15, 0x19));
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, accent.R, accent.G, accent.B));
        glowCard.Color = accent;

        txtTitle.Foreground = primary;
        txtActiveRouting.Foreground = secondary;

        borderActions.Background = inputBg;
        borderActions.BorderBrush = inputBorder;

        borderInput.Background = inputBg;
        borderInput.BorderBrush = inputBorder;
        txtRuleInput.Foreground = primary;
        txtRuleInput.CaretBrush = new SolidColorBrush(accent);

        borderList.Background = white ? new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)) : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        borderList.BorderBrush = inputBorder;
        txtEmpty.Foreground = secondary;
        txtAdvanced.Foreground = secondary;

        btnAddRule.Background = accentGrad;
        btnDone.Background = accentGrad;
        ApplyActionPills();
    }
}
