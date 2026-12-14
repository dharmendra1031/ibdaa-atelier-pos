-- IBDAA Catalogue V2: MANUAL READ-ONLY audit. Do not include in startup migrations.
-- Select the intended Atelier database in SSMS before running; use a read-only login.
-- No customer information, booked measurement values, or write statements are returned.
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.Measurements',N'U') IS NULL
 OR OBJECT_ID(N'dbo.CategoryMeasurements',N'U') IS NULL
 OR OBJECT_ID(N'dbo.ProductMeasurements',N'U') IS NULL
 OR OBJECT_ID(N'dbo.SizeChartValues',N'U') IS NULL
 OR OBJECT_ID(N'dbo.OrderItemMeasurements',N'U') IS NULL
 OR OBJECT_ID(N'dbo.Colours',N'U') IS NULL
 OR OBJECT_ID(N'dbo.ProductColours',N'U') IS NULL
 OR OBJECT_ID(N'dbo.OrderItems',N'U') IS NULL
 OR COL_LENGTH(N'dbo.Measurements',N'MeasurementCode') IS NULL
 OR COL_LENGTH(N'dbo.OrderItems',N'ColorOptionId') IS NULL
 THROW 51000, 'Catalogue V2 / Application V2 schema required. Stop and inspect database version.', 1;

-- 1. Database identity and master totals (do not infer production from the database name).
SELECT DB_NAME() AS DatabaseName, SYSUTCDATETIME() AS AuditedAtUtc,
 (SELECT COUNT_BIG(*) FROM dbo.Measurements) AS MeasurementRows,
 (SELECT COUNT_BIG(*) FROM dbo.Measurements WHERE IsActive=1) AS ActiveMeasurements,
 (SELECT COUNT_BIG(*) FROM dbo.Colours) AS ColourRows,
 (SELECT COUNT_BIG(*) FROM dbo.Colours WHERE IsActive=1) AS ActiveColours;

-- 2. Candidate measurement duplicates: identical English label, including differing Arabic labels/types.
-- English label equality is a review signal ONLY; never a merge authorization.
WITH d AS (
 SELECT MeasurementId,MeasurementCode,Name,NameAr,InputType,IsActive,
 COUNT_BIG(*) OVER(PARTITION BY TRIM(Name) COLLATE Latin1_General_100_CI_AS) AS SameEnglish,
 COUNT_BIG(*) OVER(PARTITION BY TRIM(Name) COLLATE Latin1_General_100_CI_AS,
   TRIM(NameAr) COLLATE Latin1_General_100_CI_AS,InputType) AS SameBilingualType
 FROM dbo.Measurements
)
SELECT d.*,
 (SELECT COUNT_BIG(*) FROM dbo.CategoryMeasurements c WHERE c.MeasurementId=d.MeasurementId) AS CategoryLinks,
 (SELECT COUNT_BIG(*) FROM dbo.ProductMeasurements p WHERE p.MeasurementId=d.MeasurementId) AS ProductLinks,
 (SELECT COUNT_BIG(*) FROM dbo.SizeChartValues s WHERE s.MeasurementId=d.MeasurementId) AS ChartCells,
 (SELECT COUNT_BIG(*) FROM dbo.OrderItemMeasurements o WHERE o.MeasurementId=d.MeasurementId) AS HistoricalOrderMeasurementLinks
FROM d WHERE SameEnglish>1
ORDER BY Name,InputType,NameAr,MeasurementId;

-- 3. Exact-label collisions inside the same active category or product.
WITH links AS (
 SELECT 'Category' AS ScopeType,CategoryId AS ScopeId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder
 FROM dbo.CategoryMeasurements WHERE IsActive=1
 UNION ALL
 SELECT 'Product',ProductId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder
 FROM dbo.ProductMeasurements WHERE IsActive=1
), matches AS (
 SELECT l.*,m.MeasurementCode,m.Name,m.NameAr,m.IsActive AS MasterActive,
 COUNT_BIG(*) OVER(PARTITION BY l.ScopeType,l.ScopeId,TRIM(m.Name) COLLATE Latin1_General_100_CI_AS) AS SameLabelInScope
 FROM links l JOIN dbo.Measurements m ON m.MeasurementId=l.MeasurementId
)
SELECT * FROM matches WHERE SameLabelInScope>1
ORDER BY ScopeType,ScopeId,Name,DisplayOrder,MeasurementId;

-- 4. Compare configuration of every candidate across scopes. Choices are master configuration, not customer values.
WITH candidate AS (
 SELECT MeasurementId,COUNT_BIG(*) OVER(PARTITION BY TRIM(Name) COLLATE Latin1_General_100_CI_AS) AS SameEnglish FROM dbo.Measurements
), links AS (
 SELECT 'Category' AS ScopeType,CategoryId AS ScopeId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder,IsActive
 FROM dbo.CategoryMeasurements
 UNION ALL
 SELECT 'Product',ProductId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder,IsActive
 FROM dbo.ProductMeasurements
)
SELECT l.*,m.MeasurementCode,m.Name,m.NameAr
FROM links l JOIN candidate d ON d.MeasurementId=l.MeasurementId AND d.SameEnglish>1
JOIN dbo.Measurements m ON m.MeasurementId=l.MeasurementId
ORDER BY m.Name,l.ScopeType,l.ScopeId,l.MeasurementId;

-- 5. Colour quality: script mismatch, identical labels or long descriptive names are review flags.
-- Arabic range is a heuristic, not a language validator; transliterations/mixed names require human review.
WITH c AS (
 SELECT ColourId,Name,NameAr,HexCode,IsActive,
 CASE WHEN Name COLLATE Latin1_General_100_BIN2 LIKE N'%[؀-ۿ]%' THEN 1 ELSE 0 END AS ArabicInEnglish,
 CASE WHEN NameAr COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[؀-ۿ]%' THEN 1 ELSE 0 END AS NoArabicInArabic,
 CASE WHEN TRIM(Name) COLLATE Latin1_General_100_CI_AS=TRIM(NameAr) COLLATE Latin1_General_100_CI_AS THEN 1 ELSE 0 END AS SameLabel,
 CASE WHEN LEN(TRIM(Name))>40 OR LEN(TRIM(NameAr))>40 THEN 1 ELSE 0 END AS LongLabel,
 COUNT_BIG(*) OVER(PARTITION BY TRIM(NameAr) COLLATE Latin1_General_100_CI_AS) AS SameArabicCount
 FROM dbo.Colours
)
SELECT c.*,
 (SELECT COUNT_BIG(*) FROM dbo.ProductColours p WHERE p.ColourId=c.ColourId) AS ProductLinks,
 (SELECT COUNT_BIG(*) FROM dbo.OrderItems o WHERE o.ColorOptionId=c.ColourId) AS HistoricalOrderItemLinks
FROM c WHERE ArabicInEnglish=1 OR NoArabicInArabic=1 OR SameLabel=1 OR LongLabel=1 OR SameArabicCount>1
ORDER BY ColourId;

-- 6. All FK references to masters and mapping tables, including tables added after this audit was written.
SELECT OBJECT_SCHEMA_NAME(f.parent_object_id) AS ReferencingSchema,
 OBJECT_NAME(f.parent_object_id) AS ReferencingTable,f.name AS ForeignKey,
 OBJECT_NAME(f.referenced_object_id) AS ReferencedTable,f.is_disabled,f.is_not_trusted
FROM sys.foreign_keys f
WHERE f.referenced_object_id IN (OBJECT_ID(N'dbo.Measurements'),OBJECT_ID(N'dbo.Colours'),
 OBJECT_ID(N'dbo.ProductMeasurements'),OBJECT_ID(N'dbo.ProductColours'))
ORDER BY ReferencedTable,ReferencingTable,ForeignKey;
