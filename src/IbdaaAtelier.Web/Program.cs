using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Data.Catalogue;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(options => options.Filters.Add<AtelierFormResultFilter>());
builder.Services.AddScoped<ProductImageFiles>();
// Compression is opt-in below for public scripts/styles and the initial
// catalogue JSON only. Never compress login, customer or financial responses.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = new[] { "application/javascript", "text/javascript", "text/css", "application/json" };
});

// Package-relative image storage survives extracting the application to a new folder.
var imageDirectory = builder.Configuration["FreshAuth:ImageDirectory"];
if (string.IsNullOrWhiteSpace(imageDirectory))
    imageDirectory = "ProductImages";
if (!Path.IsPathFullyQualified(imageDirectory))
    imageDirectory = Path.GetFullPath(imageDirectory, builder.Environment.ContentRootPath);
Directory.CreateDirectory(imageDirectory);
// Keep the resolved absolute path when a file-based configuration provider reloads.
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["FreshAuth:ImageDirectory"] = imageDirectory
});
// The application uses the same single database setting in every environment.
var connection = builder.Configuration.GetConnectionString("AtelierDb");
if (string.IsNullOrWhiteSpace(connection))
    throw new InvalidOperationException("Configure ConnectionStrings:AtelierDb in appsettings.json.");
var nationalIdKey = builder.Configuration["FreshAuth:NationalIdKey"];
// Missing historical encryption configuration must not stop unrelated operations.
// National ID writes remain disabled until the original key is restored.
builder.Services.AddSingleton(new FreshAuthenticationService(connection));
builder.Services.AddSingleton(new FreshAccountLifecycleService(connection));
builder.Services.AddSingleton(new FreshUserService(connection));
builder.Services.AddSingleton(new FreshCustomerService(connection, new FreshNationalIdProtector(nationalIdKey)));
builder.Services.AddSingleton(new FreshProductService(connection));
builder.Services.AddSingleton(new FreshSupplierService(connection));
builder.Services.AddSingleton(new FreshUnitService(connection));
builder.Services.AddSingleton(new FreshMaterialCategoryService(connection));
builder.Services.AddSingleton(new FreshMaterialService(connection));
builder.Services.AddSingleton(new FreshPurchaseService(connection));
builder.Services.AddSingleton(new CategoryService(connection));
builder.Services.AddSingleton(new ProductService(connection));
builder.Services.AddSingleton(new IbdaaAtelier.Web.Data.Alteration.AlterationService(connection));
builder.Services.AddSingleton(new IbdaaAtelier.Web.Data.Alteration.AlterationBookingService(connection));
builder.Services.AddSingleton(new IbdaaAtelier.Web.Data.Alteration.AlterationCapacityService(connection));
builder.Services.AddSingleton(new IbdaaAtelier.Web.Data.Alteration.AlterationSettingsService(connection));
builder.Services.AddSingleton(new FreshJobCardService(connection));
builder.Services.AddAuthentication(FreshHttpSession.Scheme)
    .AddCookie(FreshHttpSession.Scheme, FreshHttpSession.Configure);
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
if (!FreshNationalIdProtector.IsValidKey(app.Configuration["FreshAuth:NationalIdKey"]))
    app.Logger.LogWarning("National ID changes are disabled until the existing encryption key is restored.");

app.UseExceptionHandler(errorApp => errorApp.Run(context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    return context.Response.WriteAsync("An error occurred while processing the request.");
}));
app.UseHsts();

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
// Select compression inside the single request pipeline, without a route or
// environment branch. The framework middleware retains normal negotiation.
static bool CompressResponse(HttpContext context)
{
    if (!HttpMethods.IsGet(context.Request.Method)) return false;
    var path = context.Request.Path;
    if ((path.StartsWithSegments("/js") && string.Equals(Path.GetExtension(path.Value), ".js", StringComparison.OrdinalIgnoreCase)) ||
        (path.StartsWithSegments("/css") && string.Equals(Path.GetExtension(path.Value), ".css", StringComparison.OrdinalIgnoreCase)))
        return true;
    // No user-controlled search text or customer-specific data in the
    // compressed catalogue response. Existing authentication and no-store remain.
    return (path == "/pos/booking-categories" && context.Request.Query.Count == 0) ||
           (path == "/pos/booking-products" && (context.Request.Query.Count == 0 ||
             (context.Request.Query.Count == 1 && context.Request.Query.TryGetValue("search", out var search) &&
              search.Count == 1 && string.IsNullOrEmpty(search[0]))));
}
app.Use(next =>
{
    var compression = new Microsoft.AspNetCore.ResponseCompression.ResponseCompressionMiddleware(
        next, app.Services.GetRequiredService<Microsoft.AspNetCore.ResponseCompression.IResponseCompressionProvider>());
    return context => CompressResponse(context) ? compression.Invoke(context) : next(context);
});
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});
// The root URL opens the single login page.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
        path == "/")
    {
        context.Response.Redirect(context.Request.PathBase + "/login");
        return;
    }
    await next(context);
});
app.UseRouting();
// Record slow dynamic requests without logging query strings, form values or customer data.
app.Use(async (context,next) =>
{
    var start=System.Diagnostics.Stopwatch.GetTimestamp();
    try { await next(context); }
    finally
    {
        var elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(elapsed>=750)
        {
            var route=(context.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
            app.Logger.LogWarning("Slow request: {Method} {Route} status {Status} in {ElapsedMs:F0} ms",
                context.Request.Method,route,context.Response.StatusCode,elapsed);
        }
    }
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Run();
