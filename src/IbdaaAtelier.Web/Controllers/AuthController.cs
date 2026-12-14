using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Models.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IbdaaAtelier.Web.Controllers;

// Current application authentication and staff management.
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AuthController(FreshAuthenticationService auth,FreshAccountLifecycleService lifecycle) : Controller
{
    [HttpGet("/login"),AllowAnonymous]
    public IActionResult Login()
    {
        if(FreshHttpSession.Read(User) is not null) return RedirectToAction(nameof(Workspace));
        return View("~/Views/Auth/Login.cshtml",new LoginForm());
    }

    [HttpPost("/login"),AllowAnonymous,ValidateAntiForgeryToken,EnableRateLimiting("login")]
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

    [HttpGet("/dashboard")]
    public async Task<IActionResult> Workspace([FromServices] FreshProductService products,CancellationToken ct)
    {
        var identity=FreshHttpSession.Read(User);
        if(identity is null) return Challenge(FreshHttpSession.Scheme);
        try { ViewData["Dashboard"]=await products.DashboardAsync(identity,ct); return View(identity); }
        catch(UnauthorizedAccessException) { return StatusCode(403); }
    }

    [HttpPost("/logout"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var identity=FreshHttpSession.Read(User);
        if(identity is null) return Challenge(FreshHttpSession.Scheme);
        try {await lifecycle.RevokeAllSessionsAsync(identity,ct);}
        catch(UnauthorizedAccessException) { /* A concurrent revocation already invalidated this identity. */ }
        await HttpContext.SignOutAsync(FreshHttpSession.Scheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet("/access-denied")]
    public IActionResult Denied()=>StatusCode(StatusCodes.Status403Forbidden);

    [HttpPost("/language"),AllowAnonymous,ValidateAntiForgeryToken]
    public IActionResult SetLanguage(string culture)
    {
        if(culture is not ("en-US" or "ar-KW")) return BadRequest();
        Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions{Expires=DateTimeOffset.UtcNow.AddYears(1),HttpOnly=true,IsEssential=true,
                SameSite=SameSiteMode.Lax,Secure=true});
        return RedirectToAction(FreshHttpSession.Read(User) is null?nameof(Login):nameof(Workspace));
    }

    [HttpGet("/users")]
    public async Task<IActionResult> Staff(int? before,int? id,[FromServices] FreshUserService users,CancellationToken ct,bool tailor=false,string? search=null,bool create=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanOpenStaff(actor))return StatusCode(403);
        if(!ModelState.IsValid||before is <=0||id is <=0||search?.Length>100)return BadRequest();
        try{ViewData["CreateStaff"]=create&&!id.HasValue&&FreshUserService.CanManageStaff(actor)&&FreshUserService.CanDelegateStaff(actor);ViewData["StaffSearch"]=search?.Trim();ViewData["TailorMode"]=tailor&&FreshUserService.CanManageStaff(actor);ViewData["CanManageTailors"]=FreshProductService.CanManageTailors(actor);ViewData["CanDelegate"]=FreshUserService.CanDelegateStaff(actor);ViewData["CanManageAccounts"]=FreshUserService.CanManageStaff(actor);ViewData["CanCreateCashier"]=FreshUserService.CanCreateStaff(actor,FreshRole.Cashier);ViewData["EditableMask"]=actor.Role==FreshRole.Owner?FreshPermission.All:actor.Grantable;return View(await users.StaffAsync(actor,before,id,ct,search));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost("/users/save"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveStaff(int? id,int? expectedVersion,string? code,string? userName,string? name,string? nameAr,string? mobile,string? password,FreshRole role,bool active,long[] permissions,long[] grantable,[FromServices] FreshUserService users,CancellationToken ct,bool fromTailor=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanManageStaff(actor)||!FreshUserService.CanDelegateStaff(actor))return StatusCode(403);
        static bool Bits(long[]? values)=>values is not null&&values.Length<=29&&values.Distinct().Count()==values.Length&&values.All(x=>x>0&&(x&(x-1))==0&&(x&~(long)FreshPermission.All)==0);
        if(!ModelState.IsValid||!Bits(permissions)||!Bits(grantable)||id is <=0)return BadRequest("Invalid employee form.");
        try
        {
            var savedId=await users.SaveUserAsync(actor,id,expectedVersion,code,userName,name,nameAr,mobile,password,role,active,
                (FreshPermission)permissions.Aggregate(0L,(x,y)=>x|y),(FreshPermission)grantable.Aggregate(0L,(x,y)=>x|y),ct);
            if(fromTailor&&id is null&&role==FreshRole.Tailor&&active&&FreshProductService.CanManageTailors(actor))return RedirectToAction("Index","Tailors",new{id=savedId});
            return RedirectToAction(nameof(Staff));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshStaffConflictException ex){return Conflict(ex.Message);}
        catch(Microsoft.Data.SqlClient.SqlException ex) when(ex.Number is 2601 or 2627){return Conflict("Employee code or username already exists.");}
    }

    [HttpPost("/users/create"),ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateStaff(string? code,string? userName,string? name,string? password,FreshRole role,[FromServices] FreshUserService users,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanCreateStaff(actor,role))return StatusCode(403);
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(code)||string.IsNullOrWhiteSpace(userName)||string.IsNullOrWhiteSpace(name)||string.IsNullOrWhiteSpace(password))return BadRequest("Invalid employee fields.");
        try{var id=await users.CreateUserAsync(actor,code,userName,name,password,role,ct);return RedirectToAction(nameof(Staff),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest("Invalid employee fields or password.");}
        catch(Microsoft.Data.SqlClient.SqlException ex) when(ex.Number is 2601 or 2627){return Conflict("Employee code or username already exists.");}
    }

    [HttpPost("/users/permissions"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveStaffPermissions(int id,int expectedVersion,long[] permissions,long[] grantable,[FromServices] FreshUserService users,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanDelegateStaff(actor))return StatusCode(403);
        static bool Bits(long[]? values)=>values is not null&&values.Length<=29&&values.Distinct().Count()==values.Length&&values.All(x=>x>0&&(x&(x-1))==0&&(x&~(long)FreshPermission.All)==0);
        if(!ModelState.IsValid||id<=0||expectedVersion<=0||!Bits(permissions)||!Bits(grantable))return BadRequest("Invalid permission selection.");
        var mask=(FreshPermission)permissions.Aggregate(0L,(x,y)=>x|y);
        var grant=(FreshPermission)grantable.Aggregate(0L,(x,y)=>x|y);
        try{await users.ChangePermissionsAsync(actor,id,mask,grant,ct,expectedVersion);return RedirectToAction(nameof(Staff),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshStaffConflictException ex){return Conflict(ex.Message);}
    }

    [HttpPost("/users/status"),ValidateAntiForgeryToken]
    public async Task<IActionResult> StaffStatus(int id,int expectedVersion,bool active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanManageStaff(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||expectedVersion<=0||!Request.Form.ContainsKey("active"))return BadRequest();
        try{await lifecycle.SetActiveAsync(actor,id,active,ct,expectedVersion);return RedirectToAction(nameof(Staff),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshStaffConflictException ex){return Conflict(ex.Message);}
    }

    [HttpPost("/users/reset-password"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetStaffPassword(int id,int expectedVersion,string? password,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUserService.CanManageStaff(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||expectedVersion<=0||string.IsNullOrWhiteSpace(password))return BadRequest();
        try{await lifecycle.ResetPasswordAsync(actor,id,password,ct,expectedVersion);return RedirectToAction(nameof(Staff),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshStaffConflictException ex){return Conflict(ex.Message);}
        catch(ArgumentException){return BadRequest("Password must have 12 to 256 characters.");}
    }
}
