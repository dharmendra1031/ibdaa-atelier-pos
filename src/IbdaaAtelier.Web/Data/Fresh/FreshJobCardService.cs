using System.Data;
using IbdaaAtelier.Web.Data.Alteration;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshJobRow(long Id,string Invoice,string Code,string Name,string NameAr,int Quantity,string? Size,string? SizeAr,string? Colour,string? ColourAr,DateTime Due,byte Status,string? Notes,string Tailor,string? TailorAr,string Customer,string? CustomerAr,string Version,byte OrderStatus,DateTime OrderDue,bool Urgent,string? AlterationReason=null,byte ProductType=2);
public sealed record FreshJobMeasurement(string Name,string NameAr,string? Unit,decimal? Numeric,string? Text,byte? Method,int Id=0,byte InputType=0,FreshPosChoice[]? Choices=null);
public sealed record FreshJobFinancialLine(long ItemId,byte ProductType,decimal Revenue,decimal? LabourCost,decimal? MaterialCost,bool NoMaterialConfirmed);
public sealed record FreshJobFinancialSummary(decimal Revenue,decimal? LabourCost,decimal? MaterialCost,bool NoMaterialConfirmed=false)
{
    public decimal? RecordedDirectBalance=>LabourCost.HasValue&&MaterialCost.HasValue?Revenue-LabourCost.Value-MaterialCost.Value:null;
}
public sealed record FreshReassignmentTailor(int Id,string Name,string? NameAr);
public sealed record FreshJobMaterialQuantity(string Name,string Unit,decimal Taken,decimal Returned,decimal Consumed,decimal Wasted);
public sealed record FreshJobMaterialRequirement(string Name,string Unit,decimal PlannedQuantity);
public sealed record FreshAlterationJobDetails(string? Garment,string? Instructions,IReadOnlyList<AlterationBookedValue> Measurements);
public sealed record FreshJobPage(IReadOnlyList<FreshJobRow> Rows,IReadOnlyList<FreshJobMeasurement> Measurements,FreshJobFinancialSummary? ItemFinancials,bool HasMore=false,string? Search=null,byte? Stage=null,byte Scope=0,byte Priority=0,long? Before=null,FreshGalleryImage? ReferencePhoto=null,IReadOnlyList<FreshReassignmentTailor>? ReassignmentTailors=null,IReadOnlyList<FreshJobMaterialQuantity>? MaterialQuantities=null,IReadOnlyList<FreshJobMaterialRequirement>? MaterialRequirements=null,FreshAlterationJobDetails? AlterationDetails=null);

public sealed class FreshJobCardService
{
    private readonly string cs;
    public FreshJobCardService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanRead(FreshAuthIdentity actor)=>
        actor.Role==FreshRole.Tailor?FreshAuthorization.Can(actor,FreshPermission.ViewAssignedItems):
        actor.Role==FreshRole.Cashier?FreshAuthorization.Can(actor,FreshPermission.PerformQC):
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders);

    public static bool CanUpdate(FreshAuthIdentity actor)=>actor.Role==FreshRole.Tailor&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.UpdateAssignedProduction);

    public static bool CanQC(FreshAuthIdentity actor)=>actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier && CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.PerformQC);

    public static bool CanViewCosts(FreshAuthIdentity actor)=>actor.Role==FreshRole.Owner&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.ViewFullFinancialReports);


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

    public async Task CorrectMeasurementAsync(FreshAuthIdentity actor,long id,string expected,int measurement,string? value,string? reason,CancellationToken ct)
    {
        if(!CanUpdate(actor))throw new UnauthorizedAccessException();
        value=value?.Trim();reason=reason?.Trim();
        if(id<=0||measurement<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||string.IsNullOrWhiteSpace(value)||value.Length>500||string.IsNullOrWhiteSpace(reason)||reason.Length>300)
            throw new ArgumentException("Invalid measurement correction.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCorrectJobMeasurement",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@measurement",SqlDbType.Int).Value=measurement;
            cmd.Parameters.Add("@value",SqlDbType.NVarChar,500).Value=value;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid measurement correction.");}
    }

    public async Task QualityCheckAsync(FreshAuthIdentity actor,long id,string expected,bool pass,string? reason,CancellationToken ct,int? reworkMinutes=null)
    {
        if(!CanQC(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||(!pass&&string.IsNullOrWhiteSpace(reason))||reason?.Length>500)throw new ArgumentException("Invalid QC decision.");
        if(!pass&&(reworkMinutes is null or <1 or >1440))throw new ArgumentException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?"أدخل مدة إعادة العمل من ١ إلى ١٤٤٠ دقيقة.":"Enter rework minutes between 1 and 1440.");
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
            cmd.Parameters.Add("@reworkMinutes",SqlDbType.Int).Value=pass?DBNull.Value:(object?)reworkMinutes??DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53505){throw new ArgumentException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?"لا تتوفر طاقة مؤكدة لإعادة العمل قبل التسليم. راجع تقويم الخياط أو عدّل موعد التسليم بتصريح.":"Insufficient or unconfigured rework capacity before delivery. Review the tailor calendar or authorize a revised delivery date.");}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid QC decision.");}
    }

    public async Task RecordLabourAsync(FreshAuthIdentity actor,long id,string expected,decimal amount,string? reason,CancellationToken ct,bool? noMaterialConfirmed=null)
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
            cmd.Parameters.Add("@noMaterialConfirmed",SqlDbType.Bit).Value=(object?)noMaterialConfirmed??DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Invalid labour cost or no-material confirmation. Confirm no material only after QC approval, with no material movements.");}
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

    // Explicit order-list override. The HTTP caller must re-authenticate the approving user.
    public async Task<string> ApproveUrgentOrderAsync(FreshAuthIdentity actor,long order,string expected,DateOnly oldDue,DateOnly due,string? reason,CancellationToken ct)
    {
        if(!CanApproveSchedule(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(order<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||oldDue==default||due==default||due>=oldDue||string.IsNullOrWhiteSpace(reason)||reason.Length>300)
            throw new ArgumentException("Enter an earlier delivery date and a reason.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshChangeDeliveryDate",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=0L;
            cmd.Parameters.Add("@orderOverride",SqlDbType.BigInt).Value=order;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@oldDue",SqlDbType.Date).Value=oldDue.ToDateTime(TimeOnly.MinValue);
            cmd.Parameters.Add("@due",SqlDbType.Date).Value=due.ToDateTime(TimeOnly.MinValue);
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            var updated=await cmd.ExecuteScalarAsync(ct) as byte[]??throw new InvalidOperationException("Missing updated order version.");
            await tx.CommitAsync(ct);return Convert.ToHexString(updated);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53504){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53503 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53501){throw new ArgumentException("Choose an earlier configured future working day and enter a reason.");}
    }

    public static bool CanReassign(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&CanRead(actor)&&FreshAuthorization.Can(actor,FreshPermission.AssignTailor);

    public async Task ReassignAsync(FreshAuthIdentity actor,long id,string expected,int target,string? reason,CancellationToken ct)
    {
        if(!CanReassign(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(id<=0||target<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||string.IsNullOrWhiteSpace(reason)||reason.Length>300)throw new ArgumentException("Invalid reassignment.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshReassignTailor",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=id;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@target",SqlDbType.Int).Value=target;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53902){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53904){throw new KeyNotFoundException();}
        catch(SqlException ex) when(ex.Number is 53903 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53901){throw new ArgumentException("Invalid tailor or working calendar.");}
        catch(SqlException ex) when(ex.Number==53905){throw new InvalidOperationException("Insufficient capacity before delivery.");}
    }

    public async Task<FreshJobPage> ReadAsync(FreshAuthIdentity actor,long? item,long? before,CancellationToken ct,string? search=null,byte? stage=null,byte scope=0,byte priority=0)
    {
        if(!CanRead(actor))throw new UnauthorizedAccessException();
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        if(item is <=0||before is <=0||item.HasValue&&before.HasValue||search?.Length>120||stage is <1 or >5||scope>2||priority>4)throw new ArgumentException("Invalid job card or filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshJobCards",conn,tx){CommandType=CommandType.StoredProcedure};
            cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
            cmd.Parameters.Add("@item",SqlDbType.BigInt).Value=(object?)item??DBNull.Value;
            cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
            cmd.Parameters.Add("@search",SqlDbType.NVarChar,120).Value=(object?)search??DBNull.Value;
            cmd.Parameters.Add("@stage",SqlDbType.TinyInt).Value=(object?)stage??DBNull.Value;
            cmd.Parameters.Add("@scope",SqlDbType.TinyInt).Value=scope;
            cmd.Parameters.Add("@priority",SqlDbType.TinyInt).Value=priority;
            var rows=new List<FreshJobRow>();var measures=new List<FreshJobMeasurement>();var financials=new List<FreshJobFinancialLine>();FreshGalleryImage? referencePhoto=null;var alternates=new List<FreshReassignmentTailor>();var materialQuantities=new List<FreshJobMaterialQuantity>();var materialRequirements=new List<FreshJobMaterialRequirement>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetInt32(5),Optional(rd,6),Optional(rd,7),Optional(rd,8),Optional(rd,9),rd.GetDateTime(10),rd.GetByte(11),Optional(rd,12),rd.GetString(13),Optional(rd,14),rd.GetString(15),Optional(rd,16),Convert.ToHexString(rd.GetFieldValue<byte[]>(17)),rd.GetByte(18),rd.GetDateTime(19),rd.GetBoolean(20),Optional(rd,21),rd.FieldCount>22?rd.GetByte(22):(byte)2));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))measures.Add(new(rd.GetString(0),rd.GetString(1),Optional(rd,2),rd.IsDBNull(3)?null:rd.GetDecimal(3),Optional(rd,4),rd.IsDBNull(5)?null:rd.GetByte(5),
                    rd.FieldCount>=9?rd.GetInt32(6):0,rd.FieldCount>=9?rd.GetByte(7):(byte)0,
                    rd.FieldCount>=9&&!rd.IsDBNull(8)?System.Text.Json.JsonSerializer.Deserialize<FreshPosChoice[]>(rd.GetString(8),new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)):null));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))financials.Add(new(rd.GetInt64(0),rd.GetByte(1),rd.GetDecimal(2),rd.IsDBNull(3)?null:rd.GetDecimal(3),rd.IsDBNull(4)?null:rd.GetDecimal(4),rd.GetBoolean(5)));
                if(await rd.NextResultAsync(ct)&&await rd.ReadAsync(ct))referencePhoto=new(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))alternates.Add(new(rd.GetInt32(0),rd.GetString(1),Optional(rd,2)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))materialQuantities.Add(new(rd.GetString(0),rd.GetString(1),rd.GetDecimal(2),rd.GetDecimal(3),rd.GetDecimal(4),rd.GetDecimal(5)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))materialRequirements.Add(new(rd.GetString(0),rd.GetString(1),rd.GetDecimal(2)));
            }
            FreshAlterationJobDetails? alterationDetails=null;
            if(item.HasValue&&rows.Count==1&&rows[0].ProductType==3)
            {
                // The alteration extension is installed after the base production schema.
                // Older catalogue-backed type-3 jobs keep their existing projection.
                await using var detail=new SqlCommand("IF OBJECT_ID(N'dbo.AlterationJobDetails',N'P') IS NOT NULL EXEC dbo.AlterationJobDetails @actor,@version,@item;",conn,tx);
                detail.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
                detail.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
                detail.Parameters.Add("@item",SqlDbType.BigInt).Value=item.Value;
                await using var rd=await detail.ExecuteReaderAsync(ct);
                if(await rd.ReadAsync(ct))
                {
                    var values=System.Text.Json.JsonSerializer.Deserialize<List<AlterationBookedValue>>(rd.GetString(2),new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))??[];
                    alterationDetails=new(Optional(rd,0),Optional(rd,1),values);
                }
            }
            await tx.CommitAsync(ct);
            var line=CanViewCosts(actor)?financials.SingleOrDefault(x=>x.ItemId==item):null;
            var hasMore=rows.Count>100;if(hasMore)rows.RemoveAt(100);
            return new(rows,measures,line is null?null:new(line.Revenue,line.LabourCost,line.MaterialCost,line.NoMaterialConfirmed),hasMore,search,stage,scope,priority,before,referencePhoto,alternates,materialQuantities,materialRequirements,alterationDetails);
        }
        catch(SqlException ex) when(ex.Number==53502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53501){throw new KeyNotFoundException();}
    }
}
