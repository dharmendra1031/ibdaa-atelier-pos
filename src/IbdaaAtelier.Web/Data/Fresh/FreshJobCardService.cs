using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshJobRow(long Id,string Invoice,string Code,string Name,string NameAr,int Quantity,string? Size,string? SizeAr,string? Colour,string? ColourAr,DateTime Due,byte Status,string? Notes,string Tailor,string? TailorAr,string Customer,string? CustomerAr,string Version,byte OrderStatus,DateTime OrderDue,bool Urgent);
public sealed record FreshJobMeasurement(string Name,string NameAr,string? Unit,decimal? Numeric,string? Text,byte? Method);
public sealed record FreshJobMaterial(string? Code,string Name,string? NameAr,string? Colour,string? ColourAr,byte Unit,decimal Quantity,bool CustomerSupplied,long Id,decimal ActualQuantity);
public sealed record FreshConsumptionLot(long PlanId,long LotId,string Invoice,byte Unit,decimal Available,decimal Used);
public sealed record FreshJobMaterialCost(string Code,long LotId,string Invoice,byte Unit,decimal Used,decimal Received,decimal LandedAmount,decimal ActualCost,long ItemId);
public sealed record FreshJobFinancialLine(long ItemId,byte ProductType,decimal Revenue,decimal? LabourCost);
public sealed record FreshJobFinancialSummary(decimal Revenue,decimal MaterialCost,decimal? LabourCost)
{
    public decimal? DirectCost=>LabourCost is decimal labour?MaterialCost+labour:null;
    public decimal? RecordedMargin=>DirectCost is decimal cost?Revenue-cost:null;
}
public sealed record FreshJobPage(IReadOnlyList<FreshJobRow> Rows,IReadOnlyList<FreshJobMeasurement> Measurements,IReadOnlyList<FreshJobMaterial> Materials,IReadOnlyList<FreshConsumptionLot> Lots,IReadOnlyList<FreshJobMaterialCost> Costs,decimal? RecordedMaterialCost,FreshJobFinancialSummary? ItemFinancials,FreshJobFinancialSummary? OrderFinancials);

public sealed class FreshJobCardService
{
    private readonly string cs;
    public FreshJobCardService(string connectionString)
    {
        var b=new SqlConnectionStringBuilder(connectionString);
        if(b.InitialCatalog!="IbdaaAtelier_Fresh_Dev"||b.IntegratedSecurity||b.UserID!="ibdaa_ci_catalogue")
            throw new InvalidOperationException("Isolated catalogue connection required.");
        cs=connectionString;
    }
    public static bool CanRead(FreshAuthIdentity actor)=>
        actor.Role==FreshRole.Tailor?FreshAuthorization.Can(actor,FreshPermission.ViewAssignedItems):
        actor.Role==FreshRole.Cashier?FreshAuthorization.Can(actor,FreshPermission.PerformQC):
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders);

    public static bool CanUpdate(FreshAuthIdentity actor)=>actor.Role==FreshRole.Tailor&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.UpdateAssignedProduction);

    public static bool CanQC(FreshAuthIdentity actor)=>actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier && CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.PerformQC);

    public static bool CanViewCosts(FreshAuthIdentity actor)=>actor.Role==FreshRole.Owner&&CanRead(actor)&&FreshAuthorization.CanViewMaterialCost(actor);

    public static bool CanConsume(FreshAuthIdentity actor)=>actor.Role==FreshRole.Owner&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.ManageCatalog)&&FreshAuthorization.CanViewMaterialCost(actor);

    private static string? Optional(SqlDataReader rd,int i)=>rd.IsDBNull(i)?null:rd.GetString(i);

    public async Task UpdateAsync(FreshAuthIdentity actor,long id,string expected,byte next,CancellationToken ct)
    {
        if(!CanUpdate(actor))throw new UnauthorizedAccessException();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||next is <2 or >4)throw new ArgumentException("Invalid job status.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshUpdateTailorJob",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@next",SqlDbType.TinyInt).Value=next;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid job status.");}
    }

    public async Task QualityCheckAsync(FreshAuthIdentity actor,long id,string expected,bool pass,string? reason,CancellationToken ct)
    {
        if(!CanQC(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||(!pass&&string.IsNullOrWhiteSpace(reason))||reason?.Length>500)throw new ArgumentException("Invalid QC decision.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshQualityCheck",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@pass",SqlDbType.Bit).Value=pass;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,500).Value=(object?)reason??DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid QC decision.");}
    }

    public async Task ConsumeAsync(FreshAuthIdentity actor,long id,long plan,long lot,Guid key,decimal quantity,string? reason,CancellationToken ct,bool restore=false)
    {
        if(!CanConsume(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||plan<=0||lot<=0||key==Guid.Empty||quantity<=0||quantity>999999999999999.999m||decimal.Round(quantity,3)!=quantity||string.IsNullOrWhiteSpace(reason)||reason.Length>300)throw new ArgumentException("Invalid consumption.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshConsumeOrderMaterial",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@plan",SqlDbType.BigInt).Value=plan;
            cmd.Parameters.Add("@lot",SqlDbType.BigInt).Value=lot;
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@restore",SqlDbType.Bit).Value=restore;
            var qty=cmd.Parameters.Add("@qty",SqlDbType.Decimal);qty.Precision=18;qty.Scale=3;qty.Value=quantity;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid material, lot or quantity.");}
    }

    public async Task RecordLabourAsync(FreshAuthIdentity actor,long id,string expected,decimal amount,string? reason,CancellationToken ct)
    {
        if(!CanViewCosts(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||amount<0||amount>999999999999999.999m||decimal.Round(amount,3)!=amount||string.IsNullOrWhiteSpace(reason)||reason.Length>300)throw new ArgumentException("Invalid labour cost.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshRecordLabourCost",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            var param=cmd.Parameters.Add("@amount",SqlDbType.Decimal);param.Precision=18;param.Scale=3;param.Value=amount;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid labour cost.");}
    }

    public static bool CanApproveSchedule(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.ApproveUrgentSchedule);

    public async Task ChangeDeliveryAsync(FreshAuthIdentity actor,long id,string expected,DateOnly oldDue,DateOnly due,string? reason,CancellationToken ct)
    {
        if(!CanApproveSchedule(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||oldDue==default||due==default||string.IsNullOrWhiteSpace(reason)||reason.Length>300)
            throw new ArgumentException("Invalid delivery date or reason.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshChangeDeliveryDate",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@oldDue",SqlDbType.Date).Value=oldDue.ToDateTime(TimeOnly.MinValue);
            cmd.Parameters.Add("@due",SqlDbType.Date).Value=due.ToDateTime(TimeOnly.MinValue);
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid date; choose a configured future working day and enter a reason.");}
    }

    public async Task<FreshJobPage> ReadAsync(FreshAuthIdentity actor,long? item,long? before,CancellationToken ct)
    {
        if(!CanRead(actor))throw new UnauthorizedAccessException();
        if(item is <=0||before is <=0||item.HasValue&&before.HasValue)throw new ArgumentException("Invalid job card.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshJobCards",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=(object?)item??DBNull.Value;
            cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
            var rows=new List<FreshJobRow>();var measures=new List<FreshJobMeasurement>();var materials=new List<FreshJobMaterial>();var lots=new List<FreshConsumptionLot>();var costs=new List<FreshJobMaterialCost>();var financials=new List<FreshJobFinancialLine>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetInt32(5),Optional(rd,6),Optional(rd,7),Optional(rd,8),Optional(rd,9),rd.GetDateTime(10),rd.GetByte(11),Optional(rd,12),rd.GetString(13),Optional(rd,14),rd.GetString(15),Optional(rd,16),Convert.ToHexString(rd.GetFieldValue<byte[]>(17)),rd.GetByte(18),rd.GetDateTime(19),rd.GetBoolean(20)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))measures.Add(new(rd.GetString(0),rd.GetString(1),Optional(rd,2),rd.IsDBNull(3)?null:rd.GetDecimal(3),Optional(rd,4),rd.IsDBNull(5)?null:rd.GetByte(5)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))materials.Add(new(Optional(rd,0),rd.GetString(1),Optional(rd,2),Optional(rd,3),Optional(rd,4),rd.GetByte(5),rd.GetDecimal(6),rd.GetBoolean(7),rd.GetInt64(8),rd.GetDecimal(9)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))lots.Add(new(rd.GetInt64(0),rd.GetInt64(1),rd.GetString(2),rd.GetByte(3),rd.GetDecimal(4),rd.GetDecimal(5)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))
                {
                    var used=rd.GetDecimal(4);var received=rd.GetDecimal(5);var landed=rd.GetDecimal(6);
                    var cost=decimal.Round(landed*(used/received),3,MidpointRounding.AwayFromZero);
                    costs.Add(new(rd.GetString(0),rd.GetInt64(1),rd.GetString(2),rd.GetByte(3),used,received,landed,cost,rd.GetInt64(7)));
                }
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))financials.Add(new(rd.GetInt64(0),rd.GetByte(1),rd.GetDecimal(2),rd.IsDBNull(3)?null:rd.GetDecimal(3)));
            }
            await tx.CommitAsync(ct);
            var itemCosts=costs.Where(x=>x.ItemId==item).ToList();
            var line=financials.SingleOrDefault(x=>x.ItemId==item);
            FreshJobFinancialSummary? itemSummary=line is null?null:new(line.Revenue,itemCosts.Sum(x=>x.ActualCost),line.LabourCost);
            // Ready-made/mixed order cost is not implemented; never imply full margin.
            FreshJobFinancialSummary? orderSummary=financials.Count>0&&financials.All(x=>x.ProductType is 2 or 3)
                ?new(financials.Sum(x=>x.Revenue),costs.Sum(x=>x.ActualCost),financials.All(x=>x.LabourCost.HasValue)?financials.Sum(x=>x.LabourCost!.Value):null):null;
            return new(rows,measures,materials,lots,itemCosts,itemSummary?.MaterialCost,itemSummary,orderSummary);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53501){throw new KeyNotFoundException();}
    }
}
