using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using UrlShortener.Core;

namespace UrlShortener.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Link> Links => Set<Link>();
    public DbSet<Click> Clicks => Set<Click>();

    // SQL Server returns datetime2 as Kind=Unspecified; mark everything as UTC so it serializes with a 'Z'.
    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    private class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Link>(e =>
        {
            // Base62 codes are case-sensitive ("A" != "a"); the default SQL Server collation would make them collide.
            e.Property(l => l.Code).HasMaxLength(32).IsRequired().UseCollation("Latin1_General_100_CS_AS");
            e.Property(l => l.OriginalUrl).HasMaxLength(UrlValidator.MaxUrlLength).IsRequired();
            e.Property(l => l.ManageTokenHash).HasMaxLength(64);
            e.HasIndex(l => l.Code).IsUnique();
        });

        modelBuilder.Entity<Click>(e =>
        {
            e.Property(c => c.Referrer).HasMaxLength(255);
            e.Property(c => c.UserAgent).HasMaxLength(300);
            e.Property(c => c.IpHash).HasMaxLength(64);
            e.HasOne<Link>().WithMany().HasForeignKey(c => c.LinkId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.LinkId, c.ClickedAt });
        });
    }
}

/// <summary>Lets `dotnet ef` create migrations without booting the web host.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=UrlShortener;User Id=sa;Password=unused;TrustServerCertificate=True")
            .Options);
}
