using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true")
    throw new InvalidOperationException("CI only");
var password=Environment.GetEnvironmentVariable("IBDAA_AUTH_FIXTURE_PASSWORD")
    ?? throw new InvalidOperationException("Missing ephemeral password");
if (args.SequenceEqual(new[]{"--hash"}))
{
    Console.WriteLine(new PasswordHasher<object>().HashPassword(new object(),password));
    return;
}
var cs=Environment.GetEnvironmentVariable("IBDAA_FRESH_AUTH_CONNECTION")
    ?? throw new InvalidOperationException("Missing isolated authentication connection");
var clock=new TestClock();
var auth=new FreshAuthenticationService(cs,clock);
void Require(bool condition,string message) { if(!condition) throw new InvalidOperationException(message); }
async Task<FreshAuthIdentity> Login(string name) => await auth.AuthenticateAsync(name,password)
    ?? throw new InvalidOperationException("Expected successful login: "+name);

Require(await auth.AuthenticateAsync("ci-auth-missing",password)==null,"Unknown user accepted");
Require(await auth.AuthenticateAsync("ci-auth-inactive",password)==null,"Inactive user accepted");
Require(await auth.AuthenticateAsync("ci-auth-manager",password)==null,"Unapproved manager accepted");
Require(await auth.AuthenticateAsync("ci-auth-invalid",password)==null,"Invalid role permissions accepted");
Require(await auth.AuthenticateAsync("ci-auth-owner","wrong-password")==null,"Wrong password accepted");
var owner=await Login("ci-auth-owner");
var admin=await Login("ci-auth-admin");
var cashier=await Login("ci-auth-cashier");
var tailor=await Login("ci-auth-tailor");
var emptyAdmin=await Login("ci-auth-empty-admin");
// This historical V13 fixture deliberately retains its original 28-bit permission contract.
var historicalFullMask=(FreshPermission)((1L<<28)-1);
Require(owner.Permissions==historicalFullMask && owner.Grantable==historicalFullMask,"Historical Owner must have all original 28 permissions and delegation rights");
Require(!FreshAuthorization.Can(owner,FreshPermission.ManageSuppliers),"Historical fixture must not implicitly gain supplier permission");
for(int bit=0;bit<28;bit++) Require(FreshAuthorization.Can(owner,(FreshPermission)(1L<<bit)),"Owner missing permission "+bit);
Require(FreshAuthorization.Can(owner,FreshPermission.ViewFullFinancialReports),"Owner finance");
Require(!FreshAuthorization.Can(admin,FreshPermission.ViewFullFinancialReports),"Admin full finance");
Require(!FreshAuthorization.Can(emptyAdmin,FreshPermission.ViewAllOrders),"Unassigned Admin permission");
Require(FreshAuthorization.Can(cashier,FreshPermission.CreateOrder),"Cashier sale");
Require(!FreshAuthorization.Can(cashier,FreshPermission.ApproveRefund) &&
    !FreshAuthorization.Can(cashier,FreshPermission.ViewFullFinancialReports),"Cashier escalation");
Require(!FreshAuthorization.Can(cashier with { Permissions=FreshPermission.All },FreshPermission.ViewAllOrders),"Invalid cashier mask");
Require(FreshAuthorization.CanAccessAssignedItem(tailor,tailor.UserId,false) &&
    FreshAuthorization.CanAccessAssignedItem(tailor,tailor.UserId,true) &&
    !FreshAuthorization.CanAccessAssignedItem(tailor,owner.UserId,false) &&
    !FreshAuthorization.CanAccessAssignedItem(tailor,null,true),"Tailor resource scope");
Require(!FreshAuthorization.Can(tailor,FreshPermission.ViewPricesPayments) &&
    !FreshAuthorization.Can(tailor,FreshPermission.ViewCustomerContact) &&
    !FreshAuthorization.Can(tailor,FreshPermission.CreateShipment),"Tailor data restrictions");
Require(FreshAuthorization.CanViewMaterialCost(owner),"Owner cost access");
foreach(var actor in new[]{admin,cashier,tailor,emptyAdmin,owner with {Role=FreshRole.Manager},admin with {Permissions=FreshPermission.All}})
    Require(!FreshAuthorization.CanViewMaterialCost(actor),"Non-owner cost access");
Require(!FreshAuthorization.CanViewMaterialCost(owner with {Permissions=FreshPermission.None,Grantable=FreshPermission.None}),"Unassigned owner cost permission");
Require(!FreshAuthorization.Can(owner,FreshPermission.All),"Multi-bit permission not accepted");
Require(FreshAuthorization.CanChangePermissions(owner,cashier,FreshPermission.CreateOrder,FreshPermission.None),"Owner grant");
Require(!FreshAuthorization.CanChangePermissions(owner,owner,FreshPermission.All,FreshPermission.None),"Self escalation");
Require(!FreshAuthorization.CanChangePermissions(admin,owner,FreshPermission.All,FreshPermission.None),"Owner grant by Admin");
Require(!FreshAuthorization.CanChangePermissions(admin,admin,FreshPermission.All,FreshPermission.None),"Admin self grant");
var limited=cashier with {Permissions=FreshPermission.CreateOrder};
Require(FreshAuthorization.CanChangePermissions(admin,limited,FreshPermission.CreateOrder,FreshPermission.None),"Scoped delegated grant");
Require(!FreshAuthorization.CanChangePermissions(admin,limited,FreshPermission.CollectPayment,FreshPermission.None),"Grant ceiling exceeded");
Require(!FreshAuthorization.CanChangePermissions(admin,cashier,FreshPermission.CreateOrder,FreshPermission.None),"Cannot rewrite permissions outside ceiling");
Require(!FreshAuthorization.CanChangePermissions(owner,tailor,FreshPermission.ViewPricesPayments,FreshPermission.None),"Owner cannot bypass tailor ceiling");
Require(await auth.ValidateSessionAsync(owner),"Session rejected");
Require(!await auth.ValidateSessionAsync(owner with {AuthVersion=owner.AuthVersion+1}),"Wrong version accepted");
Require(!await auth.ValidateSessionAsync(owner with {Permissions=FreshPermission.None,Grantable=FreshPermission.None}),"Stale permission mask accepted");
Require(!await auth.ValidateSessionAsync(owner with {Role=FreshRole.Admin}),"Stale role accepted");
Require(!await auth.ValidateSessionAsync(owner with {UserName="changed"}),"Stale name accepted");
// Concurrent invalid logins must serialize rather than lose increments.
var invalid=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>auth.AuthenticateAsync("ci-auth-cashier","wrong-password")));
Require(invalid.All(x=>x==null),"Invalid login accepted");
Require(await auth.AuthenticateAsync("ci-auth-cashier",password)==null,"Lockout bypassed");
Require(!await auth.ValidateSessionAsync(cashier),"Locked session accepted");
clock.Now=clock.Now.AddMinutes(16);
Require(await auth.AuthenticateAsync("ci-auth-cashier",password)!=null,"Expired lockout not cleared");
Require(await auth.ValidateSessionAsync(cashier),"Expired lockout session not recovered");
// Dedicated authentication credential must not access business data or alter account authority.
await using var connection=new SqlConnection(cs);
await connection.OpenAsync();
foreach(var statement in new[]{
    "SELECT TOP(1) Amount FROM dbo.FinancialTransactions",
    "SELECT TOP(1) Mobile FROM dbo.Customers",
    "UPDATE dbo.Users SET PermissionMask=0 WHERE UserName='ci-auth-owner'",
    "UPDATE dbo.Users SET PasswordHash=N'x' WHERE UserName='ci-auth-owner'",
    "UPDATE dbo.Users SET AuthVersion=AuthVersion+1 WHERE UserName='ci-auth-owner'",
    "DELETE FROM dbo.ActivityLogs WHERE EventType=101"
})
{
    await using var command=new SqlCommand(statement,connection);
    try { await command.ExecuteNonQueryAsync(); throw new InvalidOperationException("Forbidden SQL accepted"); }
    catch(SqlException ex) when(ex.Number is 229 or 230) {}
}
Console.WriteLine("FRESH AUTH SMOKE PASS: actual hashed login, five concurrent failures and lockout recovery, stale-session checks, permission ceilings, assigned-tailor scope, six restricted SQL operations.");
sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now {get;set;}=DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow()=>Now;
}
