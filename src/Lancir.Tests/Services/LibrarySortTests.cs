using Lancir.Core.Models;
using Lancir.Core.Services;

namespace Lancir.Tests.Services;

public sealed class LibrarySortTests
{
    private static readonly DateTime Day = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static LibraryGame Game(string name, int? playedDay = null, long seconds = 0, int order = 0) => new()
    {
        FolderPath = "C:/" + name,
        DisplayName = name,
        LastPlayedUtc = playedDay is { } d ? Day.AddDays(d) : null,
        PlaytimeSeconds = seconds,
        SortOrder = order,
        AddedAtUtc = Day,
    };

    private static string Order(LibrarySortMode mode, params LibraryGame[] games) =>
        string.Join(",", LibrarySort.Sort(games, mode, g => g).Select(g => g.DisplayName));

    [Fact]
    public void LastPlayedPutsTheNewestFirstAndNeverPlayedLastByName() =>
        Assert.Equal("Yeni,Eski,A,B", Order(LibrarySortMode.LastPlayed, Game("B"), Game("Eski", 1), Game("A"), Game("Yeni", 5)));

    [Fact]
    public void MostPlayedPutsTheLongestFirstAndEqualTimesByName() =>
        Assert.Equal("Çok,Az,A,B",
            Order(LibrarySortMode.MostPlayed, Game("B"), Game("Az", seconds: 60), Game("A"), Game("Çok", seconds: 7200)));

    [Fact]
    public void MostPlayedIgnoresWhenTheGameWasPlayed() =>
        Assert.Equal("Uzun,Kısa", Order(LibrarySortMode.MostPlayed, Game("Kısa", 9, 10), Game("Uzun", 1, 500)));

    [Fact]
    public void CustomKeepsTheUsersOrder() =>
        Assert.Equal("1,2,3", Order(LibrarySortMode.Custom, Game("3", order: 3), Game("1", 1, order: 1), Game("2", 5, 99, 2)));

    [Theory]
    [InlineData(LibrarySortMode.LastPlayed, true)]
    [InlineData(LibrarySortMode.MostPlayed, true)]
    [InlineData(LibrarySortMode.Custom, false)]
    [InlineData(LibrarySortMode.Name, false)]
    public void OnlyThePlayStatSortsFollowThePlaytime(LibrarySortMode mode, bool expected) =>
        Assert.Equal(expected, LibrarySort.DependsOnPlayStats(mode));

    /// <summary>Seçim ayarlara adıyla yazılıp adından geri okunur: adlar değişirse kayıtlı seçim kaybolur.</summary>
    [Theory]
    [InlineData("Custom")]
    [InlineData("Name")]
    [InlineData("AddedDate")]
    [InlineData("ReleaseDate")]
    [InlineData("LastPlayed")]
    [InlineData("MostPlayed")]
    public void SavedNamesStayReadable(string saved) =>
        Assert.True(Enum.TryParse<LibrarySortMode>(saved, out var mode) && mode.ToString() == saved);
}
