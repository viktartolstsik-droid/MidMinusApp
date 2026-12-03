using Microsoft.EntityFrameworkCore;

namespace GraphQL;

public sealed class ReadingsDbContext(DbContextOptions<ReadingsDbContext> options) : DbContext(options)
{
    public DbSet<Reading> Readings => Set<Reading>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var reading = modelBuilder.Entity<Reading>();
        reading.ToTable("Readings");
        reading.HasKey(row => row.Id);
        reading.Property(row => row.SourceId).HasMaxLength(255);
        reading.Property(row => row.Location).HasMaxLength(100);
        reading.Property(row => row.Type).HasMaxLength(50);
        reading.Property(row => row.Value).HasPrecision(18, 4);
        reading.Property(row => row.Unit).HasMaxLength(20);
        reading.Property(row => row.IngestedAt).HasColumnType("timestamp with time zone");
        reading.Property(row => row.CreatedAt).HasColumnType("timestamp with time zone");
        reading.HasIndex(row => new { row.Location, row.Type, row.IngestedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("idx_readings_location_type_time");
        reading.HasIndex(row => row.IngestedAt)
            .IsDescending(true)
            .HasDatabaseName("idx_readings_ingested_at");

        modelBuilder.HasDbFunction(typeof(ReadingsDbContext).GetMethod(nameof(TruncateIngestedAt))!)
            .HasName("date_trunc")
            .IsBuiltIn();
    }

    public static DateTimeOffset TruncateIngestedAt(string field, DateTimeOffset value, string timeZone) =>
        throw new InvalidOperationException("TruncateIngestedAt is translated to date_trunc.");
}
