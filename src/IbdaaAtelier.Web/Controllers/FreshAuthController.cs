using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Models.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IbdaaAtelier.Web.Controllers;

// Attribute routes only; middleware blocks the entire route prefix unless explicitly enabled in Development.
[Route("FreshAuth/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshAuthController(FreshAuthenticationService auth,FreshAccountLifecycleService lifecycle) : Controller
{
    [HttpGet,AllowAnonymous]
    public IActionResult Login()
    {
        if(FreshHttpSession.Read(User) is not null) return RedirectToAction(nameof(Workspace));
        return View("~/Views/Auth/Login.cshtml",new LoginForm());
    }

    [HttpPost,AllowAnonymous,ValidateAntiForgeryToken,EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginForm form,CancellationToken ct)
    {
        if(FreshHttpSession.Read(User) is not null) return RedirectToAction(nameof(Workspace));
        var identity=ModelState.IsValid
            ?await auth.AuthenticateAsync(form.UserName,form.Password,ct):null;
        if(identity is null)
        {
            // Do not echo the supplied password or retain it in ModelState.
            form.Password=""; form.ReturnUrl=null;
            ModelState.Clear();
            ModelState.AddModelError("",CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"
                ?"اسم المستخدم أو كلمة المرور غير صحيحة.":"Invalid username or password.");
            return View("~/Views/Auth/Login.cshtml",form);
        }
        await HttpContext.SignInAsync(FreshHttpSession.Scheme,FreshHttpSession.Principal(identity),
            new AuthenticationProperties{IsPersistent=false,AllowRefresh=false});
        // No cross-database or user-supplied return URL. Future authorized modules can be added here.
        return RedirectToAction(nameof(Workspace));
    }

    [HttpGet]
    public IActionResult Workspace()
    {
        var identity=FreshHttpSession.Read(User);
        if(identity is null) return Challenge(FreshHttpSession.Scheme);
        return View(identity);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var identity=FreshHttpSession.Read(User);
        if(identity is null) return Challenge(FreshHttpSession.Scheme);
        try {await lifecycle.RevokeAllSessionsAsync(identity,ct);}
        catch(UnauthorizedAccessException) { /* A concurrent revocation already invalidated this identity. */ }
        await HttpContext.SignOutAsync(FreshHttpSession.Scheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult Denied()=>StatusCode(StatusCodes.Status403Forbidden);

    [HttpPost,AllowAnonymous,ValidateAntiForgeryToken]
    public IActionResult SetLanguage(string culture)
    {
        if(culture is not ("en-US" or "ar-KW")) return BadRequest();
        Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions{Expires=DateTimeOffset.UtcNow.AddYears(1),HttpOnly=true,IsEssential=true,
                SameSite=SameSiteMode.Lax,Secure=true});
        return RedirectToAction(FreshHttpSession.Read(User) is null?nameof(Login):nameof(Workspace));
    }
}
