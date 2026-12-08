using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

// Identity is supplied by a validated server session, never request body.
public sealed class FreshAccountLifecycleService
{
    private readonly string connectionString;
    private sealed record Account(FreshAuthIdentity Identity,bool Active,DateTime? LockedUntil);
    public FreshAccountLifecycleService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        this.connectionString=connectionString;
    }
    private static async Task<Account> Load(SqlConnection conn,SqlTransaction tx,int id,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            SELECT UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=id;
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct)) throw new UnauthorizedAccessException();
        var identity=new FreshAuthIdentity(r.GetInt32(0),r.GetString(1),(FreshRole)r.GetByte(2),
            (FreshPermission)r.GetInt64(3),(FreshPermission)r.GetInt64(4),r.GetInt32(5));
        return new(identity,r.GetBoolean(6),r.IsDBNull(7)?null:r.GetDateTime(7));
    }
    private static bool Current(Account a,FreshAuthIdentity session) =>
        a.Active && !(a.LockedUntil>DateTime.UtcNow) && a.Identity==session && FreshAuthorization.Valid(session);
    // The affected user is already locked in the surrounding serializable transaction.
    internal static async Task EnsureOperationalChangeSafeAsync(SqlConnection conn,SqlTransaction tx,
        FreshAuthIdentity target,bool disabling,FreshPermission proposed,CancellationToken ct)
    {
        var tailorAccess=FreshPermission.ViewAssignedItems|FreshPermission.UpdateAssignedProduction;
        var registerAccess=FreshPermission.ViewOwnRegister|FreshPermission.ManageOwnRegister;
        string? sql=null;string? conflict=null;
        if(target.Role==FreshRole.Tailor && (disabling ||
            ((target.Permissions&tailorAccess)==tailorAccess && (proposed&tailorAccess)!=tailorAccess)))
        {
            sql="""
                SELECT CASE WHEN EXISTS(
                    SELECT 1 FROM dbo.OrderItems i WITH(HOLDLOCK)
                    JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
                    WHERE i.AssignedTailorId=@id AND i.ProductType IN(2,3)
                    AND i.ProductionStatus<5 AND o.OrderStatus IN(1,2,3))
                THEN 1 ELSE 0 END;
                """;
            conflict="Tailor has unfinished orders. Complete or reassign them before changing access.";
        }
        else if((target.Role is FreshRole.Cashier or FreshRole.Admin) &&
            (disabling || ((target.Permissions&registerAccess)==registerAccess && (proposed&registerAccess)!=registerAccess)))
        {
            sql="SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.CashRegisterSessions WITH(HOLDLOCK) WHERE OpenedByUserId=@id AND ClosedAtUtc IS NULL) THEN 1 ELSE 0 END;";
            conflict="Employee has an open cash register. Close and reconcile it before changing access.";
        }
        if(sql is null)return;
        await using var cmd=new SqlCommand(sql,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=target.UserId;
        if((int)(await cmd.ExecuteScalarAsync(ct))! == 1)
            throw new FreshStaffConflictException(conflict!);
    }
    private static async Task Audit(SqlConnection conn,SqlTransaction tx,int actor,int target,short code,object changes,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,ChangesJson)
            VALUES(@actor,@event,2,@target,@json);
            """,conn,tx);
        cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor;
        cmd.Parameters.Add("@target",SqlDbType.BigInt).Value=target;
        cmd.Parameters.Add("@event",SqlDbType.SmallInt).Value=code;
        cmd.Parameters.Add("@json",SqlDbType.NVarChar,-1).Value=JsonSerializer.Serialize(changes);
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public Task<bool> SetActiveAsync(FreshAuthIdentity session,int targetId,bool active,CancellationToken ct=default,int? expectedVersion=null)
        => ChangeStaffAsync(session,targetId,active,null,ct,expectedVersion);
    public async Task ResetPasswordAsync(FreshAuthIdentity session,int targetId,string newPassword,CancellationToken ct=default,int? expectedVersion=null)
    {
        if(newPassword.Length<12 || newPassword.Length>256 || string.IsNullOrWhiteSpace(newPassword))
            throw new ArgumentException("Password must have 12 to 256 characters.");
        var hash=new PasswordHasher<object>().HashPassword(new object(),newPassword);
        await ChangeStaffAsync(session,targetId,null,hash,ct,expectedVersion);
    }
    private async Task<bool> ChangeStaffAsync(FreshAuthIdentity session,int targetId,bool? active,string? hash,CancellationToken ct,int? expectedVersion)
    {
        if(session.UserId==targetId || session.Role!=FreshRole.Owner || !FreshAuthorization.Can(session,FreshPermission.ManageUsers))
            throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var first=await Load(conn,tx,Math.Min(session.UserId,targetId),ct);
        var second=await Load(conn,tx,Math.Max(session.UserId,targetId),ct);
        var actor=first.Identity.UserId==session.UserId?first:second;
        var target=first.Identity.UserId==targetId?first:second;
        if(!Current(actor,session) || target.Identity.Role is not (FreshRole.Admin or FreshRole.Cashier or FreshRole.Tailor)
            || !FreshAuthorization.Valid(target.Identity)) throw new UnauthorizedAccessException();
        if(expectedVersion.HasValue && target.Identity.AuthVersion!=expectedVersion.Value)throw new FreshStaffConflictException();
        if(active.HasValue && target.Active==active.Value)
        { await tx.CommitAsync(ct); return false; }
        if(active==false)
            await EnsureOperationalChangeSafeAsync(conn,tx,target.Identity,true,target.Identity.Permissions,ct);
        // Reset never activates a disabled employee. Disabling/reactivating also clears lockout.
        var sql=active.HasValue
            ?"UPDATE dbo.Users SET IsActive=@active,FailedLoginCount=0,LockedUntilUtc=NULL,AuthVersion=AuthVersion+1 WHERE UserId=@id AND AuthVersion=@version;"
            :"UPDATE dbo.Users SET PasswordHash=@hash,FailedLoginCount=0,LockedUntilUtc=NULL,AuthVersion=AuthVersion+1 WHERE UserId=@id AND AuthVersion=@version;";
        await using(var cmd=new SqlCommand(sql,conn,tx))
        {
            cmd.Parameters.Add("@id",SqlDbType.Int).Value=targetId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=target.Identity.AuthVersion;
            if(active.HasValue) cmd.Parameters.Add("@active",SqlDbType.Bit).Value=active.Value;
            else cmd.Parameters.Add("@hash",SqlDbType.NVarChar,512).Value=hash!;
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new InvalidOperationException("Account version changed.");
        }
        await Audit(conn,tx,session.UserId,targetId,active.HasValue?(short)105:(short)106,
            new {OldActive=target.Active,NewActive=active??target.Active,OldVersion=target.Identity.AuthVersion,
                 NewVersion=target.Identity.AuthVersion+1},ct);
        await tx.CommitAsync(ct);
        return true;
    }
    // No session table: explicitly revoke ALL sessions of the current account.
    // HTTP integration must also clear the browser cookie and reject stale versions on every request.
    public async Task RevokeAllSessionsAsync(FreshAuthIdentity session,CancellationToken ct=default)
    {
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var actor=await Load(conn,tx,session.UserId,ct);
        if(!Current(actor,session)) throw new UnauthorizedAccessException();
        await using(var cmd=new SqlCommand("""
            UPDATE dbo.Users SET AuthVersion=AuthVersion+1 WHERE UserId=@id AND AuthVersion=@version;
            """,conn,tx))
        {
            cmd.Parameters.Add("@id",SqlDbType.Int).Value=session.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=session.AuthVersion;
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new InvalidOperationException("Account version changed.");
        }
        await Audit(conn,tx,session.UserId,session.UserId,107,new {OldVersion=session.AuthVersion,NewVersion=session.AuthVersion+1},ct);
        await tx.CommitAsync(ct);
    }
}
