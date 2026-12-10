using Lancir.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Lancir.Core.Data;

public sealed class LibraryDbContext : DbContext
{
    public LibraryDbContext(DbContextOptions<LibraryDbContext> options) : base(options)
    {
    }

    public DbSet<LibraryGame> Games => Set<LibraryGame>();

    /// <summary>
    /// Bir bağlam oyun kayıtlarını (LibraryGame) yazdıktan sonra tetiklenir: gönderen bağlam ve değişen oyun kimlikleri.
    /// Birden çok bağlam aynı veritabanına yazdığı için (süre takibi, toplu eşleştirme, görsel sıkıştırma, ayrıntı penceresi)
    /// arayüzün tuttuğu bağlam bu olayla değişikliği öğrenip kendi kopyasını yeniler; böylece değişiklik hemen görünür.
    /// </summary>
    public static event Action<LibraryDbContext, IReadOnlyCollection<int>, bool>? GamesSaved;

    /// <summary>Yalnızca oynama istatistikleri değiştiyse (süre takibi) arayüz ağır yeniden kurulumu atlayabilir.</summary>
    private static readonly HashSet<string> PlayStatProperties =
        [nameof(LibraryGame.PlaytimeSeconds), nameof(LibraryGame.LastPlayedUtc), nameof(LibraryGame.PlayCount)];

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var changed = ChangedGames();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        RaiseGamesSaved(changed);
        return result;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var changed = ChangedGames();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        RaiseGamesSaved(changed);
        return result;
    }

    private (List<LibraryGame> Games, bool PlayStatsOnly) ChangedGames()
    {
        var entries = ChangeTracker.Entries<LibraryGame>()
            .Where(e => e.State is EntityState.Modified or EntityState.Added or EntityState.Deleted)
            .ToList();
        var playStatsOnly = entries.All(e => e.State == EntityState.Modified
            && e.Properties.Where(p => p.IsModified).All(p => PlayStatProperties.Contains(p.Metadata.Name)));
        return (entries.Select(e => e.Entity).ToList(), playStatsOnly);
    }

    private void RaiseGamesSaved((List<LibraryGame> Games, bool PlayStatsOnly) changed)
    {
        if (changed.Games.Count > 0)
        {
            GamesSaved?.Invoke(this, changed.Games.Select(g => g.Id).Distinct().ToList(), changed.PlayStatsOnly);
        }
    }

    public DbSet<PlaySession> PlaySessions => Set<PlaySession>();

    public DbSet<WatchedFolder> WatchedFolders => Set<WatchedFolder>();

    public DbSet<IgnoredExecutable> IgnoredExecutables => Set<IgnoredExecutable>();

    public DbSet<IgnoredFolder> IgnoredFolders => Set<IgnoredFolder>();

    public DbSet<GamePerformanceSnapshot> GamePerformanceSnapshots => Set<GamePerformanceSnapshot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LibraryGame>(entity =>
        {
            entity.HasIndex(g => g.FolderPath).IsUnique();
        });

        modelBuilder.Entity<PlaySession>(entity =>
        {
            entity.HasIndex(s => new { s.GameId, s.StartedAtUtc });
        });

        modelBuilder.Entity<WatchedFolder>(entity =>
        {
            entity.HasIndex(f => f.Path).IsUnique();
        });

        modelBuilder.Entity<IgnoredExecutable>(entity =>
        {
            entity.HasIndex(e => e.ExecutablePath).IsUnique();
        });

        modelBuilder.Entity<IgnoredFolder>(entity =>
        {
            entity.HasIndex(f => f.FolderPath).IsUnique();
        });

        modelBuilder.Entity<GamePerformanceSnapshot>(entity =>
        {
            entity.HasIndex(s => new { s.GameId, s.RecordedAtUtc });
        });
    }
}
