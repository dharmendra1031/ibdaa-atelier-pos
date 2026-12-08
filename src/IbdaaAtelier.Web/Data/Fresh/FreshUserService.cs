using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

// Restricted user administration shared by smoke tests and the authorized staff UI.
public sealed record FreshStaffRow(int Id,string UserName,FreshRole Role,FreshPermission Permissions,FreshPermission Grantable,int Version,bool Active,string EmployeeCode="",string Name="",string? NameAr=null,string? Mobile=null);
public sealed record FreshStaffPage(IReadOnlyList<FreshStaffRow> Rows,int? NextBefore,FreshStaffRow? Selected);
public sealed class FreshStaffConflictException(string message="Employee changed; reload.") : Exception(message) { }

public sealed class FreshUserService
{
    private readonly string connectionString;
    private readonly bool bootstrap;
    public FreshUserService(string connectionString, bool bootstrap=false)
    {
        var cs = FreshSqlConnection.Validate(connectionString);
        // Bootstrap remains restricted to the disposable CI database and principal.
        if (bootstrap && (cs.InitialCatalog != "IbdaaAtelier_Fresh_Dev" || cs.UserID != "ibdaa_ci_bootstrap"))
            throw new InvalidOperationException("Isolated bootstrap connection required.");
        this.connectionString=connectionString;
        this.bootstrap=bootstrap;
    }
    private static string Field(string value,int max)
    {
        value=value.Trim();
        if(value.Length==0 || value.Length>max) throw new ArgumentException("Invalid user field.");
        return value;
    }
    private static string Hash(string password)
    {
        if(password.Length<12 || password.Length>256 || string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Password must have 12 to 256 characters.");
        return new PasswordHasher<object>().HashPassword(new object(),password);
    }
    private async Task<SqlConnection> Open(CancellationToken ct)
    {
        var conn=new SqlConnection(connectionString);
        try { await conn.OpenAsync(ct); return conn; }
        catch { await conn.DisposeAsync(); throw; }
    }
    private static async Task<int> Insert(SqlConnection conn,SqlTransaction tx,string code,string name,string display,
        string hash,FreshRole role,FreshPermission permissions,FreshPermission grantable,CancellationToken ct,string? nameAr=null,string? mobile=null,bool active=true)
    {
        await using var cmd=new SqlCommand("""
            INSERT dbo.Users(EmployeeCode,UserName,Name,NameAr,Mobile,PasswordHash,Role,PermissionMask,GrantablePermissionMask,IsActive)
            VALUES(@code,@name,@display,@ar,@mobile,@hash,@role,@mask,@grant,@active);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """,conn,tx);
        cmd.Parameters.Add("@code",SqlDbType.VarChar,20).Value=code;
        cmd.Parameters.Add("@name",SqlDbType.NVarChar,60).Value=name;
        cmd.Parameters.Add("@display",SqlDbType.NVarChar,120).Value=display;
        cmd.Parameters.Add("@ar",SqlDbType.NVarChar,120).Value=(object?)nameAr??DBNull.Value;
        cmd.Parameters.Add("@mobile",SqlDbType.VarChar,16).Value=(object?)mobile??DBNull.Value;
        cmd.Parameters.Add("@active",SqlDbType.Bit).Value=active;
        cmd.Parameters.Add("@hash",SqlDbType.NVarChar,512).Value=hash;
        cmd.Parameters.Add("@role",SqlDbType.TinyInt).Value=(byte)role;
        cmd.Parameters.Add("@mask",SqlDbType.BigInt).Value=(long)permissions;
        cmd.Parameters.Add("@grant",SqlDbType.BigInt).Value=(long)grantable;
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }
    private static async Task Audit(SqlConnection conn,SqlTransaction tx,int actor,int target,short code,string json,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,ChangesJson)
            VALUES(@actor,@event,2,@target,@json);
            """,conn,tx);
        cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor;
        cmd.Parameters.Add("@target",SqlDbType.BigInt).Value=target;
        cmd.Parameters.Add("@event",SqlDbType.SmallInt).Value=code;
        cmd.Parameters.Add("@json",SqlDbType.NVarChar,-1).Value=json;
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task<int> BootstrapOwnerAsync(string code,string userName,string name,string password,CancellationToken ct=default)
    {
        if(!bootstrap) throw new UnauthorizedAccessException();
        code=Field(code,20); userName=Field(userName,60); name=Field(name,120);
        var hash=Hash(password);
        await using var conn=await Open(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using(var check=new SqlCommand("SELECT COUNT_BIG(UserId) FROM dbo.Users WITH(TABLOCKX,HOLDLOCK);",conn,tx))
            if((long)(await check.ExecuteScalarAsync(ct))! != 0) throw new InvalidOperationException("Bootstrap is disabled after any user exists.");
        var id=await Insert(conn,tx,code,userName,name,hash,FreshRole.Owner,FreshPermission.All,FreshPermission.All,ct);
        await Audit(conn,tx,id,id,102,JsonSerializer.Serialize(new {Role=1,Permissions=(long)FreshPermission.All}),ct);
        await tx.CommitAsync(ct);
        return id;
    }
    private static async Task<FreshAuthIdentity> Load(SqlConnection conn,SqlTransaction tx,int id,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            SELECT UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=id;
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct) || !r.GetBoolean(6) || (!r.IsDBNull(7)&&r.GetDateTime(7)>DateTime.UtcNow))
            throw new UnauthorizedAccessException();
        var identity=new FreshAuthIdentity(r.GetInt32(0),r.GetString(1),(FreshRole)r.GetByte(2),
            (FreshPermission)r.GetInt64(3),(FreshPermission)r.GetInt64(4),r.GetInt32(5));
        if(!FreshAuthorization.Valid(identity)) throw new UnauthorizedAccessException();
        return identity;
    }
    public static bool CanManageStaff(FreshAuthIdentity actor)=>
        actor.Role==FreshRole.Owner && FreshAuthorization.Can(actor,FreshPermission.ManageUsers);
    public static bool CanDelegateStaff(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin) &&
        FreshAuthorization.Can(actor,FreshPermission.ManageUsers) &&
        FreshAuthorization.Can(actor,FreshPermission.DelegatePermissions);
    public static bool CanCreateStaff(FreshAuthIdentity actor,FreshRole role)=>
        CanManageStaff(actor) && role is (FreshRole.Admin or FreshRole.Cashier or FreshRole.Tailor) ||
        actor.Role==FreshRole.Admin && role==FreshRole.Cashier && CanDelegateStaff(actor) &&
        (actor.Grantable & FreshAuthorization.CashierDefault)==FreshAuthorization.CashierDefault;
    public static bool CanOpenStaff(FreshAuthIdentity actor)=>CanManageStaff(actor)||CanDelegateStaff(actor);

    public async Task<FreshStaffPage> StaffAsync(FreshAuthIdentity session,int? before,int? selected,CancellationToken ct,string? search=null)
    {
        if(bootstrap||!CanOpenStaff(session))throw new UnauthorizedAccessException();
        search=search?.Trim()??"";
        if(search.Length>100)throw new ArgumentException("Invalid employee search.");
        var pattern="%"+search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=await Open(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(await Load(conn,tx,session.UserId,ct)!=session)throw new UnauthorizedAccessException();
        const string columns="UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,EmployeeCode,Name,NameAr,Mobile";
        static FreshStaffRow Read(SqlDataReader rd)=>new(rd.GetInt32(0),rd.GetString(1),(FreshRole)rd.GetByte(2),(FreshPermission)rd.GetInt64(3),(FreshPermission)rd.GetInt64(4),rd.GetInt32(5),rd.GetBoolean(6),rd.GetString(7),rd.GetString(8),rd.IsDBNull(9)?null:rd.GetString(9),rd.IsDBNull(10)?null:rd.GetString(10));
        const string scope="Role IN(2,4,5) AND (@owner=1 OR (Role IN(4,5) AND IsActive=1 AND ((PermissionMask | GrantablePermissionMask) & ~@grant)=0))";
        var rows=new List<FreshStaffRow>();
        await using(var cmd=new SqlCommand($"SELECT TOP(51) {columns} FROM dbo.Users WHERE {scope} AND (@before IS NULL OR UserId<@before) AND (UserName LIKE @pattern ESCAPE '~' OR Name LIKE @pattern ESCAPE '~' OR NameAr LIKE @pattern ESCAPE '~' OR EmployeeCode LIKE @pattern ESCAPE '~' OR Mobile LIKE @pattern ESCAPE '~') ORDER BY UserId DESC",conn,tx))
        {
            cmd.Parameters.Add("@owner",SqlDbType.Bit).Value=session.Role==FreshRole.Owner;
            cmd.Parameters.Add("@grant",SqlDbType.BigInt).Value=(long)session.Grantable;
            cmd.Parameters.Add("@before",SqlDbType.Int).Value=(object?)before??DBNull.Value;
            cmd.Parameters.Add("@pattern",SqlDbType.NVarChar,202).Value=pattern;
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))rows.Add(Read(rd));
        }
        int? next=rows.Count==51?rows[49].Id:null;
        if(next.HasValue)rows.RemoveAt(50);
        FreshStaffRow? detail=null;
        if(selected.HasValue){
            await using var cmd=new SqlCommand($"SELECT {columns} FROM dbo.Users WHERE UserId=@id AND {scope}",conn,tx);
            cmd.Parameters.Add("@owner",SqlDbType.Bit).Value=session.Role==FreshRole.Owner;
            cmd.Parameters.Add("@grant",SqlDbType.BigInt).Value=(long)session.Grantable;
            cmd.Parameters.Add("@id",SqlDbType.Int).Value=selected.Value;
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(await rd.ReadAsync(ct))detail=Read(rd);
            else throw new UnauthorizedAccessException();
        }
        await tx.CommitAsync(ct);return new(rows,next,detail);
    }

    public async Task<int> CreateUserAsync(FreshAuthIdentity session,string code,string userName,string name,string password,
        FreshRole role,CancellationToken ct=default)
    {
        if(bootstrap || role is not (FreshRole.Admin or FreshRole.Cashier or FreshRole.Tailor))
            throw new UnauthorizedAccessException();
        code=Field(code,20); userName=Field(userName,60); name=Field(name,120);
        var hash=Hash(password);
        await using var conn=await Open(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var actor=await Load(conn,tx,session.UserId,ct);
        if(actor!=session || !CanCreateStaff(actor,role))
            throw new UnauthorizedAccessException();
        var permissions=role==FreshRole.Cashier?FreshAuthorization.CashierDefault:FreshPermission.None;
        var id=await Insert(conn,tx,code,userName,name,hash,role,permissions,FreshPermission.None,ct);
        await Audit(conn,tx,actor.UserId,id,103,JsonSerializer.Serialize(new {Role=(byte)role,Permissions=(long)permissions}),ct);
        await tx.CommitAsync(ct);
        return id;
    }
    public async Task<int> SaveUserAsync(FreshAuthIdentity session,int? id,int? expectedVersion,string? code,string? userName,
        string? name,string? nameAr,string? mobile,string? password,FreshRole role,bool active,
        FreshPermission permissions,FreshPermission grantable,CancellationToken ct)
    {
        if(bootstrap||!CanManageStaff(session)||!CanDelegateStaff(session)||id==session.UserId||
            role is not (FreshRole.Admin or FreshRole.Cashier or FreshRole.Tailor))
            throw new UnauthorizedAccessException();
        code=Field(code??"",20);userName=Field(userName??"",60);name=Field(name??"",120);
        nameAr=string.IsNullOrWhiteSpace(nameAr)?null:Field(nameAr,120);
        mobile=string.IsNullOrWhiteSpace(mobile)?null:Field(mobile,16);
        if(mobile is not null && (mobile.Count(char.IsAsciiDigit)<7 ||
            mobile.Any(x=>!char.IsAsciiDigit(x)&&x!='+') || mobile.LastIndexOf('+')>0))
            throw new ArgumentException("Enter a valid mobile number.");
        if((permissions & ~FreshAuthorization.Ceiling(role))!=0||(grantable&~permissions)!=0||
            (role!=FreshRole.Admin&&grantable!=FreshPermission.None))
            throw new UnauthorizedAccessException();
        var hash=string.IsNullOrEmpty(password)?null:Hash(password);
        if(!id.HasValue&&hash is null)throw new ArgumentException("Password is required.");
        await using var conn=await Open(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(await Load(conn,tx,session.UserId,ct)!=session)throw new UnauthorizedAccessException();
        if(!id.HasValue)
        {
            var created=await Insert(conn,tx,code,userName,name,hash!,role,permissions,grantable,ct,nameAr,mobile,active);
            await Audit(conn,tx,session.UserId,created,103,JsonSerializer.Serialize(new {Role=(byte)role,Permissions=(long)permissions,Active=active}),ct);
            await tx.CommitAsync(ct);return created;
        }
        if(id<=0||expectedVersion is null or <=0)throw new ArgumentException("Invalid employee.");
        FreshAuthIdentity target;bool wasActive;string existingCode;
        await using(var read=new SqlCommand("""
            SELECT UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,EmployeeCode
            FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@id;
            """,conn,tx))
        {
            read.Parameters.Add("@id",SqlDbType.Int).Value=id.Value;
            await using var rd=await read.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))throw new FreshStaffConflictException();
            target=new(rd.GetInt32(0),rd.GetString(1),(FreshRole)rd.GetByte(2),(FreshPermission)rd.GetInt64(3),(FreshPermission)rd.GetInt64(4),rd.GetInt32(5));
            wasActive=rd.GetBoolean(6);existingCode=rd.GetString(7);
        }
        if(target.Role!=role||existingCode!=code||!FreshAuthorization.CanChangePermissions(session,target,permissions,grantable))
            throw new UnauthorizedAccessException();
        if(target.AuthVersion!=expectedVersion.Value)throw new FreshStaffConflictException();
        await FreshAccountLifecycleService.EnsureOperationalChangeSafeAsync(conn,tx,target,!active,permissions,ct);
        await using(var update=new SqlCommand("""
            UPDATE dbo.Users SET UserName=@username,Name=@name,NameAr=@ar,Mobile=@mobile,
                PermissionMask=@permissions,GrantablePermissionMask=@grantable,IsActive=@active,
                PasswordHash=COALESCE(@hash,PasswordHash),
                FailedLoginCount=CASE WHEN @reset=1 THEN 0 ELSE FailedLoginCount END,
                LockedUntilUtc=CASE WHEN @reset=1 THEN NULL ELSE LockedUntilUtc END,
                AuthVersion=AuthVersion+1
            WHERE UserId=@id AND AuthVersion=@version;
            """,conn,tx))
        {
            update.Parameters.Add("@username",SqlDbType.NVarChar,60).Value=userName;
            update.Parameters.Add("@name",SqlDbType.NVarChar,120).Value=name;
            update.Parameters.Add("@ar",SqlDbType.NVarChar,120).Value=(object?)nameAr??DBNull.Value;
            update.Parameters.Add("@mobile",SqlDbType.VarChar,16).Value=(object?)mobile??DBNull.Value;
            update.Parameters.Add("@permissions",SqlDbType.BigInt).Value=(long)permissions;
            update.Parameters.Add("@grantable",SqlDbType.BigInt).Value=(long)grantable;
            update.Parameters.Add("@active",SqlDbType.Bit).Value=active;
            update.Parameters.Add("@hash",SqlDbType.NVarChar,512).Value=(object?)hash??DBNull.Value;
            update.Parameters.Add("@reset",SqlDbType.Bit).Value=hash is not null||active!=wasActive;
            update.Parameters.Add("@id",SqlDbType.Int).Value=id.Value;
            update.Parameters.Add("@version",SqlDbType.Int).Value=expectedVersion.Value;
            if(await update.ExecuteNonQueryAsync(ct)!=1)throw new FreshStaffConflictException();
        }
        await Audit(conn,tx,session.UserId,id.Value,104,JsonSerializer.Serialize(new {OldPermissions=(long)target.Permissions,NewPermissions=(long)permissions,OldGrantable=(long)target.Grantable,NewGrantable=(long)grantable,OldActive=wasActive,NewActive=active,PasswordChanged=hash is not null}),ct);
        await tx.CommitAsync(ct);return id.Value;
    }

    public async Task<bool> ChangePermissionsAsync(FreshAuthIdentity session,int targetId,FreshPermission permissions,
        FreshPermission grantable,CancellationToken ct=default,int? expectedVersion=null)
    {
        if(bootstrap || targetId==session.UserId) throw new UnauthorizedAccessException();
        await using var conn=await Open(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        // Lock identities in deterministic key order, and revalidate the authenticated actor.
        var first=await Load(conn,tx,Math.Min(session.UserId,targetId),ct);
        var second=await Load(conn,tx,Math.Max(session.UserId,targetId),ct);
        var actor=first.UserId==session.UserId?first:second;
        var target=first.UserId==targetId?first:second;
        if(actor!=session || !FreshAuthorization.CanChangePermissions(actor,target,permissions,grantable))
            throw new UnauthorizedAccessException();
        if(expectedVersion.HasValue && target.AuthVersion!=expectedVersion.Value)throw new FreshStaffConflictException();
        if(target.Permissions==permissions && target.Grantable==grantable)
        { await tx.CommitAsync(ct); return false; }
        await FreshAccountLifecycleService.EnsureOperationalChangeSafeAsync(conn,tx,target,false,permissions,ct);
        await using(var cmd=new SqlCommand("""
            UPDATE dbo.Users SET PermissionMask=@mask,GrantablePermissionMask=@grant,AuthVersion=AuthVersion+1
            WHERE UserId=@id AND AuthVersion=@version;
            """,conn,tx))
        {
            cmd.Parameters.Add("@mask",SqlDbType.BigInt).Value=(long)permissions;
            cmd.Parameters.Add("@grant",SqlDbType.BigInt).Value=(long)grantable;
            cmd.Parameters.Add("@id",SqlDbType.Int).Value=targetId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=target.AuthVersion;
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new InvalidOperationException("User version changed.");
        }
        await Audit(conn,tx,actor.UserId,targetId,104,JsonSerializer.Serialize(new
        {
            OldPermissions=(long)target.Permissions,NewPermissions=(long)permissions,
            OldGrantable=(long)target.Grantable,NewGrantable=(long)grantable
        }),ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
