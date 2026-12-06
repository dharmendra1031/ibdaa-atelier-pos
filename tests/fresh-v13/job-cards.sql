SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshJobCards @actor int,@version int,@item bigint=NULL,@before bigint=NULL
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint;
 IF @@TRANCOUNT=0 THROW 53502,'Transaction required',1;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR NOT ((@role=5 AND (@mask&8192)=8192) OR (@role IN(1,2) AND (@mask&1)=1) OR (@role=4 AND (@mask&128)=128)) THROW 53502,'Job card permission required',1;
 -- Material and measurement projections are scoped to the same authorized item.
 IF @item IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7) THROW 53501,'Job card unavailable',1;
 SELECT TOP(100) i.OrderItemId,o.InvoiceNumber,i.ProductCode,i.ProductName,i.ProductNameAr,i.Quantity,i.SizeName,i.SizeNameAr,i.ColorName,i.ColorNameAr,i.DeliveryDate,i.ProductionStatus,i.Notes,u.Name,u.NameAr,o.CustomerName,o.CustomerNameAr,CONVERT(binary(8),i.RowVersion),o.OrderStatus
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 WHERE i.ProductType IN(2,3) AND o.OrderStatus<>7 AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND (@item IS NULL OR i.OrderItemId=@item) AND (@before IS NULL OR i.OrderItemId<@before)
 ORDER BY i.OrderItemId DESC;
 SELECT m.MeasurementName,m.MeasurementNameAr,m.Unit,m.NumericValue,m.TextValue
 FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 ORDER BY m.MeasurementId;
 SELECT m.MaterialCode,m.Name,m.NameAr,m.Colour,m.ColourAr,m.StockUnit,m.PlannedQuantity,CONVERT(bit,CASE WHEN m.MaterialId IS NULL THEN 1 ELSE 0 END)
 FROM dbo.OrderItemMaterials m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 ORDER BY m.OrderItemMaterialId;
END;
GO
GRANT EXECUTE ON dbo.FreshJobCards TO ibdaa_ci_catalogue;

GO
-- Fresh booking stages: 1 New, 2 Received, 3 In tailoring, 4 Ready for QC.
CREATE OR ALTER PROCEDURE dbo.FreshUpdateTailorJob @actor int,@version int,@item bigint,@expected binary(8),@next tinyint
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @next IS NULL OR @next NOT BETWEEN 2 AND 4 THROW 53501,'Invalid job status',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,'Tailor permission required',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8);
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,'Job unavailable',1;
 IF @old=@next RETURN;
 IF @rv<>@expected OR @old NOT BETWEEN 1 AND 3 OR @next<>@old+1 THROW 53503,'Invalid or stale transition',1;
 UPDATE dbo.OrderItems SET ProductionStatus=@next WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks)
 VALUES(@actor,138,7,@order,@order,@item,@old,@next,N'Production.TailorStatus');
END;
GO
GRANT EXECUTE ON dbo.FreshUpdateTailorJob TO ibdaa_ci_catalogue;

GO
-- QC is operational, not a financial refund. Rework retains the original order/item.
CREATE OR ALTER PROCEDURE dbo.FreshQualityCheck @actor int,@version int,@item bigint,@expected binary(8),@pass bit,@reason nvarchar(500)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @pass IS NULL OR (@pass=0 AND @reason IS NULL) THROW 53501,'Invalid QC decision',1;
 DECLARE @role tinyint,@mask bigint;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR @role NOT IN(1,2,4) OR (@mask&128)<>128 OR (@role IN(1,2) AND (@mask&1)<>1) THROW 53502,'QC permission required',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8),@next tinyint=CASE WHEN @pass=1 THEN 5 ELSE 3 END;
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId IS NOT NULL AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor);
 IF @order IS NULL THROW 53504,'Job unavailable',1;
 IF @rv<>@expected OR (@pass=1 AND @old<>4) OR (@pass=0 AND @old NOT IN(4,5)) THROW 53503,'Invalid or stale QC transition',1;
 UPDATE dbo.OrderItems SET ProductionStatus=@next WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,139,7,@order,@order,@item,@old,@next,CASE WHEN @pass=1 THEN N'Production.QCPassed' ELSE N'Production.Alteration' END,
 (SELECT @reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshQualityCheck TO ibdaa_ci_catalogue;
