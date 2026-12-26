using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ServiceLib.Common;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using ServiceLib.ViewModels;

namespace v2rayN.Views;

public partial class SailaAddView : UserControl
{
    private static Config _config => AppManager.Instance.Config;
    private bool _isSubTab = true;
    private bool _subAdvOpen;

    private Border borderBack => SailaTemplate.Part<Border>(btnBack, "borderBack");
    private MaterialDesignThemes.Wpf.PackIcon iconBack => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnBack, "iconBack");
    private Border borderPaste => SailaTemplate.Part<Border>(btnPaste, "borderPaste");
    private MaterialDesignThemes.Wpf.PackIcon iconPaste => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnPaste, "iconPaste");
    private TextBlock txtPaste => SailaTemplate.Part<TextBlock>(btnPaste, "txtPaste");
    private Border borderScan => SailaTemplate.Part<Border>(btnScan, "borderScan");
    private MaterialDesignThemes.Wpf.PackIcon iconScan => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnScan, "iconScan");
    private TextBlock txtScan => SailaTemplate.Part<TextBlock>(btnScan, "txtScan");
    private Border borderSubPaste => SailaTemplate.Part<Border>(btnSubPaste, "borderSubPaste");
    private MaterialDesignThemes.Wpf.PackIcon iconSubPaste => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnSubPaste, "iconSubPaste");
    private Border borderSubScan => SailaTemplate.Part<Border>(btnSubScan, "borderSubScan");
    private MaterialDesignThemes.Wpf.PackIcon iconSubScan => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnSubScan, "iconSubScan");
    private MaterialDesignThemes.Wpf.PackIcon iconSubAdvChevron => SailaTemplate.Part<MaterialDesignThemes.Wpf.PackIcon>(btnSubAdvanced, "iconSubAdvChevron");
    private TextBlock txtSubAdvTitle => SailaTemplate.Part<TextBlock>(btnSubAdvanced, "txtSubAdvTitle");
    private TextBlock txtSubAdvHint => SailaTemplate.Part<TextBlock>(btnSubAdvanced, "txtSubAdvHint");
    private TextBlock txtAddSubBtn => SailaTemplate.Part<TextBlock>(btnAddSub, "txtAddSubBtn");

    public void SetWide(bool wide)
    {
        rootPage.Margin = wide ? new Thickness(20, 8, 20, 12) : new Thickness(16, 14, 16, 104);
        gridHeader.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        txtCardTitle.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
    }

    public SailaAddView()
    {
        InitializeComponent();

        Loaded += (s, e) => ApplyThemeStyle();
        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible)
            {
                ApplyThemeStyle();
                txtFeedback.Text = string.Empty;
                txtSubFeedback.Text = string.Empty;
                _ = LoadGroupsAsync();
                Dispatcher.BeginInvoke(() => Focus());
            }
        };
    }

    private void SetTab(bool isSubscription)
    {
        _isSubTab = isSubscription;
        panelSub.Visibility = isSubscription ? Visibility.Visible : Visibility.Collapsed;
        panelConfig.Visibility = isSubscription ? Visibility.Collapsed : Visibility.Visible;
        txtFeedback.Text = string.Empty;
        txtSubFeedback.Text = string.Empty;
        ApplyTabStyles();
    }

    private void BtnTabSub_Click(object sender, RoutedEventArgs e) => SetTab(true);
    private void BtnTabConfig_Click(object sender, RoutedEventArgs e) => SetTab(false);

    private void BtnSubAdvanced_Click(object sender, RoutedEventArgs e)
    {
        _subAdvOpen = !_subAdvOpen;
        panelSubAdvanced.Visibility = _subAdvOpen ? Visibility.Visible : Visibility.Collapsed;
        if (iconSubAdvChevron != null)
        {
            iconSubAdvChevron.Kind = _subAdvOpen
                ? MaterialDesignThemes.Wpf.PackIconKind.ChevronDown
                : MaterialDesignThemes.Wpf.PackIconKind.ChevronRight;
        }
    }

    private static bool IsSubscriptionUrl(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains('\n') || text.Contains('\r'))
        {
            return false;
        }
        return Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private void ApplySmartPaste(string raw)
    {
        var text = raw.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (IsSubscriptionUrl(text))
        {
            SetTab(true);
            txtSubUrl.Text = text;
            txtSubUrl.CaretIndex = text.Length;
        }
        else
        {
            SetTab(false);
            txtInput.Text = text;
            txtInput.CaretIndex = text.Length;
        }
    }

    private void SailaAddView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        // Let normal paste work inside secondary metadata fields (name, interval, filter, UA)
        if (Keyboard.FocusedElement is TextBox focused &&
            (focused == txtSubName || focused == txtSubAutoUpdate || focused == txtSubFilter || focused == txtSubUserAgent))
        {
            return;
        }

        var clip = WindowsUtils.GetClipboardData();
        if (!string.IsNullOrWhiteSpace(clip))
        {
            ApplySmartPaste(clip);
            e.Handled = true;
        }
    }

    // "No group" plus every subscription; starts on the one open on the Servers page.
    private async Task LoadGroupsAsync()
    {
        var groups = new List<SubItem> { new() { Id = string.Empty, Remarks = ResUI.saila_no_group } };
        groups.AddRange(await AppManager.Instance.SubItems() ?? []);
        var selectedId = (Application.Current.MainWindow as MainWindow)?.viewServers.SelectedSubId ?? string.Empty;
        cmbGroup.ItemsSource = groups;
        cmbGroup.SelectedItem = groups.FirstOrDefault(t => t.Id == selectedId) ?? groups[0];
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Home);
    }

    private void BtnPaste_Click(object sender, RoutedEventArgs e)
    {
        var clip = WindowsUtils.GetClipboardData();
        if (!string.IsNullOrWhiteSpace(clip))
        {
            ApplySmartPaste(clip);
        }
    }

    private async void BtnScan_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow mw)
        {
            await mw.ScanScreenTaskAsync();
            mw.NavigateTo(SailaPage.Servers);
        }
    }

    private async void BtnAddSub_Click(object sender, RoutedEventArgs e)
    {
        var cleanUrl = txtSubUrl.Text?.Trim() ?? string.Empty;
        if (!IsSubscriptionUrl(cleanUrl))
        {
            // If the user pasted single configs into the URL box, route cleanly to Config tab
            if (!string.IsNullOrWhiteSpace(cleanUrl))
            {
                ApplySmartPaste(cleanUrl);
                return;
            }
            txtSubFeedback.Text = ResUI.saila_invalid_sub_url;
            txtSubFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            return;
        }

        btnAddSub.IsEnabled = false;
        if (txtAddSubBtn != null)
        {
            txtAddSubBtn.Text = ResUI.saila_updating_sub;
        }

        try
        {
            var uri = new Uri(cleanUrl);
            var customName = txtSubName.Text?.Trim() ?? string.Empty;
            var existingSubs = await AppManager.Instance.SubItems();
            var existing = existingSubs?.FirstOrDefault(s =>
                string.Equals((s.Url ?? string.Empty).Trim(), cleanUrl, StringComparison.OrdinalIgnoreCase));

            string targetSubId;
            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(customName))
                {
                    existing.Remarks = customName;
                    await ConfigHandler.AddSubItem(_config, existing);
                }
                targetSubId = existing.Id;
                txtSubFeedback.Text = ResUI.saila_add_success;
                txtSubFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
            }
            else
            {
                int.TryParse(txtSubAutoUpdate.Text?.Trim(), out var interval);
                var subItem = new SubItem
                {
                    Id = Utils.GetGuid(false),
                    Url = cleanUrl,
                    Remarks = string.IsNullOrWhiteSpace(customName) ? uri.Host : customName,
                    Enabled = true,
                    AutoUpdateInterval = Math.Max(0, interval),
                    Filter = txtSubFilter.Text?.Trim() ?? string.Empty,
                    UserAgent = txtSubUserAgent.Text?.Trim() ?? string.Empty
                };

                await ConfigHandler.AddSubItem(_config, subItem);
                targetSubId = subItem.Id;

                txtSubFeedback.Text = ResUI.saila_add_success;
                txtSubFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
            }

            if (Application.Current.MainWindow is MainWindow mw && mw.ViewModel != null)
            {
                await mw.ViewModel.UpdateSubscriptionProcess(targetSubId, false);
                mw.viewServers.SelectSub(targetSubId);
            }
            else
            {
                StatusBarViewModel.Instance.SubUpdateCmd.Execute().Subscribe();
            }

            await Task.Delay(400);
            txtSubName.Clear();
            txtSubUrl.Clear();
            txtSubAutoUpdate.Clear();
            txtSubFilter.Clear();
            txtSubUserAgent.Clear();
            txtSubFeedback.Text = string.Empty;
            (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Servers);
        }
        catch (Exception ex)
        {
            txtSubFeedback.Text = $"{ResUI.saila_add_failed}: {ex.Message}";
            txtSubFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        }
        finally
        {
            btnAddSub.IsEnabled = true;
            if (txtAddSubBtn != null)
            {
                txtAddSubBtn.Text = ResUI.saila_add_update_sub;
            }
        }
    }

    private async void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        var rawText = txtInput.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            txtFeedback.Text = ResUI.saila_config_paste_hint;
            txtFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            return;
        }

        // If user pasted a subscription link into the Config box, handle it as a subscription seamlessly
        if (IsSubscriptionUrl(rawText))
        {
            txtInput.Clear();
            ApplySmartPaste(rawText);
            BtnAddSub_Click(sender, e);
            return;
        }

        try
        {
            // isSub false: added by hand, so updating that subscription keeps them.
            var groupId = (cmbGroup.SelectedItem as SubItem)?.Id ?? string.Empty;
            int count = await ConfigHandler.AddBatchServers(_config, rawText, groupId, groupId.IsNullOrEmpty());
            if (count > 0)
            {
                txtFeedback.Text = $"{ResUI.saila_add_success} ({count})";
                txtFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));

                await Task.Delay(500);
                txtInput.Clear();
                txtFeedback.Text = string.Empty;
                (Application.Current.MainWindow as MainWindow)?.NavigateTo(SailaPage.Servers);
            }
            else
            {
                txtFeedback.Text = ResUI.saila_add_failed;
                txtFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            }
        }
        catch (Exception ex)
        {
            txtFeedback.Text = $"{ResUI.saila_add_failed}: {ex.Message}";
            txtFeedback.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        }
    }

    private void ApplyTabStyles()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        Color deeperAccent = SailaHomeView.Deeper(accentColor, 0.25f);
        var accentGrad = new LinearGradientBrush(accentColor, deeperAccent, new Point(0, 0), new Point(1, 1));
        accentGrad.Freeze();

        Brush inactiveFg = look == "White"
            ? new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))
            : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

        btnTabSub.Background = _isSubTab ? accentGrad : Brushes.Transparent;
        btnTabSub.Foreground = _isSubTab ? Brushes.White : inactiveFg;
        btnTabConfig.Background = !_isSubTab ? accentGrad : Brushes.Transparent;
        btnTabConfig.Foreground = !_isSubTab ? Brushes.White : inactiveFg;
    }

    public void ApplyThemeStyle()
    {
        string look = _config.UiItem.SailaLook ?? "Nexus";
        string accentHex = _config.UiItem.SailaAccent ?? "#7AB0FF";
        Color accentColor = SailaHomeView.ParseColor(accentHex);
        Color deeperAccent = SailaHomeView.Deeper(accentColor, 0.25f);
        var accentGrad = new LinearGradientBrush(accentColor, deeperAccent, new Point(0, 0), new Point(1, 1));
        accentGrad.Freeze();

        btnAdd.Background = accentGrad;
        btnAddSub.Background = accentGrad;
        ApplyTabStyles();

        Brush cardBg;
        Brush cardBorder;
        Brush textPrimary;
        Brush textSecondary;
        Brush textMuted;
        Brush inputBg;
        Brush inputBorder;
        Brush secBtnBg;
        Brush secBtnBorder;
        Brush tabTrackBg;

        switch (look)
        {
            case "White":
                cardBg = Brushes.White;
                cardBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                textPrimary = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
                textSecondary = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
                textMuted = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                iconBack.Foreground = textPrimary;
                txtTitle.Foreground = textPrimary;

                inputBg = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
                inputBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                tabTrackBg = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                secBtnBg = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
                secBtnBorder = new SolidColorBrush(Color.FromRgb(0xE2, 0xE7, 0xF0));
                break;

            case "Glass":
                cardBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                cardBorder = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
                textMuted = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                inputBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                inputBorder = new SolidColorBrush(Color.FromArgb(53, 255, 255, 255));
                tabTrackBg = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                secBtnBg = new SolidColorBrush(Color.FromArgb(37, 255, 255, 255));
                secBtnBorder = new SolidColorBrush(Color.FromArgb(53, 255, 255, 255));
                break;

            case "Black":
                cardBg = new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x19));
                cardBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                textPrimary = Brushes.White;
                textSecondary = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
                textMuted = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

                borderBack.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                inputBg = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                inputBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
                tabTrackBg = new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x25));
                secBtnBg = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2A));
                secBtnBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x33));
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
                textMuted = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

                borderBack.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                borderBack.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                iconBack.Foreground = Brushes.White;
                txtTitle.Foreground = Brushes.White;

                inputBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                inputBorder = new SolidColorBrush(Color.FromArgb(53, 255, 255, 255));
                tabTrackBg = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                secBtnBg = new SolidColorBrush(Color.FromArgb(37, 255, 255, 255));
                secBtnBorder = new SolidColorBrush(Color.FromArgb(53, 255, 255, 255));
                break;
        }

        cardBg.Freeze();
        cardBorder.Freeze();

        cardMain.Background = cardBg;
        cardMain.BorderBrush = cardBorder;
        txtCardTitle.Foreground = textPrimary;

        borderTabs.Background = tabTrackBg;
        borderTabs.BorderBrush = inputBorder;

        // Subscription tab
        txtSubNameLabel.Foreground = textSecondary;
        borderSubName.Background = inputBg;
        borderSubName.BorderBrush = inputBorder;
        txtSubName.Foreground = textPrimary;

        txtSubUrlLabel.Foreground = textSecondary;
        borderSubUrl.Background = inputBg;
        borderSubUrl.BorderBrush = inputBorder;
        txtSubUrl.Foreground = textPrimary;

        if (borderSubPaste != null)
        {
            borderSubPaste.Background = secBtnBg;
            borderSubPaste.BorderBrush = secBtnBorder;
        }
        if (iconSubPaste != null) iconSubPaste.Foreground = textSecondary;

        if (borderSubScan != null)
        {
            borderSubScan.Background = secBtnBg;
            borderSubScan.BorderBrush = secBtnBorder;
        }
        if (iconSubScan != null) iconSubScan.Foreground = textSecondary;

        borderSubAdvanced.Background = tabTrackBg;
        borderSubAdvanced.BorderBrush = inputBorder;
        if (iconSubAdvChevron != null) iconSubAdvChevron.Foreground = textSecondary;
        if (txtSubAdvTitle != null) txtSubAdvTitle.Foreground = textPrimary;
        if (txtSubAdvHint != null) txtSubAdvHint.Foreground = textMuted;

        txtSubIntervalLabel.Foreground = textSecondary;
        borderSubInterval.Background = inputBg;
        borderSubInterval.BorderBrush = inputBorder;
        txtSubAutoUpdate.Foreground = textPrimary;

        txtSubFilterLabel.Foreground = textSecondary;
        borderSubFilter.Background = inputBg;
        borderSubFilter.BorderBrush = inputBorder;
        txtSubFilter.Foreground = textPrimary;

        txtSubUaLabel.Foreground = textSecondary;
        borderSubUa.Background = inputBg;
        borderSubUa.BorderBrush = inputBorder;
        txtSubUserAgent.Foreground = textPrimary;

        txtSwitchHint.Foreground = textMuted;

        // Config tab
        txtGroupLabel.Foreground = textSecondary;
        borderGroup.Background = inputBg;
        borderGroup.BorderBrush = inputBorder;
        cmbGroup.Foreground = textPrimary;

        borderInput.Background = inputBg;
        borderInput.BorderBrush = inputBorder;
        txtInput.Foreground = textPrimary;

        if (borderPaste != null)
        {
            borderPaste.Background = secBtnBg;
            borderPaste.BorderBrush = secBtnBorder;
        }
        if (iconPaste != null) iconPaste.Foreground = textSecondary;
        if (txtPaste != null) txtPaste.Foreground = textPrimary;

        if (borderScan != null)
        {
            borderScan.Background = secBtnBg;
            borderScan.BorderBrush = secBtnBorder;
        }
        if (iconScan != null) iconScan.Foreground = textSecondary;
        if (txtScan != null) txtScan.Foreground = textPrimary;
    }
}
