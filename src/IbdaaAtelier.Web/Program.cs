using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using IbdaaAtelier.Web.Controllers;
using IbdaaAtelier.Web.Data;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Models.Security;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// A published application always runs the current system. The compatibility
// path is restricted to development while the legacy regression suite is retired.
var freshOnly = !builder.Environment.IsDevelopment() ||
    builder.Configuration.GetValue<bool>("FreshAuth:FreshOnly");
var freshAuthEnabled = freshOnly || builder.Configuration.GetValue<bool>("FreshAuth:Enabled");
var mvc = builder.Services.AddControllersWithViews();
if (freshOnly)
    mvc.ConfigureApplicationPartManager(manager =>
        manager.FeatureProviders.Add(new FreshOnlyControllerFeatureProvider()));
// Product image validation is shared by the current and legacy catalogues.
builder.Services.AddScoped<ProductImageFiles>();

// Legacy database and services must not be registered in the FreshOnly host.
if (!freshOnly)
{
    builder.Services.AddDbContext<AtelierDbContext>(options =>
        options.UseSqlServer(builder.Configuration.GetConnectionString("AtelierDb")));
    builder.Services.AddScoped<IPasswordHasher<ShopUser>, PasswordHasher<ShopUser>>();
    builder.Services.AddScoped<OrderLineBuilder>();
    builder.Services.AddScoped<PosOrderService>();
    builder.Services.AddScoped<PaymentService>();
    builder.Services.AddScoped<RefundService>();
    builder.Services.AddScoped<OrderStatusService>();
    builder.Services.AddScoped<InvoiceReportService>();
    builder.Services.AddScoped<PrintQueueService>();
    builder.Services.AddScoped<CashRegisterService>();

    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/Auth/Login";
            options.AccessDeniedPath = "/Auth/Denied";
            options.Cookie.Name = "IbdaaAtelier.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.Events.OnValidatePrincipal = async context =>
            {
                var identity = context.Principal;
                if (identity is null ||
                    !int.TryParse(identity.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                    userId <= 0)
                {
                    context.RejectPrincipal();
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AtelierDbContext>();
                var user = await db.Users.AsNoTracking()
                    .Where(item => item.UserId == userId)
                    .Select(item => new { item.IsActive, item.Role, item.UserName, item.AuthVersion })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                if (user is null || !user.IsActive ||
                    user.Role != identity.FindFirstValue(ClaimTypes.Role) ||
                    user.UserName != identity.FindFirstValue(ClaimTypes.Name) ||
                    user.AuthVersion.ToString(CultureInfo.InvariantCulture) != identity.FindFirstValue("auth_version"))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }
            };
        });
}
if (freshAuthEnabled)
{
    // Package-relative image storage survives extracting the application to a new folder.
    var imageDirectory = builder.Configuration["FreshAuth:ImageDirectory"];
    if (string.IsNullOrWhiteSpace(imageDirectory))
        imageDirectory = "ProductImages";
    if (!Path.IsPathFullyQualified(imageDirectory))
        imageDirectory = Path.GetFullPath(imageDirectory, builder.Environment.ContentRootPath);
    Directory.CreateDirectory(imageDirectory);
    builder.Configuration["FreshAuth:ImageDirectory"] = imageDirectory;
    // One database connection for the installed application.
    // The existing isolated SQL regression harness may supply its scoped accounts in Development.
    var connection = builder.Configuration.GetConnectionString("AtelierDb");
    string DatabaseConnection(string testName)
    {
        if (builder.Environment.IsDevelopment())
        {
            var testConnection = builder.Configuration.GetConnectionString(testName);
            if (!string.IsNullOrWhiteSpace(testConnection))
                return testConnection;
        }
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Configure ConnectionStrings:AtelierDb in appsettings.json.");
        return connection;
    }
    var authConnection = DatabaseConnection("FreshAuth");
    var lifecycleConnection = DatabaseConnection("FreshLifecycle");
    var userConnection = DatabaseConnection("FreshUserAdmin");
    var customerConnection = DatabaseConnection("FreshCustomers");
    var catalogueConnection = DatabaseConnection("FreshCatalogue");
    FreshSqlConnection.ValidateSameDatabase(authConnection, lifecycleConnection, userConnection,
        customerConnection, catalogueConnection);
    var nationalIdKey = builder.Configuration["FreshAuth:NationalIdKey"];
    // Missing historical encryption configuration must not stop unrelated operations.
    // National ID writes remain disabled until the original key is restored.
    builder.Services.AddSingleton(new FreshAuthenticationService(authConnection));
    builder.Services.AddSingleton(new FreshAccountLifecycleService(lifecycleConnection));
    builder.Services.AddSingleton(new FreshUserService(userConnection));
    builder.Services.AddSingleton(new FreshCustomerService(customerConnection, new FreshNationalIdProtector(nationalIdKey)));
    builder.Services.AddSingleton(new FreshProductService(catalogueConnection));
    builder.Services.AddSingleton(new FreshJobCardService(catalogueConnection));
    var authentication = freshOnly
        ? builder.Services.AddAuthentication(FreshHttpSession.Scheme)
        : builder.Services.AddAuthentication();
    authentication.AddCookie(FreshHttpSession.Scheme, FreshHttpSession.Configure);
}
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});

var app = builder.Build();
if (freshAuthEnabled && !FreshNationalIdProtector.IsValidKey(app.Configuration["FreshAuth:NationalIdKey"]))
    app.Logger.LogWarning("National ID changes are disabled until the existing encryption key is restored.");

if (args.Contains("--bootstrap-admin", StringComparer.OrdinalIgnoreCase))
{
    if (freshOnly)
        throw new InvalidOperationException("Legacy administrator bootstrap is unavailable in FreshOnly mode.");
    var userName = app.Configuration["Bootstrap:AdminUser"]?.Trim();
    var password = app.Configuration["Bootstrap:AdminPassword"];

    if (string.IsNullOrWhiteSpace(userName) || userName.Length > 60 ||
        string.IsNullOrWhiteSpace(password) || password.Length < 12)
        throw new InvalidOperationException("Configure Bootstrap:AdminUser and a password of at least 12 characters using local user-secrets.");

    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AtelierDbContext>();
    if (await db.Users.AnyAsync())
        throw new InvalidOperationException("User records already exist. The one-time admin bootstrap is disabled.");

    var admin = new ShopUser { UserName = userName, Role = "Admin" };
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<ShopUser>>();
    admin.PasswordHash = hasher.HashPassword(admin, password);
    db.Users.Add(admin);
    await db.SaveChangesAsync();
    Console.WriteLine("Initial administrator created. Remove the bootstrap password from user-secrets.");
    return;
}

if (!app.Environment.IsDevelopment())
{
    if (freshOnly)
        app.UseExceptionHandler(errorApp => errorApp.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return context.Response.WriteAsync("An error occurred while processing the request.");
        }));
    else
        app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

var cultures = new[] { new CultureInfo("en-US"), new CultureInfo("ar-KW") };
var localization = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(cultures[0]),
    SupportedCultures = cultures,
    SupportedUICultures = cultures
};
localization.RequestCultureProviders.Clear();
localization.RequestCultureProviders.Add(new CookieRequestCultureProvider());

app.UseRequestLocalization(localization);
app.UseHttpsRedirection();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});
app.Use(async (context,next) =>
{
    var path = context.Request.Path;
    var freshPath = path.StartsWithSegments("/FreshAuth");
    if (freshOnly && !freshPath && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
        (path == "/" || path == "/Auth/Login" || path == "/Auth/Login/"))
    {
        context.Response.Redirect(context.Request.PathBase + "/FreshAuth/Login");
        return;
    }
    if ((freshPath && !freshAuthEnabled) || (freshOnly && !freshPath))
    {
        context.Response.StatusCode=StatusCodes.Status404NotFound;
        return;
    }
    await next(context);
});
app.UseRouting();
app.UseRateLimiter();
// The FreshOnly host uses one cookie scheme; compatibility mode isolates both schemes.
if (freshOnly)
    app.UseAuthentication();
else
    app.UseWhen(context => !context.Request.Path.StartsWithSegments("/FreshAuth"),
        branch => branch.UseAuthentication());
if (freshAuthEnabled && !freshOnly)
{
    app.Use(async (context,next) =>
    {
        if (context.Request.Path.StartsWithSegments("/FreshAuth"))
        {
            var result=await context.AuthenticateAsync(FreshHttpSession.Scheme);
            context.User=result.Principal??new ClaimsPrincipal(new ClaimsIdentity());
        }
        await next(context);
    });
}
app.UseAuthorization();

app.MapControllers();
if (!freshOnly)
    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

internal sealed class FreshOnlyControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
{
    private static readonly HashSet<Type> Allowed = new()
    {
        typeof(FreshAuthController),
        typeof(FreshCustomersController),
        typeof(FreshInventoryController),
        typeof(FreshJobCardsController),
        typeof(FreshMaterialsController),
        typeof(FreshPosController),
        typeof(FreshProductMaterialsController),
        typeof(FreshProductsController),
        typeof(FreshPurchasesController),
        typeof(FreshTailorsController)
    };

    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        for (int i = feature.Controllers.Count - 1; i >= 0; i--)
        {
            if (!Allowed.Contains(feature.Controllers[i].AsType()))
                feature.Controllers.RemoveAt(i);
        }
    }
}
