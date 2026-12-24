using System.Text;
using static Lancir.Core.OptiScaler.OptiScalerException;

namespace Lancir.Core.OptiScaler;

/// <summary>Bir ini'nin yazılması: <paramref name="Old"/> sayfanın okuduğu metin, dosya o arada değiştiyse yazılmaz.</summary>
public sealed record IniWrite(string Root, string RelativePath, string Old, string New);

/// <summary>
/// Yönetici sayfasının bütün dosya erişimi buradan geçer: yalnızca listedeki bir oyunun klasörü ya da ortak klasör içinde
/// okunur, yalnızca var olan .ini dosyalarına yazılır. Yazmadan önce yedek alınır; oyun açıksa hiçbir dosya yazılmaz.
/// </summary>
public sealed class OptiScalerFiles(string sharedFolder, Func<IReadOnlyList<OptiScalerGame>> games, Func<IReadOnlyList<string>, string?> runningIn)
{
    public const string SharedRoot = "ortak";
    public const string BackupExtension = ".kontrolbak"; // OptiScaler Yönetici'nin yedekleriyle aynı
    private const long MaxTextSize = 16 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public string Resolve(string root, string relative)
    {
        var folder = root == SharedRoot
            ? sharedFolder
            : games().FirstOrDefault(g => g.Id == root)?.Folder
              ?? throw new OptiScalerException(L("Bu oyun listede yok: ", "This game is not in the list: ") + root);
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        var full = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', '\\').TrimStart('\\'))).TrimEnd('\\');
        if (!full.Equals(folder, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
        {
            throw new OptiScalerException(L("Klasörün dışında bir yol istendi: ", "A path outside the folder was asked for: ") + relative);
        }

        return full;
    }

    /// <summary>Metin (varsa BOM, U+FEFF olarak kalır); dosya yoksa ya da metin olamayacak kadar büyükse null.</summary>
    public string? Text(string root, string relative)
    {
        var path = Resolve(root, relative);
        var info = new FileInfo(path);
        return info.Exists && info.Length <= MaxTextSize ? Encoding.UTF8.GetString(Read(path)) : null;
    }

    public long? Size(string root, string relative)
    {
        var info = new FileInfo(Resolve(root, relative));
        return info.Exists ? info.Length : null;
    }

    public IReadOnlyList<(string Name, bool IsFolder)> List(string root, string relative)
    {
        var dir = new DirectoryInfo(Resolve(root, relative));
        return dir.Exists ? dir.EnumerateFileSystemInfos().Select(e => (e.Name, e is DirectoryInfo)).ToList() : [];
    }

    /// <summary>İlk dosya yazılmadan önce hepsi denetlenir: biri bile uygun değilse hiçbiri yazılmaz.</summary>
    public void Write(IReadOnlyList<IniWrite> items)
    {
        var ready = new List<(string Path, byte[] Bytes)>();
        foreach (var item in items)
        {
            var path = IniPath(item.Root, item.RelativePath);
            if (!Read(path).AsSpan().SequenceEqual(StrictUtf8.GetBytes(item.Old)))
            {
                throw new OptiScalerException(path + L(
                    " bu sayfa açıkken değişmiş ya da UTF-8 değil. Hiçbir dosya yazılmadı; oyunun ayarlarını yeniden aç.",
                    " changed while this page was open, or is not UTF-8. No file was written; open the game's settings again."));
            }

            if (ready.Any(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            {
                throw new OptiScalerException(path + L(" iki kez yazılmak istendi. Hiçbir dosya yazılmadı.", " was to be written twice. No file was written."));
            }

            ready.Add((path, StrictUtf8.GetBytes(item.New)));
        }

        RequireClosed(items.Select(i => i.Root));

        var done = new List<string>();
        foreach (var (path, bytes) in ready)
        {
            try
            {
                File.Copy(path, path + BackupExtension, true);
                File.SetLastWriteTimeUtc(path + BackupExtension, DateTime.UtcNow); // listede görünen kayıt zamanı
                Replace(path, bytes);
                done.Add(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new OptiScalerException(path + L(" yazılamadı: ", " could not be written: ") + e.Message +
                    (done.Count > 0
                        ? L("\nBunlar yazıldı: ", "\nThese were written: ") + string.Join(", ", done)
                        : L("\nHiçbir dosya yazılmadı.", "\nNo file was written.")));
            }
        }
    }

    /// <summary>Son kaydı geri alır: ini ile yedeği yer değiştirir, tekrarı kaydı geri getirir.</summary>
    public void Undo(string root, string relative)
    {
        var path = IniPath(root, relative);
        var backup = path + BackupExtension;
        if (!File.Exists(backup))
        {
            throw new OptiScalerException(L("Bu dosyanın yedeği yok: ", "This file has no backup: ") + backup);
        }

        RequireClosed([root]);
        var now = Read(path);
        Replace(path, Read(backup));
        File.WriteAllBytes(backup, now);
    }

    private string IniPath(string root, string relative)
    {
        var path = Resolve(root, relative);
        if (!path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
        {
            throw new OptiScalerException(L("Yalnızca .ini dosyaları yazılır: ", "Only .ini files are written: ") + path);
        }

        return File.Exists(path) ? path : throw new OptiScalerException(L("Dosya yok: ", "No such file: ") + path);
    }

    // ortak dosya bütün oyunlarındır, oyunun kendi dosyası yalnızca onun
    private void RequireClosed(IEnumerable<string> roots)
    {
        var set = roots.ToHashSet();
        var folders = games().Where(g => set.Contains(SharedRoot) || set.Contains(g.Id)).Select(g => g.Folder).ToList();
        if (runningIn(folders) is { } name)
        {
            throw new OptiScalerException(name + L(
                " açık. Oyun kapanınca kaydet: oyun içi menü ayarları kendisi de yazabilir. Hiçbir dosya yazılmadı.",
                " is running. Save once the game is closed: its own menu may write the settings too. No file was written."));
        }
    }

    private static byte[] Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        file.CopyTo(memory);
        return memory.ToArray();
    }

    // önce yanına yazılır: dolu disk ya da çökme yarım bir ini bırakmaz
    private static void Replace(string path, byte[] bytes)
    {
        var temp = path + ".yeni";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
