using System.Data;
using System.Text.Json;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Catalogue;

public sealed record CatalogueCategory(int Id, string Name, string NameAr, int DisplayOrder, bool IsActive, byte[] Version);
public sealed record CatalogueCategoryPage(IReadOnlyList<CatalogueCategory> Rows, int? Before);
public sealed record CatalogueMeasurement(int? MeasurementId, string Code, string Name, string NameAr,
    byte InputType, string? Unit, byte MethodPolicy, decimal? MinValue, decimal? MaxValue,
    bool IsRequired, string? ChoicesJson, int DisplayOrder, bool IsActive);
public sealed record CatalogueCategoryForm(int? Id, byte[]? Version, string Name, string NameAr,
    int DisplayOrder, bool IsActive, IReadOnlyList<CatalogueMeasurement> Measurements);
public sealed class CatalogueConflictException : Exception
{
    public CatalogueConflictException(string message) : base(message) { }
}

// Fresh catalogue V2 only. Uses the application connection supplied at composition.
// Not registered or routed until the catalogue cutover is completed.
public sealed class CategoryService
{
    private readonly string connectionString;
    public CategoryService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        this.connectionString = connectionString;
    }

    // Supply reusable masters and category templates from a consistent database snapshot.
    public async Task<CatalogueReferences> ReferencesAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT CategoryId,Name,NameAr,IsActive FROM dbo.Categories ORDER BY DisplayOrder,CategoryId;
            SELECT SizeId,Name,NameAr,DisplayOrder FROM dbo.Sizes WHERE IsActive=1 ORDER BY DisplayOrder,SizeId;
            SELECT ColourId,Name,NameAr,HexCode FROM dbo.Colours WHERE IsActive=1 ORDER BY Name,ColourId;
            -- Reuse one master choice for identical bilingual labels and input type.
            -- Existing category/product mappings retain their original measurement IDs.
            WITH choices AS (
                SELECT MeasurementId,MeasurementCode,Name,NameAr,InputType,
                       ROW_NUMBER() OVER(PARTITION BY TRIM(Name) COLLATE Latin1_General_100_CI_AS,TRIM(NameAr) COLLATE Latin1_General_100_CI_AS,InputType ORDER BY MeasurementId) AS rn
                FROM dbo.Measurements WHERE IsActive=1
            )
            SELECT MeasurementId,MeasurementCode,Name,NameAr,InputType FROM choices WHERE rn=1 ORDER BY Name,MeasurementId;
            SELECT c.CategoryId,m.MeasurementId,m.MeasurementCode,m.Name,m.NameAr,m.InputType,c.Unit,c.MethodPolicy,
                   c.MinValue,c.MaxValue,c.IsRequired,c.ChoicesJson,c.DisplayOrder
            FROM dbo.CategoryMeasurements c JOIN dbo.Measurements m ON m.MeasurementId=c.MeasurementId
            JOIN dbo.Categories cat ON cat.CategoryId=c.CategoryId
            WHERE c.IsActive=1 AND m.IsActive=1 AND cat.IsActive=1
            ORDER BY c.CategoryId,c.DisplayOrder,m.MeasurementId;
            """,conn,tx);
        var categories=new List<CatalogueCategoryChoice>();
        var sizes=new List<CatalogueOption>();
        var colours=new List<CatalogueOption>();
        var measurements=new List<CatalogueMeasurement>();
        var defaults=new Dictionary<int,List<CatalogueMeasurement>>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
        {
            while(await rd.ReadAsync(ct))
                categories.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetBoolean(3)));
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))
                sizes.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),null,rd.GetInt32(3),true));
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))
                colours.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),colours.Count,true));
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))
            {
                byte type=rd.GetByte(4);
                measurements.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),type,
                    type==1?"cm":null,0,null,null,false,type==3?"[]":null,measurements.Count,true));
            }
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))
            {
                int id=rd.GetInt32(0);
                if(!defaults.TryGetValue(id,out var fields))defaults[id]=fields=[];
                fields.Add(new(rd.GetInt32(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetByte(5),
                    rd.IsDBNull(6)?null:rd.GetString(6),rd.GetByte(7),rd.IsDBNull(8)?null:rd.GetDecimal(8),
                    rd.IsDBNull(9)?null:rd.GetDecimal(9),rd.GetBoolean(10),rd.IsDBNull(11)?null:rd.GetString(11),rd.GetInt32(12),true));
            }
        }
        await tx.CommitAsync(ct);
        return new(categories,sizes,colours,measurements,defaults);
    }

    // Master identities are immutable once created. Unit, method and choices belong to the mapping.
    public async Task<int> CreateMeasurementAsync(FreshAuthIdentity actor,string name,string nameAr,byte inputType,CancellationToken ct)
    {
        name=CatalogueSql.Required(name,100);nameAr=CatalogueSql.Required(nameAr,100);
        if(inputType is <1 or >3)throw new ArgumentException("Invalid measurement type.");
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
            // Existing aliases are not rewritten. Reuse an identical active definition.
            await using(var find=new SqlCommand("""
                SELECT TOP(1) MeasurementId FROM dbo.Measurements WITH(UPDLOCK,HOLDLOCK)
                WHERE IsActive=1 AND InputType=@type
                  AND TRIM(Name) COLLATE Latin1_General_100_CI_AS=@name COLLATE Latin1_General_100_CI_AS
                  AND TRIM(NameAr) COLLATE Latin1_General_100_CI_AS=@ar COLLATE Latin1_General_100_CI_AS
                ORDER BY MeasurementId;
                """,conn,tx))
            {
                CatalogueSql.Add(find,"@name",SqlDbType.NVarChar,name,100);
                CatalogueSql.Add(find,"@ar",SqlDbType.NVarChar,nameAr,100);
                CatalogueSql.Add(find,"@type",SqlDbType.TinyInt,inputType);
                if(await find.ExecuteScalarAsync(ct) is int found){await tx.CommitAsync(ct);return found;}
            }
            var field=new CatalogueMeasurement(null,"M-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),name,nameAr,inputType,inputType==1?"cm":null,0,null,null,false,null,0,true);
            var id=await CatalogueSql.ResolveMeasurementAsync(conn,tx,field,ct);
            await CatalogueSql.AuditAsync(conn,tx,actor,id,207,29,"Catalogue.MeasurementCreated",ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627 or 1205)
        {throw new CatalogueConflictException("Measurement changed or is busy. Reload and retry.");}
    }

    public async Task<CatalogueCategoryPage> ListAsync(FreshAuthIdentity actor, string? search, int? before, CancellationToken ct)
    {
        search = search?.Trim() ?? "";
        if (search.Length > 100 || before is <= 0) throw new ArgumentException("Invalid search.");
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CatalogueSql.AuthorizeAsync(conn, tx, actor, ct);
        await using var cmd = new SqlCommand("""
            SELECT TOP(26) CategoryId,Name,NameAr,DisplayOrder,IsActive,RowVersion
            FROM dbo.Categories
            WHERE (@before IS NULL OR CategoryId<@before)
              AND (Name LIKE @search ESCAPE '~' OR NameAr LIKE @search ESCAPE '~')
            ORDER BY CategoryId DESC;
            """, conn, tx);
        CatalogueSql.Add(cmd, "@before", SqlDbType.Int, before);
        CatalogueSql.Add(cmd, "@search", SqlDbType.NVarChar,
            search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%", 201);
        var rows = new List<CatalogueCategory>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct))
                rows.Add(new(reader.GetInt32(0),reader.GetString(1),reader.GetString(2),
                    reader.GetInt32(3),reader.GetBoolean(4),reader.GetFieldValue<byte[]>(5)));
        await tx.CommitAsync(ct);
        return new(rows.Take(25).ToArray(), rows.Count > 25 ? rows[24].Id : null);
    }

    public async Task<CatalogueCategoryForm?> GetAsync(FreshAuthIdentity actor, int id, CancellationToken ct)
    {
        if (id <= 0) throw new ArgumentException("Invalid category.");
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
        await using var cmd = new SqlCommand("""
            SELECT CategoryId,Name,NameAr,DisplayOrder,IsActive,RowVersion
            FROM dbo.Categories WHERE CategoryId=@id;
            SELECT m.MeasurementId,m.MeasurementCode,m.Name,m.NameAr,m.InputType,
                   c.Unit,c.MethodPolicy,c.MinValue,c.MaxValue,c.IsRequired,c.ChoicesJson,c.DisplayOrder,c.IsActive
            FROM dbo.CategoryMeasurements c JOIN dbo.Measurements m ON m.MeasurementId=c.MeasurementId
            WHERE c.CategoryId=@id ORDER BY c.DisplayOrder,m.MeasurementId;
            """,conn,tx);
        CatalogueSql.Add(cmd,"@id",SqlDbType.Int,id);
        CatalogueCategoryForm? result = null;
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (await rd.ReadAsync(ct))
            {
                var category = new CatalogueCategory(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),
                    rd.GetInt32(3),rd.GetBoolean(4),rd.GetFieldValue<byte[]>(5));
                var fields = new List<CatalogueMeasurement>();
                await rd.NextResultAsync(ct);
                while (await rd.ReadAsync(ct))
                    fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),
                        rd.IsDBNull(5)?null:rd.GetString(5),rd.GetByte(6),rd.IsDBNull(7)?null:rd.GetDecimal(7),
                        rd.IsDBNull(8)?null:rd.GetDecimal(8),rd.GetBoolean(9),rd.IsDBNull(10)?null:rd.GetString(10),
                        rd.GetInt32(11),rd.GetBoolean(12)));
                result = new(category.Id,category.Version,category.Name,category.NameAr,category.DisplayOrder,category.IsActive,fields);
            }
        }
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<int> SaveAsync(FreshAuthIdentity actor, CatalogueCategoryForm form, CancellationToken ct)
    {
        var name=CatalogueSql.Required(form.Name,150);
        var nameAr=CatalogueSql.Required(form.NameAr,150);
        if (form.DisplayOrder<0 || form.Id is <=0 ||
            (form.Id.HasValue ? form.Version?.Length!=8 : form.Version is not null) ||
            form.Measurements is null || form.Measurements.Count>200)
            throw new ArgumentException("Invalid category configuration.");
        foreach(var field in form.Measurements) CatalogueSql.Validate(field);
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
            await using var cmd = new SqlCommand(form.Id.HasValue ? """
                UPDATE dbo.Categories SET Name=@name,NameAr=@ar,DisplayOrder=@order,IsActive=@active
                OUTPUT INSERTED.CategoryId WHERE CategoryId=@id AND RowVersion=@version;
                """ : """
                INSERT dbo.Categories(Name,NameAr,DisplayOrder,IsActive)
                OUTPUT INSERTED.CategoryId VALUES(@name,@ar,@order,@active);
                """,conn,tx);
            CatalogueSql.Add(cmd,"@name",SqlDbType.NVarChar,name,150);
            CatalogueSql.Add(cmd,"@ar",SqlDbType.NVarChar,nameAr,150);
            CatalogueSql.Add(cmd,"@order",SqlDbType.Int,form.DisplayOrder);
            CatalogueSql.Add(cmd,"@active",SqlDbType.Bit,form.IsActive);
            if(form.Id.HasValue)
            {
                CatalogueSql.Add(cmd,"@id",SqlDbType.Int,form.Id);
                CatalogueSql.Add(cmd,"@version",SqlDbType.Binary,form.Version,8);
            }
            if(await cmd.ExecuteScalarAsync(ct) is not int id)
                throw new CatalogueConflictException("Category changed or no longer exists. Reload before saving.");
            if(!form.IsActive)
            {
                await using var active = new SqlCommand("SELECT TOP(1) ProductId FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE CategoryId=@id AND IsActive=1 AND ProductType IN(1,2,3);",conn,tx);
                CatalogueSql.Add(active,"@id",SqlDbType.Int,id);
                if(await active.ExecuteScalarAsync(ct) is not null)
                    throw new CatalogueConflictException("Deactivate active products before deactivating the category.");
            }
            // Only defaults are replaced; resolved ProductMeasurements are never touched.
            await using(var clear=new SqlCommand("DELETE FROM dbo.CategoryMeasurements WHERE CategoryId=@id;",conn,tx))
            {
                CatalogueSql.Add(clear,"@id",SqlDbType.Int,id);
                await clear.ExecuteNonQueryAsync(ct);
            }
            var seen=new HashSet<int>();
            foreach(var field in form.Measurements)
            {
                int measurementId=await CatalogueSql.ResolveMeasurementAsync(conn,tx,field,ct);
                if(!seen.Add(measurementId))throw new ArgumentException("Duplicate category measurement.");
                await using var insert=new SqlCommand("""
                    INSERT dbo.CategoryMeasurements(CategoryId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder,IsActive)
                    VALUES(@id,@measurement,@type,@unit,@method,@min,@max,@required,@choices,@order,@active);
                    """,conn,tx);
                CatalogueSql.Add(insert,"@id",SqlDbType.Int,id);
                CatalogueSql.BindMeasurement(insert,measurementId,field);
                await insert.ExecuteNonQueryAsync(ct);
            }
            await CatalogueSql.EnsureUniqueActiveMeasurementsAsync(conn,tx,id,false,ct);
            await CatalogueSql.AuditAsync(conn,tx,actor,id,form.Id.HasValue?(short)110:(short)111,5,form.Id.HasValue?"Category.Update":"Category.Create",ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627)
        {
            throw new CatalogueConflictException("Duplicate category or measurement definition.");
        }
    }
}

internal static class CatalogueSql
{
    internal static async Task AuditAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,int id,short eventType,byte entity,string remarks,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks)
            VALUES(@actor,@event,@entity,@id,@remarks);
            """,conn,tx);
        Add(cmd,"@actor",SqlDbType.Int,actor.UserId);
        Add(cmd,"@event",SqlDbType.SmallInt,eventType);
        Add(cmd,"@entity",SqlDbType.TinyInt,entity);
        Add(cmd,"@id",SqlDbType.BigInt,(long)id);
        Add(cmd,"@remarks",SqlDbType.NVarChar,remarks,100);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static void Add(SqlCommand cmd,string name,SqlDbType type,object? value,int size=0)
    {
        var p=size==0?cmd.Parameters.Add(name,type):cmd.Parameters.Add(name,type,size);
        if(type==SqlDbType.Decimal){p.Precision=9;p.Scale=2;}
        p.Value=value??DBNull.Value;
    }

    internal static string Required(string? value,int max)
    {
        var result=value?.Trim()??"";
        if(result.Length==0||result.Length>max)throw new ArgumentException("Invalid required text.");
        return result;
    }

    internal static async Task AuthorizeAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        if(actor.Role is not (FreshRole.Owner or FreshRole.Admin)||!FreshAuthorization.Can(actor,FreshPermission.ManageCatalog))
            throw new UnauthorizedAccessException();
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        Add(cmd,"@id",SqlDbType.Int,actor.UserId);
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)||!rd.GetBoolean(5)||(!rd.IsDBNull(6)&&rd.GetDateTime(6)>DateTime.UtcNow)||
            new FreshAuthIdentity(actor.UserId,rd.GetString(0),(FreshRole)rd.GetByte(1),(FreshPermission)rd.GetInt64(2),
                (FreshPermission)rd.GetInt64(3),rd.GetInt32(4))!=actor)
            throw new UnauthorizedAccessException();
    }

    internal static void Validate(CatalogueMeasurement f)
    {
        if(f.MeasurementId is <=0||f.InputType is <1 or >3||f.DisplayOrder<0||f.MethodPolicy>3)
            throw new ArgumentException("Invalid measurement.");
        if(!f.MeasurementId.HasValue)
        {
            Required(f.Code,40);Required(f.Name,100);Required(f.NameAr,100);
            if(f.Code.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-'))
                throw new ArgumentException("Invalid measurement code.");
        }
        if(f.InputType==1)
        {
            Required(f.Unit,10);
            if(f.ChoicesJson is not null||f.MinValue is <0 or >9999999.99m||f.MaxValue is <0 or >9999999.99m||
                (f.MinValue.HasValue&&f.MaxValue.HasValue&&f.MinValue>f.MaxValue)||
                (f.MinValue.HasValue&&decimal.Round(f.MinValue.Value,2)!=f.MinValue)||
                (f.MaxValue.HasValue&&decimal.Round(f.MaxValue.Value,2)!=f.MaxValue))
                throw new ArgumentException("Invalid numeric measurement.");
            return;
        }
        if(f.Unit is not null||f.MethodPolicy!=0||f.MinValue.HasValue||f.MaxValue.HasValue)
            throw new ArgumentException("Invalid nonnumeric measurement.");
        if(f.InputType==2)
        {
            if(f.ChoicesJson is not null)throw new ArgumentException("Text measurements cannot contain choices.");
            return;
        }
        if(string.IsNullOrWhiteSpace(f.ChoicesJson)||f.ChoicesJson.Length>20000)throw new ArgumentException("Selection choices required.");
        try
        {
            using var doc=JsonDocument.Parse(f.ChoicesJson);
            if(doc.RootElement.ValueKind!=JsonValueKind.Array||doc.RootElement.GetArrayLength() is <1 or >100)
                throw new ArgumentException("Invalid selection choices.");
            var codes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var choice in doc.RootElement.EnumerateArray())
            {
                if(choice.ValueKind!=JsonValueKind.Object||!choice.TryGetProperty("code",out var c)||
                    !choice.TryGetProperty("name",out var n)||!choice.TryGetProperty("nameAr",out var a)||
                    c.ValueKind!=JsonValueKind.String||n.ValueKind!=JsonValueKind.String||a.ValueKind!=JsonValueKind.String||
                    !codes.Add(Required(c.GetString(),40)))
                    throw new ArgumentException("Invalid or duplicate choice.");
                Required(n.GetString(),100);Required(a.GetString(),100);
            }
        }
        catch(JsonException){throw new ArgumentException("Invalid selection JSON.");}
    }

    internal static async Task<int> ResolveMeasurementAsync(SqlConnection conn,SqlTransaction tx,CatalogueMeasurement f,CancellationToken ct)
    {
        if(f.MeasurementId is int id)
        {
            await using var existing=new SqlCommand("SELECT MeasurementId FROM dbo.Measurements WITH(HOLDLOCK) WHERE MeasurementId=@id AND InputType=@type AND (IsActive=1 OR @active=0);",conn,tx);
            Add(existing,"@id",SqlDbType.Int,id);Add(existing,"@type",SqlDbType.TinyInt,f.InputType);
            Add(existing,"@active",SqlDbType.Bit,f.IsActive);
            if(await existing.ExecuteScalarAsync(ct) is int found)return found;
            throw new ArgumentException("Measurement unavailable or incompatible.");
        }
        // New entries with identical bilingual labels and type reuse an active master.
        // Never remap a supplied historical ID or silently reuse a code for a different definition.
        var code=Required(f.Code,40).ToUpperInvariant();
        var name=Required(f.Name,100);
        var nameAr=Required(f.NameAr,100);
        await using(var match=new SqlCommand("""
            SELECT TOP(1) MeasurementId,IsActive,
                CONVERT(bit,CASE WHEN TRIM(Name) COLLATE Latin1_General_100_CI_AS=@name COLLATE Latin1_General_100_CI_AS
                    AND TRIM(NameAr) COLLATE Latin1_General_100_CI_AS=@ar COLLATE Latin1_General_100_CI_AS AND InputType=@type THEN 1 ELSE 0 END)
            FROM dbo.Measurements WITH(UPDLOCK,HOLDLOCK)
            WHERE MeasurementCode=@code OR (IsActive=1 AND InputType=@type
                  AND TRIM(Name) COLLATE Latin1_General_100_CI_AS=@name COLLATE Latin1_General_100_CI_AS
                  AND TRIM(NameAr) COLLATE Latin1_General_100_CI_AS=@ar COLLATE Latin1_General_100_CI_AS)
            ORDER BY CASE WHEN MeasurementCode=@code THEN 0 ELSE 1 END,MeasurementId;
            """,conn,tx))
        {
            Add(match,"@code",SqlDbType.VarChar,code,40);
            Add(match,"@name",SqlDbType.NVarChar,name,100);
            Add(match,"@ar",SqlDbType.NVarChar,nameAr,100);
            Add(match,"@type",SqlDbType.TinyInt,f.InputType);
            await using var rd=await match.ExecuteReaderAsync(ct);
            if(await rd.ReadAsync(ct))
            {
                if(!rd.GetBoolean(1)||!rd.GetBoolean(2))throw new CatalogueConflictException("Measurement code already exists or is inactive. Select an existing measurement or use a different code.");
                return rd.GetInt32(0);
            }
        }
        await using var insert=new SqlCommand("""
            INSERT dbo.Measurements(MeasurementCode,Name,NameAr,InputType)
            OUTPUT INSERTED.MeasurementId VALUES(@code,@name,@ar,@type);
            """,conn,tx);
        Add(insert,"@code",SqlDbType.VarChar,code,40);
        Add(insert,"@name",SqlDbType.NVarChar,name,100);
        Add(insert,"@ar",SqlDbType.NVarChar,nameAr,100);
        Add(insert,"@type",SqlDbType.TinyInt,f.InputType);
        return (int)(await insert.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Measurement insert failed."));
    }

    // Validate stored identities, not labels supplied by the browser. Historical IDs remain intact.
    internal static async Task EnsureUniqueActiveMeasurementsAsync(SqlConnection conn,SqlTransaction tx,int id,bool product,CancellationToken ct)
    {
        var table=product?"ProductMeasurements":"CategoryMeasurements";
        var key=product?"ProductId":"CategoryId";
        await using var cmd=new SqlCommand($"""
            SELECT TOP(1) 1
            FROM dbo.{table} AS mapping JOIN dbo.Measurements AS m ON m.MeasurementId=mapping.MeasurementId
            WHERE mapping.{key}=@id AND mapping.IsActive=1 AND m.IsActive=1
            GROUP BY TRIM(m.Name) COLLATE Latin1_General_100_CI_AS,
                     TRIM(m.NameAr) COLLATE Latin1_General_100_CI_AS,m.InputType
            HAVING COUNT(*)>1;
            """,conn,tx);
        Add(cmd,"@id",SqlDbType.Int,id);
        if(await cmd.ExecuteScalarAsync(ct) is not null)
            throw new ArgumentException("Duplicate equivalent measurements. Keep one active field in this configuration.");
    }

    internal static void BindMeasurement(SqlCommand cmd,int id,CatalogueMeasurement f)
    {
        Add(cmd,"@measurement",SqlDbType.Int,id);
        Add(cmd,"@type",SqlDbType.TinyInt,f.InputType);
        Add(cmd,"@unit",SqlDbType.VarChar,f.Unit?.Trim(),10);
        Add(cmd,"@method",SqlDbType.TinyInt,f.MethodPolicy);
        Add(cmd,"@min",SqlDbType.Decimal,f.MinValue);
        Add(cmd,"@max",SqlDbType.Decimal,f.MaxValue);
        Add(cmd,"@required",SqlDbType.Bit,f.IsRequired);
        Add(cmd,"@choices",SqlDbType.NVarChar,f.ChoicesJson,-1);
        Add(cmd,"@order",SqlDbType.Int,f.DisplayOrder);
        Add(cmd,"@active",SqlDbType.Bit,f.IsActive);
    }
}
