using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;
if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true") throw new InvalidOperationException("CI only");
string Env(string name)=>Environment.GetEnvironmentVariable(name)??throw new InvalidOperationException("Missing "+name);
void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
async Task Denied(Func<Task> action){try{await action();}catch(UnauthorizedAccessException){return;}throw new InvalidOperationException("Unauthorized operation accepted");}
var password=Env("IBDAA_AUTH_FIXTURE_PASSWORD");
if(args.SequenceEqual(new[]{"--bootstrap"}))
{
    var bootstrap=new FreshUserService(Env("IBDAA_BOOTSTRAP_CONNECTION"),true);
    async Task<bool> Attempt(string suffix)
    {
        try { await bootstrap.BootstrapOwnerAsync("CI-BOOT-"+suffix,"ci-bootstrap-"+suffix,"CI bootstrap",password); return true; }
        catch(InvalidOperationException ex) when(ex.Message.StartsWith("Bootstrap is disabled")){return false;}
    }
    var attempts=await Task.WhenAll(Attempt("A"),Attempt("B"));
    Require(attempts.Count(x=>x)==1,"Concurrent bootstrap count");
    Require(!await Attempt("C"),"Repeated bootstrap accepted");
    Console.WriteLine("PASS: concurrent one-time Owner bootstrap; second and repeated bootstrap rejected");
    return;
}
var auth=new FreshAuthenticationService(Env("IBDAA_FRESH_AUTH_CONNECTION"));
var users=new FreshUserService(Env("IBDAA_USERADMIN_CONNECTION"));
async Task<FreshAuthIdentity> Login(string name)=>await auth.AuthenticateAsync(name,password)??throw new InvalidOperationException("Login failed");
var owner=await Login("ci-auth-owner");
var admin=await Login("ci-auth-admin");
var cashier=await Login("ci-auth-cashier");
var tailor=await Login("ci-auth-tailor");
var id=await users.CreateUserAsync(owner,"CI-NEW-C","ci-new-cashier","CI new cashier",password,FreshRole.Cashier);
var initial=await Login("ci-new-cashier");
Require(initial.UserId==id && initial.Permissions==FreshAuthorization.CashierDefault && initial.Grantable==0 && initial.AuthVersion==1,"New staff defaults");
await Denied(()=>users.CreateUserAsync(admin,"CI-DENIED","ci-denied","CI denied",password,FreshRole.Cashier));
await Denied(()=>users.CreateUserAsync(owner,"CI-DENIED","ci-denied","CI denied",password,FreshRole.Owner));
await Denied(()=>users.CreateUserAsync(owner,"CI-DENIED","ci-denied","CI denied",password,FreshRole.Manager));
await Denied(()=>users.ChangePermissionsAsync(cashier,id,FreshPermission.CreateOrder,0));
await Denied(()=>users.ChangePermissionsAsync(admin,owner.UserId,FreshPermission.All,0));
await Denied(()=>users.ChangePermissionsAsync(owner,owner.UserId,FreshPermission.All,0));
await Denied(()=>users.ChangePermissionsAsync(owner,tailor.UserId,FreshPermission.ViewPricesPayments,0));
await Denied(()=>users.ChangePermissionsAsync(admin,id,FreshPermission.CollectPayment,0));
Require(FreshProductService.CanBook(initial) && FreshProductService.CanCollect(initial) &&
    FreshCustomerService.CanCreate(initial) && FreshProductService.CanPrintReceipt(initial) &&
    FreshProductService.CanManageRegister(initial),"New cashier cannot bill immediately");
Require(!FreshAuthorization.Can(initial,FreshPermission.ViewAllOrders) &&
    !FreshAuthorization.Can(initial,FreshPermission.ManageUsers) &&
    !FreshAuthorization.Can(initial,FreshPermission.ApproveRefund),"Cashier privilege escalation");
await Denied(()=>users.ChangePermissionsAsync(admin,id,FreshPermission.CreateOrder,0));
Require(await users.ChangePermissionsAsync(owner,id,FreshPermission.CreateOrder,0),"Owner narrows default grant");
Require(!await auth.ValidateSessionAsync(initial),"Stale new staff session accepted");
var updated=await Login("ci-new-cashier");
Require(updated.AuthVersion==2 && updated.Permissions==FreshPermission.CreateOrder,"Grant/version mismatch");
Require(!await users.ChangePermissionsAsync(admin,id,FreshPermission.CreateOrder,0),"No-op modified version");
Require(await auth.ValidateSessionAsync(updated),"No-op revoked session");
Require(await users.ChangePermissionsAsync(owner,id,FreshPermission.CreateOrder|FreshPermission.CollectPayment,0),"Owner grant");
Require(!await auth.ValidateSessionAsync(updated),"Owner grant did not revoke old session");
var final=await Login("ci-new-cashier");
Require(final.AuthVersion==3 && FreshAuthorization.Can(final,FreshPermission.CollectPayment),"Final grant mismatch");
await Denied(()=>users.ChangePermissionsAsync(admin,id,FreshPermission.CreateOrder,0));
await using var conn=new SqlConnection(Env("IBDAA_USERADMIN_CONNECTION")); await conn.OpenAsync();
foreach(var statement in new[]{"SELECT PasswordHash FROM dbo.Users","UPDATE dbo.Users SET Role=1 WHERE UserId=1","UPDATE dbo.Users SET PasswordHash=N'x' WHERE UserId=1","DELETE dbo.Users WHERE UserId=1","SELECT Amount FROM dbo.FinancialTransactions"})
{
    await using var cmd=new SqlCommand(statement,conn);
    try{await cmd.ExecuteNonQueryAsync();throw new InvalidOperationException("Forbidden SQL accepted");}
    catch(SqlException ex) when(ex.Number is 229 or 230){}
}
Console.WriteLine("USER MASTER SMOKE PASS: cashier billing defaults, scoped delegation, eight-plus unauthorized mutations rejected, atomic session version, no-op stability, five SQL denials.");

// Account lifecycle: isolated credential, real SQL transaction and session validation.
var lifecycle=new FreshAccountLifecycleService(Env("IBDAA_LIFECYCLE_CONNECTION"));
var nextPassword=Env("IBDAA_RESET_FIXTURE_PASSWORD");
await Denied(()=>lifecycle.SetActiveAsync(admin,id,false));
await Denied(()=>lifecycle.SetActiveAsync(owner,owner.UserId,false));
await Denied(()=>lifecycle.ResetPasswordAsync(admin,id,nextPassword));
await Denied(()=>lifecycle.ResetPasswordAsync(owner,owner.UserId,nextPassword));
Require(await lifecycle.SetActiveAsync(owner,id,false),"Disable failed");
Require(!await auth.ValidateSessionAsync(final),"Disabled session valid");
Require(await auth.AuthenticateAsync("ci-new-cashier",password)==null,"Disabled login accepted");
Require(!await lifecycle.SetActiveAsync(owner,id,false),"Repeated disable changed state");
await lifecycle.ResetPasswordAsync(owner,id,nextPassword);
Require(await auth.AuthenticateAsync("ci-new-cashier",nextPassword)==null,"Reset activated user");
Require(await lifecycle.SetActiveAsync(owner,id,true),"Reactivation failed");
Require(await auth.AuthenticateAsync("ci-new-cashier",password)==null,"Old password valid");
var current=await auth.AuthenticateAsync("ci-new-cashier",nextPassword)??throw new InvalidOperationException("Reset login failed");
Require(current.AuthVersion==6 && current.Permissions==final.Permissions,"Lifecycle version/mask mismatch");
Require(!await auth.ValidateSessionAsync(final),"Reactivation restored stale session");
var secondSession=await auth.AuthenticateAsync("ci-new-cashier",nextPassword)??throw new InvalidOperationException("Second login failed");
async Task<bool> Revoke(FreshAuthIdentity session)
{
    try {await lifecycle.RevokeAllSessionsAsync(session);return true;}
    catch(UnauthorizedAccessException){return false;}
}
var revoked=await Task.WhenAll(Revoke(current),Revoke(secondSession));
Require(revoked.Count(x=>x)==1,"Concurrent revocation not serialized");
Require(!await auth.ValidateSessionAsync(current)&&!await auth.ValidateSessionAsync(secondSession),"Old session valid");
var renewed=await auth.AuthenticateAsync("ci-new-cashier",nextPassword)??throw new InvalidOperationException("Fresh login failed");
Require(renewed.AuthVersion==7 && await auth.ValidateSessionAsync(renewed),"Fresh session invalid");
await Denied(()=>lifecycle.RevokeAllSessionsAsync(current));
await using var lifecycleConn=new SqlConnection(Env("IBDAA_LIFECYCLE_CONNECTION"));
await lifecycleConn.OpenAsync();
foreach(var statement in new[]{"SELECT PasswordHash FROM dbo.Users","UPDATE dbo.Users SET Role=1 WHERE UserId=1","UPDATE dbo.Users SET PermissionMask=0 WHERE UserId=1","DELETE dbo.Users WHERE UserId=1","SELECT Amount FROM dbo.FinancialTransactions"})
{
    await using var cmd=new SqlCommand(statement,lifecycleConn);
    try{await cmd.ExecuteNonQueryAsync();throw new InvalidOperationException("Forbidden lifecycle SQL accepted");}
    catch(SqlException ex) when(ex.Number is 229 or 230){}
}
Console.WriteLine("ACCOUNT LIFECYCLE SMOKE PASS: Owner-only staff status/reset, disabled login and stale sessions rejected, reset does not activate, concurrent all-session revocation, five SQL denials.");
