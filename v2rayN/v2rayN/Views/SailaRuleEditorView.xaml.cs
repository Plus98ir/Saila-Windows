using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;

namespace v2rayN.Views;

/// <summary>
/// Saila: sleek full-featured rule editor dialog used from SailaRoutingView (replaces RoutingRuleDetailsWindow).
/// </summary>
public partial class SailaRuleEditorView : UserControl
{
    private static readonly string[] AvailableProtocols = ["http", "tls", "quic", "bittorrent"];
    private static Config _config => AppManager.Instance.Config;

    private readonly RulesItem _rule;
    private string _selectedAction;
    private readonly HashSet<string> _selectedProtocols = new(StringComparer.OrdinalIgnoreCase);

    public SailaRuleEditorView(RulesItem rule, bool isNew)
    {
        InitializeComponent();
        _rule = rule;
        _selectedAction = rule.OutboundTag is Global.DirectTag or Global.ProxyTag or Global.BlockTag
            ? rule.OutboundTag
            : Global.ProxyTag;

        bool isFa = (_config.UiItem.CurrentLanguage ?? string.Empty).StartsWith("fa");
        FlowDirection = isFa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        txtTitle.Text = isNew ? ResUI.saila_routing_add_rule : ResUI.saila_routing_edit_rule;

        cmbNetwork.ItemsSource = new[] { ResUI.saila_rule_any, "tcp", "udp", "tcp,udp" };
        cmbNetwork.SelectedItem = string.IsNullOrWhiteSpace(rule.Network) ? ResUI.saila_rule_any : rule.Network;
        if (cmbNetwork.SelectedIndex < 0)
        {
            cmbNetwork.SelectedIndex = 0;
        }

        cmbRuleType.ItemsSource = new[] { "Default", nameof(ERuleType.Routing), nameof(ERuleType.DNS) };
        cmbRuleType.SelectedItem = rule.RuleType?.ToString() ?? "Default";

        txtRemarks.Text = rule.Remarks ?? string.Empty;
        txtDomains.Text = rule.Domain is { Count: > 0 } ? string.Join(Environment.NewLine, rule.Domain) : string.Empty;
        txtIps.Text = rule.Ip is { Count: > 0 } ? string.Join(Environment.NewLine, rule.Ip) : string.Empty;
        txtApps.Text = rule.Process is { Count: > 0 } ? string.Join(Environment.NewLine, rule.Process) : string.Empty;
        txtPort.Text = rule.Port ?? string.Empty;

        if (rule.Protocol is { Count: > 0 })
        {
            foreach (var p in rule.Protocol)
            {
                _selectedProtocols.Add(p);
            }
        }

        ApplyLook();
        BuildProtocolPills();
    }

    private void BuildProtocolPills()
    {
        panelProtocols.Children.Clear();
        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        var idleBg = white ? Color.FromRgb(0xF1, 0xF5, 0xF9) : Color.FromRgb(0x1F, 0x22, 0x2A);
        var idleBorder = white ? Color.FromRgb(0xE2, 0xE7, 0xF0) : Color.FromRgb(0x2A, 0x2C, 0x33);
        Brush idleFg = new SolidColorBrush(white ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0xCB, 0xD5, 0xE1));

        foreach (var proto in AvailableProtocols)
        {
            bool active = _selectedProtocols.Contains(proto);
            var chip = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(active ? accent : idleBg),
                BorderBrush = new SolidColorBrush(active ? accent : idleBorder),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = proto,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = active ? Brushes.White : idleFg
                }
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                if (!_selectedProtocols.Add(proto))
                {
                    _selectedProtocols.Remove(proto);
                }
                BuildProtocolPills();
            };
            panelProtocols.Children.Add(chip);
        }
    }

    private static List<string>? ParseLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var items = text
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct()
            .ToList();
        return items.Count > 0 ? items : null;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_rule.Id))
        {
            _rule.Id = Utils.GetGuid(false);
        }
        _rule.OutboundTag = _selectedAction;
        _rule.Remarks = txtRemarks.Text?.Trim() ?? string.Empty;
        _rule.Domain = ParseLines(txtDomains.Text);
        _rule.Ip = ParseLines(txtIps.Text);
        _rule.Process = ParseLines(txtApps.Text);

        var port = txtPort.Text?.Trim();
        _rule.Port = string.IsNullOrWhiteSpace(port) ? null : port;

        var net = cmbNetwork.SelectedItem as string;
        _rule.Network = string.IsNullOrWhiteSpace(net) || net == ResUI.saila_rule_any ? null : net;

        var rtype = cmbRuleType.SelectedItem as string;
        _rule.RuleType = rtype switch
        {
            nameof(ERuleType.Routing) => ERuleType.Routing,
            nameof(ERuleType.DNS) => ERuleType.DNS,
            _ => null,
        };

        _rule.Protocol = _selectedProtocols.Count > 0 ? _selectedProtocols.ToList() : null;

        DialogHost.CloseDialogCommand.Execute(true, this);
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogHost.CloseDialogCommand.Execute(false, this);
    }

    private void BtnActDirect_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.DirectTag; ApplyActionPills(); }
    private void BtnActProxy_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.ProxyTag; ApplyActionPills(); }
    private void BtnActBlock_Click(object sender, RoutedEventArgs e) { _selectedAction = Global.BlockTag; ApplyActionPills(); }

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
        var accentBrush = new SolidColorBrush(accent);

        card.Background = new SolidColorBrush(white ? Colors.White : Color.FromRgb(0x14, 0x15, 0x19));
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, accent.R, accent.G, accent.B));
        glowCard.Color = accent;

        txtTitle.Foreground = primary;
        txtCancel.Foreground = secondary;

        foreach (var lbl in new[] { lblRemarks, lblDomains, lblIps, lblApps, lblPort, lblNetwork, lblRuleType, lblProtocol })
        {
            lbl.Foreground = secondary;
        }
        foreach (var b in new[] { borderActions, borderRemarks, borderDomains, borderIps, borderApps, borderPort })
        {
            b.Background = inputBg;
            b.BorderBrush = inputBorder;
        }
        foreach (var tb in new[] { txtRemarks, txtDomains, txtIps, txtApps, txtPort })
        {
            tb.Foreground = primary;
            tb.CaretBrush = accentBrush;
        }
        cmbNetwork.Foreground = primary;
        cmbRuleType.Foreground = primary;

        btnSave.Background = accentGrad;
        ApplyActionPills();
    }
}
