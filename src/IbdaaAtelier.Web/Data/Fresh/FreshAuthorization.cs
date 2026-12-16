using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public enum FreshRole : byte { Owner=1, Admin=2, Manager=3, Cashier=4, Tailor=5 }

[Flags]
public enum FreshPermission : long
{
    None=0, ViewAllOrders=1L<<0, ViewPricesPayments=1L<<1, ViewCustomerContact=1L<<2,
    CreateOrder=1L<<3, EditUnconfirmedOrder=1L<<4, CollectPayment=1L<<5,
    AssignTailor=1L<<6, PerformQC=1L<<7, ShopHandover=1L<<8, CreateShipment=1L<<9,
    PrintCustomerReceipt=1L<<10, ViewOwnRegister=1L<<11, ManageOwnRegister=1L<<12,
    ViewAssignedItems=1L<<13, UpdateAssignedProduction=1L<<14, ViewOperationalReports=1L<<15,
    ViewScopedFinancialReports=1L<<16, ViewFullFinancialReports=1L<<17, ManageCatalog=1L<<18,
    ManageSettings=1L<<19, ManageUsers=1L<<20, DelegatePermissions=1L<<21,
    ApproveRefund=1L<<22, ApproveCashExpense=1L<<23, CancelOrder=1L<<24,
    ApproveUrgentSchedule=1L<<25, ViewAudit=1L<<26, ManageTailorCalendar=1L<<27,
    ManageSuppliers=1L<<28,
    All=(1L<<29)-1
}

// Only construct from a server-validated account; never bind this record from HTTP input.
public sealed record FreshAuthIdentity(int UserId, string UserName, FreshRole Role,
    FreshPermission Permissions, FreshPermission Grantable, int AuthVersion);

public static class FreshAuthorization
{
    // Owner is the root permission authority; role and transaction guards still apply.
    public const FreshPermission ProposedOwnerMask=FreshPermission.All;
    public const FreshPermission CashierCeiling=(FreshPermission)40959L;
    // Standard billing, own cash register and shop QC/handover; no all-order,
    // financial-report, administrative, refund or permission-delegation grants.
    public const FreshPermission CashierDefault=FreshPermission.ViewPricesPayments |
        FreshPermission.ViewCustomerContact | FreshPermission.CreateOrder |
        FreshPermission.EditUnconfirmedOrder | FreshPermission.CollectPayment |
        FreshPermission.PerformQC | FreshPermission.ShopHandover |
        FreshPermission.PrintCustomerReceipt | FreshPermission.ViewOwnRegister |
        FreshPermission.ManageOwnRegister;
    public const FreshPermission TailorCeiling=(FreshPermission)24576L;
    // Conservative until owner approves expanded Admin financial scope. Manager remains disabled.
    public static FreshPermission Ceiling(FreshRole role) => role switch
    {
        FreshRole.Owner => FreshPermission.All,
        FreshRole.Admin => FreshPermission.All & ~FreshPermission.ViewFullFinancialReports,
        FreshRole.Cashier => CashierCeiling,
        FreshRole.Tailor => TailorCeiling,
        _ => FreshPermission.None
    };

    public static bool Valid(FreshAuthIdentity actor) =>
        actor.UserId > 0 && actor.AuthVersion > 0 && !string.IsNullOrWhiteSpace(actor.UserName) &&
        Ceiling(actor.Role) != FreshPermission.None &&
        (actor.Permissions & ~Ceiling(actor.Role)) == 0 &&
        (actor.Grantable & ~actor.Permissions) == 0 &&
        ((actor.Role is FreshRole.Owner or FreshRole.Admin) || actor.Grantable == 0);

    public static bool Can(FreshAuthIdentity actor, FreshPermission permission)
    {
        var bit=(long)permission;
        return bit > 0 && (bit & (bit-1)) == 0 && Valid(actor) &&
            (actor.Permissions & permission) == permission;
    }

    // SRS: material purchase/landed cost, wages and profit are strictly owner-only.
    // Do not expose these fields through scoped operational reports or job-card DTOs.
    public static bool CanViewMaterialCost(FreshAuthIdentity actor)=>
        actor.Role==FreshRole.Owner && Can(actor,FreshPermission.ViewFullFinancialReports);

    // Assignment is a separate resource-level condition, not just a permission bit.
    public static bool CanAccessAssignedItem(FreshAuthIdentity actor, int? assignedTailorId, bool update)
        => actor.Role == FreshRole.Tailor && assignedTailorId == actor.UserId &&
            Can(actor, update ? FreshPermission.UpdateAssignedProduction : FreshPermission.ViewAssignedItems);

    // Stored procedures own their live account, permission and resource checks.
    // Bind only the server-authenticated identity, never values from HTTP input.
    internal static void BindProcedureActor(SqlCommand command,FreshAuthIdentity actor)
    {
        command.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
        command.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
    }

    // Revalidate the live account inside the caller's transaction. HOLDLOCK
    // preserves the permission snapshot until that transaction completes.
    // Callers must first apply their own operation/resource permission policy.
    internal static async Task RequireCurrentIdentityAsync(SqlConnection conn,SqlTransaction tx,
        FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=actor.UserId;
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)||!rd.GetBoolean(5)||(!rd.IsDBNull(6)&&rd.GetDateTime(6)>DateTime.UtcNow)||
            new FreshAuthIdentity(actor.UserId,rd.GetString(0),(FreshRole)rd.GetByte(1),(FreshPermission)rd.GetInt64(2),
                (FreshPermission)rd.GetInt64(3),rd.GetInt32(4))!=actor)
            throw new UnauthorizedAccessException();
    }

    // This evaluates an existing target's permission change, not user creation or role changes.
    // Both actor and target must be loaded from the database inside the eventual write transaction.
    public static bool CanChangePermissions(FreshAuthIdentity actor, FreshAuthIdentity target,
        FreshPermission proposed, FreshPermission proposedGrantable)
    {
        if (!Can(actor,FreshPermission.ManageUsers) || !Can(actor,FreshPermission.DelegatePermissions) ||
            !Valid(target) || actor.UserId == target.UserId ||
            target.Role is FreshRole.Owner or FreshRole.Manager ||
            (actor.Role != FreshRole.Owner && actor.Role != FreshRole.Admin) ||
            !Valid(target with { Permissions=proposed, Grantable=proposedGrantable })) return false;
        if (actor.Role == FreshRole.Owner) return true;
        if (target.Role is not (FreshRole.Cashier or FreshRole.Tailor)) return false;
        return ((target.Permissions | target.Grantable | proposed | proposedGrantable) & ~actor.Grantable) == 0;
    }
}
