using System.Collections.Concurrent;

namespace Lancir.Core.OptiScaler;

/// <summary>OptiScaler'ın kurulacağı klasör: oyunun asıl .exe dosyasının bulunduğu yer.</summary>
public static class OptiScalerGameFolder
{
    private static readonly ConcurrentDictionary<string, string> Found = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Başlatılan exe'nin klasörü. Unreal oyunlarında kökteki exe yalnızca başlatıcıdır; asıl oyun
    /// <c>&lt;proje&gt;\Binaries\Win64</c> içindeki "…-Shipping.exe" olduğundan o klasör döner. Yol yoksa null.
    /// </summary>
    public static string? Of(string? executablePath)
    {
        try
        {
            return string.IsNullOrWhiteSpace(executablePath) || Path.GetDirectoryName(executablePath) is not { Length: > 0 } folder
                ? null
                : Found.GetOrAdd(folder, Resolve);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Resolve(string folder)
    {
        // OptiScaler zaten buradaysa yeri kullanıcı seçmiştir
        if (!Directory.Exists(folder) || Directory.Exists(Path.Combine(folder, "OptiScaler")))
        {
            return folder;
        }

        return Directory.EnumerateDirectories(folder)
            .Where(d => !Path.GetFileName(d).Equals("Engine", StringComparison.OrdinalIgnoreCase))
            .SelectMany(d => new[] { Path.Combine(d, @"Binaries\Win64"), Path.Combine(d, @"Binaries\WinGDK") })
            .FirstOrDefault(d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*-Shipping.exe").Any()) ?? folder;
    }
}
