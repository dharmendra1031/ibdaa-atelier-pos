using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

var cs = Environment.GetEnvironmentVariable("IBDAA_FRESH_CI_CONNECTION")
    ?? throw new InvalidOperationException("Isolated CI connection required.");
var connection = new SqlConnectionStringBuilder(cs);
if (connection.InitialCatalog != "IbdaaAtelier_Fresh_Dev" ||
    connection.UserID != "ibdaa_ci_ef_reader" ||
    Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
    throw new InvalidOperationException("Only the isolated CI database and reader are permitted.");
await using var db = new FreshAtelierReadDbContext(
    new DbContextOptionsBuilder<FreshAtelierReadDbContext>().UseSqlServer(cs).Options);
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
Require(await db.Database.SqlQueryRaw<string>("SELECT DB_NAME() AS [Value]").SingleAsync()
    == "IbdaaAtelier_Fresh_Dev", "Wrong database");
Require(db.Model.GetEntityTypes().Count() == 23, "Read model count");
Require(await db.Categories.CountAsync() == 5, "Categories");
Require(await db.Products.CountAsync() == 45, "Products");
Require(await db.MeasurementDefinitions.CountAsync() == 232, "Measurements");
Require(await db.Countries.CountAsync() == 6, "Countries");
Require(!await db.Products.AnyAsync(p => p.IsActive), "Seed products must remain inactive");
Require(!await db.Categories.AnyAsync(c => c.IsActive), "Seed categories must remain inactive");
var product = await db.Products.SingleAsync(p => p.ProductCode == "IBD-WEB-001");
Require(product.Name == "Al Fursan Djellaba" && product.NameAr == "جلابة الفرسان" &&
    product.RegularPrice == 20.000m && product.RowVersion.Length == 8 &&
    product.DiscountPrice is null, "Product bilingual/decimal/rowversion mapping");
var catalogue = await (from p in db.Products join c in db.Categories
    on new { p.CategoryId, p.CategoryType } equals new { c.CategoryId, c.CategoryType }
    orderby c.DisplayOrder, p.DisplayOrder, p.ProductId
    select new { p.ProductCode, Category = c.Name, p.NameAr, p.RegularPrice }).ToListAsync();
Require(catalogue.Count == 45 && catalogue.All(x => !string.IsNullOrWhiteSpace(x.NameAr)), "Catalogue join");
var chest = await db.MeasurementDefinitions.SingleAsync(m => m.ProductId == product.ProductId && m.FieldCode == "chest");
Require(chest.NameAr == "الصدر" && chest.Unit == "cm" && chest.IsRequired && chest.InputType == 1, "Dynamic measurement mapping");
var options = await db.ProductOptions.Where(o => o.ProductId == product.ProductId).ToListAsync();
Require(options.Count == 2 && options.Any(o => o.OptionType == 1) && options.Any(o => o.OptionType == 2), "Typed options");
var size = options.Single(o => o.OptionType == 1);
var chart = await db.SizeChartValues.SingleAsync(s => s.SizeOptionId == size.OptionId && s.MeasurementId == chest.MeasurementId);
Require(chart.Value == 100m && chart.ProductId == product.ProductId, "Size chart composite key");
var image = await db.ProductImages.SingleAsync(i => i.ProductId == product.ProductId);
Require(image.IsPrimary && image.ImagePath == "ci/fixture.webp", "Image mapping (synthetic fixture)");
var guide = await db.SizeGuides.SingleAsync(g => g.Name == "CI EF guide");
using var guideJson = JsonDocument.Parse(guide.GuideJson);
Require(guideJson.RootElement.ValueKind == JsonValueKind.Object && !guide.IsActive, "Size guide JSON");
var countries = await db.Countries.OrderBy(c => c.CountryCode).ToListAsync();
Require(countries.All(c => c.ShippingCharge is null && c.DeliveryDays == (c.CountryCode == "KW" ? 10 : 14)), "Country delivery rules");
foreach (var country in countries) using (JsonDocument.Parse(country.AddressRulesJson)) { }
Require(!db.ChangeTracker.Entries().Any(), "Unexpected tracked entities");
try { await db.SaveChangesAsync(); throw new InvalidOperationException("SaveChanges accepted"); }
catch (NotSupportedException) { }
Console.WriteLine("EF CATALOGUE READ PASS: eight tables, bilingual catalogue, typed options, measurements, size chart, image fixture, guide and country policies.");
var customer = await db.Customers.SingleAsync(x => x.Mobile == "+96500000000");
Require(customer.Name == "CI customer" && customer.NameAr is null && customer.AddressJson is null &&
    customer.RowVersion.Length == 8 && customer.CreatedAtUtc.Year >= 2026, "Customer mapping");
Require(await db.Database.SqlQueryRaw<long>("SELECT COUNT_BIG(CustomerId) AS [Value] FROM dbo.Customers").SingleAsync() == 10001, "Customer benchmark count");
var customerCountry = await (from c in db.Customers join co in db.Countries on c.CountryId equals co.CountryId
    where c.CustomerId == customer.CustomerId select co.CountryCode).SingleAsync();
Require(customerCountry == "KW", "Customer country join");
var users = await db.Users.OrderBy(x => x.EmployeeCode).ToListAsync();
Require(users.Count == 2 && users.All(u => !u.IsActive && u.AuthVersion == 1 &&
    u.RowVersion.Length == 8 && u.PermissionMask == 0 && u.GrantablePermissionMask == 0), "User defaults");
var owner = users.Single(u => u.EmployeeCode == "CI-O");
var tailor = users.Single(u => u.EmployeeCode == "CI-T");
Require(owner.Role == 1 && owner.DailyWorkMinutes is null && tailor.Role == 5 &&
    tailor.DailyWorkMinutes == 480 && tailor.LeaveJson is null, "Role and capacity mapping");
var settings = await db.ShopSettings.SingleAsync();
using var settingsJson = JsonDocument.Parse(settings.SettingsJson);
Require(settings.SettingsId == 1 && settings.StoreCode == "CI-TEST-ONLY" &&
    settings.BusinessName == "IBDAA Atelier" && settings.BusinessNameAr == "إبداع أتيليه" &&
    settings.WhatsApp == "+96598713551" && settings.EnableCashRegister &&
    !settings.EnableDiscount && settings.WorkingDaysMask == 127 && settings.AlertBeforeDays == 2 &&
    settings.RowVersion.Length == 8 &&
    settingsJson.RootElement.GetProperty("currency").GetString() == "KWD" &&
    !settingsJson.RootElement.GetProperty("setupComplete").GetBoolean() &&
    !settingsJson.RootElement.GetProperty("calendarConfirmed").GetBoolean(), "Shop settings mapping");
var terminal = await db.PosTerminals.SingleAsync();
Require(terminal.TerminalCode == "CI-POS" && terminal.TerminalName == "CI counter" &&
    terminal.PaperType == 1 && terminal.PrinterName is null, "Terminal mapping");
Require(!db.ChangeTracker.Entries().Any(), "Unexpected tracked master entities");
// Verify the actual SELECT-only principal cannot read sensitive columns or mutate catalogue.
await db.Database.OpenConnectionAsync();
var sqlConnection = (SqlConnection)db.Database.GetDbConnection();
foreach (var statement in new[] {
    "SELECT PasswordHash FROM dbo.Users",
    "SELECT Mobile FROM dbo.Users",
    "SELECT ProtectedNationalId FROM dbo.Customers",
    "SELECT TokenHash FROM dbo.PosTerminals",
    "SELECT Fingerprint FROM dbo.TransactionRequests",
    "SELECT ShipmentRequestKey FROM dbo.Shipments",
    "SELECT AddressSnapshotJson FROM dbo.Shipments",
    "SELECT ChangesJson FROM dbo.ActivityLogs",
    "SELECT Remarks FROM dbo.ActivityLogs",
    "SELECT RequestKey FROM dbo.BackgroundJobs",
    "SELECT PayloadJson FROM dbo.BackgroundJobs",
    "SELECT ClaimToken FROM dbo.BackgroundJobs",
    "SELECT ErrorMessage FROM dbo.BackgroundJobs",
    "UPDATE dbo.FinancialTransactions SET Amount=1 WHERE TransactionId=1",
    "UPDATE dbo.Products SET IsActive=1 WHERE ProductCode='IBD-WEB-001'"
})
{
    await using var command = new SqlCommand(statement, sqlConnection);
    try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("Forbidden SQL accepted"); }
    catch (SqlException ex) when (ex.Number == 229 || ex.Number == 230) { }
}
Require(!await db.Products.AnyAsync(p => p.IsActive), "Product activation must remain blocked");
Console.WriteLine("EF MASTER READ PASS: customer, user metadata, shop settings, terminal; 15 sensitive access/write denials.");
// Reference fixture plus synthetic benchmark rows are already committed in disposable SQL.
Require(await db.Orders.LongCountAsync() == 100001, "Order count");
Require(await db.OrderItems.LongCountAsync() == 300003, "Order item count");
Require(await db.FinancialTransactions.LongCountAsync() == 100008, "Ledger count");
Require(await db.Database.SqlQueryRaw<long>("SELECT COUNT_BIG(RequestId) AS [Value] FROM dbo.TransactionRequests").SingleAsync() == 200008, "Request count");
var order = await db.Orders.SingleAsync(o => o.CustomerId == customer.CustomerId);
Require(order.CustomerName == customer.Name && order.CountryId == customer.CountryId &&
    order.SalesChannel == 1 && order.InvoiceNumber.StartsWith("IBD-S-") &&
    order.GrandTotal == 60.000m && order.Subtotal == 60m && order.DiscountAmount == 0m &&
    order.ShippingCharge == 0m && !order.IsCOD && order.RowVersion.Length == 8 &&
    order.DeliveryDate >= DateOnly.FromDateTime(order.CreatedAtUtc), "Order invoice snapshot and date mapping");
using (var invoiceJson = JsonDocument.Parse(order.InvoiceSnapshotJson))
    Require(invoiceJson.RootElement.ValueKind == JsonValueKind.Object, "Invoice snapshot JSON");
var creation = await db.TransactionRequests.SingleAsync(r => r.RequestId == order.CreationRequestId);
Require(creation.RequestType == 1 && creation.UserId == owner.UserId && creation.RequestKey != Guid.Empty, "Creation request link");
var items = await db.OrderItems.Where(i => i.OrderId == order.OrderId).OrderBy(i => i.OrderItemId).ToListAsync();
Require(items.Count == 3 && items.Sum(i => i.LineTotal) == order.Subtotal &&
    items.All(i => i.Quantity == 1 && i.UnitPrice == 20m && i.RowVersion.Length == 8 &&
        i.AssignedTailorId == tailor.UserId), "Order line snapshots");
var measured = items.Single(i => i.SizeOptionId != null);
Require(measured.SizeOptionId == size.OptionId && measured.ColorOptionId == options.Single(o => o.OptionType == 2).OptionId &&
    measured.SizeOptionType == 1 && measured.ColorOptionType == 2 &&
    measured.ProductNameAr == product.NameAr && measured.RequiredWorkMinutes == 120, "Historical garment options");
var measurement = await db.OrderItemMeasurements.SingleAsync(m => m.OrderItemId == measured.OrderItemId && m.MeasurementId == chest.MeasurementId);
Require(measurement.MeasurementNameAr == "الصدر" && measurement.NumericValue == 100.00m &&
    measurement.TextValue is null && measurement.InputType == 1 && measurement.Unit == "cm", "Measurement snapshot and composite key");
var ledger = await (from t in db.FinancialTransactions
    join r in db.TransactionRequests on t.RequestId equals r.RequestId
    where t.OrderId == order.OrderId
    orderby t.TransactionId
    select new { Transaction = t, RequestType = r.RequestType, r.RequestKey }).ToListAsync();
Require(ledger.Count == 7 && ledger.All(x => x.RequestKey != Guid.Empty &&
    x.Transaction.Amount > 0 && ((x.Transaction.TransactionType == 1 && x.RequestType == 2) ||
    (x.Transaction.TransactionType == 2 && x.RequestType == 3))), "Ledger and request integrity");
var net = ledger.Sum(x => x.Transaction.TransactionType == 1 ? x.Transaction.Amount : -x.Transaction.Amount);
var cashNet = ledger.Where(x => x.Transaction.PaymentMethod == 1)
    .Sum(x => x.Transaction.TransactionType == 1 ? x.Transaction.Amount : -x.Transaction.Amount);
Require(net == 57m && order.GrandTotal - net == 3m && cashNet == 4m, "Order payment reconciliation");
var tender = ledger.Single(x => x.Transaction.TenderedAmount.HasValue).Transaction;
Require(tender.TenderedAmount == 10m && tender.ChangeAmount == 5m && tender.Amount == 5m &&
    tender.RegisterSessionId.HasValue && tender.LineNo == 1, "Cash tender/change mapping");
var replay = await db.TransactionRequests.SingleAsync(r => r.RequestKey == Guid.Parse("f1010000-0000-4000-8000-000000000001"));
Require(await db.FinancialTransactions.CountAsync(t => t.RequestId == replay.RequestId) == 1, "Duplicate replay ledger");
var expense = await db.FinancialTransactions.SingleAsync(t => t.TransactionType == 3);
Require(expense.OrderId is null && expense.RegisterSessionId.HasValue && expense.Amount == 1m, "Nullable expense order");
Require(!db.ChangeTracker.Entries().Any(), "Unexpected tracked transaction entities");
Console.WriteLine("EF TRANSACTION READ PASS: 100001 orders, 300003 items, 100008 ledger entries, 200008 requests; original invoice 60.000, net 57.000, outstanding 3.000 KWD.");
// Operational read acceptance: reference ledger + explicitly synthetic shipping/job fixtures.
var registers = await db.CashRegisterSessions.OrderBy(s => s.SessionId).ToListAsync();
Require(registers.Count == 3 && registers.Select(s => s.ExpectedCash).SequenceEqual(new decimal?[] {13m,7m,3m}) &&
    registers.All(s => s.ExpectedCash == s.CountedCash && s.ClosedAtUtc >= s.OpenedAtUtc &&
        s.ClosedByUserId == owner.UserId && s.OpenedByUserId == owner.UserId &&
        s.TerminalId == terminal.TerminalId && s.ApprovedAtUtc is null && s.ApprovedByUserId is null), "Register closures");
foreach (var register in registers)
{
    var movements = await db.FinancialTransactions.Where(t => t.RegisterSessionId == register.SessionId && t.PaymentMethod == 1).ToListAsync();
    var expected = register.OpeningCash + movements.Sum(t => t.TransactionType is 1 or 4 or 5 ? t.Amount : -t.Amount);
    Require(expected == register.ExpectedCash, "Register ledger reconciliation");
}
var skill = await db.TailorSkills.SingleAsync(s => s.TailorId == tailor.UserId && s.CategoryId == product.CategoryId);
Require(skill.MinutesPerPiece == 120 && skill.IsActive, "Tailor skill composite key");
var reservations = await (from r in db.ProductionReservations join i in db.OrderItems on r.OrderItemId equals i.OrderItemId
    where i.OrderId == order.OrderId select r).ToListAsync();
Require(reservations.Count == 2 && reservations.Sum(r => r.ReservedMinutes) == 360 &&
    reservations.All(r => r.TailorId == tailor.UserId && r.Status == 1) &&
    reservations.Select(r => r.WorkDate).Distinct().Count() == 1 &&
    reservations.Sum(r => r.ReservedMinutes) <= tailor.DailyWorkMinutes, "Tailor original order capacity");
Require(await db.Database.SqlQueryRaw<long>("SELECT COUNT_BIG(ReservationId) AS [Value] FROM dbo.ProductionReservations").SingleAsync() == 367, "Reservation benchmark count");
var shipment = await db.Shipments.SingleAsync();
var shippedOrder = await db.Orders.SingleAsync(o => o.OrderId == shipment.OrderId);
Require(shipment.CountryId == shippedOrder.CountryId && shippedOrder.FulfillmentType == 2 && shippedOrder.IsCOD &&
    shipment.Weight == 1.250m && shipment.Pieces == 3 && shipment.CODAmount == 20m &&
    shipment.ShippingCost == 0m && shipment.Status == 1 && shipment.RowVersion.Length == 8 &&
    shipment.TrackingNumber is null && shipment.CourierReference is null && shipment.ShippedAtUtc is null &&
    shipment.DeliveredAtUtc is null && shipment.LastSyncAtUtc is null, "Synthetic shipment mapping");
var audit = await db.ActivityLogs.SingleAsync(a => a.OrderId == order.OrderId && a.OrderItemId == measured.OrderItemId);
Require(audit.UserId == owner.UserId && audit.EntityId == measured.OrderItemId &&
    audit.OldStatus == 1 && audit.NewStatus == 2 && audit.EventType == 1, "Audit metadata mapping");
var jobs = await db.BackgroundJobs.Where(j => j.OrderId == order.OrderId).OrderBy(j => j.JobType).ToListAsync();
Require(jobs.Count == 3, "Job count");
var receiptJob = jobs.Single(j => j.JobType == 1);
var cardJob = jobs.Single(j => j.JobType == 2);
var notificationJob = jobs.Single(j => j.JobType == 3);
Require(receiptJob.Status == 1 && receiptJob.Attempts == 0 && receiptJob.TerminalId == terminal.TerminalId &&
    receiptJob.OrderItemId is null && receiptJob.LeaseUntilUtc is null, "Pending receipt metadata");
Require(cardJob.Status == 2 && cardJob.Attempts == 1 && cardJob.TerminalId == terminal.TerminalId &&
    cardJob.OrderItemId == measured.OrderItemId && cardJob.LeaseUntilUtc.HasValue &&
    cardJob.CompletedAtUtc is null, "Claimed job metadata");
Require(notificationJob.Status == 3 && notificationJob.Attempts == 1 && notificationJob.TerminalId is null &&
    notificationJob.CompletedAtUtc.HasValue && notificationJob.LeaseUntilUtc is null &&
    notificationJob.ExternalReference == "CI-NOT-SENT", "Synthetic completed job metadata");
Require(!db.ChangeTracker.Entries().Any(), "Unexpected tracked operational entities");
Console.WriteLine("EF OPERATIONS READ PASS: three reconciled registers, tailor skills and capacity, synthetic draft shipment, audit metadata and three job states.");
Console.WriteLine("EF READ SMOKE PASS: 23 mapped tables; read-only context and SQL permissions verified.");
