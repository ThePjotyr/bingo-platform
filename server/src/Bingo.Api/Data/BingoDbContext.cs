using Bingo.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bingo.Api.Data;

public sealed class BingoDbContext(DbContextOptions<BingoDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomMember> RoomMembers => Set<RoomMember>();
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SessionEntry> SessionEntries => Set<SessionEntry>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<Mark> Marks => Set<Mark>();
    public DbSet<SessionResult> SessionResults => Set<SessionResult>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no native timestamp type; everything is stored as UTC and read back as UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(32);
            e.Property(x => x.NormalizedUsername).HasMaxLength(32);
            e.Property(x => x.DisplayName).HasMaxLength(40);
            e.HasIndex(x => x.NormalizedUsername).IsUnique();
        });

        modelBuilder.Entity<Room>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Slug).HasMaxLength(80);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Theme).HasMaxLength(32);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<RoomMember>(e =>
        {
            e.HasKey(x => new { x.RoomId, x.UserId });
            e.HasOne(x => x.Room).WithMany(r => r.Members).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany(u => u.Memberships).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<Entry>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(200);
            e.HasOne(x => x.Room).WithMany(r => r.Entries).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.RoomId, x.Status });
        });

        modelBuilder.Entity<Invite>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(32);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne(x => x.Room).WithMany(r => r.Invites).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Schedule>(e =>
        {
            e.HasOne(x => x.Room).WithMany(r => r.Schedules).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Session>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(120);
            e.HasOne(x => x.Room).WithMany(r => r.Sessions).HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.RoomId, x.Status });
            e.HasIndex(x => new { x.RoomId, x.Number }).IsUnique();
        });

        modelBuilder.Entity<SessionEntry>(e =>
        {
            e.HasKey(x => new { x.SessionId, x.Index });
            e.Property(x => x.Text).HasMaxLength(200);
            e.HasOne(x => x.Session).WithMany(s => s.Entries).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Entry).WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Card>(e =>
        {
            e.HasKey(x => new { x.SessionId, x.UserId });
            e.HasOne(x => x.Session).WithMany(s => s.Cards).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Mark>(e =>
        {
            e.HasOne(x => x.Session).WithMany(s => s.Marks).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.SessionId, x.UserId, x.EntryIndex }).IsUnique();
        });

        modelBuilder.Entity<SessionResult>(e =>
        {
            e.HasKey(x => new { x.SessionId, x.UserId });
            e.HasOne(x => x.Session).WithMany(s => s.Results).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
        });
    }

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v : v.Value.ToUniversalTime()) : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
