using Lancir.Core.Services;

namespace Lancir.Tests.Services;

public sealed class LibraryNavigationTests
{
    // 3 sütun, 8 oyun: 0 1 2 / 3 4 5 / 6 7
    [Theory]
    [InlineData(4, NavigationDirection.Left, 3)]
    [InlineData(3, NavigationDirection.Left, 2)]
    [InlineData(0, NavigationDirection.Left, 0)]
    [InlineData(2, NavigationDirection.Right, 3)]
    [InlineData(7, NavigationDirection.Right, 7)]
    [InlineData(4, NavigationDirection.Up, 1)]
    [InlineData(1, NavigationDirection.Up, 1)]
    [InlineData(1, NavigationDirection.Down, 4)]
    [InlineData(5, NavigationDirection.Down, 7)] // altı boş: son oyuna iner
    [InlineData(6, NavigationDirection.Down, 6)]
    public void MovesInTheGrid(int from, NavigationDirection direction, int expected) =>
        Assert.Equal(expected, LibraryNavigation.Move(from, 8, 3, direction));

    [Theory]
    [InlineData(1, NavigationDirection.Down, 2)]
    [InlineData(1, NavigationDirection.Up, 0)]
    [InlineData(2, NavigationDirection.Down, 2)]
    [InlineData(1, NavigationDirection.Left, 1)]
    [InlineData(1, NavigationDirection.Right, 1)]
    public void MovesInTheList(int from, NavigationDirection direction, int expected) =>
        Assert.Equal(expected, LibraryNavigation.Move(from, 3, 1, direction));

    [Fact]
    public void WithoutASelectionTheFirstGameIsChosen() =>
        Assert.Equal(0, LibraryNavigation.Move(-1, 5, 3, NavigationDirection.Down));

    [Fact]
    public void AnEmptyListHasNothingToChoose() =>
        Assert.Equal(-1, LibraryNavigation.Move(-1, 0, 3, NavigationDirection.Down));
}
