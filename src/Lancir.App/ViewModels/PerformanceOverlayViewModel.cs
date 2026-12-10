using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Lancir.Core.Models;
using Lancir.Core.Services;

namespace Lancir.App.ViewModels;

/// <summary>
/// Performans overlay penceresinin ViewModel'i. Oyun çalışırken canlı metrik gösterir.
/// PlaytimeTracker.RunningChanged event'ine abone olarak doğru oyunu takip eder.
/// </summary>
public sealed class PerformanceOverlayViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly PerformanceMonitor _monitor;
    private readonly PlaytimeTracker _playtimeTracker;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _refreshTimer;

    private bool _isVisible;
    private double _scale = 1.0;
    private double _opacity = 0.80;
    private string _position = "TopLeft";
    private int _currentGameId = 0;

    public PerformanceOverlayViewModel(
        PerformanceMonitor monitor,
        PlaytimeTracker playtimeTracker,
        SettingsService settingsService)
    {
        _monitor = monitor;
        _playtimeTracker = playtimeTracker;
        _settingsService = settingsService;

        // Her saniye en son performans fotoğrafını yeniden yansıt, böylece XAML binding'leri canlı güncellenir.
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) => OnPropertyChanged(nameof(Latest));

        // Oyun başladığında/bittiğinde takibi güncelle
        _playtimeTracker.RunningChanged += OnRunningChanged;

        // Ayarlar değiştiğinde overlay'i güncelle
        _settingsService.SettingsChanged += OnSettingsChanged;

        // Mevcut ayarları uygula
        ApplySettings();
    }

    private void OnRunningChanged(int gameId, string processName, bool isRunning)
    {
        // Sadece performans izleme ve overlay etkinse işle
        var settings = _settingsService.Load();
        if (!settings.PerformanceMonitoringEnabled)
        {
            return;
        }

        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (isRunning)
            {
                // Oyun başladı: bu oyunu takip et
                if (settings.PerformanceOverlayEnabled)
                {
                    StartTrackingGame(gameId, processName);
                }
            }
            else
            {
                // Oyun bitti: takibi durdur
                if (_currentGameId == gameId)
                {
                    StopTrackingGame();
                }
            }
        });
    }

    private void OnSettingsChanged()
    {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            ApplySettings();
        });
    }

    private void ApplySettings()
    {
        var settings = _settingsService.Load();

        // Overlay ayarlarını güncelle
        Opacity = settings.PerformanceOverlayOpacity;
        Scale = settings.PerformanceOverlayScale;
        Position = settings.PerformanceOverlayPosition;

        // Overlay görünürlüğünü ayarla
        if (settings.PerformanceOverlayEnabled)
        {
            // Eğer şu anda bir oyun çalışıyorsa onu takip et
            // (PlaytimeTracker'dan çalışan oyunları bulmak için _sessions'a bakmamız gerekir,
            // ama RunningChanged event'i zaten bize bildirdiği için ekstra bir şey yapmaya gerek yok)
            if (!IsVisible)
            {
                IsVisible = true;
                _refreshTimer.Start();
            }
        }
        else
        {
            // Overlay devre dışıysa gizle
            if (IsVisible)
            {
                IsVisible = false;
                _refreshTimer.Stop();
                if (_currentGameId != 0)
                {
                    _monitor.StopTracking(_currentGameId);
                    _currentGameId = 0;
                }
            }
        }
    }

    private void StartTrackingGame(int gameId, string processName)
    {
        // Önceki oyun takip ediliyorsa durdur
        if (_currentGameId != 0 && _currentGameId != gameId)
        {
            _monitor.StopTracking(_currentGameId);
        }

        _currentGameId = gameId;

        // processName tam yol olabilir (C:\Games\Game.exe), sadece process adını al (Game)
        var cleanProcessName = ExtractProcessName(processName);
        _monitor.StartTracking(gameId, cleanProcessName);

        IsVisible = true;
        _refreshTimer.Start();
    }

    /// <summary>
    /// Tam yol veya dosya adından sadece process adını çıkarır.
    /// Örn: "C:\Games\Game.exe" → "Game", "Game" → "Game"
    /// </summary>
    private static string ExtractProcessName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
        {
            return "";
        }

        // Dosya adı varsa extension'sız hali
        var fileName = System.IO.Path.GetFileNameWithoutExtension(pathOrName);
        return fileName;
    }

    private void StopTrackingGame()
    {
        if (_currentGameId != 0)
        {
            _monitor.StopTracking(_currentGameId);
            _currentGameId = 0;
        }
        // Overlay'i gizle ama timer'ı durdurmayalım (boş snapshot gösterilsin)
        // IsVisible = false; // overlay ayarı true olduğu sürece göstermeye devam et
    }

    /// <summary>Overlay visible mi?</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible != value)
            {
                _isVisible = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Ölçek faktörü (0.75, 1.0, 1.25).</summary>
    public double Scale
    {
        get => _scale;
        set { _scale = value; OnPropertyChanged(); }
    }

    /// <summary>Şeffaflık (0.40 - 1.0).</summary>
    public double Opacity
    {
        get => _opacity;
        set { _opacity = value; OnPropertyChanged(); }
    }

    /// <summary>Konum: TopLeft, TopRight, BottomLeft, BottomRight.</summary>
    public string Position
    {
        get => _position;
        set { _position = value; OnPropertyChanged(); }
    }

    /// <summary>Son performans fotoğrafı (takip edilen oyun için; yoksa boş snapshot).</summary>
    public GamePerformanceSnapshot Latest =>
        _currentGameId != 0 ? _monitor.GetLatest(_currentGameId) ?? new GamePerformanceSnapshot() : new GamePerformanceSnapshot();

    public void Dispose()
    {
        _playtimeTracker.RunningChanged -= OnRunningChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _refreshTimer.Stop();
        if (_currentGameId != 0)
        {
            _monitor.StopTracking(_currentGameId);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
