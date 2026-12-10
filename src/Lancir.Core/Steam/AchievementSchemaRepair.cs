using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lancir.Core.Steam;

/// <summary>Başarım şeması onarımının durumu.</summary>
public enum SchemaStatus
{
    /// <summary>Oyun klasöründe steam_settings yok: Goldberg/GSE katmanı kullanılmıyor ya da henüz kurulmamış; onarılacak bir şey yok.</summary>
    NoSettingsDir,

    /// <summary>steam_settings var ama achievements.json yok: katman başarımları kaydedemez.</summary>
    Missing,

    /// <summary>achievements.json var ama Steam listesindeki bazı başarımlar eksik.</summary>
    Partial,

    /// <summary>Şema tam.</summary>
    Complete,

    /// <summary>achievements.json okunamadı (bozuk ya da beklenmeyen biçim); dokunulmaz.</summary>
    Unreadable,
}

/// <summary>Onarım planı: hangi dosya, kaç başarım eksik.</summary>
public sealed record SchemaPlan(SchemaStatus Status, string? SettingsDir, string? SchemaPath, int Total, int Missing);

/// <summary>Onarım sonucu: yazılan dosya, eklenen sayısı ve (varsa) özgün dosyanın yedeği.</summary>
public sealed record SchemaRepairResult(string Path, int Added, string? BackupPath);

/// <summary>
/// Goldberg/GSE'nin kullandığı steam_settings\achievements.json şemasını Steam'in herkese açık listesinden üretir. Katmanın
/// başarımı kaydedebilmesi için bu şema gerekir; yoksa açılan başarım hiç yazılmaz. Dosya yalnızca kullanıcı onaylayınca yazılır;
/// var olan dosya önce yedeklenir ve yalnızca eksik başarımlar eklenir (mevcut girdilere dokunulmaz). Simgeler indirilmez.
/// </summary>
public static class AchievementSchemaRepair
{
    public const string FileName = "achievements.json";
    public const string BackupSuffix = ".lancir-yedek";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Oyun klasörünün durumunu inceler; hiçbir şey yazmaz.</summary>
    public static SchemaPlan Inspect(string? installDir, string? exePath, IReadOnlyList<SteamAchievement> items) =>
        InspectDir(LocalAchievements.SettingsDir(installDir, exePath), items);

    public static SchemaPlan InspectDir(string? settingsDir, IReadOnlyList<SteamAchievement> items)
    {
        if (settingsDir is null)
        {
            return new(SchemaStatus.NoSettingsDir, null, null, items.Count, 0);
        }

        var path = Path.Combine(settingsDir, FileName);
        if (!File.Exists(path))
        {
            return new(SchemaStatus.Missing, settingsDir, path, items.Count, items.Count);
        }

        if (ReadExisting(path) is not { } existing)
        {
            return new(SchemaStatus.Unreadable, settingsDir, path, items.Count, 0);
        }

        var have = Names(existing);
        var missing = items.Count(a => !have.Contains(a.ApiName));
        return new(missing == 0 ? SchemaStatus.Complete : SchemaStatus.Partial, settingsDir, path, items.Count, missing);
    }

    /// <summary>Şemayı yazar. Yalnızca <see cref="SchemaStatus.Missing"/> ve <see cref="SchemaStatus.Partial"/> durumunda çalışır, aksi halde null.</summary>
    public static SchemaRepairResult? Apply(SchemaPlan plan, IReadOnlyList<SteamAchievement> items)
    {
        if (plan.Status is not (SchemaStatus.Missing or SchemaStatus.Partial) || plan.SchemaPath is null || items.Count == 0)
        {
            return null;
        }

        var array = plan.Status == SchemaStatus.Partial ? ReadExisting(plan.SchemaPath) : new JsonArray();
        if (array is null)
        {
            return null;
        }

        string? backup = null;
        if (File.Exists(plan.SchemaPath))
        {
            backup = plan.SchemaPath + BackupSuffix;
            if (File.Exists(backup))
            {
                backup = plan.SchemaPath + BackupSuffix + DateTime.Now.ToString("-yyyyMMdd-HHmmss");
            }

            File.Copy(plan.SchemaPath, backup);
        }

        var have = Names(array);
        var added = 0;
        foreach (var a in items)
        {
            if (!have.Add(a.ApiName))
            {
                continue;
            }

            array.Add(new JsonObject
            {
                ["name"] = a.ApiName,
                ["displayName"] = a.Name,
                ["description"] = a.Description ?? "",
                ["hidden"] = a.Hidden ? "1" : "0",
                ["icon"] = "",
                ["icongray"] = "",
            });
            added++;
        }

        // UTF-8 (BOM'suz): katmanlar BOM'lu JSON'u bazen okuyamaz.
        File.WriteAllText(plan.SchemaPath, array.ToJsonString(WriteOptions), new System.Text.UTF8Encoding(false));
        return new(plan.SchemaPath, added, backup);
    }

    private static HashSet<string> Names(JsonArray array)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in array)
        {
            if (node is JsonObject o && o["name"]?.GetValue<string>() is { Length: > 0 } name)
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static JsonArray? ReadExisting(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonArray;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}
