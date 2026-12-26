using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using RemoteController.Data.Entities;

namespace RemoteController.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<UserRecord> Users => Set<UserRecord>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserRecord>(user =>
        {
            user.Property(x => x.Username).HasMaxLength(64);
            user.Property(x => x.NormalizedUsername).HasMaxLength(64);
            user.Property(x => x.DisplayName).HasMaxLength(128);
            user.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);

            // SQLite allows multiple nulls in unique index.
            user.HasIndex(x => x.NormalizedUsername).IsUnique();
            user.HasIndex(x => x.GoogleSubject).IsUnique();
        });

        modelBuilder.Entity<UserSession>(session =>
        {
            session.Property(x => x.DeviceInfo).HasMaxLength(256);
            session.HasIndex(x => x.TokenHash).IsUnique();
            session.HasOne(x => x.User)
                .WithMany(x => x.Sessions)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// SQLite does not store kind of date, so without this converter UTC dates are read as unspecified.
    /// </summary>
    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        x => x.ToUniversalTime(),
        x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
}
