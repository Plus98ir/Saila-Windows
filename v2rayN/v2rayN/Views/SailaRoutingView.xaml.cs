using System.Text.Json;
using System.Text.Json.Serialization;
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
using ServiceLib.ViewModels;

namespace v2rayN.Views;

/// <summary>
/// Saila: native advanced routing &amp; rules editor page (replaces v2rayN's RoutingSettingWindow,
/// RoutingRuleSettingWindow, and RoutingRuleDetailsWindow inside MainWindow).
/// </summary>
public partial class SailaRoutingView : UserControl, ISailaEditPage
{
    public event Action? Cancelled;

    public RoutingSettingViewModel? ViewModel { get; set; }

    private static Config _config => AppManager.Instance.Config;

    private List<RoutingItem> _routings = [];
    private RoutingItem? _selectedRouting;
    private List<RulesItem> _rules = [];
    private bool _initializing = true;
    private bool _isModified;
    private bool _creatingProfile;
    private bool _deleteArmed;

    public SailaRoutingView()
    {
        InitializeComponent();
        SailaEditTheme.Apply(this);
        Loaded += async (_, _) => await LoadAllAsync();
    }

    public void SetWide(bool wide)
    {
        rootEdit.Margin = wide ? new Thickness(20, 8, 20, 16) : new Thickness(16, 4, 16, 84);
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            ViewModel.IsModified = _isModified;
        }
        Cancelled?.Invoke();
    }

    private async Task LoadAllAsync(string? selectId = null)
    {
        _initializing = true;
        _deleteArmed = false;

        bool isFa = (_config.UiItem.CurrentLanguage ?? string.Empty).StartsWith("fa");
        FlowDirection = isFa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        SailaEditTheme.Apply(this);

        var look = _config.UiItem.SailaLook ?? "Nexus";
        sepStrategy.Background = look == "White"
            ? new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0))
            : new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));

        cmbDomainStrategy.ItemsSource = Global.DomainStrategies;
        cmbDomainStrategy.SelectedItem = _config.RoutingBasicItem.DomainStrategy.IsNotEmpty()
            ? _config.RoutingBasicItem.DomainStrategy
            : Global.AsIs;

        await ConfigHandler.InitBuiltinRouting(_config);
        _routings = await AppManager.Instance.RoutingItems() ?? [];

        var targetId = selectId ?? _selectedRouting?.Id;
        _selectedRouting = (targetId != null ? _routings.FirstOrDefault(r => r.Id == targetId) : null)
            ?? _routings.FirstOrDefault(r => r.IsActive)
            ?? _routings.FirstOrDefault();

        LoadSelectedRules();
        RenderProfiles();
        RenderRules();

        _initializing = false;
    }

    private void LoadSelectedRules()
    {
        if (_selectedRouting == null || _selectedRouting.RuleSet.IsNullOrEmpty())
        {
            _rules = [];
            return;
        }
        _rules = JsonUtils.Deserialize<List<RulesItem>>(_selectedRouting.RuleSet) ?? [];
        foreach (var r in _rules)
        {
            if (r.Id.IsNullOrEmpty())
            {
                r.Id = Utils.GetGuid(false);
            }
        }
    }

    private void RenderProfiles()
    {
        panelProfiles.Children.Clear();
        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        var idleBg = white ? Color.FromRgb(0xF1, 0xF5, 0xF9) : Color.FromRgb(0x1F, 0x22, 0x2A);
        var idleBorder = white ? Color.FromRgb(0xE2, 0xE7, 0xF0) : Color.FromRgb(0x2A, 0x2C, 0x33);
        Brush idleFg = new SolidColorBrush(white ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xE2, 0xE8, 0xF0));
        Brush mutedFg = new SolidColorBrush(white ? Color.FromRgb(0x64, 0x74, 0x8B) : Color.FromRgb(0x94, 0xA3, 0xB8));

        foreach (var item in _routings)
        {
            bool selected = _selectedRouting != null && item.Id == _selectedRouting.Id;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            if (item.IsActive)
            {
                sp.Children.Add(new Border
                {
                    Width = 7,
                    Height = 7,
                    CornerRadius = new CornerRadius(3.5),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(selected ? Colors.White : Color.FromRgb(0x22, 0xC5, 0x5E))
                });
            }

            sp.Children.Add(new TextBlock
            {
                Text = item.Remarks,
                FontSize = 12,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected ? Brushes.White : idleFg,
                VerticalAlignment = VerticalAlignment.Center
            });

            sp.Children.Add(new TextBlock
            {
                Text = $" ({item.RuleNum})",
                FontSize = 11,
                Foreground = selected ? new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)) : mutedFg,
                VerticalAlignment = VerticalAlignment.Center
            });

            var chip = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(selected ? accent : idleBg),
                BorderBrush = new SolidColorBrush(selected ? accent : idleBorder),
                BorderThickness = new Thickness(1),
                Child = sp
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                _selectedRouting = item;
                _deleteArmed = false;
                HideNotice();
                panelProfileNameEdit.Visibility = Visibility.Collapsed;
                LoadSelectedRules();
                RenderProfiles();
                RenderRules();
            };
            panelProfiles.Children.Add(chip);
        }

        bool isActive = _selectedRouting?.IsActive == true;
        badgeActive.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
        btnSetActive.Visibility = _selectedRouting != null && !isActive ? Visibility.Visible : Visibility.Collapsed;
        btnRenameProfile.IsEnabled = _selectedRouting != null;
        btnDeleteProfile.IsEnabled = _selectedRouting != null && _routings.Count > 1;
        btnDeleteProfile.Opacity = btnDeleteProfile.IsEnabled ? 1.0 : 0.35;
    }

    private void RenderRules()
    {
        panelRules.Children.Clear();
        txtRulesHeader.Text = $"{ResUI.saila_routing_rules} ({_rules.Count})";

        txtEmpty.Visibility = _rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var look = _config.UiItem.SailaLook ?? "Nexus";
        var white = look == "White";
        var accent = SailaHomeView.ParseColor(_config.UiItem.SailaAccent ?? "#7AB0FF");
        Brush rowBg = white ? new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) : new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
        Brush rowBorder = white ? new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0)) : new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
        Brush textPrimary = white ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)) : Brushes.White;
        Brush textMuted = white ? new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)) : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        for (int i = 0; i < _rules.Count; i++)
        {
            var rule = _rules[i];
            int idx = i;
            var (actionLabel, actionColor) = DescribeAction(rule.OutboundTag, accent);
            var (title, summary) = DescribeRule(rule);

            var rowBorderEl = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8, 8, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Background = rowBg,
                BorderBrush = rowBorder,
                BorderThickness = new Thickness(1),
                Opacity = rule.Enabled ? 1.0 : 0.55
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Badge
            var badge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(40, actionColor.R, actionColor.G, actionColor.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, actionColor.R, actionColor.G, actionColor.B)),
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

            // Title + summary (clickable to edit)
            var info = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = textPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (rule.RuleType != null)
            {
                titleRow.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(28, accent.R, accent.G, accent.B)),
                    Child = new TextBlock
                    {
                        Text = rule.RuleType.ToString(),
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(accent)
                    }
                });
            }
            info.Children.Add(titleRow);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                info.Children.Add(new TextBlock
                {
                    Text = summary,
                    FontSize = 11,
                    Foreground = textMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 8, 0)
                });
            }
            info.MouseLeftButtonUp += async (_, _) => await OpenRuleEditorAsync(rule, isNew: false);
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            // Controls: Up, Down, Edit, Toggle, Delete
            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            controls.Children.Add(MakeIconBtn(PackIconKind.ChevronUp, textMuted, idx > 0, async () => await MoveRuleAsync(idx, -1)));
            controls.Children.Add(MakeIconBtn(PackIconKind.ChevronDown, textMuted, idx < _rules.Count - 1, async () => await MoveRuleAsync(idx, 1)));
            controls.Children.Add(MakeIconBtn(PackIconKind.PencilOutline, textMuted, true, async () => await OpenRuleEditorAsync(rule, isNew: false)));

            var tog = new ToggleButton
            {
                IsChecked = rule.Enabled,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(accent),
                Style = (Style)FindResource("SailaSwitch")
            };
            tog.Click += async (_, _) =>
            {
                rule.Enabled = tog.IsChecked == true;
                await SaveCurrentRoutingAsync();
                RenderRules();
            };
            controls.Children.Add(tog);

            controls.Children.Add(MakeIconBtn(
                PackIconKind.DeleteOutline,
                new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
                true,
                async () =>
                {
                    _rules.Remove(rule);
                    await SaveCurrentRoutingAsync();
                    RenderProfiles();
                    RenderRules();
                }));

            Grid.SetColumn(controls, 2);
            grid.Children.Add(controls);

            rowBorderEl.Child = grid;
            panelRules.Children.Add(rowBorderEl);
        }
    }

    private Button MakeIconBtn(PackIconKind kind, Brush fg, bool enabled, Func<Task> onClick)
    {
        var btn = new Button
        {
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.25,
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource("MaterialDesignFlatButton"),
            Content = new PackIcon { Kind = kind, Width = 15, Height = 15, Foreground = fg }
        };
        btn.Click += async (_, _) => await onClick();
        return btn;
    }

    private async Task MoveRuleAsync(int index, int delta)
    {
        int target = index + delta;
        if (target < 0 || target >= _rules.Count)
        {
            return;
        }
        (_rules[index], _rules[target]) = (_rules[target], _rules[index]);
        await SaveCurrentRoutingAsync();
        RenderRules();
    }

    private async Task OpenRuleEditorAsync(RulesItem rule, bool isNew)
    {
        if (_selectedRouting == null)
        {
            return;
        }
        var editor = new SailaRuleEditorView(rule, isNew);
        var result = await DialogHost.Show(editor, "RootDialog");
        if (result is true)
        {
            if (isNew)
            {
                _rules.Insert(0, rule);
            }
            await SaveCurrentRoutingAsync();
            RenderProfiles();
            RenderRules();
        }
    }

    private async Task SaveCurrentRoutingAsync()
    {
        if (_selectedRouting == null)
        {
            return;
        }
        foreach (var r in _rules)
        {
            if (r.Id.IsNullOrEmpty())
            {
                r.Id = Utils.GetGuid(false);
            }
        }
        _selectedRouting.RuleSet = JsonUtils.Serialize(_rules, false);
        _selectedRouting.RuleNum = _rules.Count;
        await ConfigHandler.SaveRoutingItem(_config, _selectedRouting);
        MarkModifiedAndReload();
    }

    private void MarkModifiedAndReload()
    {
        _isModified = true;
        if (ViewModel != null)
        {
            ViewModel.IsModified = true;
        }
        if (Application.Current.MainWindow is MainWindow mw)
        {
            _ = mw.ViewModel?.Reload();
        }
    }

    private void ShowNotice(string text)
    {
        txtNotice.Text = text;
        txtNotice.Visibility = Visibility.Visible;
    }

    private void HideNotice()
    {
        txtNotice.Text = string.Empty;
        txtNotice.Visibility = Visibility.Collapsed;
    }

    private async void BtnAddRule_Click(object sender, RoutedEventArgs e)
    {
        var rule = new RulesItem
        {
            Id = Utils.GetGuid(false),
            OutboundTag = Global.DirectTag,
            Enabled = true,
        };
        await OpenRuleEditorAsync(rule, isNew: true);
    }

    private async void BtnSetActive_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRouting == null)
        {
            return;
        }
        await ConfigHandler.SetDefaultRouting(_config, _selectedRouting);
        MarkModifiedAndReload();
        await LoadAllAsync(_selectedRouting.Id);
    }

    private void BtnNewProfile_Click(object sender, RoutedEventArgs e)
    {
        _creatingProfile = true;
        txtProfileName.Text = string.Empty;
        panelProfileNameEdit.Visibility = Visibility.Visible;
        txtProfileName.Focus();
    }

    private void BtnRenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRouting == null)
        {
            return;
        }
        _creatingProfile = false;
        txtProfileName.Text = _selectedRouting.Remarks;
        panelProfileNameEdit.Visibility = Visibility.Visible;
        txtProfileName.Focus();
        txtProfileName.SelectAll();
    }

    private async void BtnSaveProfileName_Click(object sender, RoutedEventArgs e) => await SaveProfileNameAsync();

    private void BtnCancelProfileName_Click(object sender, RoutedEventArgs e) => panelProfileNameEdit.Visibility = Visibility.Collapsed;

    private async void TxtProfileName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SaveProfileNameAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            panelProfileNameEdit.Visibility = Visibility.Collapsed;
        }
    }

    private async Task SaveProfileNameAsync()
    {
        var name = txtProfileName.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        panelProfileNameEdit.Visibility = Visibility.Collapsed;

        if (_creatingProfile)
        {
            var created = new RoutingItem
            {
                Remarks = name,
                RuleSet = "[]",
                RuleNum = 0,
                Sort = _routings.Count + 1,
            };
            await ConfigHandler.SaveRoutingItem(_config, created);
            MarkModifiedAndReload();
            await LoadAllAsync(created.Id);
        }
        else if (_selectedRouting != null)
        {
            _selectedRouting.Remarks = name;
            await ConfigHandler.SaveRoutingItem(_config, _selectedRouting);
            MarkModifiedAndReload();
            await LoadAllAsync(_selectedRouting.Id);
        }
    }

    private async void BtnDeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRouting == null || _routings.Count <= 1)
        {
            return;
        }
        if (!_deleteArmed)
        {
            _deleteArmed = true;
            ShowNotice(ResUI.saila_routing_delete_confirm);
            return;
        }
        _deleteArmed = false;
        HideNotice();

        bool wasActive = _selectedRouting.IsActive;
        await ConfigHandler.RemoveRoutingItem(_selectedRouting);
        _selectedRouting = null;
        MarkModifiedAndReload();
        await LoadAllAsync();
        if (wasActive && _selectedRouting != null)
        {
            await ConfigHandler.SetDefaultRouting(_config, _selectedRouting);
            await LoadAllAsync(_selectedRouting.Id);
        }
    }

    private async void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        await ConfigHandler.InitRouting(_config, true);
        MarkModifiedAndReload();
        await LoadAllAsync();
        ShowNotice(ResUI.OperationSuccess);
    }

    private async void CmbDomainStrategy_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }
        if (cmbDomainStrategy.SelectedItem is string strat && strat.IsNotEmpty())
        {
            _config.RoutingBasicItem.DomainStrategy = strat;
            await ConfigHandler.SaveConfig(_config);
            MarkModifiedAndReload();
        }
    }

    private async void BtnImportRules_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRouting == null)
        {
            return;
        }
        var clip = WindowsUtils.GetClipboardData();
        if (clip.IsNullOrEmpty())
        {
            ShowNotice(ResUI.OperationFailed);
            return;
        }
        try
        {
            var imported = JsonUtils.Deserialize<List<RulesItem>>(clip);
            if (imported is not { Count: > 0 })
            {
                ShowNotice(ResUI.OperationFailed);
                return;
            }
            foreach (var r in imported)
            {
                r.Id = Utils.GetGuid(false);
            }
            _rules.InsertRange(0, imported);
            await SaveCurrentRoutingAsync();
            RenderProfiles();
            RenderRules();
            ShowNotice($"{ResUI.OperationSuccess} (+{imported.Count})");
        }
        catch
        {
            ShowNotice(ResUI.OperationFailed);
        }
    }

    private void BtnExportRules_Click(object sender, RoutedEventArgs e)
    {
        if (_rules.Count == 0)
        {
            return;
        }
        var copy = _rules.Select(r =>
        {
            var c = JsonUtils.DeepCopy(r);
            if (c != null)
            {
                c.Id = null;
            }
            return c ?? new RulesItem();
        }).ToList();

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        WindowsUtils.SetClipboardData(JsonUtils.Serialize(copy, options));
        ShowNotice(ResUI.saila_copied);
    }

    private static (string Label, Color Color) DescribeAction(string? tag, Color accent) => tag switch
    {
        Global.DirectTag => (ResUI.saila_rule_direct, Color.FromRgb(0x22, 0xC5, 0x5E)),
        Global.BlockTag => (ResUI.saila_rule_block, Color.FromRgb(0xEF, 0x44, 0x44)),
        Global.ProxyTag => (ResUI.saila_rule_proxy, accent),
        _ => (string.IsNullOrWhiteSpace(tag) ? ResUI.saila_rule_proxy : tag, accent),
    };

    private static (string Title, string Summary) DescribeRule(RulesItem rule)
    {
        var parts = new List<string>();
        if (rule.Domain is { Count: > 0 })
        {
            parts.Add($"Domain: {string.Join(", ", rule.Domain.Take(4))}{(rule.Domain.Count > 4 ? $" (+{rule.Domain.Count - 4})" : "")}");
        }
        if (rule.Ip is { Count: > 0 })
        {
            parts.Add($"IP: {string.Join(", ", rule.Ip.Take(3))}{(rule.Ip.Count > 3 ? $" (+{rule.Ip.Count - 3})" : "")}");
        }
        if (rule.Process is { Count: > 0 })
        {
            parts.Add($"App: {string.Join(", ", rule.Process.Take(3))}{(rule.Process.Count > 3 ? $" (+{rule.Process.Count - 3})" : "")}");
        }
        if (rule.Port.IsNotEmpty())
        {
            parts.Add($"Port: {rule.Port}");
        }
        if (rule.Network.IsNotEmpty())
        {
            parts.Add(rule.Network);
        }
        if (rule.Protocol is { Count: > 0 })
        {
            parts.Add($"Proto: {string.Join(", ", rule.Protocol)}");
        }

        var summary = string.Join(" · ", parts);
        var title = rule.Remarks.IsNotEmpty()
            ? rule.Remarks
            : (parts.FirstOrDefault() ?? "Rule");

        return (title, title == summary ? string.Empty : summary);
    }
}
