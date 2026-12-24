using Lancir.Core.Models;

namespace Lancir.Core.Services;

/// <summary>Kütüphane sıralaması. Arayüz oyunları sarmaladığı için oyunun kendisi <c>game</c> seçicisiyle alınır.</summary>
public static class LibrarySort
{
    /// <summary>Oynadıkça değişen sıralamalar: oynama bilgisi yenilenince liste yeniden sıralanmalıdır.</summary>
    public static bool DependsOnPlayStats(LibrarySortMode mode) => mode is LibrarySortMode.LastPlayed or LibrarySortMode.MostPlayed;

    public static List<T> Sort<T>(IEnumerable<T> items, LibrarySortMode mode, Func<T, LibraryGame> game) => mode switch
    {
        LibrarySortMode.Name => items.OrderBy(i => game(i).DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
        LibrarySortMode.AddedDate => items.OrderByDescending(i => game(i).AddedAtUtc).ToList(),
        // Yayınlanma tarihi olmayanlar sona gider.
        LibrarySortMode.ReleaseDate => items
            .OrderBy(i => game(i).ReleaseDateUtc is null)
            .ThenByDescending(i => game(i).ReleaseDateUtc)
            .ToList(),
        // Hiç oynanmayanlar sona gider; eşitler kendi içinde ada göre dizilir.
        LibrarySortMode.LastPlayed => items
            .OrderBy(i => game(i).LastPlayedUtc is null)
            .ThenByDescending(i => game(i).LastPlayedUtc)
            .ThenBy(i => game(i).DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList(),
        LibrarySortMode.MostPlayed => items
            .OrderByDescending(i => game(i).PlaytimeSeconds)
            .ThenBy(i => game(i).DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList(),
        _ => items.OrderBy(i => game(i).SortOrder).ThenByDescending(i => game(i).AddedAtUtc).ToList(),
    };
}
