SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53100,'Development only',1;
GO
IF OBJECT_ID(N'dbo.Materials',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.Materials(
   MaterialId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Materials PRIMARY KEY,
   MaterialCode varchar(30) NOT NULL CONSTRAINT UQ_Materials_Code UNIQUE,
   Name nvarchar(150) NOT NULL,NameAr nvarchar(150) NULL,
   MaterialType tinyint NOT NULL CONSTRAINT CK_Materials_Type CHECK(MaterialType IN(1,2)),
   StockUnit tinyint NOT NULL CONSTRAINT CK_Materials_Unit CHECK(StockUnit IN(1,2,3)),
   Colour nvarchar(100) NULL,ColourAr nvarchar(100) NULL,Specifications nvarchar(500) NULL,
   LowStockThreshold decimal(18,3) NOT NULL CONSTRAINT DF_Materials_Threshold DEFAULT(0),
   IsActive bit NOT NULL CONSTRAINT DF_Materials_Active DEFAULT(1),
   CreatedAtUtc datetime2(0) NOT NULL CONSTRAINT DF_Materials_Created DEFAULT(SYSUTCDATETIME()),
   RowVersion rowversion NOT NULL,
   CONSTRAINT CK_Materials_Threshold CHECK(LowStockThreshold>=0 AND (StockUnit=1 OR LowStockThreshold=FLOOR(LowStockThreshold))),
   CONSTRAINT CK_Materials_FabricUnit CHECK(MaterialType<>1 OR StockUnit=1),
   CONSTRAINT CK_Materials_Name CHECK(LEN(LTRIM(RTRIM(Name)))>0)
 );
END;
IF OBJECT_ID(N'dbo.MaterialSuppliers',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.MaterialSuppliers(
   SupplierId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MaterialSuppliers PRIMARY KEY,
   SupplierCode varchar(30) NOT NULL CONSTRAINT UQ_MaterialSuppliers_Code UNIQUE,
   Name nvarchar(150) NOT NULL,NameAr nvarchar(150) NULL,
   CountryCode char(2) NOT NULL CONSTRAINT CK_MaterialSuppliers_Country CHECK(CountryCode IN('MA','KW','SA')),
   PartyType tinyint NOT NULL CONSTRAINT CK_MaterialSuppliers_Type CHECK(PartyType IN(1,2,3)),
   ContactName nvarchar(120) NULL,Phone nvarchar(40) NULL,Email nvarchar(150) NULL,Address nvarchar(500) NULL,
   IsActive bit NOT NULL CONSTRAINT DF_MaterialSuppliers_Active DEFAULT(1),
   CreatedAtUtc datetime2(0) NOT NULL CONSTRAINT DF_MaterialSuppliers_Created DEFAULT(SYSUTCDATETIME()),
   RowVersion rowversion NOT NULL,
   CONSTRAINT CK_MaterialSuppliers_Name CHECK(LEN(LTRIM(RTRIM(Name)))>0)
 );
END;
GO
-- No direct grants; authenticated actor validated in every master operation.
-- No financial data, stock balance or purchasing logic in identity masters.
CREATE OR ALTER PROCEDURE dbo.FreshMaterialMaster
 @actor int,@version int,@operation tinyint=0,@id int=NULL,@expected varbinary(8)=NULL,
 @code varchar(30)=NULL,@name nvarchar(150)=NULL,@nameAr nvarchar(150)=NULL,
 @type tinyint=NULL,@unit tinyint=NULL,@colour nvarchar(100)=NULL,@colourAr nvarchar(100)=NULL,
 @spec nvarchar(500)=NULL,@threshold decimal(18,3)=NULL,@active bit=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR @operation IS NULL OR @operation NOT IN(0,1,2) THROW 53101,'Invalid material operation',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53102,'Owner catalogue permission required',1;
 IF @operation=0
 BEGIN
  SELECT MaterialId,MaterialCode,Name,NameAr,MaterialType,StockUnit,Colour,ColourAr,Specifications,LowStockThreshold,IsActive,CONVERT(binary(8),RowVersion) FROM dbo.Materials ORDER BY MaterialCode;
  RETURN;
 END;
 IF @code IS NULL OR LEN(@code) NOT BETWEEN 1 AND 30 OR @code COLLATE Latin1_General_100_BIN2 LIKE '%[^A-Z0-9_-]%' OR @name IS NULL OR LEN(LTRIM(RTRIM(@name)))=0 OR @type IS NULL OR @type NOT IN(1,2) OR @unit IS NULL OR @unit NOT IN(1,2,3) OR (@type=1 AND @unit<>1) OR @threshold IS NULL OR @threshold<0 OR (@unit<>1 AND @threshold<>FLOOR(@threshold)) OR @active IS NULL THROW 53101,'Invalid material fields',1;
 IF @operation=1
 BEGIN
  IF EXISTS(SELECT 1 FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE MaterialCode=@code) THROW 53103,'Duplicate material code',1;
  INSERT dbo.Materials(MaterialCode,Name,NameAr,MaterialType,StockUnit,Colour,ColourAr,Specifications,LowStockThreshold,IsActive)
  VALUES(@code,@name,@nameAr,@type,@unit,@colour,@colourAr,@spec,@threshold,@active);
  SET @id=CONVERT(int,SCOPE_IDENTITY());
 END
 ELSE
 BEGIN
  -- Identity, type and base unit immutable after creation, preserving future stock history.
  IF @expected IS NULL OR DATALENGTH(@expected)<>8 OR NOT EXISTS(SELECT 1 FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE MaterialId=@id AND RowVersion=@expected AND MaterialCode=@code AND MaterialType=@type AND StockUnit=@unit) THROW 53103,'Material changed or identity is immutable',1;
  IF EXISTS(SELECT 1 FROM dbo.Materials WHERE MaterialId=@id AND Name=@name AND ISNULL(NameAr,N'')=ISNULL(@nameAr,N'') AND ISNULL(Colour,N'')=ISNULL(@colour,N'') AND ISNULL(ColourAr,N'')=ISNULL(@colourAr,N'') AND ISNULL(Specifications,N'')=ISNULL(@spec,N'') AND LowStockThreshold=@threshold AND IsActive=@active) RETURN;
  UPDATE dbo.Materials SET Name=@name,NameAr=@nameAr,Colour=@colour,ColourAr=@colourAr,Specifications=@spec,LowStockThreshold=@threshold,IsActive=@active WHERE MaterialId=@id;
 END;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,130,4,@id,N'Material.MasterSave',(SELECT @operation AS operation,@code AS code,@type AS materialType,@unit AS stockUnit,@active AS active FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshMaterialSupplier
 @actor int,@version int,@operation tinyint=0,@id int=NULL,@expected varbinary(8)=NULL,
 @code varchar(30)=NULL,@name nvarchar(150)=NULL,@nameAr nvarchar(150)=NULL,
 @country char(2)=NULL,@type tinyint=NULL,@contact nvarchar(120)=NULL,@phone nvarchar(40)=NULL,
 @email nvarchar(150)=NULL,@address nvarchar(500)=NULL,@active bit=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR @operation IS NULL OR @operation NOT IN(0,1,2) THROW 53101,'Invalid supplier operation',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53102,'Owner catalogue permission required',1;
 IF @operation=0
 BEGIN
  SELECT SupplierId,SupplierCode,Name,NameAr,CountryCode,PartyType,ContactName,Phone,Email,Address,IsActive,CONVERT(binary(8),RowVersion) FROM dbo.MaterialSuppliers ORDER BY SupplierCode;
  RETURN;
 END;
 IF @code IS NULL OR LEN(@code) NOT BETWEEN 1 AND 30 OR @code COLLATE Latin1_General_100_BIN2 LIKE '%[^A-Z0-9_-]%' OR @name IS NULL OR LEN(LTRIM(RTRIM(@name)))=0 OR @country IS NULL OR @country NOT IN('MA','KW','SA') OR @type IS NULL OR @type NOT IN(1,2,3) OR @active IS NULL THROW 53101,'Invalid supplier fields',1;
 IF @operation=1
 BEGIN
  IF EXISTS(SELECT 1 FROM dbo.MaterialSuppliers WITH(UPDLOCK,HOLDLOCK) WHERE SupplierCode=@code) THROW 53103,'Duplicate supplier code',1;
  INSERT dbo.MaterialSuppliers(SupplierCode,Name,NameAr,CountryCode,PartyType,ContactName,Phone,Email,Address,IsActive)
  VALUES(@code,@name,@nameAr,@country,@type,@contact,@phone,@email,@address,@active);
  SET @id=CONVERT(int,SCOPE_IDENTITY());
 END
 ELSE
 BEGIN
  IF @expected IS NULL OR DATALENGTH(@expected)<>8 OR NOT EXISTS(SELECT 1 FROM dbo.MaterialSuppliers WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@id AND RowVersion=@expected AND SupplierCode=@code AND CountryCode=@country AND PartyType=@type) THROW 53103,'Supplier changed or identity is immutable',1;
  IF EXISTS(SELECT 1 FROM dbo.MaterialSuppliers WHERE SupplierId=@id AND Name=@name AND ISNULL(NameAr,N'')=ISNULL(@nameAr,N'') AND ISNULL(ContactName,N'')=ISNULL(@contact,N'') AND ISNULL(Phone,N'')=ISNULL(@phone,N'') AND ISNULL(Email,N'')=ISNULL(@email,N'') AND ISNULL(Address,N'')=ISNULL(@address,N'') AND IsActive=@active) RETURN;
  UPDATE dbo.MaterialSuppliers SET Name=@name,NameAr=@nameAr,ContactName=@contact,Phone=@phone,Email=@email,Address=@address,IsActive=@active WHERE SupplierId=@id;
 END;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,131,4,@id,N'Material.SupplierSave',(SELECT @operation AS operation,@code AS code,@country AS country,@type AS partyType,@active AS active FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshMaterialMaster TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshMaterialSupplier TO ibdaa_ci_catalogue;
