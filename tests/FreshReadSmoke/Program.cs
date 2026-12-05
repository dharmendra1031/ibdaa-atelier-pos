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
Require(db.Model.GetEntityTypes().Count() == 12, "Read model count");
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
Require(await db.Customers.CountAsync() == 10001, "Customer benchmark count");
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
    "UPDATE dbo.Products SET IsActive=1 WHERE ProductCode='IBD-WEB-001'"
})
{
    await using var command = new SqlCommand(statement, sqlConnection);
    try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("Forbidden SQL accepted"); }
    catch (SqlException ex) when (ex.Number == 229 || ex.Number == 230) { }
}
Require(!await db.Products.AnyAsync(p => p.IsActive), "Product activation must remain blocked");
Console.WriteLine("EF MASTER READ PASS: customer, user metadata, shop settings, terminal; five sensitive access/write denials.");
Console.WriteLine("EF READ SMOKE PASS: 12 mapped tables; read-only context and SQL permissions verified.");
