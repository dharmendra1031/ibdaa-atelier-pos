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

    public DbSet<FreshCustomer> Customers => Set<FreshCustomer>();
    public DbSet<FreshUser> Users => Set<FreshUser>();
    public DbSet<FreshShopSettings> ShopSettings => Set<FreshShopSettings>();
    public DbSet<FreshPosTerminal> PosTerminals => Set<FreshPosTerminal>();

    public DbSet<FreshOrder> Orders => Set<FreshOrder>();
    public DbSet<FreshOrderItem> OrderItems => Set<FreshOrderItem>();
    public DbSet<FreshOrderItemMeasurement> OrderItemMeasurements => Set<FreshOrderItemMeasurement>();
    public DbSet<FreshTransactionRequest> TransactionRequests => Set<FreshTransactionRequest>();
    public DbSet<FreshFinancialTransaction> FinancialTransactions => Set<FreshFinancialTransaction>();

    public DbSet<FreshCashRegisterSession> CashRegisterSessions => Set<FreshCashRegisterSession>();
    public DbSet<FreshTailorSkill> TailorSkills => Set<FreshTailorSkill>();
    public DbSet<FreshProductionReservation> ProductionReservations => Set<FreshProductionReservation>();
    public DbSet<FreshShipment> Shipments => Set<FreshShipment>();
    public DbSet<FreshActivityLog> ActivityLogs => Set<FreshActivityLog>();
    public DbSet<FreshBackgroundJob> BackgroundJobs => Set<FreshBackgroundJob>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => throw new NotSupportedException("Fresh database context is read-only.");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Fresh database context is read-only.");
}
