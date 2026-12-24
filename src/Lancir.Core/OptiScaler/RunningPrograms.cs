using System.Diagnostics;
using Lancir.Core.Services;

namespace Lancir.Core.OptiScaler;

/// <summary>Hangi klasörden program çalıştığı (oyun açıkken ini yazılmaz).</summary>
public static class RunningPrograms
{
    public static List<string> Paths()
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (PlaytimeTracker.QueryImagePath(process.Id) is { } path)
                {
                    paths.Add(path);
                }
            }
        }

        return paths;
    }

    /// <summary>Bu klasörlerin birinden çalışan ilk programın dosya adı.</summary>
    public static string? FirstIn(IReadOnlyList<string> folders, IReadOnlyList<string> paths) =>
        paths.FirstOrDefault(p => folders.Any(f => p.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) is { } hit
            ? Path.GetFileName(hit)
            : null;
}
