-- CI-only mapping fixtures, not courier submission or a production job dispatch.
BEGIN TRAN;
DECLARE @order bigint=(SELECT o.OrderId FROM dbo.Orders o JOIN dbo.Customers c ON c.CustomerId=o.CustomerId WHERE c.Mobile='+96500000000'),
 @owner int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @terminal int=(SELECT TerminalId FROM dbo.PosTerminals WHERE TerminalCode='CI-POS'),
 @item bigint,@shipOrder bigint=(SELECT MAX(OrderId) FROM dbo.Orders),@country tinyint,
 @now datetime2(0)=SYSUTCDATETIME();
IF @order IS NULL OR @shipOrder IS NULL OR @order=@shipOrder THROW 51900,'Missing isolated order fixtures',1;
SELECT @item=MIN(OrderItemId) FROM dbo.OrderItems WHERE OrderId=@order;
SELECT @country=CountryId FROM dbo.Orders WHERE OrderId=@shipOrder;
UPDATE dbo.Orders SET FulfillmentType=2,IsCOD=1,DeliveryAddressJson=N'{"area":"CI fixture","block":"1","street":"1","house":"1"}' WHERE OrderId=@shipOrder;
INSERT dbo.Shipments(OrderId,CountryId,ShipmentRequestKey,AddressSnapshotJson,Weight,Pieces,ShippingCost,CODAmount)
VALUES(@shipOrder,@country,'f1030000-0000-4000-8000-000000000001',N'{"area":"CI fixture","block":"1","street":"1","house":"1"}',1.250,3,0,20.000);
INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks,ChangesJson)
VALUES(@owner,1,1,@item,@order,@item,1,2,N'CI fixture only',N'{"fixture":true}');
INSERT dbo.BackgroundJobs(JobType,OrderId,OrderItemId,TerminalId,RequestKey,PayloadJson,Status,Attempts,LeaseUntilUtc,ClaimToken)
VALUES(2,@order,@item,@terminal,HASHBYTES('SHA2_256','CI-EF-jobcard'),N'{"fixture":true}',2,1,DATEADD(minute,5,@now),'f1030000-0000-4000-8000-000000000002');
INSERT dbo.BackgroundJobs(JobType,OrderId,RequestKey,PayloadJson,Status,Attempts,ExternalReference,CompletedAtUtc)
VALUES(3,@order,HASHBYTES('SHA2_256','CI-EF-notification'),N'{"fixture":true}',3,1,'CI-NOT-SENT',@now);
COMMIT;
PRINT 'PASS: synthetic operational read fixtures created; no external calls';
