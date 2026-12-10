using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using Lancir.App.Views;
using Lancir.Core.Services;
using Lancir.Core.Steam;

namespace Lancir.App.Services;

/// <summary>
/// Steam dışı oyunlarda başarımların canlı açılması: Steam API katmanlarının yerel başarım klasörleri izlenir; bir dosya
/// değişince (700 ms bekletilerek) o oyunun durumları yeniden okunur, önceki görüntüyle karşılaştırılır ve yeni açılanlar için
/// köşede bildirim gösterilir. Hiçbir dosyaya yazılmaz.
/// </summary>
public sealed class AchievementWatcher : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(700);

    private readonly SettingsService _settingsService;
    private readonly ISteamAchievementsClient _client;
    private readonly DebugLogService _log;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<int, HashSet<string>> _known = new();
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _pending = new();

    /// <summary>Sayaçlı başarımların bilinen son ilerlemesi (App ID, API adı); ilerleme bildirimi bunun üstüne basar.</summary>
    private readonly ConcurrentDictionary<(int AppId, string Api), double> _progress = new();

    /// <summary>Bir oyunun yerel başarım durumu değişti (App ID). Detay paneli açık oyunu yeniler.</summary>
    public static event Action<int>? Changed;

    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;

    public AchievementWatcher(
        SettingsService settingsService, ISteamAchievementsClient client, DebugLogService log,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        _settingsService = settingsService;
        _client = client;
        _log = log;
        _settingsService.SettingsChanged += () =>
        {
            ConfigureSources();
            Task.Run(Restart);
        };
    }

    /// <summary>Ayardaki kapalı kaynaklar ve özel klasörler okuyucuya bildirilir (izleyici yeniden kurulmadan önce).</summary>
    private void ConfigureSources()
    {
        var settings = _settingsService.Load();
        LocalAchievements.Configure(settings.DisabledAchievementSources, settings.AchievementCustomFolders);
    }

    public void Start()
    {
        ConfigureSources();
        Task.Run(Restart);
    }

    private readonly object _gate = new();

    private void Restart()
    {
        lock (_gate)
        {
            StopWatchers();
            if (!_settingsService.Load().ReadLocalAchievements)
            {
                return;
            }

            // Başlangıç görüntüsü: o an açık olanlar bildirim üretmez.
            foreach (var id in LocalAchievements.KnownAppIds())
            {
                var baseline = LocalAchievements.ReadStates(id);
                _known.TryAdd(id, baseline.Where(kv => kv.Value.Achieved).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase));
                foreach (var (api, s) in baseline)
                {
                    if (s.Progress is { } p)
                    {
                        _progress[(id, api.ToLowerInvariant())] = p;
                    }
                }
            }

            if (Directory.Exists(LocalAchievements.UplaySavesRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(LocalAchievements.UplaySavesRoot))
                {
                    if (int.TryParse(Path.GetFileName(dir), out var uid))
                    {
                        _uplayKnown.TryAdd(uid, LocalAchievements.ReadUplayStatesByName(uid, null, null)
                            .Where(kv => kv.Value.Achieved).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase));
                    }
                }
            }

            foreach (var root in LocalAchievements.Roots())
            {
                try
                {
                    var watcher = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    };
                    watcher.Changed += OnFileEvent;
                    watcher.Created += OnFileEvent;
                    watcher.Renamed += OnFileEvent;
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    _log.Log($"Başarım izleyici başlatılamadı ({root}): {ex.Message}");
                }
            }

            if (_watchers.Count > 0)
            {
                _log.Log($"Başarım izleyici: {_watchers.Count} klasör izleniyor.");
            }
        }
    }

    private static HashSet<string> Unlocked(int appId) =>
        LocalAchievements.ReadStates(appId).Where(kv => kv.Value.Achieved).Select(kv => kv.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (!LocalAchievements.IsStateFile(e.FullPath))
        {
            return;
        }

        // Ubisoft katmanı: klasördeki sayı Ubisoft kimliği; adlar Steam listesiyle eşleştirildiği için açık panel yenilenir
        // (-1: kimliği ne olursa olsun açık oyunu yenile). Bildirim için önceki/yeni durum ad üzerinden karşılaştırılır.
        if (LocalAchievements.IsUplayPath(e.FullPath))
        {
            if (Path.GetFileName(e.FullPath).Equals("achievements.json", StringComparison.OrdinalIgnoreCase)
                && LocalAchievements.AppIdOf(e.FullPath) is { } uplayId)
            {
                Schedule(-uplayId - 1, () => CheckUplayAsync(uplayId, e.FullPath));
            }

            return;
        }

        if (LocalAchievements.AppIdOf(e.FullPath) is not { } appId)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _pending.AddOrUpdate(appId, cts, (_, old) =>
        {
            old.Cancel();
            return cts;
        });
        _ = CheckLaterAsync(appId, cts.Token);
    }

    private readonly ConcurrentDictionary<int, HashSet<string>> _uplayKnown = new();

    private void Schedule(int key, Func<Task> work)
    {
        var cts = new CancellationTokenSource();
        _pending.AddOrUpdate(key, cts, (_, old) =>
        {
            old.Cancel();
            return cts;
        });
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Debounce, cts.Token);
                await work();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _log.Log($"Başarım izleyici hatası: {ex.Message}");
            }
        });
    }

    /// <summary>Ubisoft katmanının achievements.json'u değişti: yeni açılanlar (ad ya da kimlik) bildirilir, açık panel yenilenir.</summary>
    private async Task CheckUplayAsync(int uplayId, string file)
    {
        var states = LocalAchievements.ReadUplayStatesByName(uplayId, null, null);
        var now = states.Where(kv => kv.Value.Achieved).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var first = !_uplayKnown.TryGetValue(uplayId, out var before);
        _uplayKnown[uplayId] = now;
        Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke(-1));
        if (first)
        {
            return; // ilk görüşte hangisinin yeni olduğu bilinemez
        }

        var added = now.Where(n => !before!.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (added.Count == 0)
        {
            return;
        }

        // Oyun: Ubisoft katmanı olan ve kimliği bu olan kütüphane oyunu; Steam kimliği varsa adlar Steam listesine eşlenir
        // (simge, açıklama, oran gelir).
        var game = FindGame(g => LocalAchievements.DetectUplayId(g.FolderPath, g.ExecutablePath) == uplayId);
        _log.Log($"Başarım açıldı (Ubisoft {uplayId}, {game?.DisplayName ?? "?"}): {added.Count} yeni.");
        if (game?.SteamAppId is { } steamId)
        {
            var items = await SteamListAsync(steamId);
            var matched = LocalAchievements.ApplyByName(items,
                    added.ToDictionary(n => n, _ => new LocalUnlock(true, DateTime.UtcNow), StringComparer.OrdinalIgnoreCase))
                .Where(a => a.Achieved).Select(a => a.ApiName).ToList();
            if (matched.Count > 0)
            {
                await AnnounceAsync(steamId, matched, "ubisoft", game.DisplayName);
                return;
            }
        }

        var notify = _settingsService.Load().AchievementNotifications;
        foreach (var name in added)
        {
            AchievementHistory.Add(new AchievementHistoryEntry(DateTime.UtcNow, 0, game?.DisplayName ?? "", name, name, null, "ubisoft"));
            if (notify)
            {
                Application.Current?.Dispatcher.BeginInvoke(() => AchievementToast.Show(name, "", null, null, game?.DisplayName));
            }
        }
    }

    private async Task CheckLaterAsync(int appId, CancellationToken token)
    {
        try
        {
            await Task.Delay(Debounce, token);
            var states = LocalAchievements.ReadStates(appId);
            var now = states.Where(kv => kv.Value.Achieved).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var before = _known.GetOrAdd(appId, _ => []);
            var added = now.Where(n => !before.Contains(n)).ToList();
            _known[appId] = now;
            var progressed = ProgressChanges(appId, states, now);
            if (added.Count == 0)
            {
                if (progressed.Count > 0)
                {
                    Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke(appId));
                    await AnnounceProgressAsync(appId, progressed, GameNameFor(g => g.SteamAppId == appId));
                }

                return;
            }

            _log.Log($"Başarım açıldı: appid={appId}, {added.Count} yeni.");
            Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke(appId));

            await AnnounceAsync(appId, added, "local", GameNameFor(g => g.SteamAppId == appId));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.Log($"Başarım izleyici hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Açılmamış sayaçlı başarımlardan, ilerlemesi ayardaki aralığın (yüzde 10/25/50) yeni bir eşiğini geçenler. Her durumda bilinen
    /// ilerleme güncellenir; açılan başarımlar için ilerleme bildirimi üretilmez.
    /// </summary>
    private List<(string Api, double Current, double Max)> ProgressChanges(
        int appId, IReadOnlyDictionary<string, LocalUnlock> states, HashSet<string> unlocked)
    {
        var step = Math.Clamp(_settingsService.Load().AchievementProgressStep, 5, 50);
        var result = new List<(string, double, double)>();
        foreach (var (api, s) in states)
        {
            if (s.Progress is not { } cur)
            {
                continue;
            }

            var key = (appId, api.ToLowerInvariant());
            _progress.TryGetValue(key, out var old);
            _progress[key] = cur;
            if (unlocked.Contains(api) || s.MaxProgress is not { } max || max <= 0 || cur <= old)
            {
                continue;
            }

            if (Math.Floor(cur / max * 100 / step) > Math.Floor(old / max * 100 / step))
            {
                result.Add((api, cur, max));
            }
        }

        return result;
    }

    private async Task AnnounceProgressAsync(int appId, List<(string Api, double Current, double Max)> items, string game)
    {
        var settings = _settingsService.Load();
        if (!settings.AchievementNotifications || !settings.AchievementProgressNotifications
            || ToastSettings.Effective(settings, appId).MuteProgress)
        {
            return;
        }

        var byName = (await SteamListAsync(appId)).ToDictionary(a => a.ApiName, StringComparer.OrdinalIgnoreCase);
        foreach (var (api, cur, max) in items)
        {
            byName.TryGetValue(api, out var a);
            var title = a?.Name ?? api;
            Application.Current?.Dispatcher.BeginInvoke(() => AchievementToast.ShowProgress(title, a?.IconUrl, game, cur, max, appId));
        }
    }

    /// <summary>Steam listesi: önbellek, yoksa Steam'in herkese açık listesi.</summary>
    private async Task<IReadOnlyList<SteamAchievement>> SteamListAsync(int appId)
    {
        var view = AchievementCache.Load(appId);
        if (view is null || view.Items.Count == 0)
        {
            view = await _client.GetPublicAchievementsAsync(appId, AppLanguage.SteamLanguage);
            if (view.Status == AchievementsStatus.Ok)
            {
                AchievementCache.Save(appId, view);
            }
        }

        return view.Items;
    }

    /// <summary>Yeni açılanlar geçmişe yazılır; ayar açıksa bildirim gösterilir. Ad/simge Steam listesinden.</summary>
    private async Task AnnounceAsync(int appId, IReadOnlyList<string> apiNames, string source, string game)
    {
        var byName = (await SteamListAsync(appId)).ToDictionary(a => a.ApiName, StringComparer.OrdinalIgnoreCase);
        var options = _settingsService.Load();
        var notify = options.AchievementNotifications;
        var shot = options.AchievementScreenshot;
        // Son açılan başarımla birlikte listedeki her şey açıldıysa o bildirim "tamamlandı" olarak gösterilir.
        var allDone = source == "local" && byName.Count > 0
            && LocalAchievements.ReadStates(appId).Count(kv => kv.Value.Achieved && byName.ContainsKey(kv.Key)) >= byName.Count;
        foreach (var api in apiNames)
        {
            byName.TryGetValue(api, out var a);
            var completed = allDone && api == apiNames[^1];
            var title = a?.Name ?? api;
            AchievementHistory.Add(new AchievementHistoryEntry(DateTime.UtcNow, appId, game, api, title, a?.IconUrl, source));
            if (notify || shot)
            {
                var description = a?.Description ?? "";
                var rarity = a?.GlobalPercent;
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    // Ekran görüntüsü bildirim çıkmadan alınır ki kartı içermesin.
                    if (shot)
                    {
                        AchievementScreenshot.Capture(game, title);
                    }

                    if (notify)
                    {
                        AchievementToast.Show(title, description, a?.IconUrl, rarity, game, completed, appId);
                    }
                });
            }
        }
    }

    /// <summary>Kütüphanede koşulu sağlayan ilk oyunun adı (geçmiş kaydı için); bulunamazsa boş.</summary>
    private string GameNameFor(Func<Lancir.Core.Models.LibraryGame, bool> match) => FindGame(match)?.DisplayName ?? "";

    private Lancir.Core.Models.LibraryGame? FindGame(Func<Lancir.Core.Models.LibraryGame, bool> match)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<Lancir.Core.Data.LibraryDbContext>(scope.ServiceProvider);
            return Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Games).AsEnumerable().FirstOrDefault(match);
        }
        catch (Exception ex)
        {
            _log.Log($"Başarım izleyici: oyun bulunamadı: {ex.Message}");
            return null;
        }
    }

    private void StopWatchers()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }

        _watchers.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            StopWatchers();
        }
    }
}
