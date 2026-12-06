SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52700,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshRegister
 @actor int,@version int,@terminalCode varchar(20),@operation tinyint=0,
 @key uniqueidentifier=NULL,@session bigint=NULL,@cash decimal(18,3)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,2) THROW 52701,'Invalid register request',1;
 DECLARE @permission bigint=CASE WHEN @operation=0 THEN 2048 ELSE 6144 END;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&@permission)=@permission AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52702,'Register permission required',1;
 DECLARE @terminal int;
 IF @operation=0 SELECT @terminal=TerminalId FROM dbo.PosTerminals WHERE TerminalCode=@terminalCode AND IsActive=1;
 ELSE SELECT @terminal=TerminalId FROM dbo.PosTerminals WITH(UPDLOCK,HOLDLOCK) WHERE TerminalCode=@terminalCode AND IsActive=1;
 IF @terminal IS NULL THROW 52701,'Active terminal required',1;
 IF @operation=0
 BEGIN
   SELECT TOP(1) s.SessionId,s.OpeningCash,COALESCE(s.ExpectedCash,s.OpeningCash+COALESCE(f.Movement,0)),s.CountedCash,s.OpenedAtUtc,s.ClosedAtUtc
   FROM dbo.CashRegisterSessions s OUTER APPLY(SELECT SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END) AS Movement FROM dbo.FinancialTransactions WHERE RegisterSessionId=s.SessionId AND PaymentMethod=1) f
   WHERE s.TerminalId=@terminal AND s.OpenedByUserId=@actor ORDER BY s.SessionId DESC;
   RETURN;
 END;
 IF @key IS NULL OR @cash IS NULL OR @cash<0 OR (@operation=1 AND @session IS NOT NULL) OR (@operation=2 AND ISNULL(@session,0)<=0) THROW 52701,'Invalid register input',1;
 DECLARE @fingerprint binary(32)=HASHBYTES('SHA2_256',CONCAT('register|',@operation,'|',@terminal,'|',@session,'|',@cash)),
 @request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32);
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
   IF @storedActor<>@actor OR @storedType<>7 OR @storedHash<>@fingerprint THROW 52703,'Request conflict',1;
   RETURN;
 END;
 DECLARE @current bigint,@openedBy int,@opening decimal(18,3),@expected decimal(18,3);
 SELECT @current=SessionId,@openedBy=OpenedByUserId,@opening=OpeningCash FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE TerminalId=@terminal AND ClosedAtUtc IS NULL;
 IF @operation=1 AND @current IS NOT NULL THROW 52703,'Terminal already has open register',1;
 IF @operation=2 AND (@current IS NULL OR @current<>@session OR @openedBy<>@actor) THROW 52703,'Own open register required',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,7,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 IF @operation=1
 BEGIN
   INSERT dbo.CashRegisterSessions(TerminalId,OpenedByUserId,OpeningCash) VALUES(@terminal,@actor,@cash);
   SET @session=SCOPE_IDENTITY();
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,120,8,@session,N'Register.Open',(SELECT @request AS requestId,@cash AS openingCash FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   SELECT @expected=@opening+COALESCE(SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END),0)
   FROM dbo.FinancialTransactions WHERE RegisterSessionId=@session AND PaymentMethod=1;
   UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@actor,ExpectedCash=@expected,CountedCash=@cash WHERE SessionId=@session AND ClosedAtUtc IS NULL;
   IF @@ROWCOUNT<>1 THROW 52703,'Register already closed',1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,121,8,@session,N'Register.Close',(SELECT @request AS requestId,@expected AS expectedCash,@cash AS countedCash,@cash-@expected AS difference FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END;
END;
GO
GRANT EXECUTE ON dbo.FreshRegister TO ibdaa_ci_catalogue;
