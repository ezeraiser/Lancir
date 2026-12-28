using System.Diagnostics;
using System.Security.Cryptography;
using static Lancir.Core.OptiScaler.OptiScalerException;

namespace Lancir.Core.OptiScaler;

/// <summary>Oyundaki OptiScaler'ın pakete göre durumu.</summary>
public enum OptiScalerPackageState
{
    /// <summary>Oyundaki dll paketinkiyle aynı.</summary>
    Current,

    /// <summary>Paket daha yeni.</summary>
    UpdateAvailable,

    /// <summary>Oyundaki dll paketinkinden yeni (eski bir pakete dönülmüş).</summary>
    PackageIsOlder,
}

/// <summary>Bir OptiScaler paketi klasörü (kur.ps1, dxgi.dll, OptiScaler\) ve oyundaki dll ile karşılaştırılması.</summary>
public static class OptiScalerPackage
{
    /// <summary>kur.ps1 ve Yönetici, son kullanılan paketin yerini ortak klasördeki bu dosyaya yazar.</summary>
    private const string RecordFile = "paket.txt";

    /// <summary>Daha önce seçilmiş paketler (satır başına bir klasör); ortak klasörün dışındakiler de geri dönmek için hatırlansın.</summary>
    private const string KnownFile = "paketler.txt";

    /// <summary>Klasör kullanılabilir bir paketse null, değilse nedeni.</summary>
    public static string? Problem(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return L("Klasör yok: ", "No such folder: ") + dir;
        }

        foreach (var need in (string[])["kur.ps1", "dxgi.dll", @"OptiScaler\OptiScaler.ini"])
        {
            if (!File.Exists(Path.Combine(dir, need)))
            {
                return L("Bu bir OptiScaler paketi değil, bulunamadı: ", "Not an OptiScaler package, not found: ") + Path.Combine(dir, need);
            }
        }

        return File.ReadAllText(Path.Combine(dir, "kur.ps1")).Contains("$SharedDir")
            ? null
            : L("Bu paketin kur.ps1 dosyası ortak klasörü tanımıyor: ", "This package's kur.ps1 does not know the shared folder: ") + dir;
    }

    public static string? Recorded(string sharedFolder)
    {
        var file = Path.Combine(sharedFolder, RecordFile);
        var dir = File.Exists(file) ? File.ReadLines(file).FirstOrDefault()?.Trim().TrimStart('\uFEFF') : null;
        return !string.IsNullOrEmpty(dir) && Problem(dir) is null ? dir : null;
    }

    public static void Record(string sharedFolder, string dir)
    {
        // kur.ps1 paket.txt'nin üstüne yazar; önceki paket kaybolmadan listeye alınır
        var known = new List<string?>([Recorded(sharedFolder), dir]).OfType<string>().Concat(Known(sharedFolder)).Distinct(StringComparer.OrdinalIgnoreCase);
        File.WriteAllLines(Path.Combine(sharedFolder, KnownFile), known);
        File.WriteAllText(Path.Combine(sharedFolder, RecordFile), dir);
    }

    /// <summary>Daha önce seçilmiş ve hâlâ kullanılabilir paketler, en son seçilen başta.</summary>
    public static List<string> Known(string sharedFolder)
    {
        var file = Path.Combine(sharedFolder, KnownFile);
        return File.Exists(file) ? File.ReadLines(file).Where(d => d.Length > 0 && Problem(d) is null).ToList() : [];
    }

    /// <summary>Paketin hazırlandığı zaman: yeni bir paketin getirebileceği dosyaların en yenisi (dxgi.dll aynı kalmış olabilir).</summary>
    public static DateTime MadeAt(string dir) =>
        ((string[])["dxgi.dll", @"OptiScaler\" + ManagerPage.ExeName, @"OptiScaler\plugins\f5low.dll"])
            .Select(f => Path.Combine(dir, f)).Where(File.Exists).Select(File.GetLastWriteTime).DefaultIfEmpty(DateTime.MinValue).Max();

    /// <summary>
    /// Seçili paketin yanındaki klasörlerde ondan yeni olan en yeni paket, yoksa null (Yönetici'deki Paket.DahaYeni ile aynı kural).
    /// Yalnızca bakar; seçmez, kurmaz. Zip zamanları iki saniyeye yuvarlar, bir dakikalık pay ondan.
    /// </summary>
    public static string? Newer(string package)
    {
        try
        {
            if (Path.GetDirectoryName(package.TrimEnd('\\')) is not { } parent)
            {
                return null;
            }

            var limit = MadeAt(package).AddMinutes(1);
            return Directory.EnumerateDirectories(parent, "*", new EnumerationOptions { IgnoreInaccessible = true })
                .Where(d => MadeAt(d) > limit && IsUsable(d)).MaxBy(MadeAt);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // oyun listesi yine de açılsın
        }
    }

    private static bool IsUsable(string dir)
    {
        try
        {
            return Problem(dir) is null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static (string Version, DateTime Date)? DllInfo(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var v = FileVersionInfo.GetVersionInfo(path);
        return ($"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}", File.GetLastWriteTime(path));
    }

    public static bool SameFile(string a, string b) =>
        File.Exists(a) && File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && Hash(a).SequenceEqual(Hash(b));

    /// <summary>Oyundaki dll'i paketinkiyle karşılaştırır; biri yoksa null.</summary>
    public static OptiScalerPackageState? Compare(string gameDll, string? package)
    {
        var packageDll = package is null ? null : Path.Combine(package, "dxgi.dll");
        if (!File.Exists(packageDll) || !File.Exists(gameDll))
        {
            return null;
        }

        return SameFile(gameDll, packageDll) ? OptiScalerPackageState.Current
            : File.GetLastWriteTime(packageDll) < File.GetLastWriteTime(gameDll).AddMinutes(-1) ? OptiScalerPackageState.PackageIsOlder
            : OptiScalerPackageState.UpdateAvailable;
    }

    private static byte[] Hash(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(file);
    }

    /// <summary>kur.ps1 kendi konsol penceresinde çalışır: bir şey kaldırmadan önce sorar, yanıtları kullanıcı verir.</summary>
    public static Process Install(string package, string gameFolder, string sharedFolder)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = package };
        foreach (var argument in (string[])["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(package, "kur.ps1"),
                     "-GameDir", gameFolder, "-SharedDir", sharedFolder])
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new OptiScalerException(L("kur.ps1 başlatılamadı.", "kur.ps1 could not be started."));
    }
}
