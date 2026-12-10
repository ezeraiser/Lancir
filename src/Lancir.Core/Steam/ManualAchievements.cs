using System.Text.Json;
using Lancir.Core.Services;

namespace Lancir.Core.Steam;

/// <summary>
/// Elle işaretlenen başarımlar: oyunun Steam App ID'sine göre bir JSON dosyası (API adı → açılış zamanı). Steam'den ya da yerel
/// dosyadan gelen açılış her zaman önce gelir; elle işaret yalnızca açık olmayanları açık gösterir.
/// </summary>
public static class ManualAchievements
{
    private static readonly object Gate = new();

    private static string PathFor(int appId, string? folder) =>
        Path.Combine(folder ?? Path.Combine(AppPaths.AchievementsFolder, "manual"), $"{appId}.json");

    public static IReadOnlyDictionary<string, DateTime> Load(int appId, string? folder = null)
    {
        lock (Gate)
        {
            try
            {
                var path = PathFor(appId, folder);
                if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(path)) is { } map)
                {
                    return new Dictionary<string, DateTime>(map, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
            }

            return new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>İşareti açar ya da kaldırır; işaret konduysa true döner.</summary>
    public static bool Toggle(int appId, string apiName, string? folder = null)
    {
        lock (Gate)
        {
            var map = new Dictionary<string, DateTime>(Load(appId, folder), StringComparer.OrdinalIgnoreCase);
            var added = !map.Remove(apiName);
            if (added)
            {
                map[apiName] = DateTime.UtcNow;
            }

            try
            {
                var path = PathFor(appId, folder);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (map.Count == 0)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllText(path, JsonSerializer.Serialize(map));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            return added;
        }
    }

    public static IReadOnlyDictionary<string, LocalUnlock> AsStates(int appId, string? folder = null) =>
        Load(appId, folder).ToDictionary(kv => kv.Key, kv => new LocalUnlock(true, kv.Value), StringComparer.OrdinalIgnoreCase);
}
