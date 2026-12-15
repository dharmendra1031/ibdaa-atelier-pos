using System.Data;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public class FreshCustomerForm
{
    [Required,StringLength(120)] public string Name {get;set;}="";
    [StringLength(120)] public string? NameAr {get;set;}
    [Required,StringLength(40)] public string Mobile {get;set;}="";
    [StringLength(40)] public string? AlternateMobile {get;set;}
    [StringLength(100)] public string? Area {get;set;}
    [StringLength(20)] public string? Block {get;set;}
    [StringLength(100)] public string? Street {get;set;}
    [StringLength(40)] public string? House {get;set;}
    [StringLength(40)] public string? Apartment {get;set;}
    [StringLength(250)] public string? AddressNotes {get;set;}
    [StringLength(500)] public string? Notes {get;set;}
    [Required,StringLength(2)] public string CountryCode {get;set;}="KW";
    [StringLength(100)] public string? City {get;set;}
    [StringLength(100)] public string? District {get;set;}
    [StringLength(20)] public string? PostalCode {get;set;}
    [StringLength(20)] public string? AdditionalNumber {get;set;}
    [StringLength(20)] public string? ShortAddress {get;set;}
    [StringLength(64)] public string? NationalId {get;set;}
}
public sealed class FreshCustomerEditForm : FreshCustomerForm
{
    [Range(1,long.MaxValue)] public long CustomerId {get;set;}
    [Required,StringLength(24)] public string Version {get;set;}="";
    // Presentation only; UpdateAsync uses the locked database row, never this value.
    public string OriginalCountryCode {get;set;}="";
}
public sealed class FreshCustomerConflictException : Exception { }
public sealed record FreshKuwaitAddress(string? Area,string? Block,string? Street,string? House);
public sealed record FreshCustomerRow(long Id,string Name,string? NameAr,string Mobile,string CountryCode,FreshKuwaitAddress? KuwaitAddress=null);
public sealed record FreshCustomerPage(string Search,IReadOnlyList<FreshCustomerRow> Rows,long? NextBefore);
public sealed class FreshCustomerDuplicateException : Exception { }
public sealed class FreshCustomerService
{
    private readonly string cs;
    private readonly FreshNationalIdProtector nationalIds;
    public FreshCustomerService(string connectionString,FreshNationalIdProtector nationalIds)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
        this.nationalIds=nationalIds;
    }
    public static bool CanRead(FreshAuthIdentity a) =>
        (a.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier) &&
        FreshAuthorization.Can(a,FreshPermission.ViewCustomerContact);
    public static bool CanCreate(FreshAuthIdentity a) => CanRead(a) &&
        (a.Role==FreshRole.Owner || FreshAuthorization.Can(a,FreshPermission.CreateOrder));
    // A shared lock on the actor is held through the operation, preventing permission revocation races.
    private static async Task Check(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,bool write,CancellationToken ct)
    {
        if(!(write?CanCreate(actor):CanRead(actor))) throw new UnauthorizedAccessException();
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=actor.UserId;
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct) || !r.GetBoolean(5) || (!r.IsDBNull(6)&&r.GetDateTime(6)>DateTime.UtcNow) ||
            new FreshAuthIdentity(actor.UserId,r.GetString(0),(FreshRole)r.GetByte(1),
                (FreshPermission)r.GetInt64(2),(FreshPermission)r.GetInt64(3),r.GetInt32(4))!=actor)
            throw new UnauthorizedAccessException();
    }
    public static string NormalizeMobile(string country,string input)=>FreshGccCustomerPolicy.NormalizeMobile(country,input);
    private static string? Clean(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    private static void Param(SqlCommand cmd,string name,SqlDbType type,int size,string? value) =>
        cmd.Parameters.Add(name,type,size).Value=(object?)value??DBNull.Value;
    public async Task<FreshCustomerPage> SearchAsync(FreshAuthIdentity actor,string? search,long? before,CancellationToken ct,string? countryCode=null,bool includeKuwaitAddress=false,long? customerId=null)
    {
        search=search?.Trim()??"";
        if(search.Length>100 || before is <=0 || customerId is <=0 || (countryCode is not null&&!FreshGccCustomerPolicy.Countries.Contains(countryCode))) throw new ArgumentException("Invalid search.");
        var phones=new string?[6];
        for(var n=0;n<phones.Length;n++)
            try{phones[n]=NormalizeMobile(FreshGccCustomerPolicy.Countries[n],search);}catch(ArgumentException){}
        var pattern=search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        // Partial local phone search is intentionally limited to 4–7 digits; full numbers still use exact normalization.
        var part=new string(FreshGccCustomerPolicy.Digits(search).Where(c=>c is not (' ' or '-' or '(' or ')')).ToArray());
        var mobilePart=part.Length is >=4 and <=7 && part.All(c=>c is >= '0' and <= '9')?"%"+part+"%":null;
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,false,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) c.CustomerId,c.Name,c.NameAr,c.Mobile,k.CountryCode,
              CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.area') END,
              CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.block') END,
              CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.street') END,
              CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN COALESCE(JSON_VALUE(c.AddressJson,'$.plotHouse'),JSON_VALUE(c.AddressJson,'$.house')) END
            FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId
            WHERE DATALENGTH(c.Mobile)>0 AND (@before IS NULL OR c.CustomerId<@before)
              AND (@customerId IS NULL OR c.CustomerId=@customerId)
              AND (@countryCode IS NULL OR k.CountryCode=@countryCode)
              AND (@search=N'' OR c.Mobile IN (@phone0,@phone1,@phone2,@phone3,@phone4,@phone5) OR c.Name LIKE @pattern ESCAPE '~' OR c.NameAr LIKE @pattern ESCAPE '~' OR (@mobilePart IS NOT NULL AND c.Mobile LIKE @mobilePart))
            ORDER BY c.CustomerId DESC;
            """,conn,tx);
        cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
        cmd.Parameters.Add("@customerId",SqlDbType.BigInt).Value=(object?)customerId??DBNull.Value;
        Param(cmd,"@search",SqlDbType.NVarChar,100,search);
        Param(cmd,"@countryCode",SqlDbType.Char,2,countryCode);
        cmd.Parameters.Add("@includeKuwaitAddress",SqlDbType.Bit).Value=includeKuwaitAddress;
        for(var n=0;n<phones.Length;n++) Param(cmd,"@phone"+n,SqlDbType.VarChar,16,phones[n]);
        Param(cmd,"@pattern",SqlDbType.NVarChar,201,pattern);
        Param(cmd,"@mobilePart",SqlDbType.VarChar,16,mobilePart);
        var rows=new List<FreshCustomerRow>();
        await using(var r=await cmd.ExecuteReaderAsync(ct))
            while(await r.ReadAsync(ct))
            {
                string? Part(int i)=>r.IsDBNull(i)?null:r.GetString(i);
                var address=includeKuwaitAddress&&r.GetString(4)=="KW"&&!Enumerable.Range(5,4).All(r.IsDBNull)
                    ?new FreshKuwaitAddress(Part(5),Part(6),Part(7),Part(8)):null;
                rows.Add(new(r.GetInt64(0),r.GetString(1),Part(2),r.GetString(3),r.GetString(4),address));
            }
        await tx.CommitAsync(ct);
        var page=rows.Take(25).ToList();
        return new(search,page,rows.Count>25?page[^1].Id:null);
    }
    public async Task<long> CreateAsync(FreshAuthIdentity actor,FreshCustomerForm f,CancellationToken ct)
    {
        Validator.ValidateObject(f,new ValidationContext(f),true);
        var name=Clean(f.Name)??throw new ArgumentException("Name is required.");
        var mobile=NormalizeMobile(f.CountryCode,f.Mobile);
        var alt=Clean(f.AlternateMobile) is string a?NormalizeMobile(f.CountryCode,a):null;
        if(alt==mobile) throw new ArgumentException("Alternate number must differ.");
        var address=FreshGccCustomerPolicy.Address(f);
        byte[]? protectedId=null;
        if(f.CountryCode=="OM")
        {
            if(string.IsNullOrWhiteSpace(f.NationalId)) throw new ArgumentException("Oman National ID is required.");
            protectedId=nationalIds.Protect(f.NationalId);
        }
        else if(!string.IsNullOrWhiteSpace(f.NationalId)) throw new ArgumentException("National ID is only collected for Oman.");
        var json=address.Values.All(x=>x is null)?null:JsonSerializer.Serialize(address);
        if(json?.Length>4000) throw new ArgumentException("Address too long.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,true,ct);
        try
        {
            await using var cmd=new SqlCommand("""
                DECLARE @country tinyint=(SELECT CountryId FROM dbo.Countries WITH(HOLDLOCK) WHERE CountryCode=@countryCode AND IsActive=1);
                IF @country IS NULL THROW 52200,'Selected country unavailable',1;
                INSERT dbo.Customers(Name,NameAr,Mobile,AlternateMobile,CountryId,AddressJson,Notes,ProtectedNationalId)
                OUTPUT INSERTED.CustomerId
                VALUES(@name,@nameAr,@mobile,@alternate,@country,@address,@notes,@protectedId);
                """,conn,tx);
            Param(cmd,"@countryCode",SqlDbType.Char,2,f.CountryCode);
            cmd.Parameters.Add("@protectedId",SqlDbType.VarBinary,512).Value=(object?)protectedId??DBNull.Value;
            Param(cmd,"@name",SqlDbType.NVarChar,120,name);
            Param(cmd,"@nameAr",SqlDbType.NVarChar,120,Clean(f.NameAr));
            Param(cmd,"@mobile",SqlDbType.VarChar,16,mobile);
            Param(cmd,"@alternate",SqlDbType.VarChar,16,alt);
            Param(cmd,"@address",SqlDbType.NVarChar,4000,json);
            Param(cmd,"@notes",SqlDbType.NVarChar,500,Clean(f.Notes));
            var id=(long)(await cmd.ExecuteScalarAsync(ct))!;
            await using var audit=new SqlCommand("""
                INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks)
                VALUES(@actor,108,3,@id,N'Customer.Create');
                """,conn,tx);
            audit.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            audit.Parameters.Add("@id",SqlDbType.BigInt).Value=id;
            await audit.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627) {throw new FreshCustomerDuplicateException();}
        catch(SqlException ex) when(ex.Number==52200) {throw new ArgumentException("Selected country is unavailable.");}
    }

    // Existing National ID is never read or redisplayed; country transitions update it only when necessary.
    private sealed record Editable(FreshCustomerEditForm Form, string? AddressJson);
    private static async Task<Editable?> ReadEditable(SqlConnection conn,SqlTransaction tx,long id,bool locking,CancellationToken ct)
    {
        var hint=locking?"WITH(UPDLOCK,HOLDLOCK)":"";
        await using var cmd=new SqlCommand($"""
            SELECT c.CustomerId,c.Name,c.NameAr,c.Mobile,c.AlternateMobile,c.AddressJson,c.Notes,c.RowVersion,k.CountryCode
            FROM dbo.Customers c {hint} JOIN dbo.Countries k ON k.CountryId=c.CountryId
            WHERE c.CustomerId=@id AND k.IsActive=1 AND DATALENGTH(c.Mobile)>0;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.BigInt).Value=id;
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)) return null;
        string? Get(int n)=>rd.IsDBNull(n)?null:rd.GetString(n);
        var json=Get(5);
        var address=json is null?new System.Text.Json.Nodes.JsonObject():
            System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject
                ??throw new InvalidOperationException("Invalid existing address.");
        string? Part(string key)=>address[key] is System.Text.Json.Nodes.JsonValue j && j.TryGetValue<string>(out var value)?value:null;
        return new(new FreshCustomerEditForm{
            CustomerId=rd.GetInt64(0),Name=rd.GetString(1),NameAr=Get(2),Mobile=rd.GetString(3),
            AlternateMobile=Get(4),Notes=Get(6),Version=Convert.ToBase64String((byte[])rd.GetValue(7)),
            CountryCode=rd.GetString(8),OriginalCountryCode=rd.GetString(8),Area=Part("area"),Block=Part("block"),Street=Part("street"),
            House=rd.GetString(8)=="KW"?Part("plotHouse")??Part("house"):Part("buildingNumber"),
            Apartment=Part("apartmentNumber")??Part("apartment"),AddressNotes=Part("deliveryNotes")??Part("notes"),
            City=Part("city"),District=Part("district"),PostalCode=Part("postalCode"),
            AdditionalNumber=Part("additionalNumber"),ShortAddress=Part("shortAddress")
        },json);
    }
    public async Task<FreshCustomerEditForm?> GetEditAsync(FreshAuthIdentity actor,long id,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,true,ct);
        var existing=await ReadEditable(conn,tx,id,false,ct);
        await tx.CommitAsync(ct);
        return existing?.Form;
    }
    public async Task<bool> UpdateAsync(FreshAuthIdentity actor,FreshCustomerEditForm f,CancellationToken ct)
    {
        Validator.ValidateObject(f,new ValidationContext(f),true);
        byte[] version;
        try{version=Convert.FromBase64String(f.Version);}catch(FormatException){throw new ArgumentException("Invalid customer version.");}
        if(version.Length!=8) throw new ArgumentException("Invalid customer version.");
        var name=Clean(f.Name)??throw new ArgumentException("Name is required.");
        var mobile=NormalizeMobile(f.CountryCode,f.Mobile);
        var alt=Clean(f.AlternateMobile) is string a?NormalizeMobile(f.CountryCode,a):null;
        if(alt==mobile) throw new ArgumentException("Alternate number must differ.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,true,ct);
        var existing=await ReadEditable(conn,tx,f.CustomerId,true,ct);
        if(existing is null) return false;
        if(!version.SequenceEqual(Convert.FromBase64String(existing.Form.Version))) throw new FreshCustomerConflictException();
        var countryChanged=existing.Form.CountryCode!=f.CountryCode;
        if (countryChanged && (existing.Form.CountryCode=="OM" || f.CountryCode=="OM") && !nationalIds.IsConfigured)
            throw new ArgumentException("National ID changes are unavailable until the existing encryption key is restored.");
        byte[]? protectedId=null;
        if(countryChanged && f.CountryCode=="OM")
        {
            if(string.IsNullOrWhiteSpace(f.NationalId)) throw new ArgumentException("Oman National ID is required.");
            protectedId=nationalIds.Protect(f.NationalId);
        }
        else if(!string.IsNullOrWhiteSpace(f.NationalId))
            throw new ArgumentException("National ID cannot be changed here; it is collected only when moving to Oman.");
        // Preserve unknown fields within the same country; discard old-country address keys on transition.
        var address=countryChanged||existing.AddressJson is null?new System.Text.Json.Nodes.JsonObject():
            (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(existing.AddressJson)!;
        var parts=FreshGccCustomerPolicy.Address(f);
        address.Remove("apartment"); address.Remove("notes");
        if(f.CountryCode=="KW") address.Remove("house");
        foreach(var part in parts)
        {
            if(part.Value is null) address.Remove(part.Key);
            else address[part.Key]=part.Value;
        }
        var json=address.Count==0?null:address.ToJsonString();
        if(json?.Length>4000) throw new ArgumentException("Address too long.");
        var changed=new List<string>();
        void Changed(string field,string? old,string? next){if(old!=next) changed.Add(field);}
        Changed("Country",existing.Form.CountryCode,f.CountryCode);
        if(countryChanged&&(existing.Form.CountryCode=="OM"||f.CountryCode=="OM"))changed.Add("ProtectedNationalId");
        Changed("Name",existing.Form.Name,name);
        Changed("NameAr",existing.Form.NameAr,Clean(f.NameAr));
        Changed("Mobile",existing.Form.Mobile,mobile);
        Changed("AlternateMobile",existing.Form.AlternateMobile,alt);
        Changed("Notes",existing.Form.Notes,Clean(f.Notes));
        if(!System.Text.Json.Nodes.JsonNode.DeepEquals(
            existing.AddressJson is null?new System.Text.Json.Nodes.JsonObject():System.Text.Json.Nodes.JsonNode.Parse(existing.AddressJson),
            json is null?new System.Text.Json.Nodes.JsonObject():System.Text.Json.Nodes.JsonNode.Parse(json))) changed.Add("Address");
        if(changed.Count==0){await tx.CommitAsync(ct);return true;}
        try
        {
            // Use a separate fixed statement only on transition, so same-country edits never touch protected ID.
            var sql=countryChanged?"""
                DECLARE @country tinyint=(SELECT CountryId FROM dbo.Countries WITH(HOLDLOCK) WHERE CountryCode=@countryCode AND IsActive=1);
                IF @country IS NULL THROW 52200,'Selected country unavailable',1;
                UPDATE dbo.Customers SET Name=@name,NameAr=@nameAr,Mobile=@mobile,
                    AlternateMobile=@alternate,AddressJson=@address,Notes=@notes,CountryId=@country,ProtectedNationalId=@protectedId
                WHERE CustomerId=@id AND RowVersion=@version;
                """:"""
                UPDATE dbo.Customers SET Name=@name,NameAr=@nameAr,Mobile=@mobile,
                    AlternateMobile=@alternate,AddressJson=@address,Notes=@notes
                WHERE CustomerId=@id AND RowVersion=@version;
                """;
            await using var cmd=new SqlCommand(sql,conn,tx);
            if(countryChanged)
            {
                Param(cmd,"@countryCode",SqlDbType.Char,2,f.CountryCode);
                cmd.Parameters.Add("@protectedId",SqlDbType.VarBinary,512).Value=(object?)protectedId??DBNull.Value;
            }
            cmd.Parameters.Add("@id",SqlDbType.BigInt).Value=f.CustomerId;
            cmd.Parameters.Add("@version",SqlDbType.Timestamp,8).Value=version;
            Param(cmd,"@name",SqlDbType.NVarChar,120,name);
            Param(cmd,"@nameAr",SqlDbType.NVarChar,120,Clean(f.NameAr));
            Param(cmd,"@mobile",SqlDbType.VarChar,16,mobile);
            Param(cmd,"@alternate",SqlDbType.VarChar,16,alt);
            Param(cmd,"@address",SqlDbType.NVarChar,4000,json);
            Param(cmd,"@notes",SqlDbType.NVarChar,500,Clean(f.Notes));
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new FreshCustomerConflictException();
            await using var audit=new SqlCommand("""
                INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
                VALUES(@actor,109,3,@id,N'Customer.Update',@changes);
                """,conn,tx);
            audit.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            audit.Parameters.Add("@id",SqlDbType.BigInt).Value=f.CustomerId;
            // Field names only; avoid copying contact/address data to an audit log.
            Param(audit,"@changes",SqlDbType.NVarChar,4000,JsonSerializer.Serialize(new {Fields=changed}));
            await audit.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627) {throw new FreshCustomerDuplicateException();}
        catch(SqlException ex) when(ex.Number==52200) {throw new ArgumentException("Selected country is unavailable.");}
    }

    public static bool CanHistory(FreshAuthIdentity a)=>CanRead(a)&&FreshAuthorization.Can(a,FreshPermission.ViewAllOrders);
    private static async Task CheckHistory(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanHistory(actor)) throw new UnauthorizedAccessException();
        await Check(conn,tx,actor,false,ct);
    }
    private static void Id(SqlCommand cmd,string name,long? value)=>cmd.Parameters.Add(name,SqlDbType.BigInt).Value=(object?)value??DBNull.Value;
    private static FreshHistoryOrder HistoryOrder(SqlDataReader r)=>new(r.GetInt64(0),r.GetString(1),r.GetByte(2),r.GetByte(3),r.GetDateTime(4),DateOnly.FromDateTime(r.GetDateTime(5)));
    private static FreshHistoryItem HistoryItem(SqlDataReader r)=>new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.GetByte(6));
    public async Task<FreshHistoryPage?> HistoryAsync(FreshAuthIdentity actor,long customerId,long? before,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CheckHistory(conn,tx,actor,ct);
        string? name;
        await using(var customer=new SqlCommand("SELECT Name FROM dbo.Customers WHERE CustomerId=@id AND DATALENGTH(Mobile)>0",conn,tx))
        {
            Id(customer,"@id",customerId);
            name=(string?)await customer.ExecuteScalarAsync(ct);
        }
        if(name is null)return null;
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) OrderId,InvoiceNumber,SalesChannel,OrderStatus,CreatedAtUtc,DeliveryDate
            FROM dbo.Orders WHERE CustomerId=@id AND (@before IS NULL OR OrderId<@before)
            ORDER BY OrderId DESC;
            """,conn,tx);
        Id(cmd,"@id",customerId); Id(cmd,"@before",before);
        var rows=new List<FreshHistoryOrder>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))rows.Add(HistoryOrder(rd));
        await tx.CommitAsync(ct);
        var page=rows.Take(25).ToList();
        return new(customerId,name,page,rows.Count>25?page[^1].Id:null);
    }
    public async Task<FreshHistoryOrderPage?> HistoryOrderAsync(FreshAuthIdentity actor,long customerId,long orderId,long? after,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CheckHistory(conn,tx,actor,ct);
        FreshHistoryOrder order;
        await using(var cmd=new SqlCommand("""
            SELECT OrderId,InvoiceNumber,SalesChannel,OrderStatus,CreatedAtUtc,DeliveryDate
            FROM dbo.Orders WHERE CustomerId=@id AND OrderId=@order AND EXISTS(SELECT 1 FROM dbo.Customers c WHERE c.CustomerId=@id AND DATALENGTH(c.Mobile)>0);
            """,conn,tx))
        {
            Id(cmd,"@id",customerId);Id(cmd,"@order",orderId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            order=HistoryOrder(rd);
        }
        await using var items=new SqlCommand("""
            SELECT TOP(51) OrderItemId,ProductName,ProductNameAr,Quantity,SizeName,ColorName,ProductionStatus
            FROM dbo.OrderItems WHERE OrderId=@order AND (@after IS NULL OR OrderItemId>@after)
            ORDER BY OrderItemId;
            """,conn,tx);
        Id(items,"@order",orderId);Id(items,"@after",after);
        var rows=new List<FreshHistoryItem>();
        await using(var rd=await items.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))rows.Add(HistoryItem(rd));
        await tx.CommitAsync(ct);
        var page=rows.Take(50).ToList();
        return new(customerId,order,page,rows.Count>50?page[^1].Id:null);
    }
    public async Task<FreshHistoryMeasurementPage?> HistoryMeasurementsAsync(FreshAuthIdentity actor,long customerId,long orderId,long itemId,int? after,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CheckHistory(conn,tx,actor,ct);
        FreshHistoryItem item;
        await using(var cmd=new SqlCommand("""
            SELECT i.OrderItemId,i.ProductName,i.ProductNameAr,i.Quantity,i.SizeName,i.ColorName,i.ProductionStatus
            FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
            WHERE o.CustomerId=@customer AND o.OrderId=@order AND i.OrderItemId=@item AND EXISTS(SELECT 1 FROM dbo.Customers c WHERE c.CustomerId=@customer AND DATALENGTH(c.Mobile)>0);
            """,conn,tx))
        {
            Id(cmd,"@customer",customerId);Id(cmd,"@order",orderId);Id(cmd,"@item",itemId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            item=HistoryItem(rd);
        }
        await using var measures=new SqlCommand("""
            SELECT TOP(51) MeasurementId,MeasurementName,MeasurementNameAr,Unit,EntryUnit,MeasurementMethod,NumericValue,TextValue
            FROM dbo.OrderItemMeasurements WHERE OrderItemId=@item AND (@after IS NULL OR MeasurementId>@after)
            ORDER BY MeasurementId;
            """,conn,tx);
        Id(measures,"@item",itemId);
        measures.Parameters.Add("@after",SqlDbType.Int).Value=(object?)after??DBNull.Value;
        var rows=new List<(int Id,FreshHistoryMeasurement Value)>();
        await using(var rd=await measures.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))
                rows.Add((rd.GetInt32(0),new(rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),
                    rd.IsDBNull(4)?null:rd.GetString(4),rd.IsDBNull(5)?null:rd.GetByte(5),
                    rd.IsDBNull(6)?null:rd.GetDecimal(6),rd.IsDBNull(7)?null:rd.GetString(7))));
        await tx.CommitAsync(ct);
        return new(customerId,orderId,item,rows.Take(50).Select(x=>x.Value).ToList(),rows.Count>50?rows[49].Id:null);
    }
}
