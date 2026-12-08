-- IBDAA Catalogue V2: standalone clean SQL Server 2022+ schema.
-- Run ONLY in a new empty development/test database. No migration, DROP, seed or production execution.
-- Scope: ordinary products, alterations; no category hierarchy, bundles, inventory or purchase.
-- Category measurements are templates copied to ProductMeasurements on explicit product creation/application.
-- POS reads only the resolved ProductMeasurements; category edits never silently modify existing products.
-- ProductType: 1 ready-made, 2 made-to-measure, 3 alteration.
-- InputType: 1 numeric, 2 text, 3 selection. MethodPolicy: 0 none, 1 body, 2 flat garment, 3 cashier selects.
-- Selection JSON is an ordered array of bilingual {code,name,nameAr} objects, validated by the application.
-- Master identities and types are stable; deactivate rather than delete used definitions.
-- Save a complete aggregate in one transaction; use RowVersion for optimistic concurrency.
-- Transactional service must validate active references, product type applicability, required options,
-- unique selection choice codes, chart limits, and historical order snapshots. DDL alone is not the service.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_ID()<=4 THROW 54000,'Use a dedicated empty user database.',1;
IF EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0)
    THROW 54001,'Catalogue V2 requires an empty database. No existing database may be modified by this script.',1;
BEGIN TRANSACTION;

CREATE TABLE dbo.Categories(
    CategoryId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Categories PRIMARY KEY,
    Name nvarchar(150) NOT NULL,
    NameAr nvarchar(150) NOT NULL,
    DisplayOrder int NOT NULL CONSTRAINT DF_Categories_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_Categories_Active DEFAULT(1),
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_Categories_Name UNIQUE(Name),
    CONSTRAINT UQ_Categories_NameAr UNIQUE(NameAr),
    CONSTRAINT CK_Categories_Name CHECK(LEN(TRIM(Name))>0 AND LEN(TRIM(NameAr))>0),
    CONSTRAINT CK_Categories_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.Products(
    ProductId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    CategoryId int NOT NULL CONSTRAINT FK_Products_Category REFERENCES dbo.Categories(CategoryId),
    ProductCode varchar(30) NOT NULL CONSTRAINT UQ_Products_Code UNIQUE,
    Name nvarchar(200) NOT NULL,
    NameAr nvarchar(200) NOT NULL,
    Description nvarchar(max) NULL,
    DescriptionAr nvarchar(max) NULL,
    ProductType tinyint NOT NULL,
    RegularPrice decimal(18,3) NOT NULL,
    DiscountPrice decimal(18,3) NULL,
    ProductionMinutes int NULL,
    RequireSize bit NOT NULL CONSTRAINT DF_Products_RequireSize DEFAULT(0),
    RequireColour bit NOT NULL CONSTRAINT DF_Products_RequireColour DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_Products_Active DEFAULT(0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_Products_Name CHECK(LEN(TRIM(Name))>0 AND LEN(TRIM(NameAr))>0 AND LEN(TRIM(ProductCode))>0),
    CONSTRAINT CK_Products_Type CHECK(ProductType IN(1,2,3)),
    CONSTRAINT CK_Products_Price CHECK(RegularPrice>0 AND (DiscountPrice IS NULL OR (DiscountPrice>0 AND DiscountPrice<RegularPrice))),
    CONSTRAINT CK_Products_Duration CHECK((ProductType=1 AND ProductionMinutes IS NULL) OR (ProductType IN(2,3) AND (ProductionMinutes IS NULL OR ProductionMinutes>0) AND (IsActive=0 OR ProductionMinutes IS NOT NULL))),
    CONSTRAINT CK_Products_ServiceOptions CHECK(ProductType<>3 OR (RequireSize=0 AND RequireColour=0))
);

CREATE TABLE dbo.Sizes(
    SizeId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Sizes PRIMARY KEY,
    Name nvarchar(50) NOT NULL CONSTRAINT UQ_Sizes_Name UNIQUE,
    NameAr nvarchar(50) NOT NULL,
    DisplayOrder int NOT NULL CONSTRAINT DF_Sizes_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_Sizes_Active DEFAULT(1),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_Sizes_Name CHECK(LEN(TRIM(Name))>0 AND LEN(TRIM(NameAr))>0),
    CONSTRAINT CK_Sizes_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.Colours(
    ColourId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Colours PRIMARY KEY,
    Name nvarchar(200) NOT NULL CONSTRAINT UQ_Colours_Name UNIQUE,
    NameAr nvarchar(200) NOT NULL,
    HexCode char(7) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_Colours_Active DEFAULT(1),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_Colours_Name CHECK(LEN(TRIM(Name))>0 AND LEN(TRIM(NameAr))>0),
    CONSTRAINT CK_Colours_Hex CHECK(HexCode IS NULL OR (LEFT(HexCode,1)='#' AND SUBSTRING(HexCode,2,6) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-Fa-f]%'))
);

CREATE TABLE dbo.Measurements(
    MeasurementId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Measurements PRIMARY KEY,
    MeasurementCode varchar(40) NOT NULL CONSTRAINT UQ_Measurements_Code UNIQUE,
    Name nvarchar(100) NOT NULL,
    NameAr nvarchar(100) NOT NULL,
    InputType tinyint NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_Measurements_Active DEFAULT(1),
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_Measurements_IdType UNIQUE(MeasurementId,InputType),
    CONSTRAINT CK_Measurements_Name CHECK(LEN(TRIM(MeasurementCode))>0 AND LEN(TRIM(Name))>0 AND LEN(TRIM(NameAr))>0),
    CONSTRAINT CK_Measurements_Type CHECK(InputType IN(1,2,3))
);

CREATE TABLE dbo.CategoryMeasurements(
    CategoryId int NOT NULL CONSTRAINT FK_CategoryMeasurements_Category REFERENCES dbo.Categories(CategoryId),
    MeasurementId int NOT NULL,
    InputType tinyint NOT NULL,
    Unit varchar(10) NULL,
    MethodPolicy tinyint NOT NULL CONSTRAINT DF_CategoryMeasurements_Method DEFAULT(0),
    MinValue decimal(9,2) NULL,
    MaxValue decimal(9,2) NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_CategoryMeasurements_Required DEFAULT(0),
    ChoicesJson nvarchar(max) NULL,
    DisplayOrder int NOT NULL CONSTRAINT DF_CategoryMeasurements_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_CategoryMeasurements_Active DEFAULT(1),
    CONSTRAINT PK_CategoryMeasurements PRIMARY KEY(CategoryId,MeasurementId),
    CONSTRAINT FK_CategoryMeasurements_Measurement FOREIGN KEY(MeasurementId,InputType) REFERENCES dbo.Measurements(MeasurementId,InputType),
    CONSTRAINT CK_CategoryMeasurements_Config CHECK(
        (InputType=1 AND Unit IS NOT NULL AND LEN(TRIM(Unit))>0 AND MethodPolicy IN(0,1,2,3) AND ChoicesJson IS NULL
            AND (MinValue IS NULL OR MinValue>=0) AND (MaxValue IS NULL OR MaxValue>=0)
            AND (MinValue IS NULL OR MaxValue IS NULL OR MinValue<=MaxValue))
        OR (InputType=2 AND Unit IS NULL AND MethodPolicy=0 AND MinValue IS NULL AND MaxValue IS NULL AND ChoicesJson IS NULL)
        OR (InputType=3 AND Unit IS NULL AND MethodPolicy=0 AND MinValue IS NULL AND MaxValue IS NULL AND ChoicesJson IS NOT NULL AND ISJSON(ChoicesJson,ARRAY)=1)),
    CONSTRAINT CK_CategoryMeasurements_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.ProductMeasurements(
    ProductId int NOT NULL CONSTRAINT FK_ProductMeasurements_Product REFERENCES dbo.Products(ProductId),
    MeasurementId int NOT NULL,
    InputType tinyint NOT NULL,
    Unit varchar(10) NULL,
    MethodPolicy tinyint NOT NULL CONSTRAINT DF_ProductMeasurements_Method DEFAULT(0),
    MinValue decimal(9,2) NULL,
    MaxValue decimal(9,2) NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_ProductMeasurements_Required DEFAULT(0),
    ChoicesJson nvarchar(max) NULL,
    DisplayOrder int NOT NULL CONSTRAINT DF_ProductMeasurements_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_ProductMeasurements_Active DEFAULT(1),
    CONSTRAINT PK_ProductMeasurements PRIMARY KEY(ProductId,MeasurementId),
    CONSTRAINT UQ_ProductMeasurements_Type UNIQUE(ProductId,MeasurementId,InputType),
    CONSTRAINT FK_ProductMeasurements_Measurement FOREIGN KEY(MeasurementId,InputType) REFERENCES dbo.Measurements(MeasurementId,InputType),
    CONSTRAINT CK_ProductMeasurements_Config CHECK(
        (InputType=1 AND Unit IS NOT NULL AND LEN(TRIM(Unit))>0 AND MethodPolicy IN(0,1,2,3) AND ChoicesJson IS NULL
            AND (MinValue IS NULL OR MinValue>=0) AND (MaxValue IS NULL OR MaxValue>=0)
            AND (MinValue IS NULL OR MaxValue IS NULL OR MinValue<=MaxValue))
        OR (InputType=2 AND Unit IS NULL AND MethodPolicy=0 AND MinValue IS NULL AND MaxValue IS NULL AND ChoicesJson IS NULL)
        OR (InputType=3 AND Unit IS NULL AND MethodPolicy=0 AND MinValue IS NULL AND MaxValue IS NULL AND ChoicesJson IS NOT NULL AND ISJSON(ChoicesJson,ARRAY)=1)),
    CONSTRAINT CK_ProductMeasurements_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.ProductSizes(
    ProductId int NOT NULL CONSTRAINT FK_ProductSizes_Product REFERENCES dbo.Products(ProductId),
    SizeId int NOT NULL CONSTRAINT FK_ProductSizes_Size REFERENCES dbo.Sizes(SizeId),
    DisplayOrder int NOT NULL CONSTRAINT DF_ProductSizes_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_ProductSizes_Active DEFAULT(1),
    CONSTRAINT PK_ProductSizes PRIMARY KEY(ProductId,SizeId),
    CONSTRAINT CK_ProductSizes_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.ProductColours(
    ProductId int NOT NULL CONSTRAINT FK_ProductColours_Product REFERENCES dbo.Products(ProductId),
    ColourId int NOT NULL CONSTRAINT FK_ProductColours_Colour REFERENCES dbo.Colours(ColourId),
    DisplayOrder int NOT NULL CONSTRAINT DF_ProductColours_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_ProductColours_Active DEFAULT(1),
    CONSTRAINT PK_ProductColours PRIMARY KEY(ProductId,ColourId),
    CONSTRAINT CK_ProductColours_Order CHECK(DisplayOrder>=0)
);

CREATE TABLE dbo.SizeChartValues(
    ProductId int NOT NULL,
    SizeId int NOT NULL,
    MeasurementId int NOT NULL,
    InputType tinyint NOT NULL CONSTRAINT DF_SizeChartValues_Type DEFAULT(1),
    Value decimal(9,2) NOT NULL,
    CONSTRAINT PK_SizeChartValues PRIMARY KEY(ProductId,SizeId,MeasurementId),
    CONSTRAINT FK_SizeChartValues_Size FOREIGN KEY(ProductId,SizeId) REFERENCES dbo.ProductSizes(ProductId,SizeId),
    CONSTRAINT FK_SizeChartValues_Field FOREIGN KEY(ProductId,MeasurementId,InputType) REFERENCES dbo.ProductMeasurements(ProductId,MeasurementId,InputType),
    CONSTRAINT CK_SizeChartValues_Numeric CHECK(InputType=1 AND Value>=0)
);

CREATE TABLE dbo.ProductImages(
    ImageId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProductImages PRIMARY KEY,
    ProductId int NOT NULL CONSTRAINT FK_ProductImages_Product REFERENCES dbo.Products(ProductId),
    ImagePath nvarchar(500) NOT NULL,
    IsPrimary bit NOT NULL CONSTRAINT DF_ProductImages_Primary DEFAULT(0),
    DisplayOrder int NOT NULL CONSTRAINT DF_ProductImages_Order DEFAULT(0),
    IsActive bit NOT NULL CONSTRAINT DF_ProductImages_Active DEFAULT(1),
    CONSTRAINT CK_ProductImages_Path CHECK(LEN(TRIM(ImagePath))>0),
    CONSTRAINT CK_ProductImages_Order CHECK(DisplayOrder>=0),
    CONSTRAINT CK_ProductImages_PrimaryActive CHECK(IsPrimary=0 OR IsActive=1)
);

CREATE INDEX IX_Products_CategoryStatus ON dbo.Products(CategoryId,IsActive,ProductId DESC);
CREATE INDEX IX_Products_TypeStatus ON dbo.Products(ProductType,IsActive,ProductId DESC);
CREATE INDEX IX_Products_Name ON dbo.Products(Name,ProductId);
CREATE INDEX IX_Products_NameAr ON dbo.Products(NameAr,ProductId);
CREATE INDEX IX_CategoryMeasurements_Master ON dbo.CategoryMeasurements(MeasurementId,InputType);
CREATE INDEX IX_ProductMeasurements_Master ON dbo.ProductMeasurements(MeasurementId,InputType);
CREATE INDEX IX_ProductSizes_Size ON dbo.ProductSizes(SizeId,ProductId);
CREATE INDEX IX_ProductColours_Colour ON dbo.ProductColours(ColourId,ProductId);
CREATE INDEX IX_SizeChartValues_Field ON dbo.SizeChartValues(ProductId,MeasurementId,InputType);
CREATE INDEX IX_ProductImages_Order ON dbo.ProductImages(ProductId,IsActive,DisplayOrder,ImageId);
CREATE UNIQUE INDEX UX_ProductImages_Primary ON dbo.ProductImages(ProductId) WHERE IsPrimary=1;

IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>11
    THROW 54002,'Unexpected catalogue table count.',1;
COMMIT TRANSACTION;
