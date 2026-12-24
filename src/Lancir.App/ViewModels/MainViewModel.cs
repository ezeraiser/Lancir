using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lancir.App.Views;
using Lancir.Core.Models;
using Lancir.Core.OptiScaler;
using Lancir.Core.Services;

namespace Lancir.App.ViewModels;

public enum AppTab
{
    Library,
    Settings,
    OptiScaler,
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly PerformanceOverlayViewModel _overlayViewModel;
    private readonly PerformanceOverlayWindow _overlayWindow;

    public MainViewModel(
        LibraryViewModel libraryViewModel,
        ScanReviewViewModel scanReviewViewModel,
        SettingsViewModel settingsViewModel,
        DebugConsoleViewModel debugConsoleViewModel,
        SettingsService settingsService,
        PlayHistoryService playHistoryService,
        PerformanceOverlayViewModel overlayViewModel,
        PerformanceOverlayWindow overlayWindow,
        OptiScalerPackageService optiScalerPackages,
        DebugLogService debugLog)
    {
        _settingsService = settingsService;
        _overlayViewModel = overlayViewModel;
        _overlayWindow = overlayWindow;

        _overlayWindow.DataContext = _overlayViewModel;
        ApplyOverlaySettings();
        _settingsService.SettingsChanged += ApplyOverlaySettings;

        // PerformanceOverlayViewModel artık PlaytimeTracker.RunningChanged event'ini dinleyerek
        // doğru oyunu takip edecek. Overlay görünürlüğü PerformanceOverlayEnabled ayarına göre ayarlanır.
        ApplyOverlaySettings();
        _isNavCollapsed = settingsService.Load().IsNavCollapsed;

        LibraryViewModel = libraryViewModel;
        IReadOnlyList<LibraryGame> Games() => libraryViewModel.Games.Select(g => g.Game).ToList();
        OptiScalerPackages = new OptiScalerPackagesViewModel(settingsService, optiScalerPackages, debugLog, Games);
        GamePanelViewModel = new GamePanelViewModel(libraryViewModel, settingsService, playHistoryService, OptiScalerPackages);
        OptiScalerViewModel = new OptiScalerViewModel(settingsService, Games);
        OptiScalerPackages.UnsavedChanges = () => UnsavedOptiScalerChanges;
        GamePanelViewModel.OptiScalerPageRequested += status =>
        {
            SelectedTab = AppTab.OptiScaler;
            OptiScalerViewModel.Open(status);
        };
        ScanReviewViewModel = scanReviewViewModel;
        SettingsViewModel = settingsViewModel;
        DebugConsoleViewModel = debugConsoleViewModel;

        LibraryViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.IsListView))
            {
                OnPropertyChanged(nameof(LibraryMinWidth));
                ApplyLayout();
            }
            else if (e.PropertyName == nameof(LibraryViewModel.HasSelectedGame))
            {
                OnPropertyChanged(nameof(ShowDetailsPane));
            }
        };

        // The folder scan lives in Settings now: it starts when its section is opened.
        SettingsViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.SelectedSectionIndex)
                && SettingsViewModel.SelectedSectionIndex == SettingsViewModel.ScanSectionIndex
                && SelectedTab == AppTab.Settings)
            {
                _ = ScanReviewViewModel.ScanCommand.ExecuteAsync(null);
            }
            else if (e.PropertyName == nameof(SettingsViewModel.SelectedSectionIndex)
                && SettingsViewModel.SelectedSectionIndex == SettingsViewModel.OptiScalerSectionIndex)
            {
                _ = OptiScalerPackages.OpenAsync();
            }
        };
        LibraryViewModel.LayoutResetRequested += ResetLayout;
        ApplyLayout();

        ScanReviewViewModel.ReviewCompleted += async (_, _) =>
        {
            SelectedTab = AppTab.Library;
            await LibraryViewModel.LoadCommand.ExecuteAsync(null);
        };
    }


    /// <summary>Kaydedilmiş performans overlay ayarlarını overlay ViewModel ve Window'a yansıtır.</summary>
    private void ApplyOverlaySettings()
    {
        var settings = _settingsService.Load();
        _overlayViewModel.Opacity = settings.PerformanceOverlayOpacity;
        _overlayViewModel.Scale = settings.PerformanceOverlayScale;
        _overlayViewModel.Position = settings.PerformanceOverlayPosition;

        // Overlay etkinse pencereyi göster, değilse gizle
        if (settings.PerformanceOverlayEnabled)
        {
            if (!_overlayWindow.IsVisible)
            {
                _overlayWindow.Show();
            }
        }
        else
        {
            if (_overlayWindow.IsVisible)
            {
                _overlayWindow.Hide();
            }
        }
    }

    public LibraryViewModel LibraryViewModel { get; }

    public GamePanelViewModel GamePanelViewModel { get; }

    public OptiScalerViewModel OptiScalerViewModel { get; }

    /// <summary>Ayarlar → OptiScaler; oyun paneli de kurulumu bununla yapar.</summary>
    public OptiScalerPackagesViewModel OptiScalerPackages { get; }

    /// <summary>OptiScaler sayfasında ve oyun panelindeki sekmede kaydedilmemiş değişikliklerin toplamı.</summary>
    public int UnsavedOptiScalerChanges => OptiScalerViewModel.UnsavedChanges + GamePanelViewModel.OptiScalerSettings.UnsavedChanges;

    public ScanReviewViewModel ScanReviewViewModel { get; }

    public SettingsViewModel SettingsViewModel { get; }

    public DebugConsoleViewModel DebugConsoleViewModel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetailsPane))]
    private AppTab _selectedTab = AppTab.Library;

    partial void OnSelectedTabChanged(AppTab oldValue, AppTab newValue)
    {
        if (oldValue == AppTab.OptiScaler)
        {
            _ = GamePanelViewModel.RefreshOptiScalerAsync(); // ayarlar orada değişmiş olabilir
        }
    }

    /// <summary>The game side panel only belongs to the library: Settings (with everything in it) use the whole width.</summary>
    public bool ShowDetailsPane => SelectedTab == AppTab.Library && LibraryViewModel.HasSelectedGame;

    [ObservableProperty]
    private bool _isNavCollapsed;

    /// <summary>
    /// Width of the game details side panel, user-resizable via a GridSplitter. Kept here (not
    /// in LibraryViewModel) so it persists across tab switches for the lifetime of the window.
    /// </summary>
    [ObservableProperty]
    private GridLength _detailsPaneWidth = new(400);

    private const double DefaultGridFraction = 0.30;
    private const double DefaultListFraction = 0.60;
    private const double MinDetailsWidth = 320;
    private const double MinLibraryWidthGrid = 360;
    private const double MinLibraryWidthList = 200; // dar alanda kutucuk görünümünün de alt sınırı (tek sütun)
    private const double SplitterWidth = 6;

    /// <summary>Width shared by the library column, splitter and details pane (window minus nav pane), set by the window.</summary>
    private double _availableWidth;

    /// <summary>The narrowest the library column may get: a list only needs names, tiles need room for a tile.</summary>
    /// <remarks>
    /// Dar pencerede ya da büyütülmüş arayüzde (%150) kutucukların payı küçülür; yoksa detay panelinin sağı pencereden taşardı.
    /// </remarks>
    public double LibraryMinWidth => LibraryViewModel.IsListView
        ? MinLibraryWidthList
        : _availableWidth <= 0
            ? MinLibraryWidthGrid
            : Math.Clamp(_availableWidth - SplitterWidth - MinDetailsWidth, MinLibraryWidthList, MinLibraryWidthGrid);

    public void UpdateAvailableWidth(double width)
    {
        _availableWidth = width;
        OnPropertyChanged(nameof(LibraryMinWidth));
        ApplyLayout();
    }

    /// <summary>
    /// Sets the details pane width for the current library view as the user's saved share of the
    /// available width (or the default share), so the layout scales as the window is resized or maximized.
    /// </summary>
    public void ApplyLayout()
    {
        var settings = _settingsService.Load();
        var listView = LibraryViewModel.IsListView;
        var fraction = (listView ? settings.DetailsPaneFractionList : settings.DetailsPaneFractionGrid)
                       ?? (listView ? DefaultListFraction : DefaultGridFraction);

        var available = _availableWidth > 0 ? _availableWidth : 900;
        var maxWidth = Math.Max(MinDetailsWidth, available - SplitterWidth - LibraryMinWidth);
        try
        {
            DetailsPaneWidth = new GridLength(Math.Clamp(fraction * available, MinDetailsWidth, maxWidth));
        }
        finally
        {
        }
    }

    /// <summary>Remembers the pane width the user just dragged to, as a share of the available width.</summary>
    public void SaveUserPaneWidth(double width)
    {
        if (_availableWidth <= 0 || width < 1)
        {
            return;
        }

        var fraction = Math.Clamp(width / _availableWidth, 0.05, 0.95);
        var settings = _settingsService.Load();
        if (LibraryViewModel.IsListView)
        {
            settings.DetailsPaneFractionList = fraction;
        }
        else
        {
            settings.DetailsPaneFractionGrid = fraction;
        }

        _settingsService.Save(settings);
    }

    private void ResetLayout(bool listView)
    {
        var settings = _settingsService.Load();
        if (listView)
        {
            settings.DetailsPaneFractionList = null;
        }
        else
        {
            settings.DetailsPaneFractionGrid = null;
        }

        _settingsService.Save(settings);

        if (listView == LibraryViewModel.IsListView)
        {
            ApplyLayout();
        }
    }

    [RelayCommand]
    private void ToggleNav() => IsNavCollapsed = !IsNavCollapsed;

    partial void OnIsNavCollapsedChanged(bool value)
    {
        var settings = _settingsService.Load();
        settings.IsNavCollapsed = value;
        _settingsService.Save(settings);
    }

    /// <summary>Opens the library page on one of the strip's lists (all games, a status, a library of the user's own).</summary>
    [RelayCommand]
    private async Task SelectScopeAsync(LibraryScopeItem? scope)
    {
        if (scope is null)
        {
            return;
        }

        SelectedTab = AppTab.Library;
        if (LibraryViewModel.Games.Count == 0)
        {
            await LibraryViewModel.LoadCommand.ExecuteAsync(null);
        }

        LibraryViewModel.SelectScope(scope);
    }

    [RelayCommand]
    private async Task GoToLibraryAsync()
    {
        SelectedTab = AppTab.Library;
        await LibraryViewModel.LoadCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void GoToOptiScaler() => SelectedTab = AppTab.OptiScaler;

    [RelayCommand]
    private async Task GoToSettingsAsync()
    {
        SelectedTab = AppTab.Settings;
        SettingsViewModel.Backup.Refresh();
        await SettingsViewModel.LoadCommand.ExecuteAsync(null);
    }
}


