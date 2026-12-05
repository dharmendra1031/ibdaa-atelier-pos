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
Require(db.Model.GetEntityTypes().Count() == 8, "Read model count");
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
Console.WriteLine("EF READ SMOKE PASS: eight mapped tables, bilingual catalogue, typed options, measurements, size chart, image fixture, guide and country policies; no writes.");
