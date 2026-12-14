-- Independent Alteration Master. Apply after the application schema in the existing AtelierDb.
-- Additive, rerunnable migration. Does NOT migrate or delete legacy product/order records.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_ID()<=4 OR COL_LENGTH(N'dbo.Users',N'AuthVersion') IS NULL OR DATABASE_PRINCIPAL_ID(N'ibdaa_runtime_guard') IS NULL
    THROW 54600,'Select the existing IBDAA application database.',1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.AlterationServices',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.AlterationServices(
    AlterationServiceId int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    Name nvarchar(150) COLLATE Latin1_General_100_CI_AS NOT NULL UNIQUE,
    NameAr nvarchar(150) NOT NULL,
    PriceType tinyint NOT NULL CHECK(PriceType IN(1,2)),
    PriceKwd decimal(18,3) NOT NULL CHECK(PriceKwd>0),
    WorkMinutes int NULL CHECK(WorkMinutes>0),
    Description nvarchar(500) NULL,
    MeasurementsJson nvarchar(max) NOT NULL DEFAULT N'[]' CHECK(ISJSON(MeasurementsJson)=1 AND LEFT(LTRIM(MeasurementsJson),1)=N'['),
    IsActive bit NOT NULL DEFAULT 0,
    UpdatedBy int NULL,
    UpdatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_AlterationServices_ActiveMinutes CHECK(IsActive=0 OR WorkMinutes IS NOT NULL)
 );
 -- Client proposed prices, NOT approved for sale. Measurement choices are proposed defaults.
 -- The Moroccan size adjustment needs garment-specific configuration; work duration is not assumed.
 INSERT dbo.AlterationServices(Name,NameAr,PriceType,PriceKwd,MeasurementsJson) VALUES
 (N'Dishdasha Length Shortening',N'تقصير طول الدشداشة',1,2.000,N'[{"name":"Length","nameAr":"الطول","unit":"cm","isRequired":true}]'),
 (N'Dishdasha Sleeve Shortening',N'تقصير أكمام الدشداشة',1,2.000,N'[{"name":"Sleeve Length","nameAr":"طول الكم","unit":"cm","isRequired":true}]'),
 (N'Dishdasha Side Slimming',N'تضييق جوانب الدشداشة',1,3.000,N'[{"name":"Width","nameAr":"العرض","unit":"cm","isRequired":true}]'),
 (N'Chest Adjustment',N'تعديل عرض الصدر',1,3.000,N'[{"name":"Chest","nameAr":"الصدر","unit":"cm","isRequired":true}]'),
 (N'Trouser Length Shortening',N'تقصير طول البنطلون',1,2.000,N'[{"name":"Trouser Length","nameAr":"طول البنطلون","unit":"cm","isRequired":true}]'),
 (N'Waist Adjustment',N'تضييق أو توسيع الخصر',1,2.500,N'[{"name":"Waist","nameAr":"الخصر","unit":"cm","isRequired":true}]'),
 (N'Trouser Leg Slimming',N'تضييق أرجل البنطلون',1,2.500,N'[{"name":"Leg Width","nameAr":"عرض الرجل","unit":"cm","isRequired":true}]'),
 (N'Shirt Sleeve Shortening',N'تقصير أكمام القميص',1,2.000,N'[{"name":"Sleeve Length","nameAr":"طول الكم","unit":"cm","isRequired":true}]'),
 (N'Shirt Length Shortening',N'تقصير طول القميص',1,2.500,N'[{"name":"Shirt Length","nameAr":"طول القميص","unit":"cm","isRequired":true}]'),
 (N'Moroccan Garment Size Adjustment',N'تعديل مقاس الملابس المغربية',2,3.000,N'[]'),
 (N'Moroccan Garment Sleeve Adjustment',N'تعديل أكمام الملابس المغربية',1,2.500,N'[{"name":"Sleeve Length","nameAr":"طول الكم","unit":"cm","isRequired":true}]'),
 (N'Zipper Repair or Replacement',N'إصلاح أو تبديل السحاب',2,2.000,N'[]'),
 (N'Seam Repair',N'إصلاح الخياطة',2,1.500,N'[]'),
 (N'Tear Repair',N'إصلاح التمزق',2,1.500,N'[]');
END;
IF COL_LENGTH(N'dbo.AlterationServices',N'ImageName') IS NULL
 ALTER TABLE dbo.AlterationServices ADD ImageName nvarchar(80) NULL;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationMasterRead
 @actor int,@version int,@id int=NULL,@search nvarchar(100)=NULL,@imageOnly bit=0
AS
BEGIN
 SET NOCOUNT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2)
    AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
    THROW 54601,'Alteration master permission required.',1;
 IF @imageOnly=1
 BEGIN
  SELECT ImageName FROM dbo.AlterationServices WHERE AlterationServiceId=@id;
  RETURN;
 END;
 SELECT AlterationServiceId,Name,NameAr,PriceType,PriceKwd,WorkMinutes,Description,MeasurementsJson,IsActive,RowVersion,ImageName
 FROM dbo.AlterationServices
 WHERE (@id IS NULL OR AlterationServiceId=@id) AND (@search IS NULL OR CHARINDEX(@search,Name)>0 OR CHARINDEX(@search,NameAr)>0
    OR CHARINDEX(@search,CONCAT('ALT-',AlterationServiceId))>0)
 ORDER BY Name,AlterationServiceId;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationMasterSave
 @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,
 @name nvarchar(150),@nameAr nvarchar(150),@priceType tinyint,@price decimal(18,3),@minutes int=NULL,
 @description nvarchar(500)=NULL,@measurements nvarchar(max),@active bit,
 @imageChanged bit=0,@imageName nvarchar(80)=NULL
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 BEGIN TRY
  BEGIN TRANSACTION;
  IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2)
    AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
    THROW 54601,'Alteration master permission required.',1;
  SET @name=LTRIM(RTRIM(@name)); SET @nameAr=LTRIM(RTRIM(@nameAr));
  IF NULLIF(@name,N'') IS NULL OR NULLIF(@nameAr,N'') IS NULL OR @priceType IS NULL OR @priceType NOT IN(1,2)
    OR @price IS NULL OR @price<=0 OR @minutes<=0 OR @active IS NULL OR (@active=1 AND @minutes IS NULL)
    OR @measurements IS NULL OR ISJSON(@measurements)<>1 OR LEFT(LTRIM(@measurements),1)<>N'['
    OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL))
    THROW 54602,'Invalid alteration service.',1;
  IF (SELECT COUNT(*) FROM OPENJSON(@measurements))>20 OR EXISTS(
    SELECT 1 FROM OPENJSON(@measurements) j WHERE j.type<>5 OR NULLIF(LTRIM(RTRIM(JSON_VALUE(j.value,'$.name'))),N'') IS NULL
      OR LEN(JSON_VALUE(j.value,'$.name'))>100 OR NULLIF(LTRIM(RTRIM(JSON_VALUE(j.value,'$.nameAr'))),N'') IS NULL
      OR LEN(JSON_VALUE(j.value,'$.nameAr'))>100 OR COALESCE(JSON_VALUE(j.value,'$.unit'),N'') NOT IN(N'cm',N'inch')
      OR COALESCE(JSON_VALUE(j.value,'$.isRequired'),N'') NOT IN(N'true',N'false'))
    THROW 54602,'Invalid alteration measurements.',1;
  IF EXISTS(SELECT LTRIM(RTRIM(JSON_VALUE(value,'$.name'))) COLLATE Latin1_General_100_CI_AS FROM OPENJSON(@measurements)
      GROUP BY LTRIM(RTRIM(JSON_VALUE(value,'$.name'))) COLLATE Latin1_General_100_CI_AS HAVING COUNT(*)>1)
    OR EXISTS(SELECT LTRIM(RTRIM(JSON_VALUE(value,'$.nameAr'))) FROM OPENJSON(@measurements)
      GROUP BY LTRIM(RTRIM(JSON_VALUE(value,'$.nameAr'))) HAVING COUNT(*)>1)
    THROW 54602,'Duplicate alteration measurement.',1;
  IF @imageChanged IS NULL OR (@imageChanged=0 AND @imageName IS NOT NULL)
    OR (@imageName IS NOT NULL AND (LEFT(@imageName,11)<>N'alteration-'
       OR SUBSTRING(@imageName,12,32) COLLATE Latin1_General_100_BIN2 LIKE N'%[^0-9a-f]%'
       OR SUBSTRING(@imageName,44,80) COLLATE Latin1_General_100_BIN2 NOT IN(N'.jpg',N'.png',N'.webp')))
    THROW 54602,'Invalid service image.',1;
  IF @id IS NULL
  BEGIN
   INSERT dbo.AlterationServices(Name,NameAr,PriceType,PriceKwd,WorkMinutes,Description,MeasurementsJson,IsActive,UpdatedBy,ImageName)
   VALUES(@name,@nameAr,@priceType,@price,@minutes,@description,@measurements,@active,@actor,@imageName);
   SET @id=CONVERT(int,SCOPE_IDENTITY());
  END
  ELSE
  BEGIN
   UPDATE dbo.AlterationServices SET Name=@name,NameAr=@nameAr,PriceType=@priceType,PriceKwd=@price,WorkMinutes=@minutes,
     Description=@description,MeasurementsJson=@measurements,IsActive=@active,UpdatedBy=@actor,UpdatedAtUtc=SYSUTCDATETIME(),
     ImageName=CASE WHEN @imageChanged=1 THEN @imageName ELSE ImageName END
   WHERE AlterationServiceId=@id AND RowVersion=@expected;
   IF @@ROWCOUNT<>1 THROW 54603,'Alteration service changed; reload.',1;
  END;
  COMMIT TRANSACTION;
  SELECT @id;
 END TRY
 BEGIN CATCH
  IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
  THROW;
 END CATCH;
END;
GO
GRANT EXECUTE ON dbo.AlterationMasterRead TO ibdaa_runtime_guard;
GRANT EXECUTE ON dbo.AlterationMasterSave TO ibdaa_runtime_guard;
DENY INSERT,UPDATE,DELETE ON dbo.AlterationServices TO ibdaa_runtime_guard;
COMMIT TRANSACTION;
GO
