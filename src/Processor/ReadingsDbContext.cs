using Microsoft.EntityFrameworkCore;

namespace Processor;

public sealed class ReadingsDbContext(DbContextOptions<ReadingsDbContext> options) : DbContext(options)
{
    public DbSet<Reading> Readings => Set<Reading>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var reading = modelBuilder.Entity<Reading>();
        reading.ToTable("Readings");
        reading.HasKey(row => row.Id);
        reading.Property(row => row.Id).HasDefaultValueSql("gen_random_uuid()");
        reading.Property(row => row.SourceId).HasMaxLength(255);
        reading.Property(row => row.Location).HasMaxLength(100);
        reading.Property(row => row.Type).HasMaxLength(50);
        reading.Property(row => row.Value).HasPrecision(18, 4);
        reading.Property(row => row.Unit).HasMaxLength(20);
        reading.Property(row => row.IngestedAt).HasColumnType("timestamp with time zone");
        reading.Property(row => row.CreatedAt).HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        reading.HasAlternateKey(row => new { row.SourceId, row.IngestedAt }).HasName("uq_readings_source_ingested");
        reading.HasIndex(row => new { row.Location, row.Type, row.IngestedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("idx_readings_location_type_time");
        reading.HasIndex(row => row.IngestedAt)
            .IsDescending(true)
            .HasDatabaseName("idx_readings_ingested_at");
    }
}
