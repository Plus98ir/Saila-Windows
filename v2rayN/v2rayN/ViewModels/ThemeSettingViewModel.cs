using MaterialDesignColors;
using MaterialDesignColors.ColorManipulation;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;

namespace v2rayN.ViewModels;

public partial class ThemeSettingViewModel : MyReactiveObject
{
    private readonly PaletteHelper _paletteHelper = new();

    public BulkObservableCollection<Swatch> Swatches { get; } = [];

    [Reactive]
    public partial Swatch SelectedSwatch { get; set; }

    [Reactive] public partial string CurrentTheme { get; set; }

    [Reactive] public partial int CurrentFontSize { get; set; }

    [Reactive] public partial string CurrentLanguage { get; set; }

    public BulkObservableCollection<string> SailaLooks { get; } = ["Nexus", "Glass", "Black", "White"];
    public BulkObservableCollection<ComboItem> SailaAccents { get; } = [
        // Same vivid list as SailaSettingsView.AccentList.
        new ComboItem { ID = "#EF4444", Text = "Red (#EF4444)" },
        new ComboItem { ID = "#EC4899", Text = "Pink (#EC4899)" },
        new ComboItem { ID = "#F97316", Text = "Orange (#F97316)" },
        new ComboItem { ID = "#EAB308", Text = "Yellow (#EAB308)" },
        new ComboItem { ID = "#22C55E", Text = "Green (#22C55E)" },
        new ComboItem { ID = "#3B82F6", Text = "Blue (#3B82F6)" },
        new ComboItem { ID = "#A855F7", Text = "Purple (#A855F7)" },
    ];

    [Reactive] public partial string SelectedSailaLook { get; set; }
    [Reactive] public partial ComboItem SelectedSailaAccent { get; set; }

    public ThemeSettingViewModel()
    {
        _config = AppManager.Instance.Config;

        RegisterSystemColorSet(_config, ModifyTheme);

        BindingUI();
        RestoreUI();
    }

    private void RestoreUI()
    {
        ModifyTheme();
        ModifyFontSize();
        if (!_config.UiItem.ColorPrimaryName.IsNullOrEmpty())
        {
            var swatch = new SwatchesProvider().Swatches.FirstOrDefault(t => t.Name == _config.UiItem.ColorPrimaryName);
            if (swatch?.ExemplarHue?.Color is not null)
            {
                ChangePrimaryColor(swatch.ExemplarHue.Color);
            }
        }
    }

    private void BindingUI()
    {
        Swatches.AddRange(new SwatchesProvider().Swatches);
        if (!_config.UiItem.ColorPrimaryName.IsNullOrEmpty())
        {
            SelectedSwatch = Swatches.FirstOrDefault(t => t.Name == _config.UiItem.ColorPrimaryName);
        }
        CurrentTheme = _config.UiItem.CurrentTheme;
        CurrentFontSize = _config.UiItem.CurrentFontSize;
        CurrentLanguage = _config.UiItem.CurrentLanguage;

        SelectedSailaLook = _config.UiItem.SailaLook ?? "Nexus";
        // This view model is built at every start (MainWindow pbTheme): never fall back to another colour here,
        // that saved blue over the user's accent (custom or not in this list). Unknown accent -> add it as an item.
        var accent = _config.UiItem.SailaAccent;
        if (!accent.IsNullOrEmpty())
        {
            var item = SailaAccents.FirstOrDefault(t => string.Equals(t.ID, accent, StringComparison.OrdinalIgnoreCase));
            if (item == null)
            {
                item = new ComboItem { ID = accent, Text = $"Custom ({accent})" };
                SailaAccents.Add(item);
            }
            SelectedSailaAccent = item;
        }

        this.WhenAnyValue(x => x.SelectedSailaLook)
            .Where(y => y != null && !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
            {
                if (_config.UiItem.SailaLook != SelectedSailaLook)
                {
                    _config.UiItem.SailaLook = SelectedSailaLook;
                    await ConfigHandler.SaveConfig(_config);
                    (Application.Current?.MainWindow as Views.MainWindow)?.sailaHomeView?.ApplyThemeStyle();
                }
            });

        this.WhenAnyValue(x => x.SelectedSailaAccent)
            .Where(y => y != null && !y.ID.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
            {
                if (!string.Equals(_config.UiItem.SailaAccent, SelectedSailaAccent.ID, StringComparison.OrdinalIgnoreCase))
                {
                    _config.UiItem.SailaAccent = SelectedSailaAccent.ID;
                    await ConfigHandler.SaveConfig(_config);
                    (Application.Current?.MainWindow as Views.MainWindow)?.sailaHomeView?.ApplyThemeStyle();
                }
            });

        this.WhenAnyValue(x => x.CurrentTheme)
            .Where(y => y != null && !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
             {
                 if (_config.UiItem.CurrentTheme != CurrentTheme)
                 {
                     _config.UiItem.CurrentTheme = CurrentTheme;
                     ModifyTheme();
                     await ConfigHandler.SaveConfig(_config);
                 }
             });

        this.WhenAnyValue(x => x.SelectedSwatch)
             .Where(y => y != null && !y.Name.IsNullOrEmpty())
             .SubscribeAsync(async _ =>
             {
                 if (SelectedSwatch == null
                 || SelectedSwatch.Name.IsNullOrEmpty()
                 || SelectedSwatch.ExemplarHue == null
                 || SelectedSwatch.ExemplarHue?.Color == null)
                 {
                     return;
                 }
                 if (_config.UiItem.ColorPrimaryName != SelectedSwatch?.Name)
                 {
                     _config.UiItem.ColorPrimaryName = SelectedSwatch?.Name;
                     ChangePrimaryColor(SelectedSwatch.ExemplarHue.Color);
                     await ConfigHandler.SaveConfig(_config);
                 }
             });

        this.WhenAnyValue(x => x.CurrentFontSize)
              .Where(y => y > 0)
              .SubscribeAsync(async _ =>
              {
                  if (_config.UiItem.CurrentFontSize != CurrentFontSize)
                  {
                      _config.UiItem.CurrentFontSize = CurrentFontSize;
                      ModifyFontSize();
                      await ConfigHandler.SaveConfig(_config);
                  }
              });

        this.WhenAnyValue(x => x.CurrentLanguage)
            .Where(y => y != null && !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
            {
                if (CurrentLanguage.IsNotEmpty() && _config.UiItem.CurrentLanguage != CurrentLanguage)
                {
                    _config.UiItem.CurrentLanguage = CurrentLanguage;
                    Thread.CurrentThread.CurrentUICulture = new(CurrentLanguage);
                    await ConfigHandler.SaveConfig(_config);
                    NoticeManager.Instance.Enqueue(ResUI.NeedRebootTips);
                }
            });
    }

    public void ModifyTheme()
    {
        var baseTheme = CurrentTheme switch
        {
            nameof(ETheme.Dark) => BaseTheme.Dark,
            nameof(ETheme.Light) => BaseTheme.Light,
            _ => BaseTheme.Inherit,
        };

        var theme = _paletteHelper.GetTheme();
        theme.SetBaseTheme(baseTheme);
        _paletteHelper.SetTheme(theme);

        WindowsUtils.SetDarkBorder(Application.Current.MainWindow, CurrentTheme);
    }

    private void ModifyFontSize()
    {
        double size = CurrentFontSize;
        if (size < Global.MinFontSize)
        {
            return;
        }

        Application.Current.Resources["StdFontSize"] = size;
        Application.Current.Resources["StdFontSize1"] = size + 1;
        Application.Current.Resources["StdFontSize-1"] = size - 1;
    }

    public void ChangePrimaryColor(System.Windows.Media.Color color)
    {
        var theme = _paletteHelper.GetTheme();

        theme.PrimaryLight = new ColorPair(color.Lighten());
        theme.PrimaryMid = new ColorPair(color);
        theme.PrimaryDark = new ColorPair(color.Darken());

        _paletteHelper.SetTheme(theme);
    }

    public static void RegisterSystemColorSet(Config config, Action updateFunc)
    {
        SystemEvents.UserPreferenceChanged += (s, e) =>
        {
            if ((e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.General)
                && config.UiItem.CurrentTheme == nameof(ETheme.FollowSystem))
            {
                updateFunc?.Invoke();
            }
        };
    }
}
