using System.Text.RegularExpressions;

namespace Lancir.Core.OptiScaler;

/// <summary>Ortak OptiScaler klasörünü kullanan bir oyun: OptiScaler'ın dll'i ve (biliniyorsa) ini'si.</summary>
public sealed record OptiScalerGame(string Dll, string Ini)
{
    public string Folder => Path.GetDirectoryName(Dll) ?? "";

    /// <summary>Sayfanın oyunu andığı anahtar.</summary>
    public string Id => IdOf(Folder);

    public static string IdOf(string folder) => folder.TrimEnd('\\').ToLowerInvariant();
}

/// <summary>Ortak klasördeki iki listeden (games_seen.txt, games.json) oyunları okur; kurallar OptiScaler Yönetici ile aynıdır.</summary>
public static partial class OptiScalerGames
{
    public static List<OptiScalerGame> Read(string sharedFolder)
    {
        string Text(string name) => Path.Combine(sharedFolder, name) is var p && File.Exists(p) ? File.ReadAllText(p) : "";
        return FromSeenList(Text("games_seen.txt")).Concat(FromJson(Text("games.json"))).DistinctBy(g => g.Id).ToList();
    }

    /// <summary>
    /// Yeni kurulan oyunu games_seen.txt'ye ekler (OptiScaler bunu ancak oyun ilk açıldığında yapar); listedeyse dokunmaz.
    /// </summary>
    public static void Add(string sharedFolder, OptiScalerStatus game)
    {
        if (Read(sharedFolder).Any(g => g.Id == OptiScalerGame.IdOf(game.Folder)))
        {
            return;
        }

        var file = Path.Combine(sharedFolder, "games_seen.txt");
        var text = File.Exists(file) ? File.ReadAllText(file) : "";
        var line = $"{Path.Combine(game.Folder, game.DllName)}|{Path.Combine(game.Folder, @"OptiScaler\OptiScaler.ini")}\r\n";
        File.AppendAllText(file, text.Length == 0 || text.EndsWith('\n') ? line : "\r\n" + line);
    }

    /// <summary>games_seen.txt: her satırda "dll|ini".</summary>
    public static List<OptiScalerGame> FromSeenList(string text)
    {
        var games = new List<OptiScalerGame>();
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim();
            var bar = line.IndexOf('|');
            if (bar > 0 && IsFullPath(line[..bar]))
            {
                games.Add(new OptiScalerGame(line[..bar], line[(bar + 1)..]));
            }
        }

        return games;
    }

    [GeneratedRegex("\"path\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"|[ {]path=([^;}]*)")]
    private static partial Regex JsonPaths();

    /// <summary>games.json: PowerShell 5 bu dosyayı her yazışta bir kat iç içe geçirdiğinden JSON olarak değil metin olarak okunur.</summary>
    public static List<OptiScalerGame> FromJson(string text)
    {
        var games = new List<OptiScalerGame>();
        foreach (Match m in JsonPaths().Matches(text))
        {
            var path = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
                .Replace("\\\\", "\\").Replace("\\/", "\\").Replace('/', '\\').Trim().TrimEnd('\\');
            if (IsFullPath(path))
            {
                games.Add(new OptiScalerGame(path + "\\dxgi.dll", ""));
            }
        }

        return games;
    }

    /// <summary>Klasör adı; Unreal oyunlarında (oyun\proje\Binaries\Win64) oyunun kendi klasörünün adı.</summary>
    public static string NameOf(string exeFolder)
    {
        var parts = exeFolder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var last = parts.Length;
        if (last >= 2 && parts[last - 2].Equals("binaries", StringComparison.OrdinalIgnoreCase))
        {
            last -= last >= 5 ? 3 : 2;
        }

        return last <= 0 ? exeFolder : parts[last - 1];
    }

    internal static bool IsFullPath(string path) =>
        (path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\') || path.StartsWith(@"\\", StringComparison.Ordinal);
}
