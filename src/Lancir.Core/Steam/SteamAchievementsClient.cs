using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Lancir.Core.Steam;

/// <summary>One achievement of a game: its texts and icons, whether the player has it, and how rare it is.</summary>
public sealed record SteamAchievement(
    string ApiName,
    string Name,
    string Description,
    string? IconUrl,
    string? IconGrayUrl,
    bool Hidden,
    bool Achieved,
    DateTime? UnlockedUtc,
    double? GlobalPercent,
    double? Progress = null,
    double? MaxProgress = null,
    bool IsManual = false);

public enum AchievementsStatus
{
    Ok,

    /// <summary>The game has no achievements (Steam answers "no stats").</summary>
    NoAchievements,

    /// <summary>The profile or its "Game details" are not public.</summary>
    Private,

    InvalidKey,

    ProfileNotFound,

    /// <summary>No Steam profile / API key is set in Settings.</summary>
    NotConfigured,

    /// <summary>The game has no Steam app id.</summary>
    NoSteamId,

    /// <summary>Network or unexpected error.</summary>
    Failed,
}

/// <summary>What the details card shows: the achievements (maybe from the local cache) and why there are none.</summary>
public sealed record AchievementsView(
    AchievementsStatus Status,
    IReadOnlyList<SteamAchievement> Items,
    DateTime? FetchedUtc,
    bool FromCache)
{
    public static AchievementsView Empty(AchievementsStatus status) => new(status, [], null, false);

    /// <summary>Listenin ait olduğu Steam App ID'si (oyunun kendi kimliği ya da oyun klasöründen bulunan); 0 bilinmiyor.</summary>
    public int AppId { get; init; }
}

public interface ISteamAchievementsClient
{
    /// <summary>Fetches a player's achievements for one game, with texts, icons and global rarity.</summary>
    Task<AchievementsView> GetAchievementsAsync(
        string apiKey, string steamId, int appId, string language, CancellationToken cancellationToken = default);

    /// <summary>Anahtarsız ve hesapsız: oyunun herkese açık başarım listesi (hepsi kilitli) ve küresel oranları.</summary>
    Task<AchievementsView> GetPublicAchievementsAsync(int appId, string language, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads achievements through the official Web API: GetPlayerAchievements (what the player has),
/// GetSchemaForGame (texts, icons, hidden flag) and GetGlobalAchievementPercentagesForApp (rarity, no key).
/// The key is only sent to api.steampowered.com and never logged.
/// </summary>
public sealed class SteamAchievementsClient : ISteamAchievementsClient
{
    private const string ApiBase = "https://api.steampowered.com/";

    private readonly HttpClient _httpClient;

    public SteamAchievementsClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Lancir/1.0");
        }
    }

    public async Task<AchievementsView> GetAchievementsAsync(
        string apiKey, string steamId, int appId, string language, CancellationToken cancellationToken = default)
    {
        try
        {
            var key = Uri.EscapeDataString(apiKey);
            var lang = Uri.EscapeDataString(language);

            using var playerResponse = await _httpClient.GetAsync(
                $"{ApiBase}ISteamUserStats/GetPlayerAchievements/v1/?key={key}&steamid={Uri.EscapeDataString(steamId)}&appid={appId}&l={lang}",
                cancellationToken);
            var playerBody = await playerResponse.Content.ReadAsStringAsync(cancellationToken);

            // A game the account does not have answers "no stats": its achievements are still shown, all locked (the list and the
            // rarity do not depend on owning the game; this is also how a game from another store matched to a Steam id looks).
            var failure = ClassifyPlayerResponse(playerResponse.StatusCode, playerBody);
            // Steam also answers "Profile is not public" for a game that is not in the account, so that one is treated the same way
            // (a profile that really is private is reported by the Steam import in Settings).
            if (failure is { } status && status is not (AchievementsStatus.NoAchievements or AchievementsStatus.Private))
            {
                return AchievementsView.Empty(status);
            }

            var player = failure is null ? ParsePlayerAchievements(playerBody) : [];

            // Texts/icons and rarity are decoration when the player has the list: if either request fails the achievements are still shown.
            var schemaTask = FetchOrNullAsync(
                $"{ApiBase}ISteamUserStats/GetSchemaForGame/v2/?key={key}&appid={appId}&l={lang}", cancellationToken);
            var percentTask = FetchOrNullAsync(
                $"{ApiBase}ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appId}&format=json", cancellationToken);
            await Task.WhenAll(schemaTask, percentTask);

            var schema = await schemaTask is { } schemaJson
                ? ParseSchema(schemaJson)
                : new Dictionary<string, SchemaAchievement>();
            var percentages = await percentTask is { } percentJson
                ? ParseGlobalPercentages(percentJson)
                : new Dictionary<string, double>();

            if (player.Count == 0)
            {
                player = schema.Keys.Select(name => new PlayerAchievement(name, false, null, "", "")).ToList();
                if (player.Count == 0)
                {
                    return AchievementsView.Empty(AchievementsStatus.NoAchievements);
                }
            }

            return new AchievementsView(AchievementsStatus.Ok, Merge(player, schema, percentages), DateTime.UtcNow, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return AchievementsView.Empty(AchievementsStatus.Failed);
        }
    }

    /// <summary>Gizli başarımların boş açıklamalarını herkese açık listedeki gerçek metinle doldurur.</summary>
    public static IReadOnlyList<SteamAchievement> FillHiddenDescriptions(
        IReadOnlyList<SteamAchievement> items, IReadOnlyList<SteamAchievement> open)
    {
        var texts = open.Where(a => !string.IsNullOrWhiteSpace(a.Description))
            .GroupBy(a => a.ApiName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Description, StringComparer.OrdinalIgnoreCase);
        return items.Select(a => string.IsNullOrWhiteSpace(a.Description) && texts.TryGetValue(a.ApiName, out var d)
            ? a with { Description = d } : a).ToList();
    }

    /// <summary>
    /// Anahtarsız liste: önce Steam'in resmi listesi (IPlayerService); boş ya da başarısızsa Steam Community'nin başarım sayfası,
    /// o da olmazsa SteamHunters. Oranı eksik kalanlar SteamHunters'tan tamamlanır.
    /// </summary>
    public async Task<AchievementsView> GetPublicAchievementsAsync(int appId, string language, CancellationToken cancellationToken = default)
    {
        try
        {
            var lang = Uri.EscapeDataString(language);
            var listTask = FetchOrNullAsync($"{ApiBase}IPlayerService/GetGameAchievements/v1/?appid={appId}&language={lang}", cancellationToken);
            var percentTask = FetchOrNullAsync(
                $"{ApiBase}ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appId}&format=json", cancellationToken);
            await Task.WhenAll(listTask, percentTask);

            var percentages = await percentTask is { } percentJson
                ? ParseGlobalPercentages(percentJson)
                : new Dictionary<string, double>();
            var listJson = await listTask;
            IReadOnlyList<SteamAchievement> items = listJson is not null
                ? ParsePublicAchievements(listJson, appId, percentages)
                : [];
            var reached = listJson is not null; // hiç yanıt gelmediyse (internet yok) "başarım yok" değil "başarısız" denir

            string? hunters = null;
            if (items.Count == 0)
            {
                // Yedek 1: Community sayfası (yerelleştirilmiş ad, simge, gizli bilgisi).
                if (await FetchOrNullAsync(SteamSchemaFallback.CommunityUrl(appId, language), cancellationToken) is { } html)
                {
                    reached = true;
                    items = SteamSchemaFallback.ParseCommunityPage(html, appId);
                }

                // Yedek 2: SteamHunters (İngilizce metin, simge yok).
                if (items.Count == 0 && await FetchOrNullAsync(SteamSchemaFallback.SteamHuntersUrl(appId), cancellationToken) is { } json)
                {
                    reached = true;
                    hunters = json;
                    items = SteamSchemaFallback.ParseSteamHunters(json);
                }
            }

            if (items.Count > 0 && items.All(a => a.GlobalPercent is null))
            {
                hunters ??= await FetchOrNullAsync(SteamSchemaFallback.SteamHuntersUrl(appId), cancellationToken);
                if (hunters is not null)
                {
                    items = SteamSchemaFallback.FillPercentages(items, SteamSchemaFallback.ParseSteamHunters(hunters));
                }
            }

            return items.Count == 0
                ? AchievementsView.Empty(reached ? AchievementsStatus.NoAchievements : AchievementsStatus.Failed)
                : new AchievementsView(AchievementsStatus.Ok, items, DateTime.UtcNow, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return AchievementsView.Empty(AchievementsStatus.Failed);
        }
    }

    /// <summary>IPlayerService/GetGameAchievements yanıtı: internal_name, localized_name, localized_desc, icon, icon_gray, hidden.</summary>
    public static IReadOnlyList<SteamAchievement> ParsePublicAchievements(
        string json, int appId, IReadOnlyDictionary<string, double> percentages)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("response", out var response)
            || !response.TryGetProperty("achievements", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        string? Icon(string? file) => string.IsNullOrWhiteSpace(file)
            ? null
            : file.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? file
                : $"https://cdn.fastly.steamstatic.com/steamcommunity/public/images/apps/{appId}/{file}";

        var items = new List<SteamAchievement>();
        foreach (var a in list.EnumerateArray())
        {
            var api = GetString(a, "internal_name");
            if (string.IsNullOrWhiteSpace(api))
            {
                continue;
            }

            double? percent = percentages.TryGetValue(api, out var p) ? p
                : GetString(a, "player_percent_unlocked") is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var q) ? q
                : null;
            var hidden = a.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True;
            var name = GetString(a, "localized_name");
            items.Add(new SteamAchievement(
                api,
                string.IsNullOrWhiteSpace(name) ? api : name,
                GetString(a, "localized_desc") ?? "",
                Icon(GetString(a, "icon")),
                Icon(GetString(a, "icon_gray")),
                hidden,
                false,
                null,
                percent));
        }

        return items.OrderByDescending(i => i.GlobalPercent ?? -1).ToList();
    }

    private async Task<string?> FetchOrNullAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.GetStringAsync(url, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Maps a GetPlayerAchievements answer to a failure, or null when it carries achievements. Steam uses 403 both for a
    /// private profile (body says so) and for a bad key, and 400 / "no stats" for a game without achievements.
    /// </summary>
    public static AchievementsStatus? ClassifyPlayerResponse(HttpStatusCode code, string body)
    {
        var lower = body.ToLowerInvariant();
        if (lower.Contains("not public"))
        {
            return AchievementsStatus.Private;
        }

        if (lower.Contains("no stats"))
        {
            return AchievementsStatus.NoAchievements;
        }

        return code switch
        {
            HttpStatusCode.OK => null,
            HttpStatusCode.BadRequest => AchievementsStatus.NoAchievements,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AchievementsStatus.InvalidKey,
            _ => AchievementsStatus.Failed,
        };
    }

    public sealed record PlayerAchievement(string ApiName, bool Achieved, DateTime? UnlockedUtc, string Name, string Description);

    public sealed record SchemaAchievement(string DisplayName, string Description, string? Icon, string? IconGray, bool Hidden);

    public static IReadOnlyList<PlayerAchievement> ParsePlayerAchievements(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new List<PlayerAchievement>();
        if (!document.RootElement.TryGetProperty("playerstats", out var stats) ||
            !stats.TryGetProperty("achievements", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in list.EnumerateArray())
        {
            var apiName = GetString(item, "apiname");
            if (string.IsNullOrEmpty(apiName))
            {
                continue;
            }

            var achieved = item.TryGetProperty("achieved", out var a) && a.TryGetInt32(out var flag) && flag != 0;
            DateTime? unlocked = achieved && item.TryGetProperty("unlocktime", out var u) && u.TryGetInt64(out var t) && t > 0
                ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime
                : null;
            result.Add(new PlayerAchievement(apiName, achieved, unlocked, GetString(item, "name") ?? "", GetString(item, "description") ?? ""));
        }

        return result;
    }

    public static IReadOnlyDictionary<string, SchemaAchievement> ParseSchema(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new Dictionary<string, SchemaAchievement>();
        if (!document.RootElement.TryGetProperty("game", out var game) ||
            !game.TryGetProperty("availableGameStats", out var stats) ||
            !stats.TryGetProperty("achievements", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in list.EnumerateArray())
        {
            var name = GetString(item, "name");
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var hidden = item.TryGetProperty("hidden", out var h) && h.TryGetInt32(out var flag) && flag != 0;
            result[name] = new SchemaAchievement(
                GetString(item, "displayName") ?? "", GetString(item, "description") ?? "",
                GetString(item, "icon"), GetString(item, "icongray"), hidden);
        }

        return result;
    }

    public static IReadOnlyDictionary<string, double> ParseGlobalPercentages(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new Dictionary<string, double>();
        if (!document.RootElement.TryGetProperty("achievementpercentages", out var root) ||
            !root.TryGetProperty("achievements", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in list.EnumerateArray())
        {
            var name = GetString(item, "name");
            if (string.IsNullOrEmpty(name) || !item.TryGetProperty("percent", out var p))
            {
                continue;
            }

            // Steam sends the percentage as a number in some versions and as text in others.
            var ok = p.ValueKind == JsonValueKind.Number
                ? p.TryGetDouble(out var number)
                : double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            if (ok)
            {
                result[name] = number;
            }
        }

        return result;
    }

    /// <summary>
    /// Joins the three answers. The player's texts win when present (they are in the requested language), the schema fills
    /// in icons and hidden flags. Unlocked ones come first, newest first; then the rest, most common first.
    /// </summary>
    public static IReadOnlyList<SteamAchievement> Merge(
        IReadOnlyList<PlayerAchievement> player,
        IReadOnlyDictionary<string, SchemaAchievement> schema,
        IReadOnlyDictionary<string, double> percentages)
    {
        var items = player.Select(p =>
        {
            schema.TryGetValue(p.ApiName, out var s);
            var name = !string.IsNullOrWhiteSpace(p.Name) ? p.Name : s?.DisplayName;
            var description = !string.IsNullOrWhiteSpace(p.Description) ? p.Description : s?.Description;
            return new SteamAchievement(
                p.ApiName,
                string.IsNullOrWhiteSpace(name) ? p.ApiName : name,
                description ?? "",
                s?.Icon,
                s?.IconGray,
                s?.Hidden ?? false,
                p.Achieved,
                p.UnlockedUtc,
                percentages.TryGetValue(p.ApiName, out var percent) ? percent : null);
        });

        return items
            .OrderByDescending(a => a.Achieved)
            .ThenByDescending(a => a.UnlockedUtc ?? DateTime.MinValue)
            .ThenByDescending(a => a.GlobalPercent ?? -1)
            .ToList();
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
