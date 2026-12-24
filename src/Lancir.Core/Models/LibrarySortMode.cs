namespace Lancir.Core.Models;

/// <summary>Kütüphanenin sıralama seçenekleri; ayarlara adıyla yazılır (AppSettings.LibrarySortMode).</summary>
public enum LibrarySortMode
{
    Custom,
    Name,
    AddedDate,
    ReleaseDate,
    LastPlayed,
    MostPlayed,
}
