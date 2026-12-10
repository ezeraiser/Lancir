using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;
using Lancir.Core.Models;

namespace Lancir.Core.Services;

/// <summary>
/// Bir oyun sürecinin CPU, RAM, GPU ve FPS verilerini periyodik olarak ölçer.
/// Oyun çalışırken PlaytimeTracker tarafından başlatılıp durdurulur.
/// Ölçümler 1 saniyede bir yapılır; en son snapshot her zaman erişilebilir durumda kalır.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PerformanceMonitor : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<int, ProcessTracker> _trackers = [];
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;

    /// <summary>Şu anda izlenen oyunların performans fotoğrafları (gameId -> son snapshot).</summary>
    public IReadOnlyDictionary<int, GamePerformanceSnapshot> LatestSnapshots
    {
        get
        {
            lock (_lock)
            {
                var result = new Dictionary<int, GamePerformanceSnapshot>(_trackers.Count);
                foreach (var (id, tracker) in _trackers)
                {
                    result[id] = tracker.Latest;
                }

                return result;
            }
        }
    }

    /// <summary>Belirli bir oyunun son performans fotoğrafı; yoksa null.</summary>
    public GamePerformanceSnapshot? GetLatest(int gameId)
    {
        lock (_lock)
        {
            return _trackers.TryGetValue(gameId, out var tracker) ? tracker.Latest : null;
        }
    }

    /// <summary>Bir oyun için performans izlemeyi başlatır. processName null veya boşsa
    /// sadece tracker oluşturulur ancak işlem izlenmez (oyun çalışmadığında overlay açık kalır).</summary>
    public void StartTracking(int gameId, string? processName)
    {
        lock (_lock)
        {
            if (_trackers.ContainsKey(gameId))
            {
                return; // zaten izleniyor
            }

            var tracker = new ProcessTracker(gameId, processName);
            _trackers[gameId] = tracker;
        }

        EnsurePolling();
    }

    /// <summary>Bir oyun için performans izlemeyi durdurur ve son snapshot'ı döndürür.</summary>
    public GamePerformanceSnapshot? StopTracking(int gameId)
    {
        lock (_lock)
        {
            if (!_trackers.TryGetValue(gameId, out var tracker))
            {
                return null;
            }

            _trackers.Remove(gameId);
            return tracker.Latest;
        }
    }

    private void EnsurePolling()
    {
        if (_pollTask is not null && !_pollTask.IsCompleted)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(async () =>
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(PollInterval, _cts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                PollAll();
            }
        }, _cts.Token);
    }

    private void PollAll()
    {
        List<ProcessTracker> copy;
        lock (_lock)
        {
            copy = [.. _trackers.Values];
        }

        foreach (var tracker in copy)
        {
            try
            {
                tracker.Poll();
            }
            catch
            {
                // İşlem kapanmış olabilir; geçici hatalar yutulur, sonraki poll tekrar dener.
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try
        {
            _pollTask?.Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // ignore
        }

        _cts?.Dispose();
        lock (_lock)
        {
            foreach (var tracker in _trackers.Values)
            {
                tracker.Dispose();
            }

            _trackers.Clear();
        }
    }

    // ---- tek bir işlemi izleyen yardımcı sınıf ----

    private sealed class ProcessTracker : IDisposable
    {
        private readonly int _gameId;
        private readonly Process? _process;
        private TimeSpan _lastTotalProcessorTime;
        private DateTime _lastPollTime;
        private bool _firstPoll = true;

        public GamePerformanceSnapshot Latest { get; private set; } = new();

        public ProcessTracker(int gameId, string? processName)
        {
            _gameId = gameId;

            // İşlem adı yoksa (oyun çalışmadığında) process'i aramayın, tracker boş kalır.
            if (!string.IsNullOrEmpty(processName))
            {
                // İlk uygun eşleşen süreci bul (açık olan oyun exe'si).
                _process = Process.GetProcessesByName(processName)
                    .FirstOrDefault(p => !p.HasExited);
            }

            if (_process is not null)
            {
                try
                {
                    _lastTotalProcessorTime = _process.TotalProcessorTime;
                    _lastPollTime = DateTime.UtcNow;
                }
                catch
                {
                    _process = null;
                }
            }
        }

        public void Poll()
        {
            if (_process is null || _process.HasExited)
            {
                return;
            }

            _process.Refresh();

            var now = DateTime.UtcNow;
            var ramBytes = _process.WorkingSet64;

            double cpuPercent = 0;
            if (!_firstPoll)
            {
                // Delta yöntemiyle CPU yüzdesi: işlemcinin harcadığı zaman / geçen süre.
                var elapsed = (now - _lastPollTime).TotalMilliseconds;
                if (elapsed > 0)
                {
                    var deltaTicks = (_process.TotalProcessorTime - _lastTotalProcessorTime).TotalMilliseconds;
                    cpuPercent = (deltaTicks / elapsed) * 100.0;
                    if (cpuPercent < 0) cpuPercent = 0;
                    if (cpuPercent > 100) cpuPercent = 100; // çoklu çekirdeklerde 100+'e çıkabilir
                }
            }

            _firstPoll = false;
            _lastTotalProcessorTime = _process.TotalProcessorTime;
            _lastPollTime = now;

            // GPU ve FPS WMI / Desktop Duplication API ile doldurulmaya çalışılır; başarısız olursa null kalır.
            Latest = new GamePerformanceSnapshot
            {
                GameId = _gameId,
                RecordedAtUtc = now,
                CpuPercent = cpuPercent,
                CpuTemperatureCelsius = GetCpuTemperatureCelsius(),
                RamBytes = ramBytes,
                GpuPercent = GetGpuPercent(),
                GpuTemperatureCelsius = GetGpuTemperatureCelsius(),
                FramesPerSecond = null, // Desktop Duplication API gerektirir; ileride eklenecek
            };
        }

        public void Dispose()
        {
            _process?.Dispose();
        }

        // ---- WMI yardımcı metotlar (sıcaklık ve GPU) ----

        private static double? GetCpuTemperatureCelsius()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM MSAcpi_ThermalZoneTemperature");
                foreach (var obj in searcher.Get())
                {
                    var raw = obj.Properties["CurrentTemperature"]?.Value;
                    if (raw is not null)
                    {
                        // Kelvin'de 10'luk birimler; Celsius'a çevir: (raw / 10) - 273.15
                        var kelvin = Convert.ToDouble(raw) / 10.0;
                        var celsius = kelvin - 273.15;
                        if (celsius > -50 && celsius < 150)
                        {
                            return Math.Round(celsius, 1);
                        }
                    }
                }
            }
            catch
            {
                // WMI erişimi yoksa veya izin yoksa null döner
            }

            return null;
        }

        private static double? GetGpuPercent()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("root\\CIMV2", "SELECT LoadPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
                foreach (var obj in searcher.Get())
                {
                    var val = obj.Properties["LoadPercentage"]?.Value;
                    if (val is not null && double.TryParse(val.ToString(), out var pct))
                    {
                        return Math.Round(pct, 1);
                    }
                }
            }
            catch
            {
                // WMI erişimi yoksa null döner
            }

            return null;
        }

        private static double? GetGpuTemperatureCelsius()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM MSAcpi_ThermalZoneTemperature");
                foreach (var obj in searcher.Get())
                {
                    var raw = obj.Properties["CurrentTemperature"]?.Value;
                    if (raw is not null)
                    {
                        var kelvin = Convert.ToDouble(raw) / 10.0;
                        var celsius = kelvin - 273.15;
                        if (celsius > -50 && celsius < 150)
                        {
                            return Math.Round(celsius, 1);
                        }
                    }
                }
            }
            catch
            {
                // WMI erişimi yoksa null döner
            }

            return null;
        }
    }
}
