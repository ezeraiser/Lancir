using Lancir.Core.Data;
using Lancir.Core.Models;
using Lancir.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lancir.Tests.Services;

/// <summary>
/// Başka bir bağlamın (süre takibi, eşleştirme, görsel sıkıştırma) yazdığı değişikliklerin kütüphanenin bağlamında
/// hemen görünmesi: eski önbellek kopyası döndürülmemeli ve kaydedilmeyi bekleyen kendi düzenlemelerimiz silinmemeli.
/// </summary>
public sealed class ExternalChangeRefreshTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<LibraryDbContext> _options;
    private readonly int _id;

    public ExternalChangeRefreshTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<LibraryDbContext>().UseSqlite(_connection).Options;
        using var db = new LibraryDbContext(_options);
        db.Database.EnsureCreated();
        var game = new LibraryGame { FolderPath = "C:/g1", DisplayName = "Eski ad" };
        db.Games.Add(game);
        db.SaveChanges();
        _id = game.Id;
    }

    private static LibraryService ServiceFor(LibraryDbContext db) => new(db, null!, null!, null!, null!, null!, null!, null!, null!, null!);

    private void RenameElsewhere(string name)
    {
        using var other = new LibraryDbContext(_options);
        other.Games.Single(g => g.Id == _id).DisplayName = name;
        other.SaveChanges();
    }

    [Fact]
    public async Task GetLibraryReturnsValuesAnotherContextSaved()
    {
        using var db = new LibraryDbContext(_options);
        var service = ServiceFor(db);
        var first = (await service.GetLibraryAsync()).Single();

        RenameElsewhere("Yeni ad");

        var again = (await service.GetLibraryAsync()).Single();
        Assert.Same(first, again); // aynı izlenen nesne, arayüzün tuttuğu kopya
        Assert.Equal("Yeni ad", again.DisplayName);
    }

    [Fact]
    public async Task PendingOwnEditsAreNotOverwrittenByARefresh()
    {
        using var db = new LibraryDbContext(_options);
        var service = ServiceFor(db);
        var game = (await service.GetLibraryAsync()).Single();
        game.Notes = "kaydedilmedi";

        RenameElsewhere("Yeni ad");
        await service.RefreshGameAsync(_id);
        await service.GetLibraryAsync();

        Assert.Equal("kaydedilmedi", game.Notes);
    }

    [Fact]
    public void SavingRaisesGamesSavedWithThePlayStatsFlag()
    {
        var events = new List<(IReadOnlyCollection<int> Ids, bool PlayStatsOnly)>();
        using var db = new LibraryDbContext(_options);
        // olay statik: paralel çalışan diğer testlerin kayıtları sayılmasın
        void Handler(LibraryDbContext sender, IReadOnlyCollection<int> ids, bool playStatsOnly)
        {
            if (ReferenceEquals(sender, db))
            {
                events.Add((ids, playStatsOnly));
            }
        }

        LibraryDbContext.GamesSaved += Handler;
        try
        {
            var game = db.Games.Single(g => g.Id == _id);
            game.PlaytimeSeconds += 60;
            db.SaveChanges();
            game.DisplayName = "Başka";
            db.SaveChanges();
        }
        finally
        {
            LibraryDbContext.GamesSaved -= Handler;
        }

        Assert.Equal(2, events.Count);
        Assert.Equal([_id], events[0].Ids);
        Assert.True(events[0].PlayStatsOnly);
        Assert.False(events[1].PlayStatsOnly);
    }

    public void Dispose() => _connection.Dispose();
}
