using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Lancir.Core.Services;
using Lancir.Core.Steam;

namespace Lancir.App.Services;

/// <summary>
/// Başarım sorununu bildirmek için tek bir zip hazırlar (Masaüstü): Lancir ayarları (anahtarlar, gizli değerler ve Steam profili
/// çıkarılır), uygulama günlüğü, başarım geçmişi, elle işaretlenenler ve yerel başarım dosyaları. Hiçbir yere gönderilmez.
/// </summary>
public static class AchievementReport
{
    /// <summary>Tek bir başarım dosyası için üst sınır; daha büyükleri pakete alınmaz.</summary>
    private const long MaxFileBytes = 2 * 1024 * 1024;

    public static string? Create()
    {
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var path = Path.Combine(folder, $"Lancir-basarim-raporu-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

            // Load() uygulamanın kullandığı nesnenin kendisini verir: anahtarlar kopyadan silinir, yoksa sonraki kayıtta ayarlardan da silinirdi
            var current = (App.Services?.GetService(typeof(SettingsService)) as SettingsService)?.Load();
            var settings = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(current ?? new AppSettings()))!;
            settings.SteamGridDbApiKey = null;
            settings.SteamApiKeyProtected = null;
            settings.OptiScalerGitHubTokenProtected = null;
            settings.IgdbClientId = null;
            settings.IgdbClientSecret = null;
            settings.SteamProfile = null;
            settings.AchievementToastSoundFile = string.IsNullOrWhiteSpace(settings.AchievementToastSoundFile)
                ? "" : Path.GetFileName(settings.AchievementToastSoundFile);
            settings.AchievementRareSoundFile = string.IsNullOrWhiteSpace(settings.AchievementRareSoundFile)
                ? "" : Path.GetFileName(settings.AchievementRareSoundFile);
            settings.AchievementCompleteSoundFile = string.IsNullOrWhiteSpace(settings.AchievementCompleteSoundFile)
                ? "" : Path.GetFileName(settings.AchievementCompleteSoundFile);
            AddText(zip, "settings.json", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));

            if (App.Services?.GetService(typeof(DebugLogService)) is DebugLogService log)
            {
                AddText(zip, "log.txt", string.Join(Environment.NewLine, log.Lines));
            }

            AddFile(zip, Path.Combine(AppPaths.AppDataFolder, "achievement-history.jsonl"), "achievement-history.jsonl");
            AddFolder(zip, Path.Combine(AppPaths.AchievementsFolder, "manual"), "manual");

            // Yerel başarım dosyaları: köke göre yollar korunur (kullanıcı adı içermesin diye kök numaralanır).
            var index = 0;
            foreach (var root in LocalAchievements.Roots())
            {
                index++;
                if (!Directory.Exists(root))
                {
                    continue;
                }

                foreach (var file in SafeFiles(root).Where(LocalAchievements.IsStateFile))
                {
                    AddFile(zip, file, $"local/{index}-{Path.GetFileName(root)}/{Path.GetRelativePath(root, file).Replace('\\', '/')}");
                }
            }

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Views.MessageDialogWindow.Tell(Loc.T("Başarımlar"), Loc.F("Paket oluşturulamadı: {0}", ex.Message), Views.DialogKind.Warning);
            return null;
        }
    }

    private static IEnumerable<string> SafeFiles(string root)
    {
        try
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    private static void AddFile(ZipArchive zip, string file, string name)
    {
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length <= MaxFileBytes)
            {
                zip.CreateEntryFromFile(file, name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void AddFolder(ZipArchive zip, string folder, string prefix)
    {
        if (Directory.Exists(folder))
        {
            foreach (var file in SafeFiles(folder))
            {
                AddFile(zip, file, $"{prefix}/{Path.GetRelativePath(folder, file).Replace('\\', '/')}");
            }
        }
    }
}
