namespace Lancir.Core.Services;

public enum NavigationDirection
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>Ok tuşlarının seçimi hangi oyuna taşıyacağını hesaplar (kutucuklarda satır satır, listede tek sütun).</summary>
public static class LibraryNavigation
{
    /// <summary>
    /// Yeni sıra; gidilecek yer yoksa aynı sıra, liste boşsa -1. Seçim yoksa (<paramref name="current"/> &lt; 0) ilk oyun.
    /// Sol/sağ satır sonunda komşu satıra geçer; aşağı, altı boş olan sütundan son oyuna iner.
    /// </summary>
    public static int Move(int current, int count, int columns, NavigationDirection direction)
    {
        if (count <= 0)
        {
            return -1;
        }

        if (current < 0 || current >= count)
        {
            return 0;
        }

        columns = Math.Max(1, columns);
        switch (direction)
        {
            case NavigationDirection.Left:
                return columns > 1 ? Math.Max(0, current - 1) : current;
            case NavigationDirection.Right:
                return columns > 1 ? Math.Min(count - 1, current + 1) : current;
            case NavigationDirection.Up:
                return current >= columns ? current - columns : current;
            default:
                var onLastRow = current / columns == (count - 1) / columns;
                return onLastRow ? current : Math.Min(count - 1, current + columns);
        }
    }
}
