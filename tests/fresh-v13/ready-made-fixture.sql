-- Isolated fixture only, after original catalogue and manufacturing assertions.
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-READY');
IF @p IS NULL THROW 53500,'Ready-made fixture missing',1;
UPDATE dbo.Categories SET IsActive=1 WHERE CategoryId=(SELECT CategoryId FROM dbo.Products WHERE ProductId=@p);
UPDATE dbo.Products SET IsActive=1 WHERE ProductId=@p;
