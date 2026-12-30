using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ReactiveUI;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Handler.Fmt;
using ServiceLib.Helper;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Resx;
using ServiceLib.Services;
using ServiceLib.ViewModels;

namespace v2rayN.Views;

public partial class SailaServersView : UserControl
{
    private static Config _config => AppManager.Instance.Config;
    private Border borderBack => SailaTemplate.Part<Border>(btnBack, "borderBack");
    private MaterialDesignThemes.Wpf.PackIcon iconBack => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnBack, "iconBack");
    private Border borderTestAll => SailaTemplate.Part<Border>(btnTestAll, "borderTestAll");
    private Border borderUpdateSubs => SailaTemplate.Part<Border>(btnUpdateSubs, "borderUpdateSubs");
    private Border borderColumns => SailaTemplate.Part<Border>(btnColumns, "borderColumns");
    private MaterialDesignThemes.Wpf.PackIcon iconColumns => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnColumns, "iconColumns");
    private string _selectedSubId = string.Empty;
    private List<ServerDisplayItem> _allItems = [];
    private IDisposable? _reloadSubscription;
    private SpeedtestService? _speedtest;
    private bool _sortedByPing;
    private bool _wide;
    private int _appliedColumns;

    public SailaServersView()
    {
        InitializeComponent();
#if SAILA_TEST
        AddTestEditButton();
#endif

        Loaded += SailaServersView_Loaded;
        Unloaded += SailaServersView_Unloaded;
        IsVisibleChanged += SailaServersView_IsVisibleChanged;
        SizeChanged += (_, _) =>
        {
            if (_wide)
            {
                ApplyColumns();
            }
        };
    }

    private void SailaServersView_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyThemeStyle();
        _ = LoadServersAsync();
        _ = ReloadWhenPingsReadyAsync();

        _reloadSubscription?.Dispose();
        _reloadSubscription = AppEvents.DispatcherStatisticsRequested
            .AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ =>
            {
                UpdateDelayChips();
            });
    }

    private async Task ReloadWhenPingsReadyAsync()
    {
        if (CoreManager.Instance.IsReady)
        {
            return;
        }
        for (var i = 0; i < 80 && !CoreManager.Instance.IsReady; i++)
        {
            await Task.Delay(250);
        }
        await LoadServersAsync();
    }

    private void SailaServersView_Unloaded(object sender, RoutedEventArgs e)
    {
        _reloadSubscription?.Dispose();
    }

    private void SailaServersView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            ApplyThemeStyle();
            _ = LoadServersAsync();
        }
    }

    // Chip of the servers that belong to no subscription (shown when the "All" chip is switched off).
    private const string NoGroupChipId = "nogroup";
    // Newest LoadServersAsync call; an older one that is still awaiting stops instead of adding chips or rows again.
    private int _loadGen;

    public string SelectedSubId => _selectedSubId == NoGroupChipId ? string.Empty : _selectedSubId;

    public void SetWide(bool wide)
    {
        _wide = wide;
        rootPage.Margin = wide ? new Thickness(20, 8, 20, 12) : new Thickness(16, 14, 16, 104);
        btnBack.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        btnColumns.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        txtTitle.Margin = wide ? new Thickness(0) : new Thickness(12, 0, 0, 0);
        ApplyColumns();
    }

    public async Task LoadServersAsync()
    {
        try
        {
            var gen = ++_loadGen;
            if (!await LoadChipsAsync(gen))
            {
                return;
            }

            var rawModels = await AppManager.Instance.ProfileModels(SelectedSubId, txtSearch.Text.Trim()) ?? [];
            if (_selectedSubId == NoGroupChipId)
            {
                var subIds = (await AppManager.Instance.SubItems() ?? []).Select(t => t.Id).ToHashSet();
                rawModels = rawModels.Where(t => t.Subid.IsNullOrEmpty() || !subIds.Contains(t.Subid)).ToList();
            }
            var items = new List<ServerDisplayItem>();

            string activeId = _config.IndexId;

            string look = _config.UiItem.SailaLook ?? "Nexus";
            string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
            Color accentColor = SailaHomeView.ParseColor(accentHex);
            var accentBrush = new SolidColorBrush(accentColor);
            accentBrush.Freeze();

            // ProfileModels carries no delay; take the last test results so pings survive a page change.
            var delays = (await ProfileExManager.Instance.GetProfileExs())
                .GroupBy(x => x.IndexId)
                .ToDictionary(g => g.Key, g => g.First().Delay);

            foreach (var m in rawModels)
            {
                if (delays.TryGetValue(m.IndexId, out var delay))
                {
                    m.Delay = delay;
                }
                var remarks = m.Remarks.IsNullOrEmpty() ? m.Address : m.Remarks;
                var (cc, initials, cleanRemarks) = SailaFlagHelper.ParseName(remarks);

                string net = m.Network.IsNullOrEmpty() ? "tcp" : m.Network;
                string sec = m.StreamSecurity.IsNullOrEmpty() ? string.Empty : $" · {m.StreamSecurity}";
                string subLine = m.ConfigType == EConfigType.Outbound ? OutboundKind(m.Address) : $"{m.ConfigType} · {net}{sec}";

                bool isActive = m.IndexId == activeId;

                var displayItem = new ServerDisplayItem
                {
                    Model = m,
                    CountryCode = cc,
                    AvatarText = initials,
                    CleanRemarks = cleanRemarks,
                    SubtitleLine = subLine,
                    IsActive = isActive
                };

                displayItem.UpdateStyling(look, accentBrush);
                items.Add(displayItem);
            }

            if (gen != _loadGen)
            {
                return;
            }
            _allItems = _sortedByPing ? items.OrderBy(PingKey).ToList() : items;
            listServers.ItemsSource = _allItems;

            bool isEmpty = _allItems.Count == 0;
            panelEmpty.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
            scrollServers.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;

            // Load flag images asynchronously in the background
            _ = Task.Run(async () =>
            {
                await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (it, _) =>
                {
                    it.CountryCode = await SailaFlagHelper.ResolveCountryAsync(it.CountryCode, it.Model.Address);
                    if (!string.IsNullOrEmpty(it.CountryCode))
                    {
                        var flag = await SailaFlagHelper.GetFlagAsync(it.CountryCode);
                        if (flag != null)
                        {
                            Dispatcher.Invoke(() =>
                            {
                                it.FlagImage = flag;
                                it.RaisePropertyChanged(nameof(it.FlagImage));
                                it.RaisePropertyChanged(nameof(it.FlagVisibility));
                                it.RaisePropertyChanged(nameof(it.AvatarTextVisibility));
                            });
                        }
                    }
                });
            });
        }
        catch
        {
        }
    }

    private static string OutboundKind(string? fileName)
    {
        try
        {
            var outbound = JsonUtils.ParseJson(File.ReadAllText(Utils.GetConfigPath(fileName)));
            if (outbound?["protocol"]?.ToString() == "masque")
            {
                return "MASQUE";
            }
            if (outbound?["streamSettings"]?["network"]?.ToString() == "xdrive")
            {
                return "XDRIVE";
            }
            return outbound?["protocol"]?.ToString()?.ToUpperInvariant() ?? "Custom";
        }
        catch
        {
            return "Custom";
        }
    }

    private void UpdateDelayChips()
    {
        if (_allItems == null || _allItems.Count == 0) return;
        foreach (var it in _allItems)
        {
            it.UpdatePing();
        }
    }

    private async Task<bool> LoadChipsAsync(int gen)
    {
        // Overlapping calls (Loaded + IsVisibleChanged + pings ready) used to both Clear() and then both add,
        // so every chip showed twice. Do every await first, let only the newest call build, and build without awaiting.
        var subs = await AppManager.Instance.SubItems();
        var subIdSet = (subs ?? []).Select(t => t.Id).ToHashSet();
        var hasUngrouped = !_config.UiItem.SailaShowAllChip
            && (await AppManager.Instance.ProfileModels(string.Empty, string.Empty) ?? [])
                .Any(t => t.Subid.IsNullOrEmpty() || !subIdSet.Contains(t.Subid));
        if (gen != _loadGen)
        {
            return false;
        }
        panelChips.Children.Clear();

        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();

        var distinctSubs = (subs ?? [])
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Url) ? s.Id : s.Url.Trim().ToLowerInvariant())
            .Select(g => g.First())
            .ToList();

        // 1. "All" chip, or (switched off in Settings) a "No group" chip for servers outside every subscription.
        if (_config.UiItem.SailaShowAllChip)
        {
            if (_selectedSubId == NoGroupChipId)
            {
                _selectedSubId = string.Empty;
            }
            var btnAll = CreateChip(ResUI.saila_all_servers, string.Empty, _selectedSubId.IsNullOrEmpty(), accentBrush, look);
            panelChips.Children.Add(btnAll);
        }
        else
        {
            if (_selectedSubId.IsNullOrEmpty() || (_selectedSubId == NoGroupChipId && !hasUngrouped))
            {
                _selectedSubId = distinctSubs.FirstOrDefault()?.Id ?? (hasUngrouped ? NoGroupChipId : string.Empty);
            }
            if (hasUngrouped)
            {
                var btnNoGroup = CreateChip(ResUI.saila_no_group, NoGroupChipId, _selectedSubId == NoGroupChipId, accentBrush, look);
                btnNoGroup.ContextMenu = BuildNoGroupContextMenu();
                panelChips.Children.Add(btnNoGroup);
            }
        }

        // 2. Subscription Chips - distinct by URL or ID (no duplicates)
        {
            foreach (var sub in distinctSubs)
            {
                string title = sub.Remarks.IsNullOrEmpty() ? sub.Url : sub.Remarks;
                bool isSel = sub.Id == _selectedSubId;
                var btn = CreateChip(title, sub.Id, isSel, accentBrush, look);
                btn.ContextMenu = BuildSubContextMenu(sub, title);
                AttachChipDrag(btn, sub.Id);
                panelChips.Children.Add(btn);
            }
        }
        return true;
    }

    private ContextMenu BuildSubContextMenu(SubItem sub, string title)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("DefContextMenu") };

        if (!string.IsNullOrWhiteSpace(sub.Url))
        {
            var updateItem = CreateMenuItem(ResUI.saila_sub_update, MaterialDesignThemes.Wpf.PackIconKind.Sync);
            updateItem.Click += async (_, _) => await UpdateSingleSubAsync(sub.Id);
            menu.Items.Add(updateItem);

            var copyItem = CreateMenuItem(ResUI.saila_sub_copy_link, MaterialDesignThemes.Wpf.PackIconKind.LinkVariant);
            copyItem.Click += (_, _) =>
            {
                WindowsUtils.SetClipboardData(sub.Url.Trim());
                NoticeManager.Instance.Enqueue(ResUI.saila_copied);
            };
            menu.Items.Add(copyItem);
        }

        var editItem = CreateMenuItem(ResUI.menuSubEdit, MaterialDesignThemes.Wpf.PackIconKind.PencilOutline);
        editItem.Click += async (_, _) => await EditSubAsync(sub);
        menu.Items.Add(editItem);

        menu.Items.Add(new Separator());

        var earlierItem = CreateMenuItem(ResUI.saila_sub_move_earlier, MaterialDesignThemes.Wpf.PackIconKind.ArrowLeft);
        earlierItem.Click += async (_, _) => await MoveSubByAsync(sub.Id, -1);
        menu.Items.Add(earlierItem);

        var laterItem = CreateMenuItem(ResUI.saila_sub_move_later, MaterialDesignThemes.Wpf.PackIconKind.ArrowRight);
        laterItem.Click += async (_, _) => await MoveSubByAsync(sub.Id, 1);
        menu.Items.Add(laterItem);

        menu.Items.Add(new Separator());

        var deleteBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        var deleteItem = CreateMenuItem(ResUI.saila_sub_delete, MaterialDesignThemes.Wpf.PackIconKind.DeleteOutline, deleteBrush);
        deleteItem.Click += async (_, _) => await DeleteSubAsync(sub, title);
        menu.Items.Add(deleteItem);

        return menu;
    }

    private static MenuItem CreateMenuItem(string header, MaterialDesignThemes.Wpf.PackIconKind iconKind, Brush? foreground = null)
    {
        var icon = new MaterialDesignThemes.Wpf.PackIcon
        {
            Kind = iconKind,
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (foreground != null)
        {
            icon.Foreground = foreground;
        }
        var item = new MenuItem { Header = header, Icon = icon };
        if (foreground != null)
        {
            item.Foreground = foreground;
        }
        return item;
    }

    private async Task UpdateSingleSubAsync(string subId)
    {
        if (Application.Current.MainWindow is not MainWindow { ViewModel: { } vm }) return;
        btnUpdateSubs.IsEnabled = false;
        try
        {
            _selectedSubId = subId;
            await vm.UpdateSubscriptionProcess(subId, false);
            _sortedByPing = false;
            await LoadServersAsync();
        }
        finally
        {
            btnUpdateSubs.IsEnabled = true;
        }
    }

    private async Task DeleteSubAsync(SubItem sub, string title)
    {
        var answer = MessageBox.Show(
            string.Format(ResUI.saila_sub_delete_dialog, title),
            ResUI.saila_sub_delete,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        await ConfigHandler.DeleteSubItem(_config, sub.Id);
        if (Application.Current.MainWindow is MainWindow mw)
        {
            await AfterSubsChangedAsync(mw);
        }
    }

    public void SelectSub(string subId)
    {
        _selectedSubId = subId ?? string.Empty;
    }

    /// <summary>Instant Ctrl+V paste on Servers/Home: pastes into the currently selected group (or adds a subscription URL).</summary>
    public async Task PasteFromClipboardAsync()
    {
        var rawText = WindowsUtils.GetClipboardData()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        // Single-line HTTP/HTTPS URL -> add/update as subscription
        if (!rawText.Contains('\n') && !rawText.Contains('\r')
            && Uri.TryCreate(rawText, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            var existingSubs = await AppManager.Instance.SubItems();
            var existing = existingSubs?.FirstOrDefault(s =>
                string.Equals((s.Url ?? string.Empty).Trim(), rawText, StringComparison.OrdinalIgnoreCase));

            string targetSubId;
            if (existing != null)
            {
                targetSubId = existing.Id;
            }
            else
            {
                var subItem = new SubItem
                {
                    Id = Utils.GetGuid(false),
                    Url = rawText,
                    Remarks = uri.Host,
                    Enabled = true
                };
                await ConfigHandler.AddSubItem(_config, subItem);
                targetSubId = subItem.Id;
            }

            _selectedSubId = targetSubId;
            if (Application.Current.MainWindow is MainWindow mw && mw.ViewModel != null)
            {
                await mw.ViewModel.UpdateSubscriptionProcess(targetSubId, false);
            }
            NoticeManager.Instance.Enqueue(ResUI.saila_add_success);
            await LoadServersAsync();
            return;
        }

        // Config links -> paste directly into the currently selected group (isSub: false so sub updates keep them)
        var groupId = SelectedSubId;
        var count = await ConfigHandler.AddBatchServers(_config, rawText, groupId, false);
        if (count > 0)
        {
            NoticeManager.Instance.Enqueue($"{ResUI.saila_add_success} ({count})");
            await LoadServersAsync();
        }
        else
        {
            NoticeManager.Instance.Enqueue(ResUI.saila_add_failed);
        }
    }

    private ContextMenu BuildNoGroupContextMenu()
    {
        var menu = new ContextMenu { Style = (Style)FindResource("DefContextMenu") };

        var renameItem = CreateMenuItem(ResUI.saila_nogroup_rename, MaterialDesignThemes.Wpf.PackIconKind.PencilOutline);
        renameItem.Click += async (_, _) => await ConvertNoGroupToGroupAsync();
        menu.Items.Add(renameItem);

        menu.Items.Add(new Separator());

        var deleteBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        var deleteAllItem = CreateMenuItem(ResUI.saila_nogroup_delete_all, MaterialDesignThemes.Wpf.PackIconKind.DeleteOutline, deleteBrush);
        deleteAllItem.Click += async (_, _) => await DeleteAllNoGroupAsync();
        menu.Items.Add(deleteAllItem);

        return menu;
    }

    private async Task<List<ProfileItem>> GetUngroupedProfilesAsync()
    {
        var subIds = (await AppManager.Instance.SubItems() ?? []).Select(t => t.Id).ToHashSet();
        var models = (await AppManager.Instance.ProfileModels(string.Empty, string.Empty) ?? [])
            .Where(t => t.Subid.IsNullOrEmpty() || !subIds.Contains(t.Subid))
            .ToList();
        var profiles = new List<ProfileItem>();
        foreach (var m in models)
        {
            var p = await AppManager.Instance.GetProfileItem(m.IndexId);
            if (p != null)
            {
                profiles.Add(p);
            }
        }
        return profiles;
    }

    private async Task ConvertNoGroupToGroupAsync()
    {
        if (Application.Current.MainWindow is not MainWindow mw)
        {
            return;
        }
        var ungrouped = await GetUngroupedProfilesAsync();
        var vm = new SubEditViewModel(new SubItem { Remarks = "Custom", Enabled = true });
        var saved = await mw.ShowEditPageAsync(vm);
        if (saved && vm.SelectedSource.Id.IsNotEmpty())
        {
            if (ungrouped.Count > 0)
            {
                foreach (var p in ungrouped)
                {
                    p.IsSub = false;
                }
                await ConfigHandler.MoveToGroup(_config, ungrouped, vm.SelectedSource.Id);
            }
            _selectedSubId = vm.SelectedSource.Id;
            mw.NavigateTo(SailaPage.Servers);
        }
        await AfterSubsChangedAsync(mw);
    }

    private async Task DeleteAllNoGroupAsync()
    {
        var ungrouped = await GetUngroupedProfilesAsync();
        if (ungrouped.Count == 0)
        {
            return;
        }
        var answer = MessageBox.Show(
            string.Format(ResUI.saila_sub_delete_dialog, ResUI.saila_no_group),
            ResUI.saila_nogroup_delete_all,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        await ConfigHandler.RemoveServers(_config, ungrouped);
        NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
        if (Application.Current.MainWindow is MainWindow mw)
        {
            await AfterSubsChangedAsync(mw);
        }
    }

    // Saila: press a subscription chip and drag it onto another one to change the order (saved in SubItem.Sort).
    private const string ChipDragFormat = "SailaSubId";
    private Point _chipDragStart;
    private Button? _chipDragSource;
    private bool _chipDragged;

    private void AttachChipDrag(Button btn, string subId)
    {
        btn.AllowDrop = true;
        btn.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _chipDragStart = e.GetPosition(panelChips);
            _chipDragSource = btn;
            _chipDragged = false;
        };
        btn.PreviewMouseMove += (_, e) =>
        {
            if (_chipDragSource != btn || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }
            var delta = e.GetPosition(panelChips) - _chipDragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            _chipDragSource = null;
            _chipDragged = true;
            btn.ReleaseMouseCapture();
            btn.Opacity = 0.5;
            try
            {
                DragDrop.DoDragDrop(btn, new DataObject(ChipDragFormat, subId), DragDropEffects.Move);
            }
            finally
            {
                btn.Opacity = 1;
            }
        };
        btn.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(ChipDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        btn.Drop += async (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(ChipDragFormat) is string sourceId && sourceId != subId)
            {
                // Dropped on the right half of a chip: after it, else before it (mirrored in RTL).
                var after = e.GetPosition(btn).X > btn.ActualWidth / 2;
                if (FlowDirection == FlowDirection.RightToLeft)
                {
                    after = !after;
                }
                await MoveSubToAsync(sourceId, subId, after);
            }
        };
    }

    /// <summary>True once after a drag, so the chip's Click that may follow does not change the selection.</summary>
    private bool ConsumeChipDrag()
    {
        var dragged = _chipDragged;
        _chipDragged = false;
        return dragged;
    }

    private async Task MoveSubByAsync(string subId, int step)
    {
        var ids = (await AppManager.Instance.SubItems() ?? []).Select(t => t.Id).ToList();
        var from = ids.IndexOf(subId);
        if (from < 0 || from + step < 0 || from + step >= ids.Count)
        {
            return;
        }
        (ids[from], ids[from + step]) = (ids[from + step], ids[from]);
        await SaveSubOrderAsync(ids);
    }

    private async Task MoveSubToAsync(string sourceId, string targetId, bool after)
    {
        var ids = (await AppManager.Instance.SubItems() ?? []).Select(t => t.Id).ToList();
        if (!ids.Remove(sourceId))
        {
            return;
        }
        var target = ids.IndexOf(targetId);
        if (target < 0)
        {
            return;
        }
        ids.Insert(after ? target + 1 : target, sourceId);
        await SaveSubOrderAsync(ids);
    }

    private async Task SaveSubOrderAsync(List<string> orderedIds)
    {
        var subs = await AppManager.Instance.SubItems() ?? [];
        var changed = new List<SubItem>();
        foreach (var sub in subs)
        {
            var sort = orderedIds.IndexOf(sub.Id) + 1;
            if (sort > 0 && sub.Sort != sort)
            {
                sub.Sort = sort;
                changed.Add(sub);
            }
        }
        if (changed.Count > 0)
        {
            await SQLiteHelper.Instance.UpdateAllAsync(changed);
        }
        await LoadServersAsync();
    }

    /// <summary>A subscription, or a group for single configs when it has no link; opened from the Add page.</summary>
    public Task AddSubAsync() => EditSubAsync(new SubItem { Enabled = true });

    private async Task EditSubAsync(SubItem item)
    {
        if (Application.Current.MainWindow is not MainWindow mw)
        {
            return;
        }
        var isNew = item.Id.IsNullOrEmpty();
        var oldUrl = item.Url;
        var vm = new SubEditViewModel(item);
        var saved = await mw.ShowEditPageAsync(vm);
        if (saved)
        {
            _selectedSubId = vm.SelectedSource.Id;
            mw.NavigateTo(SailaPage.Servers);
            if (vm.SelectedSource.Url.IsNotEmpty() && (isNew || vm.SelectedSource.Url != oldUrl) && mw.ViewModel != null)
            {
                await mw.ViewModel.UpdateSubscriptionProcess(vm.SelectedSource.Id, false);
            }
        }
        await AfterSubsChangedAsync(mw);
    }

    private async Task AfterSubsChangedAsync(MainWindow mw)
    {
        var subs = await AppManager.Instance.SubItems();
        if (_selectedSubId.IsNotEmpty() && subs?.Any(t => t.Id == _selectedSubId) != true)
        {
            _selectedSubId = string.Empty; // it was deleted
        }
        // The active server went with a deleted subscription: pick another and restart the core on it.
        if (_config.IndexId.IsNotEmpty() && await AppManager.Instance.GetProfileItem(_config.IndexId) == null)
        {
            await ConfigHandler.GetDefaultServer(_config);
            mw.ViewModel?.Reload();
        }
        await LoadServersAsync();
        await mw.viewHome.RefreshServerInfoAsync();
    }

    private async void MenuMove_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu || menu.DataContext is not ServerDisplayItem item)
        {
            return;
        }
        var subs = await AppManager.Instance.SubItems();
        menu.Items.Clear();
        menu.Items.Add(MoveItem(ResUI.saila_no_group, string.Empty, item));
        foreach (var sub in subs ?? [])
        {
            menu.Items.Add(MoveItem(sub.Remarks.IsNullOrEmpty() ? sub.Url : sub.Remarks, sub.Id, item));
        }
    }

    private MenuItem MoveItem(string title, string subId, ServerDisplayItem item)
    {
        var entry = new MenuItem { Header = title, IsChecked = (item.Model.Subid ?? string.Empty) == subId };
        entry.Click += async (_, _) => await MoveAsync(item, subId);
        return entry;
    }

    private async Task MoveAsync(ServerDisplayItem item, string subId)
    {
        var profile = await AppManager.Instance.GetProfileItem(item.Model.IndexId);
        if (profile == null)
        {
            return;
        }
        // Not a subscription's own row any more: updating the target subscription must not delete it.
        profile.IsSub = false;
        await ConfigHandler.MoveToGroup(_config, [profile], subId);
        await LoadServersAsync();
    }

    private Button CreateChip(string text, string subId, bool isSelected, Brush accentBrush, string look)
    {
        var btn = new Button
        {
            Margin = new Thickness(0, 0, 8, 0),
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            Cursor = Cursors.Hand,
            Tag = subId,
            Style = (Style)FindResource("MaterialDesignFlatButton")
        };

        Brush bg;
        Brush borderBrush;
        Brush fg;

        if (isSelected)
        {
            bg = accentBrush;
            borderBrush = Brushes.Transparent;
            fg = Brushes.White;
        }
        else
        {
            if (look == "White")
            {
                bg = Brushes.White;
                borderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                fg = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
            }
            else if (look == "Black")
            {
                bg = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                fg = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
            }
            else
            {
                bg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                fg = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
            }
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(15),
            Padding = new Thickness(14, 0, 14, 0),
            Background = bg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1)
        };

        var tb = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        };

        border.Child = tb;

        var template = new ControlTemplate(typeof(Button));
        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        template.VisualTree = factory;
        btn.Template = template;
        btn.Content = border;

        AutomationProperties.SetName(btn, text);
        btn.Click += async (s, e) =>
        {
            if (ConsumeChipDrag())
            {
                return;
            }
            _selectedSubId = subId;
            await LoadServersAsync();
        };

        return btn;
    }

    private async void ServerRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ServerDisplayItem item)
        {
            if (Application.Current.MainWindow is MainWindow mw && mw.ViewModel?.ProfilesViewModel != null)
            {
                mw.ViewModel.ProfilesViewModel.SelectedProfile = item.Model;
                await mw.ViewModel.ProfilesViewModel.SetDefaultServer(item.Model.IndexId);
                mw.NavigateTo(SailaPage.Home);
                await mw.viewHome.RefreshServerInfoAsync();
                if (mw.IsWide)
                {
                    // The list stays open beside home: move the highlight.
                    MarkActive(item.Model.IndexId);
                }
            }
        }
    }

    /// <summary>Moves the highlight to the server now in use (a row click, or Saila's auto-switch).</summary>
    public void MarkActive(string indexId)
    {
        foreach (var it in _allItems)
        {
            it.IsActive = it.Model.IndexId == indexId;
        }
        ApplyThemeStyle();
    }

    private async void MenuEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.DataContext is ServerDisplayItem item)
        {
            await EditAsync(item);
        }
    }

    private async Task EditAsync(ServerDisplayItem item)
    {
        if (Application.Current.MainWindow is MainWindow mw && mw.ViewModel?.ProfilesViewModel != null)
        {
            mw.ViewModel.ProfilesViewModel.SelectedProfile = item.Model;
            await mw.ViewModel.ProfilesViewModel.EditServerAsync();
            await LoadServersAsync();
            await mw.viewHome.RefreshServerInfoAsync();
        }
    }

#if SAILA_TEST
    // tmp\win-paneltest.ps1: synthetic right-clicks don't reach WPF, so tests edit the first row through this.
    private void AddTestEditButton()
    {
        var button = new Button { Name = "btnTestEdit", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += async (_, _) =>
        {
            if (_allItems.Count > 0)
            {
                await EditAsync(_allItems[0]);
            }
        };
        rootPage.Children.Add(button);
        var custom = new Button { Name = "btnTestCustom", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Right };
        custom.Click += async (_, _) =>
        {
            if (Application.Current.MainWindow is MainWindow mw)
            {
                await mw.ShowEditPageAsync(new AddServer2ViewModel(new ProfileItem { ConfigType = EConfigType.Custom, Remarks = "AT Custom", Address = "custom.json" }));
            }
        };
        rootPage.Children.Add(custom);
        var subEdit = new Button { Name = "btnTestSubEdit", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        subEdit.Click += async (_, _) =>
        {
            if ((await AppManager.Instance.SubItems())?.FirstOrDefault(t => t.Id == _selectedSubId) is { } selected)
            {
                await EditSubAsync(selected);
            }
        };
        rootPage.Children.Add(subEdit);
        var move = new Button { Name = "btnTestMove", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center };
        move.Click += async (_, _) =>
        {
            var subs = await AppManager.Instance.SubItems();
            if (_allItems.Count > 0 && subs?.FirstOrDefault(t => t.Remarks == "Panel Sub") is { } target)
            {
                await MoveAsync(_allItems[0], target.Id);
            }
        };
        rootPage.Children.Add(move);
        // tmp\win-subordertest.ps1: the chip's menu item "Move later" for the selected subscription.
        var subLater = new Button { Name = "btnTestSubLater", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        subLater.Click += async (_, _) =>
        {
            if (_selectedSubId.IsNotEmpty())
            {
                await MoveSubByAsync(_selectedSubId, 1);
            }
        };
        rootPage.Children.Add(subLater);
    }
#endif

    private async void MenuShare_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.DataContext is ServerDisplayItem item)
        {
            var profile = await AppManager.Instance.GetProfileItem(item.Model.IndexId);
            if (profile == null)
            {
                return;
            }
            var url = FmtHandler.GetShareUri(profile);
            if (url.IsNullOrEmpty())
            {
                return;
            }
            WindowsUtils.SetClipboardData(url);
            NoticeManager.Instance.Enqueue(ResUI.saila_copied);
        }
    }

    private async void MenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.DataContext is ServerDisplayItem item)
        {
            var answer = MessageBox.Show(
                ResUI.RemoveServer,
                ResUI.saila_delete_server,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
            var profile = await AppManager.Instance.GetProfileItem(item.Model.IndexId);
            if (profile == null)
            {
                return;
            }
            var wasActive = profile.IndexId == _config.IndexId;
            await ConfigHandler.RemoveServers(_config, [profile]);
            NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
            await LoadServersAsync();
            if (Application.Current.MainWindow is MainWindow mw)
            {
                if (wasActive)
                {
                    await ConfigHandler.GetDefaultServer(_config);
                    mw.ViewModel?.Reload();
                }
                await mw.viewHome.RefreshServerInfoAsync();
            }
        }
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Home);
    }

    private void BtnEmptyAdd_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Add);
    }

    // Saila: tests the servers shown on this page. ProfilesViewModel.ServerSpeedtest only tests the rows
    // selected in v2rayN's hidden grid, so from here it tested nothing.
    private async void BtnTestAll_Click(object sender, RoutedEventArgs e)
    {
        if (_allItems.Count == 0) return;
        var ids = _allItems.Select(it => it.Model.IndexId).ToList();
        var profiles = await AppManager.Instance.GetProfileItemsOrderedByIndexIds(ids);
        if (profiles.Count == 0) return;

        foreach (var it in _allItems)
        {
            it.Model.Delay = 0;
            it.UpdatePing();
        }
        btnTestAll.IsEnabled = false;
        try
        {
            // Created once, so it must not keep the rows of this moment: a reload replaces them, and results
            // then went to rows no longer on screen (no pings, no sorting until the next reload).
            _speedtest ??= new SpeedtestService(_config, result =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (result.IndexId is { } id && int.TryParse(result.Delay, out var ms)
                        && _allItems.FirstOrDefault(it => it.Model.IndexId == id) is { } item)
                    {
                        item.Model.Delay = ms;
                        item.UpdatePing();
                    }
                });
                return Task.CompletedTask;
            });
            await _speedtest.RunLoop(ESpeedActionType.Realping, profiles);
            SortByPing();
        }
        finally
        {
            btnTestAll.IsEnabled = true;
        }
    }

    private void BtnSortPing_Click(object sender, RoutedEventArgs e) => SortByPing();

    // Fastest first; untested next, failed last. Display order only (the subscription's order is kept);
    // it stays on while Saila runs.
    private void SortByPing()
    {
        _sortedByPing = true;
        _allItems = _allItems.OrderBy(PingKey).ToList();
        listServers.ItemsSource = _allItems;
    }

    private static int PingKey(ServerDisplayItem it) => it.Model.Delay switch
    {
        > 0 and var d => d,
        0 => int.MaxValue - 1,
        _ => int.MaxValue,
    };

    // Saila: waits for the update to finish before reloading; reloading right away showed the old list.
    private async void BtnUpdateSubs_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is not MainWindow { ViewModel: { } vm }) return;
        if (_selectedSubId == NoGroupChipId) return;
        btnUpdateSubs.IsEnabled = false;
        try
        {
            await vm.UpdateSubscriptionProcess(_selectedSubId, false);
            // The update leaves every server untested: show the subscription's order again.
            _sortedByPing = false;
            await LoadServersAsync();
        }
        finally
        {
            btnUpdateSubs.IsEnabled = true;
        }
    }

    private async void BtnColumns_Click(object sender, RoutedEventArgs e)
    {
        _config.UiItem.SailaServerColumns = _config.UiItem.SailaServerColumns == 2 ? 1 : 2;
        ApplyColumns();
        await ConfigHandler.SaveConfig(_config);
    }

    // One or two columns of server cards; the icon shows the layout a click switches to.
    private void ApplyColumns()
    {
        // Wide window: as many columns as fit. Narrow: the user's choice.
        var columns = _wide ? Math.Max(1, (int)(ActualWidth / 300)) : _config.UiItem.SailaServerColumns == 2 ? 2 : 1;
        if (columns != _appliedColumns)
        {
            _appliedColumns = columns;
            var panel = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.UniformGrid));
            panel.SetValue(System.Windows.Controls.Primitives.UniformGrid.ColumnsProperty, columns);
            panel.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
            listServers.ItemsPanel = new ItemsPanelTemplate(panel);
        }
        if (iconColumns != null)
        {
            iconColumns.Kind = columns == 2 ? MaterialDesignThemes.Wpf.PackIconKind.ViewAgendaOutline : MaterialDesignThemes.Wpf.PackIconKind.ViewGridOutline;
        }
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _ = LoadServersAsync();
    }

    public void ApplyThemeStyle()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();

        Brush textPrimary;
        Brush textSecondary;

        switch (look)
        {
            case "White":
                textPrimary = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                textSecondary = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                iconBack.Foreground = textPrimary;
                txtTitle.Foreground = textPrimary;

                borderTestAll.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                borderTestAll.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                borderUpdateSubs.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                borderUpdateSubs.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));

                borderSearch.Background = Brushes.White;
                borderSearch.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                iconSearch.Foreground = textSecondary;
                txtSearch.Foreground = textPrimary;

                borderEmpty.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                iconEmpty.Foreground = textSecondary;
                txtEmpty.Foreground = textSecondary;
                break;

            case "Glass":
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                borderTestAll.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderTestAll.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                borderUpdateSubs.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderUpdateSubs.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));

                borderSearch.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderSearch.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconSearch.Foreground = textSecondary;
                txtSearch.Foreground = Brushes.White;

                borderEmpty.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                iconEmpty.Foreground = textSecondary;
                txtEmpty.Foreground = textSecondary;
                break;

            case "Black":
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                borderTestAll.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderTestAll.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                borderUpdateSubs.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderUpdateSubs.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));

                borderSearch.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderSearch.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                iconSearch.Foreground = textSecondary;
                txtSearch.Foreground = Brushes.White;

                borderEmpty.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                iconEmpty.Foreground = textSecondary;
                txtEmpty.Foreground = textSecondary;
                break;

            case "Nexus":
            default:
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                borderTestAll.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderTestAll.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                borderUpdateSubs.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderUpdateSubs.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));

                borderSearch.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderSearch.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconSearch.Foreground = textSecondary;
                txtSearch.Foreground = Brushes.White;

                borderEmpty.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                iconEmpty.Foreground = textSecondary;
                txtEmpty.Foreground = textSecondary;
                break;
        }

        btnTestAll.Foreground = accentBrush;
        btnUpdateSubs.Foreground = accentBrush;
        btnColumns.Foreground = accentBrush;
        btnSortPing.Foreground = accentBrush;
        SailaTemplate.Part<Border>(btnSortPing, "borderSortPing").Background = borderUpdateSubs.Background;
        borderColumns.Background = borderUpdateSubs.Background;
        ApplyColumns();
        btnEmptyAdd.Tag = accentBrush;

        if (_allItems != null)
        {
            foreach (var it in _allItems)
            {
                it.UpdateStyling(look, accentBrush);
            }
        }
    }
}

public class ServerDisplayItem : ReactiveObject
{
    public ProfileItemModel Model { get; set; } = new();
    public string? CountryCode { get; set; }
    public string AvatarText { get; set; } = "SL";
    public string CleanRemarks { get; set; } = string.Empty;
    public string SubtitleLine { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    public ImageSource? FlagImage { get; set; }
    public Visibility FlagVisibility => FlagImage != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AvatarTextVisibility => FlagImage == null ? Visibility.Visible : Visibility.Collapsed;

    public string PingText { get; set; } = "-";
    public Brush PingBgBrush { get; set; } = Brushes.Transparent;
    public Brush PingBorderBrush { get; set; } = Brushes.Transparent;
    public Brush PingFgBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

    public Brush CardBgBrush { get; set; } = Brushes.Transparent;
    public Brush CardBorderBrush { get; set; } = Brushes.Transparent;
    public Thickness CardBorderThickness { get; set; } = new Thickness(1);

    public Brush TextPrimaryBrush { get; set; } = Brushes.White;
    public Brush TextSecondaryBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
    public Brush AvatarBgBrush { get; set; } = new SolidColorBrush(Color.FromArgb(37, 255, 255, 255));
    public Brush AvatarBorderBrush { get; set; } = new SolidColorBrush(Color.FromArgb(53, 255, 255, 255));

    public void UpdatePing()
    {
        int delay = Model.Delay;
        if (delay > 0)
        {
            PingText = $"{delay} ms";
            PingFgBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
            PingBgBrush = new SolidColorBrush(Color.FromArgb(36, 0x22, 0xC5, 0x5E));
            PingBorderBrush = new SolidColorBrush(Color.FromArgb(70, 0x22, 0xC5, 0x5E));
        }
        else if (delay < 0)
        {
            PingText = "✕";
            PingFgBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            PingBgBrush = new SolidColorBrush(Color.FromArgb(36, 0xEF, 0x44, 0x44));
            PingBorderBrush = new SolidColorBrush(Color.FromArgb(70, 0xEF, 0x44, 0x44));
        }
        else
        {
            PingText = "-";
            PingFgBrush = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            PingBgBrush = Brushes.Transparent;
            PingBorderBrush = Brushes.Transparent;
        }

        this.RaisePropertyChanged(nameof(PingText));
        this.RaisePropertyChanged(nameof(PingFgBrush));
        this.RaisePropertyChanged(nameof(PingBgBrush));
        this.RaisePropertyChanged(nameof(PingBorderBrush));
    }

    public void UpdateStyling(string look, Brush accentBrush)
    {
        UpdatePing();

        switch (look)
        {
            case "White":
                TextPrimaryBrush = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                TextSecondaryBrush = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
                AvatarBgBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                AvatarBorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                CardBgBrush = Brushes.White;
                CardBorderBrush = IsActive ? accentBrush : new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                CardBorderThickness = new Thickness(IsActive ? 1.5 : 1);
                break;

            case "Glass":
                TextPrimaryBrush = Brushes.White;
                TextSecondaryBrush = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
                AvatarBgBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
                AvatarBorderBrush = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF));
                CardBgBrush = IsActive && accentBrush is SolidColorBrush gsb
                    ? new SolidColorBrush(Color.FromArgb(0x22, gsb.Color.R, gsb.Color.G, gsb.Color.B))
                    : new SolidColorBrush(Color.FromArgb(0xC4, 0x12, 0x12, 0x1A));
                CardBorderBrush = IsActive ? accentBrush : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                CardBorderThickness = new Thickness(IsActive ? 1.5 : 1);
                break;

            case "Black":
                TextPrimaryBrush = Brushes.White;
                TextSecondaryBrush = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                AvatarBgBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22));
                AvatarBorderBrush = new SolidColorBrush(Color.FromRgb(0x28, 0x2B, 0x34));
                CardBgBrush = IsActive && accentBrush is SolidColorBrush bsb
                    ? new SolidColorBrush(Color.FromArgb(0x20, bsb.Color.R, bsb.Color.G, bsb.Color.B))
                    : new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x15));
                CardBorderBrush = IsActive ? accentBrush : new SolidColorBrush(Color.FromRgb(0x22, 0x24, 0x2C));
                CardBorderThickness = new Thickness(IsActive ? 1.5 : 1);
                break;

            case "Nexus":
            default:
                TextPrimaryBrush = Brushes.White;
                TextSecondaryBrush = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                AvatarBgBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
                AvatarBorderBrush = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF));
                if (IsActive && accentBrush is SolidColorBrush nsb)
                {
                    var activeGrad = new LinearGradientBrush(
                        Color.FromArgb(0x2B, nsb.Color.R, nsb.Color.G, nsb.Color.B),
                        Color.FromArgb(0xCC, 0x12, 0x12, 0x1A),
                        new Point(0, 0), new Point(1, 1));
                    activeGrad.Freeze();
                    CardBgBrush = activeGrad;
                }
                else
                {
                    var nexusGrad = new LinearGradientBrush(
                        Color.FromArgb(0xD6, 0x14, 0x15, 0x21),
                        Color.FromArgb(0xD6, 0x0C, 0x0D, 0x16),
                        new Point(0, 0), new Point(0, 1));
                    nexusGrad.Freeze();
                    CardBgBrush = nexusGrad;
                }
                CardBorderBrush = IsActive ? accentBrush : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                CardBorderThickness = new Thickness(IsActive ? 1.5 : 1);
                break;
        }

        this.RaisePropertyChanged(nameof(TextPrimaryBrush));
        this.RaisePropertyChanged(nameof(TextSecondaryBrush));
        this.RaisePropertyChanged(nameof(AvatarBgBrush));
        this.RaisePropertyChanged(nameof(AvatarBorderBrush));
        this.RaisePropertyChanged(nameof(CardBgBrush));
        this.RaisePropertyChanged(nameof(CardBorderBrush));
        this.RaisePropertyChanged(nameof(CardBorderThickness));
    }
}
