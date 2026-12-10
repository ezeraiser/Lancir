using Lancir.Core.Data;
using Lancir.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lancir.Core.Services;

/// <summary>
/// Performans fotoğraflarını veritabanına kaydeder.
/// PlaytimeTracker'ın oyun oturumu başlangıcı/bitişiyle birlikte
/// kayıtları başlatıp durdurur.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class GamePerformanceService : IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PerformanceMonitor _monitor;
    private readonly Dictionary<int, CancellationTokenSource> _recorders = [];
    private readonly object _lock = new();

    public GamePerformanceService(IServiceScopeFactory scopeFactory, PerformanceMonitor monitor)
    {
        _scopeFactory = scopeFactory;
        _monitor = monitor;
    }

    /// <summary>Bir oyun için veritabanına performans kaydı başlatır.</summary>
    public void StartRecording(int gameId)
    {
        lock (_lock)
        {
            if (_recorders.ContainsKey(gameId))
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _recorders[gameId] = cts;

            _ = Task.Run(async () =>
            {
                try
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);

                        var snapshot = _monitor.GetLatest(gameId);
                        if (snapshot is null)
                        {
                            continue;
                        }

                        using var scope = _scopeFactory.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
                        db.GamePerformanceSnapshots.Add(snapshot);
                        await db.SaveChangesAsync(cts.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Normal kapanış
                }
                catch
                {
                    // Veritabanı hatası yutulur; sonraki tur tekrar denenir.
                }
            }, cts.Token);
        }
    }

    /// <summary>Bir oyun için veritabanına performans kaydını durdurur.</summary>
    public void StopRecording(int gameId)
    {
        lock (_lock)
        {
            if (!_recorders.TryGetValue(gameId, out var cts))
            {
                return;
            }

            _recorders.Remove(gameId);
            cts.Cancel();
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var (_, cts) in _recorders)
            {
                cts.Cancel();
                cts.Dispose();
            }

            _recorders.Clear();
        }
    }
}
