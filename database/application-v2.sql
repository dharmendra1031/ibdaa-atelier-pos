-- Fresh V2 application foundation. Run only after catalogue-v2.sql in the same new development database.
-- Catalogue tables defined once; no legacy catalogue tables, device tables or migration.
-- Existing order snapshot columns retained; V2 product mappings are the referenced identities.
-- Operational procedures, seed data and runtime permissions require separate acceptance.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_ID()<=4 OR (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>11
    OR EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0 AND (schema_id<>SCHEMA_ID(N'dbo') OR name NOT IN
      (N'Categories',N'Products',N'Sizes',N'Colours',N'Measurements',N'CategoryMeasurements',N'ProductMeasurements',N'ProductSizes',N'ProductColours',N'SizeChartValues',N'ProductImages')))
    OR COL_LENGTH(N'dbo.Products',N'ProductionMinutes') IS NULL
    OR COL_LENGTH(N'dbo.Categories',N'ParentCategoryId') IS NOT NULL
    OR EXISTS(SELECT 1 FROM sys.sequences WHERE is_ms_shipped=0)
    OR EXISTS(SELECT 1 FROM dbo.Products)
    OR EXISTS(SELECT 1 FROM dbo.Categories)
    THROW 54200,'Use an unseeded fresh V2 development catalogue database only.',1;
BEGIN TRY
BEGIN TRANSACTION;
CREATE SEQUENCE dbo.InvoiceSerialSequence AS BIGINT START WITH 1 INCREMENT BY 1 NO CYCLE CACHE 20;

CREATE TABLE dbo.Users (
    UserId INT IDENTITY(1,1) PRIMARY KEY,
    EmployeeCode VARCHAR(20) NOT NULL UNIQUE,
    UserName NVARCHAR(60) NOT NULL UNIQUE,
    Name NVARCHAR(120) NOT NULL,
    NameAr NVARCHAR(120) NULL,
    Mobile VARCHAR(16) NULL,
    PasswordHash NVARCHAR(512) NOT NULL,
    Role TINYINT NOT NULL,
    PermissionMask BIGINT NOT NULL DEFAULT 0,
    GrantablePermissionMask BIGINT NOT NULL DEFAULT 0,
    DailyWorkMinutes SMALLINT NULL,
    WeeklyOffMask TINYINT NOT NULL DEFAULT 0,
    LeaveJson NVARCHAR(MAX) NULL,
    FailedLoginCount INT NOT NULL DEFAULT 0,
    LockedUntilUtc DATETIME2(0) NULL,
    AuthVersion INT NOT NULL DEFAULT 1,
    IsActive BIT NOT NULL DEFAULT 1,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT CK_Users_Role CHECK (Role BETWEEN 1 AND 5),
    CONSTRAINT CK_Users_Permissions CHECK (PermissionMask >= 0 AND GrantablePermissionMask >= 0 AND (GrantablePermissionMask & PermissionMask) = GrantablePermissionMask),
    CONSTRAINT CK_Users_Capacity CHECK (WeeklyOffMask <= 127 AND (DailyWorkMinutes IS NULL OR (Role = 5 AND DailyWorkMinutes BETWEEN 1 AND 1440))),
    CONSTRAINT CK_Users_Auth CHECK (FailedLoginCount >= 0 AND AuthVersion >= 1),
    CONSTRAINT CK_Users_Leave CHECK (LeaveJson IS NULL OR ISJSON(LeaveJson) = 1)
);

CREATE TABLE dbo.ShopSettings (
    SettingsId INT NOT NULL PRIMARY KEY,
    StoreCode VARCHAR(20) NOT NULL,
    BusinessName NVARCHAR(150) NOT NULL,
    BusinessNameAr NVARCHAR(150) NULL,
    Address NVARCHAR(500) NULL,
    AddressAr NVARCHAR(500) NULL,
    Mobile VARCHAR(20) NULL,
    WhatsApp VARCHAR(20) NULL,
    Email NVARCHAR(150) NULL,
    LogoPath NVARCHAR(260) NULL,
    WebsiteUrl VARCHAR(250) NULL,
    EnableCashRegister BIT NOT NULL DEFAULT 1,
    EnableDiscount BIT NOT NULL DEFAULT 0,
    WorkingDaysMask TINYINT NOT NULL,
    AlertBeforeDays SMALLINT NOT NULL DEFAULT 2,
    SettingsJson NVARCHAR(MAX) NOT NULL DEFAULT N'{}',
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT CK_Settings_Singleton CHECK (SettingsId = 1),
    CONSTRAINT CK_Settings_Rules CHECK (WorkingDaysMask BETWEEN 1 AND 127 AND AlertBeforeDays >= 0 AND ISJSON(SettingsJson) = 1)
);

CREATE TABLE dbo.Countries (
    CountryId TINYINT IDENTITY(1,1) PRIMARY KEY,
    CountryCode CHAR(2) NOT NULL UNIQUE,
    Name NVARCHAR(60) NOT NULL,
    NameAr NVARCHAR(60) NOT NULL,
    PhoneCode VARCHAR(6) NOT NULL,
    DeliveryDays SMALLINT NOT NULL,
    ShippingCharge DECIMAL(18,3) NULL,
    AddressRulesJson NVARCHAR(4000) NOT NULL DEFAULT N'{}',
    IsActive BIT NOT NULL DEFAULT 1,
    CONSTRAINT CK_Countries_Policy CHECK (DeliveryDays > 0 AND (ShippingCharge IS NULL OR ShippingCharge >= 0) AND ISJSON(AddressRulesJson) = 1)
);

CREATE TABLE dbo.Customers (
    CustomerId BIGINT IDENTITY(1,1) PRIMARY KEY,
    Name NVARCHAR(120) NOT NULL,
    NameAr NVARCHAR(120) NULL,
    Mobile VARCHAR(16) NOT NULL UNIQUE,
    AlternateMobile VARCHAR(16) NULL,
    CountryId TINYINT NOT NULL REFERENCES dbo.Countries(CountryId),
    AddressJson NVARCHAR(4000) NULL,
    ProtectedNationalId VARBINARY(512) NULL,
    Notes NVARCHAR(500) NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT CK_Customers_Mobile CHECK (LEFT(Mobile,1) = '+' AND LEN(Mobile) BETWEEN 3 AND 16 AND SUBSTRING(Mobile,2,15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND SUBSTRING(Mobile,2,1) <> '0'),
    CONSTRAINT CK_Customers_Alternate CHECK (AlternateMobile IS NULL OR (LEFT(AlternateMobile,1) = '+' AND LEN(AlternateMobile) BETWEEN 3 AND 16 AND SUBSTRING(AlternateMobile,2,15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND SUBSTRING(AlternateMobile,2,1) <> '0')),
    CONSTRAINT CK_Customers_Address CHECK (AddressJson IS NULL OR ISJSON(AddressJson) = 1)
);

CREATE TABLE dbo.CashRegisterSessions (
    SessionId BIGINT IDENTITY(1,1) PRIMARY KEY,

    OpenedByUserId INT NOT NULL REFERENCES dbo.Users(UserId),
    OpeningCash DECIMAL(18,3) NOT NULL,
    ExpectedCash DECIMAL(18,3) NULL,
    CountedCash DECIMAL(18,3) NULL,
    OpenedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    ClosedAtUtc DATETIME2(0) NULL,
    ClosedByUserId INT NULL REFERENCES dbo.Users(UserId),
    ApprovedByUserId INT NULL REFERENCES dbo.Users(UserId),
    ApprovedAtUtc DATETIME2(0) NULL,
    CONSTRAINT CK_Register_Cash CHECK (OpeningCash >= 0 AND (CountedCash IS NULL OR CountedCash >= 0)),
    CONSTRAINT CK_Register_Close CHECK ((ClosedAtUtc IS NULL AND ClosedByUserId IS NULL AND ExpectedCash IS NULL AND CountedCash IS NULL) OR (ClosedAtUtc IS NOT NULL AND ClosedAtUtc >= OpenedAtUtc AND ClosedByUserId IS NOT NULL AND ExpectedCash IS NOT NULL AND CountedCash IS NOT NULL)),
    CONSTRAINT CK_Register_Approval CHECK ((ApprovedAtUtc IS NULL AND ApprovedByUserId IS NULL) OR (ApprovedAtUtc IS NOT NULL AND ApprovedByUserId IS NOT NULL AND ClosedAtUtc IS NOT NULL AND ApprovedAtUtc >= ClosedAtUtc))
);

CREATE TABLE dbo.TransactionRequests (
    RequestId BIGINT IDENTITY(1,1) PRIMARY KEY,
    RequestKey UNIQUEIDENTIFIER NOT NULL UNIQUE,
    RequestType TINYINT NOT NULL,
    UserId INT NOT NULL REFERENCES dbo.Users(UserId),
    Fingerprint BINARY(32) NOT NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_Requests_Type UNIQUE (RequestId,RequestType),
    CONSTRAINT CK_Requests_Type CHECK (RequestType BETWEEN 1 AND 7)
);

CREATE TABLE dbo.Orders (
    OrderId BIGINT IDENTITY(1,1) PRIMARY KEY,
    InvoiceSerial BIGINT NOT NULL UNIQUE,
    InvoiceNumber VARCHAR(30) NOT NULL UNIQUE,
    CreationRequestId BIGINT NOT NULL UNIQUE,
    CreationRequestType TINYINT NOT NULL DEFAULT 1,
    CustomerId BIGINT NOT NULL REFERENCES dbo.Customers(CustomerId),
    CountryId TINYINT NOT NULL REFERENCES dbo.Countries(CountryId),
    CustomerName NVARCHAR(120) NOT NULL,
    CustomerNameAr NVARCHAR(120) NULL,
    CustomerMobile VARCHAR(16) NOT NULL,
    SalesChannel TINYINT NOT NULL,
    WebsiteOrderRef VARCHAR(100) NULL,

    CashierId INT NOT NULL REFERENCES dbo.Users(UserId),
    DeliveryDate DATE NOT NULL,
    DeliveryAddressJson NVARCHAR(4000) NULL,
    DeliveryNotes NVARCHAR(500) NULL,
    FulfillmentType TINYINT NOT NULL,
    OrderStatus TINYINT NOT NULL DEFAULT 1,
    Subtotal DECIMAL(18,3) NOT NULL,
    DiscountAmount DECIMAL(18,3) NOT NULL DEFAULT 0,
    ShippingCharge DECIMAL(18,3) NOT NULL DEFAULT 0,
    GrandTotal DECIMAL(18,3) NOT NULL,
    IsCOD BIT NOT NULL DEFAULT 0,
    InvoiceSnapshotJson NVARCHAR(MAX) NOT NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT FK_Orders_CreationRequest FOREIGN KEY (CreationRequestId,CreationRequestType) REFERENCES dbo.TransactionRequests(RequestId,RequestType),
    CONSTRAINT CK_Orders_RequestType CHECK (CreationRequestType = 1),
    CONSTRAINT CK_Orders_Channel CHECK (SalesChannel IN (1,2,3) AND (WebsiteOrderRef IS NULL OR SalesChannel = 3)),
    CONSTRAINT CK_Orders_Invoice CHECK (InvoiceSerial > 0 AND InvoiceNumber COLLATE Latin1_General_100_BIN2 = CONCAT('IBD-',CASE SalesChannel WHEN 1 THEN 'S' WHEN 2 THEN 'H' WHEN 3 THEN 'W' END,'-',CASE WHEN InvoiceSerial < 100000 THEN RIGHT('00000'+CONVERT(VARCHAR(20),InvoiceSerial),5) ELSE CONVERT(VARCHAR(20),InvoiceSerial) END)),
    CONSTRAINT CK_Orders_Status CHECK (OrderStatus BETWEEN 1 AND 7 AND FulfillmentType IN (1,2) AND (IsCOD = 0 OR FulfillmentType = 2)),
    CONSTRAINT CK_Orders_Total CHECK (Subtotal >= 0 AND DiscountAmount BETWEEN 0 AND Subtotal AND ShippingCharge >= 0 AND GrandTotal = Subtotal - DiscountAmount + ShippingCharge AND GrandTotal >= 0),
    CONSTRAINT CK_Orders_Address CHECK ((DeliveryAddressJson IS NULL OR ISJSON(DeliveryAddressJson) = 1) AND (FulfillmentType = 1 OR DeliveryAddressJson IS NOT NULL)),
    CONSTRAINT CK_Orders_Snapshot CHECK (ISJSON(InvoiceSnapshotJson) = 1)
);

CREATE TABLE dbo.OrderItems (
    OrderItemId BIGINT IDENTITY(1,1) PRIMARY KEY,
    OrderId BIGINT NOT NULL REFERENCES dbo.Orders(OrderId),
    ProductId INT NOT NULL REFERENCES dbo.Products(ProductId),
    CategoryId INT NOT NULL REFERENCES dbo.Categories(CategoryId),
    ProductCode VARCHAR(30) NOT NULL,
    ProductName NVARCHAR(200) NOT NULL,
    ProductNameAr NVARCHAR(200) NOT NULL,
    ProductType TINYINT NOT NULL,
    SizeOptionId INT NULL,
    ColorOptionId INT NULL,


    SizeName NVARCHAR(100) NULL,
    SizeNameAr NVARCHAR(100) NULL,
    ColorName NVARCHAR(200) NULL,
    ColorNameAr NVARCHAR(200) NULL,
    Quantity INT NOT NULL DEFAULT 1,
    UnitPrice DECIMAL(18,3) NOT NULL,
    LineTotal DECIMAL(18,3) NOT NULL,
    AssignedTailorId INT NULL REFERENCES dbo.Users(UserId),
    ProductionStatus TINYINT NOT NULL DEFAULT 1,
    RequiredWorkMinutes INT NULL,
    DeliveryDate DATE NOT NULL,
    QcByUserId INT NULL REFERENCES dbo.Users(UserId),
    QcAtUtc DATETIME2(0) NULL,
    Notes NVARCHAR(1000) NULL,
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT UQ_OrderItems_Order UNIQUE (OrderId,OrderItemId),
    CONSTRAINT FK_OrderItems_Size FOREIGN KEY (ProductId,SizeOptionId) REFERENCES dbo.ProductSizes(ProductId,SizeId),
    CONSTRAINT FK_OrderItems_Color FOREIGN KEY (ProductId,ColorOptionId) REFERENCES dbo.ProductColours(ProductId,ColourId),
    CONSTRAINT CK_OrderItems_Types CHECK (ProductType BETWEEN 1 AND 3 AND (ProductType <> 3 OR (SizeOptionId IS NULL AND ColorOptionId IS NULL))),
    CONSTRAINT CK_OrderItems_Price CHECK (Quantity > 0 AND UnitPrice >= 0 AND LineTotal = UnitPrice * Quantity),
    CONSTRAINT CK_OrderItems_Production CHECK (ProductionStatus BETWEEN 1 AND 8 AND (RequiredWorkMinutes IS NULL OR RequiredWorkMinutes > 0)),
    CONSTRAINT CK_OrderItems_QC CHECK ((QcByUserId IS NULL AND QcAtUtc IS NULL) OR (QcByUserId IS NOT NULL AND QcAtUtc IS NOT NULL))
);

CREATE TABLE dbo.OrderItemMeasurements (
    OrderItemId BIGINT NOT NULL REFERENCES dbo.OrderItems(OrderItemId),
    MeasurementId INT NOT NULL REFERENCES dbo.Measurements(MeasurementId),
    MeasurementName NVARCHAR(100) NOT NULL,
    MeasurementNameAr NVARCHAR(100) NOT NULL,
    Unit VARCHAR(10) NULL,
    EntryUnit VARCHAR(10) NULL,
    MeasurementMethod TINYINT NULL,
    InputType TINYINT NOT NULL,
    NumericValue DECIMAL(9,2) NULL,
    TextValue NVARCHAR(500) NULL,
    CONSTRAINT PK_OrderItemMeasurements PRIMARY KEY (OrderItemId,MeasurementId),
    CONSTRAINT CK_OrderItemMeasurements_Value CHECK ((InputType = 1 AND NumericValue IS NOT NULL AND NumericValue >= 0 AND TextValue IS NULL AND Unit IS NOT NULL) OR (InputType IN (2,3) AND NumericValue IS NULL AND TextValue IS NOT NULL AND LEN(TextValue) > 0))
);

CREATE TABLE dbo.FinancialTransactions (
    TransactionId BIGINT IDENTITY(1,1) PRIMARY KEY,
    RequestId BIGINT NOT NULL REFERENCES dbo.TransactionRequests(RequestId),
    [LineNo] SMALLINT NOT NULL,
    OrderId BIGINT NULL REFERENCES dbo.Orders(OrderId),
    RegisterSessionId BIGINT NULL REFERENCES dbo.CashRegisterSessions(SessionId),
    TransactionType TINYINT NOT NULL,
    PaymentMethod TINYINT NOT NULL,
    Amount DECIMAL(18,3) NOT NULL,
    TenderedAmount DECIMAL(18,3) NULL,
    ChangeAmount DECIMAL(18,3) NULL,
    ReversalOfTransactionId BIGINT NULL REFERENCES dbo.FinancialTransactions(TransactionId),
    ApprovedByUserId INT NULL REFERENCES dbo.Users(UserId),
    ExternalReference VARCHAR(100) NULL,
    Remarks NVARCHAR(500) NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_Financial_RequestLine UNIQUE (RequestId,[LineNo]),
    CONSTRAINT CK_Financial_Type CHECK (TransactionType BETWEEN 1 AND 5 AND PaymentMethod BETWEEN 1 AND 7 AND [LineNo] > 0 AND Amount > 0),
    CONSTRAINT CK_Financial_Context CHECK ((TransactionType IN (1,2,4) AND OrderId IS NOT NULL) OR (TransactionType IN (3,5) AND OrderId IS NULL AND PaymentMethod = 1 AND RegisterSessionId IS NOT NULL)),
    CONSTRAINT CK_Financial_Cash CHECK ((TenderedAmount IS NULL AND ChangeAmount IS NULL) OR (TransactionType = 1 AND PaymentMethod = 1 AND TenderedAmount IS NOT NULL AND ChangeAmount IS NOT NULL AND TenderedAmount >= Amount AND ChangeAmount = TenderedAmount - Amount)),
    CONSTRAINT CK_Financial_Reversal CHECK ((ReversalOfTransactionId IS NULL OR ReversalOfTransactionId <> TransactionId) AND (TransactionType NOT IN (4,5) OR ReversalOfTransactionId IS NOT NULL) AND (TransactionType = 2 OR TransactionType IN (4,5) OR ReversalOfTransactionId IS NULL))
);

CREATE TABLE dbo.TailorSkills (
    TailorId INT NOT NULL REFERENCES dbo.Users(UserId),
    CategoryId INT NOT NULL REFERENCES dbo.Categories(CategoryId),
    MinutesPerPiece SMALLINT NULL,
    IsActive BIT NOT NULL DEFAULT 1,
    CONSTRAINT PK_TailorSkills PRIMARY KEY (TailorId,CategoryId),
    CONSTRAINT CK_TailorSkills_Minutes CHECK (MinutesPerPiece IS NULL OR MinutesPerPiece > 0)
);

CREATE TABLE dbo.ProductionReservations (
    ReservationId BIGINT IDENTITY(1,1) PRIMARY KEY,
    OrderItemId BIGINT NOT NULL REFERENCES dbo.OrderItems(OrderItemId),
    TailorId INT NOT NULL REFERENCES dbo.Users(UserId),
    WorkDate DATE NOT NULL,
    ReservedMinutes SMALLINT NOT NULL,
    Status TINYINT NOT NULL DEFAULT 1,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Reservations_Rules CHECK (ReservedMinutes BETWEEN 1 AND 1440 AND Status BETWEEN 1 AND 3)
);

CREATE TABLE dbo.Shipments (
    ShipmentId BIGINT IDENTITY(1,1) PRIMARY KEY,
    OrderId BIGINT NOT NULL REFERENCES dbo.Orders(OrderId),
    CountryId TINYINT NOT NULL REFERENCES dbo.Countries(CountryId),
    ShipmentRequestKey UNIQUEIDENTIFIER NOT NULL UNIQUE,
    CourierReference VARCHAR(100) NULL,
    TrackingNumber VARCHAR(100) NULL,
    AddressSnapshotJson NVARCHAR(4000) NOT NULL,
    Weight DECIMAL(9,3) NOT NULL,
    Pieces INT NOT NULL,
    ShippingCost DECIMAL(18,3) NOT NULL,
    CODAmount DECIMAL(18,3) NOT NULL DEFAULT 0,
    Status TINYINT NOT NULL DEFAULT 1,
    WaybillPath NVARCHAR(260) NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    ShippedAtUtc DATETIME2(0) NULL,
    DeliveredAtUtc DATETIME2(0) NULL,
    LastSyncAtUtc DATETIME2(0) NULL,
    RowVersion ROWVERSION NOT NULL,
    CONSTRAINT CK_Shipments_Rules CHECK (Weight > 0 AND Pieces > 0 AND ShippingCost >= 0 AND CODAmount >= 0 AND Status BETWEEN 1 AND 8 AND ISJSON(AddressSnapshotJson) = 1),
    CONSTRAINT CK_Shipments_Dates CHECK ((ShippedAtUtc IS NULL OR ShippedAtUtc >= CreatedAtUtc) AND (DeliveredAtUtc IS NULL OR (ShippedAtUtc IS NOT NULL AND DeliveredAtUtc >= ShippedAtUtc)))
);

CREATE TABLE dbo.ActivityLogs (
    LogId BIGINT IDENTITY(1,1) PRIMARY KEY,
    UserId INT NULL REFERENCES dbo.Users(UserId),
    EventType SMALLINT NOT NULL,
    EntityType TINYINT NOT NULL,
    EntityId BIGINT NULL,
    OrderId BIGINT NULL REFERENCES dbo.Orders(OrderId),
    OrderItemId BIGINT NULL,
    OldStatus TINYINT NULL,
    NewStatus TINYINT NULL,
    Remarks NVARCHAR(500) NULL,
    ChangesJson NVARCHAR(MAX) NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_Activity_OrderItem FOREIGN KEY (OrderId,OrderItemId) REFERENCES dbo.OrderItems(OrderId,OrderItemId),
    CONSTRAINT CK_Activity_Context CHECK (EventType > 0 AND EntityType > 0 AND (OrderItemId IS NULL OR OrderId IS NOT NULL) AND (ChangesJson IS NULL OR ISJSON(ChangesJson) = 1))
);

CREATE TABLE dbo.BackgroundJobs (
    JobId BIGINT IDENTITY(1,1) PRIMARY KEY,
    JobType TINYINT NOT NULL,
    OrderId BIGINT NOT NULL REFERENCES dbo.Orders(OrderId),
    OrderItemId BIGINT NULL,

    RequestKey BINARY(32) NOT NULL UNIQUE,
    PayloadJson NVARCHAR(MAX) NOT NULL,
    Status TINYINT NOT NULL DEFAULT 1,
    Attempts SMALLINT NOT NULL DEFAULT 0,
    NextAttemptAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    LeaseUntilUtc DATETIME2(0) NULL,
    ClaimToken UNIQUEIDENTIFIER NULL,
    ExternalReference VARCHAR(150) NULL,
    ErrorMessage NVARCHAR(300) NULL,
    CreatedAtUtc DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CompletedAtUtc DATETIME2(0) NULL,
    CONSTRAINT FK_Jobs_OrderItem FOREIGN KEY (OrderId,OrderItemId) REFERENCES dbo.OrderItems(OrderId,OrderItemId),
    CONSTRAINT CK_Jobs_Type CHECK ((JobType = 1 AND OrderItemId IS NULL) OR (JobType = 2 AND OrderItemId IS NOT NULL) OR JobType = 3),
    CONSTRAINT CK_Jobs_Status CHECK (Status BETWEEN 1 AND 5 AND Attempts >= 0 AND ISJSON(PayloadJson) = 1 AND ((Status = 2 AND ClaimToken IS NOT NULL AND LeaseUntilUtc IS NOT NULL) OR (Status <> 2 AND ClaimToken IS NULL AND LeaseUntilUtc IS NULL)) AND ((Status = 3 AND CompletedAtUtc IS NOT NULL) OR (Status <> 3 AND CompletedAtUtc IS NULL)))
);
-- Integrity indexes; keep extra read indexes subject to workload testing.
CREATE UNIQUE INDEX UX_Register_Open ON dbo.CashRegisterSessions(OpenedByUserId) WHERE ClosedAtUtc IS NULL;
CREATE UNIQUE INDEX UX_Orders_WebRef ON dbo.Orders(WebsiteOrderRef) WHERE WebsiteOrderRef IS NOT NULL;
CREATE UNIQUE INDEX UX_Reservations_Active ON dbo.ProductionReservations(OrderItemId,TailorId,WorkDate) WHERE Status = 1;
CREATE UNIQUE INDEX UX_Shipments_Tracking ON dbo.Shipments(TrackingNumber) WHERE TrackingNumber IS NOT NULL;
CREATE UNIQUE INDEX UX_Shipments_Active ON dbo.Shipments(OrderId) WHERE Status IN (1,2,3,4,5);
CREATE INDEX IX_Customers_Name ON dbo.Customers(Name);
CREATE INDEX IX_Customers_NameAr ON dbo.Customers(NameAr);
CREATE INDEX IX_Orders_Customer ON dbo.Orders(CustomerId,CreatedAtUtc,OrderId);
CREATE INDEX IX_Orders_ChannelDate ON dbo.Orders(SalesChannel,CreatedAtUtc,OrderId) INCLUDE (GrandTotal);
CREATE INDEX IX_Orders_Due ON dbo.Orders(OrderStatus,DeliveryDate,OrderId);
CREATE INDEX IX_OrderItems_Tailor ON dbo.OrderItems(AssignedTailorId,ProductionStatus,DeliveryDate,OrderItemId);
CREATE INDEX IX_Financial_Order ON dbo.FinancialTransactions(OrderId,TransactionType) INCLUDE (Amount,PaymentMethod) WHERE OrderId IS NOT NULL;
CREATE INDEX IX_Financial_Register ON dbo.FinancialTransactions(RegisterSessionId,PaymentMethod) INCLUDE (TransactionType,Amount) WHERE RegisterSessionId IS NOT NULL;
CREATE INDEX IX_Financial_Date ON dbo.FinancialTransactions(CreatedAtUtc,TransactionType);
CREATE INDEX IX_Financial_Reversal ON dbo.FinancialTransactions(ReversalOfTransactionId) WHERE ReversalOfTransactionId IS NOT NULL;
CREATE INDEX IX_Reservations_Tailor ON dbo.ProductionReservations(TailorId,WorkDate,Status) INCLUDE (ReservedMinutes);
CREATE INDEX IX_Activity_Order ON dbo.ActivityLogs(OrderId,CreatedAtUtc,LogId) WHERE OrderId IS NOT NULL;
CREATE INDEX IX_Jobs_Claim ON dbo.BackgroundJobs(JobType,Status,NextAttemptAtUtc,JobId) WHERE Status IN (1,2);

-- Guard role only; permissions and membership are configured during application integration.
CREATE ROLE ibdaa_runtime_guard AUTHORIZATION dbo;
DENY UPDATE, DELETE ON dbo.FinancialTransactions TO ibdaa_runtime_guard;
DENY UPDATE, DELETE ON dbo.ActivityLogs TO ibdaa_runtime_guard;
DENY UPDATE, DELETE ON dbo.TransactionRequests TO ibdaa_runtime_guard;
DENY DELETE ON dbo.Orders TO ibdaa_runtime_guard;
DENY DELETE ON dbo.OrderItems TO ibdaa_runtime_guard;
DENY DELETE ON dbo.OrderItemMeasurements TO ibdaa_runtime_guard;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0) <> 26
    THROW 51003, 'Unexpected business table count.', 1;
COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
-- Post-install inspection only.
SELECT name AS BusinessTable FROM sys.tables WHERE is_ms_shipped = 0 ORDER BY name;
