using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

// Fresh development authentication service. Not registered with the existing web runtime.
// Dedicated credential identity: do not reuse the catalogue/report reader or a database owner.
public sealed class FreshAuthenticationService
{
    private sealed record Account(FreshAuthIdentity Identity, string Hash, bool Active, int Failures, DateTime? LockedUntil);
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object HashSubject = new();
    private static readonly string DummyHash = Hasher.HashPassword(HashSubject, Guid.NewGuid().ToString("N"));
    private readonly string connectionString;
    private readonly TimeProvider clock;

    public FreshAuthenticationService(string connectionString, TimeProvider? clock = null)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (builder.InitialCatalog != "IbdaaAtelier_Fresh_Dev" || builder.IntegratedSecurity ||
            builder.UserID != "ibdaa_ci_auth")
            throw new InvalidOperationException("Isolated fresh development credential connection required.");
        this.connectionString = connectionString;
        this.clock = clock ?? TimeProvider.System;
    }

    private static bool Verify(string hash, string password)
    {
        try { return Hasher.VerifyHashedPassword(HashSubject,hash,password) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static FreshAuthIdentity Identity(SqlDataReader r) => new(
        r.GetInt32(0),r.GetString(1),(FreshRole)r.GetByte(2),
        (FreshPermission)r.GetInt64(3),(FreshPermission)r.GetInt64(4),r.GetInt32(5));

    public async Task<FreshAuthIdentity?> AuthenticateAsync(string? userName, string? password, CancellationToken ct=default)
    {
        userName=userName?.Trim();
        if (string.IsNullOrEmpty(userName) || userName.Length>60 || string.IsNullOrEmpty(password) || password.Length>256)
            return null;
        await using var connection=new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var tx=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
        Account? account=null;
        await using (var command=new SqlCommand("""
            SELECT UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,
                   PasswordHash,IsActive,FailedLoginCount,LockedUntilUtc
            FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@name;
            """,connection,tx))
        {
            command.Parameters.Add("@name",SqlDbType.NVarChar,60).Value=userName;
            await using var reader=await command.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                account=new(Identity(reader),reader.GetString(6),reader.GetBoolean(7),reader.GetInt32(8),
                    reader.IsDBNull(9)?null:reader.GetDateTime(9));
        }
        var now=clock.GetUtcNow().UtcDateTime;
        if (account is null || !account.Active || !FreshAuthorization.Valid(account.Identity) ||
            account.LockedUntil > now)
        {
            _=Verify(DummyHash,password);
            await tx.CommitAsync(ct);
            return null;
        }
        var verified=Verify(account.Hash,password);
        var failures=verified?0:Math.Min(account.Failures,4)+1;
        DateTime? locked=failures>=5?now.AddMinutes(15):null;
        if (locked.HasValue) failures=0;
        await using (var update=new SqlCommand("""
            UPDATE dbo.Users SET FailedLoginCount=@failures,LockedUntilUtc=@locked WHERE UserId=@id;
            """,connection,tx))
        {
            update.Parameters.Add("@failures",SqlDbType.Int).Value=failures;
            update.Parameters.Add("@locked",SqlDbType.DateTime2).Value=(object?)locked??DBNull.Value;
            update.Parameters.Add("@id",SqlDbType.Int).Value=account.Identity.UserId;
            if (await update.ExecuteNonQueryAsync(ct)!=1) throw new InvalidOperationException("Authentication state changed.");
        }
        if (verified)
        {
            // Event/entity codes 101/2 reserved for successful fresh authentication in this batch.
            await using var audit=new SqlCommand("""
                INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks)
                VALUES(@id,101,2,@id,N'User.Login');
                """,connection,tx);
            audit.Parameters.Add("@id",SqlDbType.Int).Value=account.Identity.UserId;
            await audit.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return verified?account.Identity:null;
    }

    // Re-read database state; a stale role, mask, name, version or inactive/locked account is rejected.
    // Cookie issuing, expiry, antiforgery, HTTP throttling and logout wiring are separate work.
    public async Task<bool> ValidateSessionAsync(FreshAuthIdentity session, CancellationToken ct=default)
    {
        if (!FreshAuthorization.Valid(session)) return false;
        await using var connection=new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command=new SqlCommand("""
            SELECT UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WHERE UserId=@id;
            """,connection);
        command.Parameters.Add("@id",SqlDbType.Int).Value=session.UserId;
        await using var reader=await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) && reader.GetBoolean(6) &&
            (reader.IsDBNull(7)||reader.GetDateTime(7)<=clock.GetUtcNow().UtcDateTime) &&
            Identity(reader)==session;
    }
}
