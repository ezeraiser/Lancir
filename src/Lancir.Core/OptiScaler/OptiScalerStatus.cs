namespace Lancir.Core.OptiScaler;

/// <summary>Bir oyunun klasöründeki OptiScaler'ın durumu (yalnızca okunur): sürüm ve ortak klasör.</summary>
public sealed record OptiScalerStatus(string Folder, string DllName, string Version, DateTime Installed, string? SharedFolder)
{
    // OptiScaler bu adlardan biriyle yüklenir; başka bir modun aynı adlı dll'i ürün adından ayırt edilir
    private static readonly string[] DllNames =
        ["dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll", "OptiScaler.asi"];

    /// <summary>Oyunun exe klasöründe OptiScaler (dll ve ini) yoksa ya da okunamıyorsa null.</summary>
    public static OptiScalerStatus? Read(string? gameFolder)
    {
        try
        {
            if (string.IsNullOrEmpty(gameFolder) || FindIni(gameFolder) is not { } iniPath || FindDll(gameFolder) is not { } dll
                || OptiScalerPackage.DllInfo(dll) is not { } info)
            {
                return null;
            }

            var ini = ParseIni(File.ReadLines(iniPath));
            return new OptiScalerStatus(gameFolder, Path.GetFileName(dll), info.Version, info.Date, SharedFolderOf(ini));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Oyunların kullandığı ortak klasör: ini'lerdeki [Libraries] OptiDllPath yollarından, içinde OptiScaler Yönetici olan ilki.
    /// </summary>
    public static string? FindSharedFolder(IEnumerable<string> gameFolders)
    {
        foreach (var folder in gameFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (FindIni(folder) is { } ini && SharedFolderOf(ParseIni(File.ReadLines(ini))) is { } shared
                    && File.Exists(Path.Combine(shared, ManagerPage.ExeName)))
                {
                    return shared;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // okunamayan oyun atlanır
            }
        }

        return null;
    }

    private static string? FindIni(string folder) =>
        new[] { @"OptiScaler\OptiScaler.ini", "OptiScaler.ini" }.Select(p => Path.Combine(folder, p)).FirstOrDefault(File.Exists);

    private static string? FindDll(string folder) =>
        DllNames.Select(n => Path.Combine(folder, n)).FirstOrDefault(p => File.Exists(p)
            && System.Diagnostics.FileVersionInfo.GetVersionInfo(p) is var v
            && $"{v.ProductName} {v.FileDescription} {v.OriginalFilename}".Contains("OptiScaler", StringComparison.OrdinalIgnoreCase));

    private static string? SharedFolderOf(Dictionary<string, string> ini) =>
        Value(ini, "Libraries", "OptiDllPath") is { } path && OptiScalerGames.IsFullPath(path) ? path.TrimEnd('\\') : null;

    /// <summary>"bölüm\nanahtar" → değer, küçük harfle.</summary>
    private static Dictionary<string, string> ParseIni(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line.EndsWith(']'))
            {
                section = line[1..^1];
            }
            else if (line.IndexOf('=') is > 0 and var equals)
            {
                values[section + "\n" + line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }

        return values;
    }

    // "auto" ve boş, "ayarlanmamış" demektir
    private static string? Value(Dictionary<string, string> ini, string section, string key) =>
        ini.TryGetValue(section + "\n" + key, out var value) && value.Length > 0 && !value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? value : null;
}
