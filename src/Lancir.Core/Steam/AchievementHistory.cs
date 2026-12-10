using System.Text.Json;
using Lancir.Core.Services;

namespace Lancir.Core.Steam;

/// <summary>Geçmişteki tek kayıt: hangi oyunda hangi başarım ne zaman, nereden (yerel dosya, Ubisoft katmanı, elle) açıldı.</summary>
public sealed record AchievementHistoryEntry(
    DateTime UnlockedUtc, int AppId, string Game, string ApiName, string Name, string? IconUrl, string Source);

/// <summary>
/// Başarım geçmişi: her satırı bir JSON kaydı olan tek bir dosya (achievement-history.jsonl). Yeni kayıt sona eklenir;
/// okuma en yeniden eskiye. Elle kaldırılan işaret geçmişten de silinir.
/// </summary>
public static class AchievementHistory
{
    private static readonly object Gate = new();

    public static string DefaultPath => Path.Combine(AppPaths.AppDataFolder, "achievement-history.jsonl");

    /// <summary>Geçmiş değişti (yeni kayıt ya da silme).</summary>
    public static event Action? Changed;

    public static void Add(AchievementHistoryEntry entry, string? path = null)
    {
        lock (Gate)
        {
            try
            {
                var file = path ?? DefaultPath;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, JsonSerializer.Serialize(entry) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }

        Changed?.Invoke();
    }

    public static void Remove(int appId, string apiName, string source, string? path = null)
    {
        lock (Gate)
        {
            var file = path ?? DefaultPath;
            var kept = ReadAll(file).Where(e => !(e.AppId == appId && e.Source == source
                && e.ApiName.Equals(apiName, StringComparison.OrdinalIgnoreCase))).ToList();
            try
            {
                File.WriteAllLines(file, kept.Select(e => JsonSerializer.Serialize(e)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }

        Changed?.Invoke();
    }

    /// <summary>En yeni <paramref name="count"/> kayıt, en yeniden eskiye.</summary>
    public static IReadOnlyList<AchievementHistoryEntry> Recent(int count, string? path = null)
    {
        lock (Gate)
        {
            return ReadAll(path ?? DefaultPath).OrderByDescending(e => e.UnlockedUtc).Take(count).ToList();
        }
    }

    private static List<AchievementHistoryEntry> ReadAll(string file)
    {
        var list = new List<AchievementHistoryEntry>();
        try
        {
            if (!File.Exists(file))
            {
                return list;
            }

            foreach (var line in File.ReadAllLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<AchievementHistoryEntry>(line) is { } e)
                    {
                        list.Add(e);
                    }
                }
                catch (JsonException)
                {
                    // bozuk satır atlanır
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return list;
    }
}
