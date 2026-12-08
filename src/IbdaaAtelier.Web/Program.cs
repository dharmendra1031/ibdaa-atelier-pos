using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddScoped<ProductImageFiles>();

// Package-relative image storage survives extracting the application to a new folder.
var imageDirectory = builder.Configuration["FreshAuth:ImageDirectory"];
if (string.IsNullOrWhiteSpace(imageDirectory))
    imageDirectory = "ProductImages";
if (!Path.IsPathFullyQualified(imageDirectory))
    imageDirectory = Path.GetFullPath(imageDirectory, builder.Environment.ContentRootPath);
Directory.CreateDirectory(imageDirectory);
builder.Configuration["FreshAuth:ImageDirectory"] = imageDirectory;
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
var materialManagementEnabled=builder.Configuration.GetValue<bool>("Features:MaterialManagement");
builder.Services.AddSingleton(new FreshProductService(connection,materialManagementEnabled));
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

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp => errorApp.Run(context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return context.Response.WriteAsync("An error occurred while processing the request.");
    }));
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
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// Keep ready-made inventory operational while raw-material operations are paused.
app.Use(async (context,next)=>
{
    var controller=context.Request.RouteValues["controller"]?.ToString();
    var action=context.Request.RouteValues["action"]?.ToString();
    if(!materialManagementEnabled && ((controller=="Materials"&&action is ("Index" or "SaveMaterial"))
        ||controller=="ProductMaterials"||(controller=="Pos"&&action=="BookingMaterials")
        ||(controller=="Inventory"&&action=="Usage")||(controller=="Purchases"&&action=="SupplierComparison")
        ||(controller=="JobCards"&&action=="Consume")))
    {
        context.Response.StatusCode=StatusCodes.Status404NotFound;
        return;
    }
    await next(context);
});

app.MapControllers();
app.Run();
