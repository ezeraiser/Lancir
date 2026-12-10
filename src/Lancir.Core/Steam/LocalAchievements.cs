using System.Globalization;
using System.Text.Json;

namespace Lancir.Core.Steam;

/// <summary>Yerel bir dosyada kayıtlı tek başarım durumu.</summary>
public sealed record LocalUnlock(bool Achieved, DateTime? UnlockedUtc, double? Progress = null, double? MaxProgress = null);

/// <summary>
/// Steam'de olmayan oyunların başarımları: oyun klasöründeki Steam API katmanının (Goldberg/GSE ve benzerleri) yazdığı
/// yerel başarım dosyaları okunur. Lancir hiçbir oyun klasörüne yazmaz, yalnızca bu dosyaları okur.
/// App ID oyun klasöründeki steam_appid.txt / ayar dosyalarından bulunur; liste ve metinler Steam'in herkese açık şemasından gelir.
/// </summary>
public static class LocalAchievements
{
    private static readonly string[] AppIdFiles =
    [
        "steam_emu.ini", "cream_api.ini", "OnlineFix.ini", "SmartSteamEmu.ini", "ds.ini", "valve.ini",
        "steam_api.ini", "tenoke.ini", "CPY.ini", "ALI213.ini",
    ];

    private static readonly string[] AppIdKeys = ["AppId", "RealAppId", "GameId"];

    /// <summary>Kök klasör ve kök\appid altında bakılacak göreli dosya; <paramref name="Name"/> ayarlardaki kaynak adıdır.</summary>
    private sealed record Place(string Root, string Relative, string Name);

    private static string Env(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private static string PublicDocuments =>
        Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", "Documents");

    public const string UplaySourceName = "Ubisoft (Goldberg UplayEmu)";
    public const string FltSourceName = "FLT";
    public const string RegistrySourceName = "GreenLuma (kayıt defteri)";
    public const string CustomSourceName = "Özel klasör";

    private static volatile HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);
    private static volatile string[] _customRoots = [];

    /// <summary>Ayarlardaki kapatılmış kaynak adları ve kullanıcının eklediği özel klasörler; uygulama açılışında ve ayar değişince çağrılır.</summary>
    public static void Configure(IEnumerable<string>? disabledSources, IEnumerable<string>? customFolders)
    {
        _disabled = new HashSet<string>(disabledSources ?? [], StringComparer.OrdinalIgnoreCase);
        _customRoots = (customFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static bool IsSourceEnabled(string name) => !_disabled.Contains(name);

    /// <summary>Bilinen bütün yerler (kapalı olanlar dahil); algılama listesi için.</summary>
    private static IEnumerable<Place> AllPlaces()
    {
        var appData = Env(Environment.SpecialFolder.ApplicationData);
        var localAppData = Env(Environment.SpecialFolder.LocalApplicationData);
        var programData = Env(Environment.SpecialFolder.CommonApplicationData);
        var documents = Env(Environment.SpecialFolder.MyDocuments);
        var pub = PublicDocuments;

        yield return new(Path.Combine(appData, "GSE Saves"), "achievements.json", "GSE / Goldberg");
        yield return new(Path.Combine(appData, "Goldberg SteamEmu Saves"), "achievements.json", "GSE / Goldberg");
        yield return new(Path.Combine(appData, "EMPRESS"), Path.Combine("remote", "achievements.json"), "EMPRESS");
        yield return new(Path.Combine(pub, "EMPRESS"), Path.Combine("remote", "achievements.json"), "EMPRESS");
        yield return new(Path.Combine(pub, "Steam", "CODEX"), "achievements.ini", "CODEX");
        yield return new(Path.Combine(appData, "Steam", "CODEX"), "achievements.ini", "CODEX");
        yield return new(Path.Combine(documents, "Steam", "CODEX"), "achievements.ini", "CODEX");
        yield return new(Path.Combine(pub, "Steam", "RUNE"), "achievements.ini", "RUNE");
        yield return new(Path.Combine(appData, "Steam", "RUNE"), "achievements.ini", "RUNE");
        yield return new(Path.Combine(pub, "Steam", "CPY"), "achievements.ini", "CPY");
        yield return new(Path.Combine(pub, "OnlineFix"), Path.Combine("Stats", "Achievements.ini"), "OnlineFix");
        yield return new(Path.Combine(programData, "RLD!"), "achievements.ini", "RLD!");
        yield return new(Path.Combine(pub, "Steam", "RLD!"), "achievements.ini", "RLD!");
        yield return new(Path.Combine(pub, "Steam", "RLD!"), "achiev.ini", "RLD!");
        yield return new(Path.Combine(appData, "Steam", "RLD!"), "achievements.ini", "RLD!");
        yield return new(Path.Combine(appData, "Steam", "RLD!"), "achiev.ini", "RLD!");
        yield return new(Path.Combine(programData, "Steam", "RLD!"), Path.Combine("stats", "achievements.ini"), "RLD!");
        yield return new(Path.Combine(programData, "Steam", "Player"), Path.Combine("stats", "achievements.ini"), "Player / dodi");
        yield return new(Path.Combine(programData, "Steam", "dodi"), Path.Combine("stats", "achievements.ini"), "Player / dodi");
        yield return new(Path.Combine(programData, "Steam"), Path.Combine("stats", "achievements.ini"), "Reloaded / 3DM");
        yield return new(Path.Combine(appData, "SmartSteamEmu"), Path.Combine("User", "Achievements.ini"), "SmartSteamEmu");
        yield return new(Path.Combine(localAppData, "SKIDROW"), Path.Combine("SteamEmu", "UserStats", "achiev.ini"), "SKIDROW");
        yield return new(Path.Combine(documents, "SKIDROW"), Path.Combine("SteamEmu", "UserStats", "achiev.ini"), "SKIDROW");
        yield return new(Path.Combine(appData, "CreamAPI"), Path.Combine("stats", "CreamAPI.Achievements.cfg"), "CreamAPI");
        yield return new(Path.Combine(appData, "TENOKE"), "user_stats.ini", "TENOKE");
    }

    /// <summary>Okunacak yerler: kapatılmamış bilinen kaynaklar ve kullanıcının özel klasörleri.</summary>
    private static IEnumerable<Place> KnownPlaces()
    {
        foreach (var p in AllPlaces().Where(p => IsSourceEnabled(p.Name)))
        {
            yield return p;
        }

        if (IsSourceEnabled(CustomSourceName))
        {
            foreach (var root in _customRoots)
            {
                yield return new(root, "achievements.json", CustomSourceName);
                yield return new(root, "achievements.ini", CustomSourceName);
            }
        }
    }

    /// <summary>Ayarlar ekranındaki kaynak listesinin bir satırı.</summary>
    public sealed record SourceInfo(string Name, string Location, bool Found, int GameCount, bool Enabled);

    private static int CountAppIds(IEnumerable<string> roots)
    {
        var ids = new HashSet<int>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                    {
                        ids.Add(id);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return ids.Count;
    }

    /// <summary>Bilinen kaynaklar: bu bilgisayarda bulunup bulunmadığı, kaç oyun kaydı olduğu ve açık/kapalı durumu.</summary>
    public static IReadOnlyList<SourceInfo> DetectSources()
    {
        var list = new List<SourceInfo>();
        foreach (var group in AllPlaces().GroupBy(p => p.Name))
        {
            var roots = group.Select(p => p.Root).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var found = roots.Where(Directory.Exists).ToList();
            list.Add(new(group.Key, string.Join("; ", (found.Count > 0 ? found : roots).Take(2)), found.Count > 0,
                CountAppIds(found), IsSourceEnabled(group.Key)));
        }

        var uplay = UplaySavesRoot;
        list.Add(new(UplaySourceName, uplay, Directory.Exists(uplay), CountAppIds([uplay]), IsSourceEnabled(UplaySourceName)));
        var flt = Path.Combine(Env(Environment.SpecialFolder.ApplicationData), "FLT");
        list.Add(new(FltSourceName, flt, Directory.Exists(flt), CountAppIds([flt]), IsSourceEnabled(FltSourceName)));
        if (OperatingSystem.IsWindows())
        {
            var apps = CountRegistryApps();
            list.Add(new(RegistrySourceName, @"HKCU\Software\GLR, GL2020, GL2024, GL2025", apps > 0, apps, IsSourceEnabled(RegistrySourceName)));
        }
        return list;
    }

    /// <summary>İzlenecek (var olan) kök klasörler.</summary>
    public static IReadOnlyList<string> Roots() =>
        KnownPlaces().Select(p => p.Root).Concat(IsSourceEnabled(UplaySourceName) ? [UplaySavesRoot] : [])
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();

    /// <summary>Yol Ubisoft katmanının kayıt kökünde mi (oradaki sayılar Steam değil Ubisoft kimliğidir).</summary>
    public static bool IsUplayPath(string path) =>
        path.StartsWith(UplaySavesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Bir dosya yolunun kökten sonraki ilk parçası sayıysa o App ID'dir (kök\appid\...).</summary>
    public static int? AppIdOf(string path)
    {
        foreach (var root in Roots())
        {
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var first = path[(root.Length + 1)..].Split(Path.DirectorySeparatorChar)[0];
            return int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        }

        return null;
    }

    public static bool IsStateFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".json" or ".ini" or ".cfg";

    /// <summary>Kökler altında klasörü olan bütün App ID'ler (izleyicinin başlangıç görüntüsü için).</summary>
    public static IReadOnlyList<int> KnownAppIds()
    {
        var ids = new HashSet<int>();
        foreach (var root in Roots())
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                    {
                        ids.Add(id);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return ids.ToList();
    }

    /// <summary>
    /// Oyun klasöründen Steam App ID'sini bulur: steam_appid.txt (steam_settings içinde de) ve Steam API katmanlarının ayar
    /// dosyalarındaki AppId / RealAppId / GameId. Spacewar (480) yok sayılır.
    /// </summary>
    public static int? DetectAppId(string? installDir, string? exePath)
    {
        foreach (var dir in CandidateDirs(installDir, exePath))
        {
            foreach (var file in new[] { Path.Combine(dir, "steam_appid.txt"), Path.Combine(dir, "steam_settings", "steam_appid.txt") })
            {
                if (TryReadText(file) is { } text && ParseAppId(text.Trim()) is { } id)
                {
                    return id;
                }
            }

            foreach (var name in AppIdFiles)
            {
                if (TryReadText(Path.Combine(dir, name)) is { } ini && AppIdFromIni(ini) is { } id)
                {
                    return id;
                }
            }
        }

        return null;
    }

    /// <summary>steam_settings klasörü (Goldberg/GSE): içinde başarım şeması (achievements.json) olabilir.</summary>
    public static string? SettingsDir(string? installDir, string? exePath)
    {
        foreach (var dir in CandidateDirs(installDir, exePath))
        {
            var settings = Path.Combine(dir, "steam_settings");
            if (Directory.Exists(settings))
            {
                return settings;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateDirs(string? installDir, string? exePath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        void Add(string? d)
        {
            if (!string.IsNullOrWhiteSpace(d) && seen.Add(d) && Directory.Exists(d))
            {
                list.Add(d);
            }
        }

        var exeDir = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
        Add(exeDir);
        Add(exeDir is null ? null : Path.GetDirectoryName(exeDir));
        Add(installDir);

        // steam_api(64).dll bazen exe'den farklı bir alt klasördedir (ör. Engine\Binaries\ThirdParty\Steamworks): iki seviye ara.
        if (!string.IsNullOrWhiteSpace(installDir) && Directory.Exists(installDir))
        {
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(installDir))
                {
                    Add(sub);
                    foreach (var sub2 in Directory.EnumerateDirectories(sub))
                    {
                        Add(sub2);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return list;
    }

    private static string? TryReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ParseAppId(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 && id != 480 ? id : null;

    public static int? AppIdFromIni(string ini)
    {
        foreach (var raw in ini.Split('\n'))
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            if (AppIdKeys.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))
                && ParseAppId(line[(eq + 1)..].Trim().Trim('"')) is { } id)
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>Bir oyunun bütün yerel kaynaklardaki başarım durumları; aynı başarım birden çok yerdeyse en erken açılış geçerli.</summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ReadStates(int appId, IEnumerable<string>? extraRoots = null)
    {
        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        var id = appId.ToString(CultureInfo.InvariantCulture);
        var places = KnownPlaces().ToList();
        foreach (var extra in extraRoots ?? [])
        {
            places.Add(new(extra, "achievements.json", CustomSourceName));
            places.Add(new(extra, "achievements.ini", CustomSourceName));
        }

        foreach (var place in places)
        {
            if (TryReadText(Path.Combine(place.Root, id, place.Relative)) is { } text)
            {
                Merge(result, ParseFile(text));
            }
        }

        if (OperatingSystem.IsWindows() && IsSourceEnabled(RegistrySourceName))
        {
            Merge(result, ReadRegistry(id));
        }

        if (IsSourceEnabled(FltSourceName))
        {
            Merge(result, ReadFltProgress(appId));
        }
        return result;
    }

    private static void Merge(Dictionary<string, LocalUnlock> into, IReadOnlyDictionary<string, LocalUnlock> from)
    {
        foreach (var (name, state) in from)
        {
            if (!into.TryGetValue(name, out var old))
            {
                into[name] = state;
                continue;
            }

            var winner = (!old.Achieved && state.Achieved)
                || (old.Achieved && state.Achieved && state.UnlockedUtc is { } t && (old.UnlockedUtc is null || t < old.UnlockedUtc))
                ? state
                : old;
            // ilerleme bilgisi hangi kaynaktan gelirse gelsin korunur
            into[name] = winner with
            {
                Progress = winner.Progress ?? (ReferenceEquals(winner, state) ? old.Progress : state.Progress),
                MaxProgress = winner.MaxProgress ?? (ReferenceEquals(winner, state) ? old.MaxProgress : state.MaxProgress),
            };
        }
    }

    /// <summary>GreenLuma'nın kayıt defteri anahtarları: HKCU\Software\&lt;ad&gt;\AppID\&lt;appid&gt;\Achievements (GLR, GL2020, GL2024, GL2025).</summary>
    private static readonly string[] GreenLumaKeys = ["GLR", "GL2020", "GL2024", "GL2025"];

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static IReadOnlyDictionary<string, LocalUnlock> ReadRegistry(string appId)
    {
        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in GreenLumaKeys)
        {
            Merge(result, ReadRegistryKey($@"Software\{root}\AppID\{appId}\Achievements"));
        }

        return result;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static IReadOnlyDictionary<string, LocalUnlock> ReadRegistryKey(string path)
    {
        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path);
            if (key is null)
            {
                return result;
            }

            foreach (var name in key.GetValueNames())
            {
                if (name.EndsWith("_Time", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (ToLong(key.GetValue(name)) is > 0)
                {
                    result[name] = new(true, FromUnix(ToLong(key.GetValue(name + "_Time"))));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return result;
    }

    /// <summary>Kayıt defterinde (GreenLuma) kaydı olan oyun sayısı; kaynak listesi için.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int CountRegistryApps()
    {
        var ids = new HashSet<string>();
        foreach (var root in GreenLumaKeys)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\{root}\AppID");
                foreach (var name in key?.GetSubKeyNames() ?? [])
                {
                    ids.Add(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }

        return ids.Count;
    }

    private static long? ToLong(object? value) => value switch
    {
        int i => i,
        long l => l,
        string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };

    private static DateTime? FromUnix(long? seconds) =>
        seconds is > 0 and < 32503680000 ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value).UtcDateTime : null;

    /// <summary>İçeriğe göre JSON ya da INI olarak çözer.</summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ParseFile(string text)
    {
        var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (trimmed.StartsWith('{'))
        {
            return ParseJson(trimmed);
        }

        // '[' hem JSON dizisini hem de INI bölüm başlığını ([ACH_X]) başlatır: önce JSON denenir, olmazsa INI okunur.
        if (trimmed.StartsWith('[') && ParseJson(trimmed) is { Count: > 0 } fromJson)
        {
            return fromJson;
        }

        return ParseIni(text);
    }

    /// <summary>
    /// Goldberg/GSE biçimi: {"ACH_X": {"earned": true, "earned_time": 1700000000}} ya da
    /// [{"name": "ACH_X", "earned": true, "earned_time": ...}] (EMPRESS benzeri liste).
    /// </summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ParseJson(string json)
    {
        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            ReadJsonInto(doc.RootElement, result);
        }
        catch (JsonException)
        {
        }

        return result;
    }

    private static readonly string[] IdKeys = ["name", "id", "achievement_id", "achievementId", "AchievementId", "key", "apiname"];

    /// <summary>
    /// Bilinen biçimler: {"ACH": {"earned": true, ...}}, {"ACH": true}, [{"name"/"id": ..., "earned"/"unlocked": ...}],
    /// yalnızca açılanların listesi ([1, 5, "ACH"]) ve bunlardan birini taşıyan {"achievements": ...} sarmalayıcısı.
    /// Ubisoft katmanının (upc_r2) biçimi doğrulanmadığından hepsi denenir.
    /// </summary>
    private static void ReadJsonInto(JsonElement root, Dictionary<string, LocalUnlock> result)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var wrapper in new[] { "achievements", "Achievements", "unlocked", "items" })
            {
                if (root.TryGetProperty(wrapper, out var inner) && inner.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                {
                    ReadJsonInto(inner, result);
                    return;
                }
            }

            foreach (var prop in root.EnumerateObject())
            {
                switch (prop.Value.ValueKind)
                {
                    case JsonValueKind.Object:
                        result[prop.Name] = StateOf(prop.Value);
                        break;
                    case JsonValueKind.True:
                        result[prop.Name] = new(true, null);
                        break;
                    case JsonValueKind.False:
                        result[prop.Name] = new(false, null);
                        break;
                    case JsonValueKind.Number when prop.Value.TryGetInt64(out var n):
                        // {"ACH": 1700000000} açılış zamanı ya da {"ACH": 1} bayrak
                        result[prop.Name] = new(n != 0, n > 100000 ? FromUnix(n) : null);
                        break;
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                switch (item.ValueKind)
                {
                    case JsonValueKind.Object when IdOf(item) is { Length: > 0 } id:
                        result[id] = StateOf(item, defaultAchieved: !HasAnyFlag(item));
                        break;
                    case JsonValueKind.Number or JsonValueKind.String:
                        result[item.ToString()] = new(true, null); // yalnızca açılanların listesi
                        break;
                }
            }
        }
    }

    private static string? IdOf(JsonElement e)
    {
        foreach (var key in IdKeys)
        {
            if (e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                return v.ToString();
            }
        }

        return null;
    }

    private static readonly string[] FlagKeys = ["earned", "achieved", "unlocked", "completed", "is_unlocked", "isUnlocked", "state"];

    private static bool HasAnyFlag(JsonElement e) => FlagKeys.Any(k => e.TryGetProperty(k, out _));

    private static LocalUnlock StateOf(JsonElement e, bool defaultAchieved = false)
    {
        bool? achieved = null;
        foreach (var key in FlagKeys)
        {
            if (Bool(e, key) is { } b)
            {
                achieved = b;
                break;
            }
        }

        var done = achieved ?? defaultAchieved;
        var time = Num(e, "earned_time") ?? Num(e, "unlock_time") ?? Num(e, "unlockTime") ?? Num(e, "unlock_timestamp")
            ?? Num(e, "timestamp") ?? Num(e, "time");
        var progress = NumD(e, "progress") ?? NumD(e, "cur_progress") ?? NumD(e, "CurProgress");
        var max = NumD(e, "max_progress") ?? NumD(e, "MaxProgress") ?? NumD(e, "maxProgress");
        return new(done, done ? FromUnix(time) : null, progress, max is > 0 ? max : null);
    }

    private static double? NumD(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDouble(out var d) => d,
            JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? Bool(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.TryGetInt64(out var n) && n != 0,
            JsonValueKind.String => v.GetString() is "1" or "true" or "True",
            _ => null,
        };
    }

    private static long? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt64(out var n) => n,
            JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }

    /// <summary>
    /// INI biçimleri: her başarım ayrı bölüm ([ACH_X] Achieved=1 UnlockTime=...; State/CurProgress da olabilir) ya da
    /// düz bir [Achievements] bölümü (ACH_X=1) ve isteğe bağlı [AchievementsUnlockTimes] (ACH_X=zaman).
    /// </summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ParseIni(string ini)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in ini.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out current))
                {
                    current = new(StringComparer.OrdinalIgnoreCase);
                    sections[name] = current;
                }

                continue;
            }

            var eq = line.IndexOf('=');
            if (current is not null && eq > 0)
            {
                current[line[..eq].Trim()] = line[(eq + 1)..].Trim().Trim('"');
            }
        }

        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        sections.TryGetValue("AchievementsUnlockTimes", out var times);
        foreach (var (name, values) in sections)
        {
            if (name.Equals("Achievements", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (ach, value) in values)
                {
                    if (ach.Equals("Count", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var achieved = IsTrue(value);
                    DateTime? at = null;
                    if (achieved && times is not null && times.TryGetValue(ach, out var t))
                    {
                        at = FromUnix(ParseLong(t));
                    }

                    result[ach] = new(achieved, at);
                }

                continue;
            }

            if (name.Equals("AchievementsUnlockTimes", StringComparison.OrdinalIgnoreCase) || name.Equals("SteamAchievements", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? flag = null;
            foreach (var key in new[] { "Achieved", "State", "Unlocked", "HaveAchieved" })
            {
                if (values.TryGetValue(key, out var v))
                {
                    flag = v;
                    break;
                }
            }

            if (flag is null)
            {
                continue;
            }

            var done = IsTrue(flag);
            long? time = null;
            foreach (var key in new[] { "UnlockTime", "Time", "HaveAchievedTime" })
            {
                if (values.TryGetValue(key, out var v) && ParseLong(v) is { } n)
                {
                    time = n;
                    break;
                }
            }

            double? cur = values.TryGetValue("CurProgress", out var c) && double.TryParse(c, NumberStyles.Float, CultureInfo.InvariantCulture, out var cd) ? cd : null;
            double? max = values.TryGetValue("MaxProgress", out var m) && double.TryParse(m, NumberStyles.Float, CultureInfo.InvariantCulture, out var md) && md > 0 ? md : null;
            result[name] = new(done, done ? FromUnix(time) : null, cur, max);
        }

        return result;
    }

    /// <summary>
    /// FLT biçimi: %AppData%\FLT\&lt;appid&gt;\stats\AchievementProgress_&lt;API adı&gt; dosyası 4 baytlık bir sayaç (ilerleme).
    /// Açılış bilgisi taşımaz; yalnızca ilerleme olarak işlenir.
    /// </summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ReadFltProgress(int appId)
    {
        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(Env(Environment.SpecialFolder.ApplicationData), "FLT", appId.ToString(CultureInfo.InvariantCulture), "stats");
        const string prefix = "AchievementProgress_";
        try
        {
            if (!Directory.Exists(dir))
            {
                return result;
            }

            foreach (var file in Directory.EnumerateFiles(dir, prefix + "*"))
            {
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length >= 4)
                {
                    var value = BitConverter.ToInt32(bytes, 0);
                    result[Path.GetFileName(file)[prefix.Length..]] = new(false, null, value, null);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    private static bool IsTrue(string value)
    {
        var v = value.Trim();
        if (v.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // State bazen onaltılık bir bayraktır (0x...): sıfırdan farklıysa açılmış sayılır.
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(v[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) && hex != 0;
        }

        return ParseLong(v) is { } n && n != 0;
    }

    private static long? ParseLong(string value) =>
        long.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    // ---- Ubisoft Connect katmanı (upc_r2, "Goldberg UplayEmu") ----

    /// <summary>Ubisoft katmanının kayıt kökü: %AppData%\Goldberg UplayEmu Saves\&lt;ubisoft id&gt;.</summary>
    public static string UplaySavesRoot =>
        Path.Combine(Env(Environment.SpecialFolder.ApplicationData), "Goldberg UplayEmu Saves");

    /// <summary>Oyun klasöründe Ubisoft katmanı var mı (upc_r2.ini / uplay_r2.ini).</summary>
    public static bool HasUplayLayer(string? installDir, string? exePath) =>
        CandidateDirs(installDir, exePath).Any(d =>
            File.Exists(Path.Combine(d, "upc_r2.ini")) || File.Exists(Path.Combine(d, "uplay_r2.ini")));

    /// <summary>Katmanın ini ayarları (upc_r2.ini / uplay_r2.ini / uplay_r1.ini) ve bulunduğu klasör.</summary>
    private static (Dictionary<string, string> Values, string Dir)? ReadUplayIni(string? installDir, string? exePath)
    {
        foreach (var dir in CandidateDirs(installDir, exePath))
        {
            foreach (var name in new[] { "upc_r2.ini", "uplay_r2.ini", "uplay_r1.ini" })
            {
                if (TryReadText(Path.Combine(dir, name)) is not { } text)
                {
                    continue;
                }

                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in text.Split('\n'))
                {
                    var line = raw.Trim();
                    var eq = line.IndexOf('=');
                    if (eq > 0 && line[0] is not (';' or '#' or '['))
                    {
                        values.TryAdd(line[..eq].Trim(), line[(eq + 1)..].Trim().Trim('"'));
                    }
                }

                return (values, dir);
            }
        }

        return null;
    }

    /// <summary>
    /// Oyunun Ubisoft kimliği: önce ini'deki GameId; yoksa kayıt kökündeki sayısal klasörlerden, içinde exe adıyla başlayan bir
    /// kayıt dosyası olanı (ör. 8006\ACShadows[AutoSave01].save). Bulunamazsa null.
    /// </summary>
    public static int? DetectUplayId(string? installDir, string? exePath)
    {
        if (ReadUplayIni(installDir, exePath) is not { } ini)
        {
            return null;
        }

        if (ini.Values.TryGetValue("GameId", out var gameId)
            && int.TryParse(gameId, NumberStyles.None, CultureInfo.InvariantCulture, out var fromIni) && fromIni > 0)
        {
            return fromIni;
        }

        if (string.IsNullOrWhiteSpace(exePath) || !Directory.Exists(UplaySavesRoot))
        {
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(exePath);
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(UplaySavesRoot))
            {
                if (!int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    continue;
                }

                if (Directory.EnumerateFiles(dir).Any(f => Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)))
                {
                    return id;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>
    /// achievements.json'un aranacağı klasörler: ini'deki AchSaveType=1 + AchSavePath; SaveType=1 (SavePath, DLL klasörüne göre,
    /// varsayılan SAVE_GAMES) ya da 2 (SavePath mutlak) altında kimlik klasörü; varsayılan %AppData%\Goldberg UplayEmu Saves\id
    /// ve R1 UplayEmu Saves\id.
    /// </summary>
    private static IEnumerable<string> UplayStateDirs(int uplayId, string? installDir, string? exePath)
    {
        var id = uplayId.ToString(CultureInfo.InvariantCulture);
        if (ReadUplayIni(installDir, exePath) is { } ini)
        {
            var v = ini.Values;
            if (v.TryGetValue("AchSaveType", out var achType) && achType == "1" && v.TryGetValue("AchSavePath", out var achPath)
                && achPath.Length > 0)
            {
                yield return Path.IsPathRooted(achPath) ? achPath : Path.Combine(ini.Dir, achPath);
            }

            v.TryGetValue("SavePath", out var savePath);
            if (v.TryGetValue("SaveType", out var saveType))
            {
                if (saveType == "1")
                {
                    yield return Path.Combine(ini.Dir, string.IsNullOrWhiteSpace(savePath) ? "SAVE_GAMES" : savePath, id);
                    yield return Path.Combine(ini.Dir, string.IsNullOrWhiteSpace(savePath) ? "SAVE_GAMES" : savePath);
                }
                else if (saveType == "2" && !string.IsNullOrWhiteSpace(savePath))
                {
                    yield return Path.Combine(savePath, id);
                    yield return savePath;
                }
            }
        }

        yield return Path.Combine(UplaySavesRoot, id);
        yield return Path.Combine(Env(Environment.SpecialFolder.ApplicationData), "R1 UplayEmu Saves", id);
    }

    /// <summary>
    /// Ubisoft katmanının açılan başarımları, başarım ADINA göre (Ubisoft kimlikleri Steam'dekilerle aynı değil; adlar çoğunlukla
    /// aynı). Durum achievements.json'dan, kimlik → ad eşlemesi achievements_schema.json'dan okunur; ikisi de kayıt klasöründe
    /// ya da oyun klasöründe olabilir. Biçim doğrulanmadı: birkaç olası biçim denenir.
    /// </summary>
    public static IReadOnlyDictionary<string, LocalUnlock> ReadUplayStatesByName(int uplayId, string? installDir, string? exePath)
    {
        // Durum dosyası kayıt klasörlerinde, şema (achievements_schema.json) katmanın DLL'inin yanında, yani oyun klasöründe.
        var dirs = UplayStateDirs(uplayId, installDir, exePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        dirs.AddRange(CandidateDirs(installDir, exePath));

        var states = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            if (TryReadText(Path.Combine(dir, "achievements.json")) is { } state)
            {
                Merge(states, ParseJson(state));
            }

            if (TryReadText(Path.Combine(dir, "achievements_schema.json")) is { } schema)
            {
                foreach (var (id, name) in ParseUplaySchema(schema))
                {
                    names.TryAdd(id, name);
                }
            }
        }

        var result = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, unlock) in states)
        {
            var name = names.TryGetValue(key, out var n) ? n : key;
            result[NormalizeName(name)] = unlock;
        }

        return result;
    }

    /// <summary>Şemadaki kimlik → ad eşlemesi: [{"id": 1, "name"/"title"/"displayName": "..."}] ya da {"1": {"name": ...}}.</summary>
    public static IReadOnlyDictionary<string, string> ParseUplaySchema(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            foreach (var wrapper in new[] { "achievements", "Achievements" })
            {
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(wrapper, out var inner))
                {
                    root = inner;
                    break;
                }
            }

            static string? NameOf(JsonElement e)
            {
                foreach (var key in new[] { "name", "title", "displayName", "display_name", "localized_name" })
                {
                    if (e.TryGetProperty(key, out var v))
                    {
                        if (v.ValueKind == JsonValueKind.String)
                        {
                            return v.GetString();
                        }

                        if (v.ValueKind == JsonValueKind.Object && v.EnumerateObject().FirstOrDefault(p => p.Value.ValueKind == JsonValueKind.String) is { Value.ValueKind: JsonValueKind.String } first)
                        {
                            return v.TryGetProperty("english", out var en) && en.ValueKind == JsonValueKind.String ? en.GetString() : first.Value.GetString();
                        }
                    }
                }

                return null;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string? id = null;
                    foreach (var key in new[] { "id", "achievement_id", "achievementId", "AchievementId", "key" })
                    {
                        if (item.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                        {
                            id = v.ToString();
                            break;
                        }
                    }

                    if (id is not null && NameOf(item) is { Length: > 0 } name)
                    {
                        result[id] = name;
                    }
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object && NameOf(prop.Value) is { Length: > 0 } name)
                    {
                        result[prop.Name] = name;
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return result;
    }

    /// <summary>Ad karşılaştırması için: küçük harf, yalnızca harf ve rakamlar (noktalama, boşluk, ™ vb. atılır).</summary>
    public static string NormalizeName(string name) =>
        new(name.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormKD)
            .Where(char.IsLetterOrDigit).ToArray());

    private static int? TrailingNumber(string text)
    {
        var end = text.Length;
        var start = end;
        while (start > 0 && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        return start < end && int.TryParse(text.AsSpan(start, Math.Min(end - start, 9)), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n
            : null;
    }

    /// <summary>Ada göre durumları Steam listesine işler (Ubisoft katmanı için).</summary>
    public static IReadOnlyList<SteamAchievement> ApplyByName(IReadOnlyList<SteamAchievement> items, IReadOnlyDictionary<string, LocalUnlock> byName)
    {
        if (byName.Count == 0)
        {
            return items;
        }

        // Şema yoksa anahtarlar "<önek><numara>" kalır (ör. AFOP_Ach_12): Steam API adının sonundaki numarayla, yalnızca tek
        // aday varsa eşleştirilir (şema üreticileri numarayı Steam adının sonundaki sayıdan alıyor).
        var byNumber = byName
            .Select(kv => (Number: TrailingNumber(kv.Key), kv.Value))
            .Where(x => x.Number is not null)
            .GroupBy(x => x.Number!.Value)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Value);
        var steamNumbers = items.Select(a => TrailingNumber(a.ApiName)).Where(n => n is not null).GroupBy(n => n!.Value)
            .Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();

        var keyed = new Dictionary<string, LocalUnlock>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in items)
        {
            if (byName.TryGetValue(NormalizeName(a.Name), out var s) || byName.TryGetValue(NormalizeName(a.ApiName), out s))
            {
                keyed[a.ApiName] = s;
            }
            else if (TrailingNumber(a.ApiName) is { } n && steamNumbers.Contains(n) && byNumber.TryGetValue(n, out var byNum))
            {
                keyed[a.ApiName] = byNum;
            }
        }

        return Apply(items, keyed);
    }

    /// <summary>
    /// Yerel durumları Steam listesinin üstüne işler: yerelde açılmış olan başarım açılmış sayılır (Steam'de açık olan açık kalır).
    /// Sıra yeniden kurulur: açılanlar önce, en yeni en üstte.
    /// </summary>
    public static IReadOnlyList<SteamAchievement> Apply(
        IReadOnlyList<SteamAchievement> items, IReadOnlyDictionary<string, LocalUnlock> states, bool markManual = false)
    {
        if (states.Count == 0)
        {
            return items;
        }

        // API adları dosyalarda farklı büyük/küçük harfle yazılabilir.
        var lookup = new Dictionary<string, LocalUnlock>(states, StringComparer.OrdinalIgnoreCase);
        return items
            .Select(a =>
            {
                if (!lookup.TryGetValue(a.ApiName, out var s))
                {
                    return a;
                }

                var withProgress = a with { Progress = s.Progress ?? a.Progress, MaxProgress = s.MaxProgress ?? a.MaxProgress };
                return !a.Achieved && s.Achieved
                    ? withProgress with { Achieved = true, UnlockedUtc = s.UnlockedUtc, IsManual = markManual }
                    : withProgress;
            })
            .OrderByDescending(a => a.Achieved)
            .ThenByDescending(a => a.UnlockedUtc ?? DateTime.MinValue)
            .ThenByDescending(a => a.GlobalPercent ?? -1)
            .ToList();
    }
}
