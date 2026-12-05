# The original archive and A/B baseline remain unchanged; apply the accepted index
# after A/B restoration for this disposable test and verify its shape.
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/accepted-index.sql"
{ cat concurrent-prefix.sql; cat <<'SQL'
IF NOT EXISTS(SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID('dbo.Orders') AND i.name='IX_Orders_ChannelDate' AND ic.key_ordinal=1 AND c.name='SalesChannel') THROW 51812,'Accepted index key missing',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID('dbo.Orders') AND i.name='IX_Orders_ChannelDate' AND ic.is_included_column=1 AND c.name='GrandTotal') THROW 51813,'Accepted index covering column missing',1;
INSERT dbo.SizeGuides(Name,GuideJson,IsActive) VALUES(N'CI EF guide',N'{}',0);
PRINT 'PASS: accepted index verified';
SQL
} > ef-fixture.sql
run_file ef-fixture.sql
{ cat concurrent-prefix.sql; cat "$GITHUB_WORKSPACE/tests/fresh-v13/ef-operations-fixture.sql"; } > ef-operations-fixture-ci.sql
run_file ef-operations-fixture-ci.sql
reader_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
echo "::add-mask::$reader_password"
query "CREATE LOGIN ibdaa_ci_ef_reader WITH PASSWORD='$reader_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
CREATE USER ibdaa_ci_ef_reader FOR LOGIN ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Categories TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Products TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.ProductImages TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.ProductOptions TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.MeasurementDefinitions TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.SizeGuides TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.SizeChartValues TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Countries TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Customers ([CustomerId],[Name],[NameAr],[Mobile],[AlternateMobile],[CountryId],[AddressJson],[Notes],[CreatedAtUtc],[RowVersion]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Users ([UserId],[EmployeeCode],[UserName],[Name],[NameAr],[Role],[PermissionMask],[GrantablePermissionMask],[DailyWorkMinutes],[WeeklyOffMask],[LeaveJson],[FailedLoginCount],[LockedUntilUtc],[AuthVersion],[IsActive],[CreatedAtUtc],[RowVersion]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.ShopSettings ([SettingsId],[StoreCode],[BusinessName],[BusinessNameAr],[Address],[AddressAr],[Mobile],[WhatsApp],[Email],[LogoPath],[WebsiteUrl],[EnableCashRegister],[EnableDiscount],[WorkingDaysMask],[AlertBeforeDays],[SettingsJson],[RowVersion]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.PosTerminals ([TerminalId],[TerminalCode],[TerminalName],[PrinterName],[PaperType],[IsActive]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Orders TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.OrderItems TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.OrderItemMeasurements TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.TransactionRequests ([RequestId],[RequestKey],[RequestType],[UserId],[CreatedAtUtc]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.FinancialTransactions TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.CashRegisterSessions ([SessionId],[TerminalId],[OpenedByUserId],[OpeningCash],[ExpectedCash],[CountedCash],[OpenedAtUtc],[ClosedAtUtc],[ClosedByUserId],[ApprovedByUserId],[ApprovedAtUtc]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.TailorSkills ([TailorId],[CategoryId],[MinutesPerPiece],[IsActive]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.ProductionReservations ([ReservationId],[OrderItemId],[TailorId],[WorkDate],[ReservedMinutes],[Status],[CreatedAtUtc]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.Shipments ([ShipmentId],[OrderId],[CountryId],[CourierReference],[TrackingNumber],[Weight],[Pieces],[ShippingCost],[CODAmount],[Status],[WaybillPath],[CreatedAtUtc],[ShippedAtUtc],[DeliveredAtUtc],[LastSyncAtUtc],[RowVersion]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.ActivityLogs ([LogId],[UserId],[EventType],[EntityType],[EntityId],[OrderId],[OrderItemId],[OldStatus],[NewStatus],[CreatedAtUtc]) TO ibdaa_ci_ef_reader;
GRANT SELECT ON dbo.BackgroundJobs ([JobId],[JobType],[OrderId],[OrderItemId],[TerminalId],[Status],[Attempts],[NextAttemptAtUtc],[LeaseUntilUtc],[ExternalReference],[CreatedAtUtc],[CompletedAtUtc]) TO ibdaa_ci_ef_reader;
SQL
} > ef-reader.sql
run_file ef-reader.sql
ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$container")
[[ "$ip" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
IBDAA_FRESH_CI_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_ef_reader;Password=$reader_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
 dotnet run --project "$GITHUB_WORKSPACE/tests/FreshReadSmoke/FreshReadSmoke.csproj" --configuration Release
unset reader_password

source "$GITHUB_WORKSPACE/tests/fresh-v13/auth-smoke.sh"
