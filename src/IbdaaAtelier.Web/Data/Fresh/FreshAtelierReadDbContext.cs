using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Data.Fresh;

// Intentionally not registered in the existing web application. No schema creation or writes.
public sealed class FreshAtelierReadDbContext(DbContextOptions<FreshAtelierReadDbContext> options) : DbContext(options)
{
    public DbSet<FreshCategory> Categories => Set<FreshCategory>();
    public DbSet<FreshProduct> Products => Set<FreshProduct>();
    public DbSet<FreshProductImage> ProductImages => Set<FreshProductImage>();
    public DbSet<FreshProductOption> ProductOptions => Set<FreshProductOption>();
    public DbSet<FreshMeasurementDefinition> MeasurementDefinitions => Set<FreshMeasurementDefinition>();
    public DbSet<FreshSizeGuide> SizeGuides => Set<FreshSizeGuide>();
    public DbSet<FreshSizeChartValue> SizeChartValues => Set<FreshSizeChartValue>();
    public DbSet<FreshCountry> Countries => Set<FreshCountry>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => throw new NotSupportedException("Fresh catalogue context is read-only.");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Fresh catalogue context is read-only.");
}
