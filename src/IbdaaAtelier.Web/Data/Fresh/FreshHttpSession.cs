using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace IbdaaAtelier.Web.Data.Fresh;

public static class FreshHttpSession
{
    public const string Scheme="FreshAtelierDevelopment";
    public const string CookieName="IbdaaAtelier.Fresh.Session";
    public static ClaimsPrincipal Principal(FreshAuthIdentity user) => new(new ClaimsIdentity(
        new[] {
            new Claim(ClaimTypes.NameIdentifier,user.UserId.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name,user.UserName),
            new Claim("fresh_role",((byte)user.Role).ToString(CultureInfo.InvariantCulture)),
            new Claim("fresh_permissions",((long)user.Permissions).ToString(CultureInfo.InvariantCulture)),
            new Claim("fresh_grantable",((long)user.Grantable).ToString(CultureInfo.InvariantCulture)),
            new Claim("auth_version",user.AuthVersion.ToString(CultureInfo.InvariantCulture))
        },Scheme,ClaimTypes.Name,"fresh_role"));
    public static FreshAuthIdentity? Read(ClaimsPrincipal? principal)
    {
        if(principal?.Identity?.AuthenticationType!=Scheme ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier),out var id) ||
            !byte.TryParse(principal.FindFirstValue("fresh_role"),out var role) ||
            !long.TryParse(principal.FindFirstValue("fresh_permissions"),out var mask) ||
            !long.TryParse(principal.FindFirstValue("fresh_grantable"),out var grant) ||
            !int.TryParse(principal.FindFirstValue("auth_version"),out var version)) return null;
        var identity=new FreshAuthIdentity(id,principal.FindFirstValue(ClaimTypes.Name)??"",
            (FreshRole)role,(FreshPermission)mask,(FreshPermission)grant,version);
        return FreshAuthorization.Valid(identity)?identity:null;
    }
    public static void Configure(CookieAuthenticationOptions options)
    {
        options.LoginPath="/FreshAuth/Login";
        options.AccessDeniedPath="/FreshAuth/Denied";
        options.Cookie.Name=CookieName;
        options.Cookie.Path="/FreshAuth";
        options.Cookie.HttpOnly=true;
        options.Cookie.SecurePolicy=CookieSecurePolicy.Always;
        options.Cookie.SameSite=SameSiteMode.Lax;
        options.ExpireTimeSpan=TimeSpan.FromHours(8);
        options.SlidingExpiration=false;
        options.Events.OnValidatePrincipal=async context =>
        {
            var identity=Read(context.Principal);
            var auth=context.HttpContext.RequestServices.GetRequiredService<FreshAuthenticationService>();
            if(identity is null || !await auth.ValidateSessionAsync(identity,context.HttpContext.RequestAborted))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(Scheme);
            }
        };
    }
}
