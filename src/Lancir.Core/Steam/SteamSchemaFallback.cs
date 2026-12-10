using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lancir.Core.Steam;

/// <summary>
/// Steam'in anahtarsız resmi listesi (IPlayerService/GetGameAchievements) boş döndüğünde ya da başarısız olduğunda kullanılan
/// yedek başarım kaynakları: önce Steam Community'nin başarım sayfası (yerelleştirilmiş ad, simge, gizli bilgisi, API adı), sonra
/// SteamHunters (API adı, İngilizce ad/açıklama, oran; simge ve gizli bilgisi yok). Yalnızca ayrıştırma burada; ağ isteği istemcide.
/// </summary>
public static class SteamSchemaFallback
{
    public static string CommunityUrl(int appId, string language) =>
        $"https://steamcommunity.com/achievements/{appId}?l={Uri.EscapeDataString(language)}";

    public static string SteamHuntersUrl(int appId) => $"https://steamhunters.com/api/apps/{appId}/achievements";

    private static string IconUrl(int appId, string? file) => string.IsNullOrWhiteSpace(file)
        ? ""
        : file.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? file
            : $"https://cdn.fastly.steamstatic.com/steamcommunity/public/images/apps/{appId}/{file}";

    private static readonly Regex SsrScript = new(
        @"<script[^>]*id=""valve-ssr-data""[^>]*>(?<json>.*?)</script>", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// Community başarım sayfasındaki gömülü veri: &lt;script id="valve-ssr-data"&gt; → renderContext.queryData (JSON metni) → queries
    /// içinde queryKey[0]="achievements" olan sorgular: schema_v2 (groups[].achievements[]) ve globalpercentages (percentages).
    /// Sayfa biçimi değişirse boş döner.
    /// </summary>
    public static IReadOnlyList<SteamAchievement> ParseCommunityPage(string html, int appId)
    {
        var match = SsrScript.Match(html);
        if (!match.Success)
        {
            return [];
        }

        try
        {
            using var page = JsonDocument.Parse(match.Groups["json"].Value);
            if (!page.RootElement.TryGetProperty("renderContext", out var context)
                || !context.TryGetProperty("queryData", out var queryData) || queryData.ValueKind != JsonValueKind.String)
            {
                return [];
            }

            using var data = JsonDocument.Parse(queryData.GetString()!);
            if (!data.RootElement.TryGetProperty("queries", out var queries) || queries.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            // Şema ve oranlar ayrı sorgularda: ["achievements", appid, "schema_v2"] → {groups} ve
            // ["achievements", appid, "globalpercentages"] → {percentages}.
            JsonElement? schemaPayload = null;
            var percentages = new Dictionary<long, double>();
            foreach (var query in queries.EnumerateArray())
            {
                if (!IsAchievementsQuery(query) || !query.TryGetProperty("state", out var state)
                    || !state.TryGetProperty("data", out var payload) || payload.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (payload.TryGetProperty("groups", out _))
                {
                    schemaPayload = payload.Clone();
                }

                foreach (var (k, v) in ReadCommunityPercentages(payload))
                {
                    percentages[k] = v;
                }
            }

            return schemaPayload is { } schema ? ReadCommunitySchema(schema, appId, percentages) : [];
        }
        catch (JsonException)
        {
        }

        return [];
    }

    private static bool IsAchievementsQuery(JsonElement query) =>
        query.TryGetProperty("queryKey", out var key) && key.ValueKind == JsonValueKind.Array
        && key.GetArrayLength() > 0 && key[0].ValueKind == JsonValueKind.String
        && key[0].GetString() == "achievements";

    /// <summary>globalpercentages.percentages: internal_key → oran (nesne ya da {internal_key, percent} listesi).</summary>
    private static Dictionary<long, double> ReadCommunityPercentages(JsonElement payload)
    {
        var result = new Dictionary<long, double>();
        if (!payload.TryGetProperty("percentages", out var list))
        {
            return result;
        }

        static double? Num(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Number when e.TryGetDouble(out var d) => Math.Round(d, 1), // float gürültüsü (36.0999…) atılır
            JsonValueKind.String when double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => Math.Round(d, 1),
            _ => null,
        };

        if (list.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in list.EnumerateObject())
            {
                if (long.TryParse(p.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var k) && Num(p.Value) is { } v)
                {
                    result[k] = v;
                }
            }
        }
        else if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in list.EnumerateArray())
            {
                if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("internal_key", out var k) && k.TryGetInt64(out var key))
                {
                    var v = p.TryGetProperty("percent", out var pe) ? Num(pe) : p.TryGetProperty("percentage", out var pg) ? Num(pg) : null;
                    if (v is { } value)
                    {
                        result[key] = value;
                    }
                }
            }
        }

        return result;
    }

    private static List<SteamAchievement> ReadCommunitySchema(JsonElement payload, int appId, Dictionary<long, double> percentages)
    {
        var items = new List<SteamAchievement>();
        if (!payload.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array)
        {
            return items;
        }

        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        foreach (var group in groups.EnumerateArray())
        {
            if (!group.TryGetProperty("achievements", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var a in list.EnumerateArray())
            {
                var api = Str(a, "api_name");
                if (api.Length == 0)
                {
                    continue;
                }

                double? percent = a.TryGetProperty("internal_key", out var k) && k.TryGetInt64(out var key)
                    && percentages.TryGetValue(key, out var p) ? p : null;
                var name = Str(a, "name");
                items.Add(new SteamAchievement(
                    api,
                    name.Length == 0 ? api : name,
                    Str(a, "description"),
                    IconUrl(appId, Str(a, "icon_achieved")) is { Length: > 0 } icon ? icon : null,
                    IconUrl(appId, Str(a, "icon_unachieved")) is { Length: > 0 } gray ? gray : null,
                    a.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True,
                    false,
                    null,
                    percent));
            }
        }

        return items.OrderByDescending(i => i.GlobalPercent ?? -1).ToList();
    }

    /// <summary>SteamHunters: [{ "apiName", "name", "description", "steamPercentage" | "estimatedSteamPercentage" }]. Simge ve gizli bilgisi yok.</summary>
    public static IReadOnlyList<SteamAchievement> ParseSteamHunters(string json)
    {
        var items = new List<SteamAchievement>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return items;
            }

            foreach (var a in doc.RootElement.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty("apiName", out var api)
                    || api.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(api.GetString()))
                {
                    continue;
                }

                double? Percent(string name) =>
                    a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

                var name = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                var desc = a.TryGetProperty("description", out var d2) && d2.ValueKind == JsonValueKind.String ? d2.GetString() : null;
                items.Add(new SteamAchievement(
                    api.GetString()!, string.IsNullOrWhiteSpace(name) ? api.GetString()! : name, desc ?? "",
                    null, null, false, false, null, Percent("steamPercentage") ?? Percent("estimatedSteamPercentage")));
            }
        }
        catch (JsonException)
        {
        }

        return items.OrderByDescending(i => i.GlobalPercent ?? -1).ToList();
    }

    /// <summary>Oranı olmayan kayıtlara SteamHunters'taki oranı ekler (ad eşleşmesi API adıyla).</summary>
    public static IReadOnlyList<SteamAchievement> FillPercentages(
        IReadOnlyList<SteamAchievement> items, IReadOnlyList<SteamAchievement> hunters)
    {
        var map = hunters.Where(h => h.GlobalPercent is not null)
            .GroupBy(h => h.ApiName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().GlobalPercent, StringComparer.OrdinalIgnoreCase);
        return items.Select(a => a.GlobalPercent is null && map.TryGetValue(a.ApiName, out var p) ? a with { GlobalPercent = p } : a).ToList();
    }
}
