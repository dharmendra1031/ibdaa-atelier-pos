using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

// No payment, quote, reservation, invoice or confirmation fields are accepted.
public sealed record FreshPosDraftInput(Guid RequestKey,long CustomerId,byte Channel,byte Fulfillment,
    string Payload,bool Alteration=false,bool Mixed=false,bool WalkIn=false,string? WalkInName=null,
    string? WalkInMobile=null,string? WebsiteRef=null,string? Area=null,string? Block=null,
    string? Street=null,string? House=null,string? Notes=null,bool SavedAddress=false);
public sealed record FreshPosDraft(Guid Revision,FreshPosDraftInput Data,DateTime ExpiresAtUtc);
public sealed class FreshPosDraftConflictException:Exception{}
public sealed partial class FreshProductService
{
    public Task<FreshPosDraft?> ReadPosDraftAsync(FreshAuthIdentity actor,CancellationToken ct)
        =>PosDraftAsync(actor,1,null,null,ct);
    public async Task<FreshPosDraft> SavePosDraftAsync(FreshAuthIdentity actor,Guid? revision,FreshPosDraftInput input,CancellationToken ct)
    {
        if(!CanBook(actor)||!FreshCustomerService.CanRead(actor))throw new UnauthorizedAccessException();
        if(input.RequestKey==Guid.Empty||input.CustomerId<0||(input.CustomerId==0)!=input.WalkIn||
            input.Channel is <1 or >3||input.Fulfillment is <1 or >2||
            input.WalkIn&&(input.Channel!=1||input.Fulfillment!=1||input.SavedAddress)||
            !input.WalkIn&&(input.WalkInName is not null||input.WalkInMobile is not null)||
            input.WalkInName?.Length>120||input.WalkInMobile?.Length>30||input.WebsiteRef?.Length>100||
            input.Area?.Length>150||input.Block?.Length>150||input.Street?.Length>150||input.House?.Length>150||input.Notes?.Length>500)
            throw new ArgumentException("Invalid draft.");
        // These are saved inputs, not a current price/measurement/capacity approval.
        var canonical=ValidateCartPayload(actor,input.Payload,input.Alteration,input.Mixed);
        if(canonical.Length>65536)throw new ArgumentException("Cart exceeds size limit.");
        return await PosDraftAsync(actor,2,revision,input with{Payload=canonical},ct)
            ??throw new InvalidOperationException("Missing saved draft.");
    }
    public async Task DeletePosDraftAsync(FreshAuthIdentity actor,Guid revision,CancellationToken ct)
        =>_ = await PosDraftAsync(actor,3,revision,null,ct);

    private async Task<FreshPosDraft?> PosDraftAsync(FreshAuthIdentity actor,byte action,Guid? revision,FreshPosDraftInput? input,CancellationToken ct)
    {
        if(!CanBook(actor)||!FreshCustomerService.CanRead(actor))throw new UnauthorizedAccessException();
        var json=input is null?null:JsonSerializer.Serialize(input,BookingJson);
        if(json?.Length>131072)throw new ArgumentException("Draft exceeds size limit.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshPosDraft",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@action",SqlDbType.TinyInt).Value=action;
            cmd.Parameters.Add("@revision",SqlDbType.UniqueIdentifier).Value=(object?)revision??DBNull.Value;
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=(object?)input?.RequestKey??DBNull.Value;
            cmd.Parameters.Add("@draft",SqlDbType.NVarChar,-1).Value=(object?)json??DBNull.Value;
            FreshPosDraft? result=null;
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                if(await rd.ReadAsync(ct))
                {
                    var data=JsonSerializer.Deserialize<FreshPosDraftInput>(rd.GetString(2),BookingJson)
                        ??throw new InvalidOperationException("Invalid stored draft.");
                    if(data.RequestKey!=rd.GetGuid(1))throw new InvalidOperationException("Invalid stored draft key.");
                    result=new(rd.GetGuid(0),data,rd.GetDateTime(3));
                }
            }
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52601){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52602){throw new ArgumentException("Invalid draft.");}
        catch(SqlException ex) when(ex.Number is 52603 or 1205){throw new FreshPosDraftConflictException();}
    }
}
