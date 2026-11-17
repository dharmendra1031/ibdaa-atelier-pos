# Numeric ID numbering — all tables

**17 November 2026 — audit scope**

IBDAA POS currently uses SQL Server `IDENTITY(1,1)` for primary keys, not UUID/GUID.
The inventory includes catalog (CategoryId, ProductId, ProductImageId, SizeId,
MeasurementId, ChartValueId, ColorId, SizeGuideId), staff (UserId, AuditId),
customers (CustomerId), services (ServiceCategoryId, ServiceId), orders
(RequestId, OrderId, OrderItemId, OrderMeasurementId, HistoryId),
payments (RequestId, PaymentBatchId, PaymentId), refunds (RequestId, RefundId),
settings/snapshots (SettingsId, InvoiceSnapshotId), cash register
(SessionId, RequestId, ExpenseId), and printing (TerminalId, PrintJobId).
Some request ID names repeat in **different tables**.

## Important SQL Server behavior

An IDENTITY value is automatically increasing, but **not guaranteed gap-free**:
failed INSERT statements, rollbacks, SQL Server restarts / identity caching and
hard deletion can create gaps. `MAX(Id)+1` is not safe across concurrent cashiers,
nor is `DBCC CHECKIDENT` a fix for ongoing, gap-free allocation. Changing visible
labels to “estimated” does not resolve skipped database IDs.

## Requirements for truly gap-free numbers across ALL tables

- Keep IDs as numeric types. Never introduce UUID/GUID.
- For each table that truly requires gap-free *persisted identifiers*, migrate
  away from `IDENTITY` and use a transactional, serialized per-table number allocator,
  coupled with the successful INSERT in the **same transaction**. Failed/rolled-back
  transactions must not consume a number.
- Forbid hard deletion of numbered business records; use deactivation/cancellation,
  preserving their original numbers. Never reuse an issued historical number.
- Preserve all existing PKs, FKs and historical printed invoices during migration.
  A gap already present in the database cannot safely be renumbered without
  rewriting foreign keys, document references, reports and audit trails.
- Test simultaneous inserts, rollbacks, crash/restart, cancelled records,
  import/migration, retries and multiple cashier accounts against isolated SQL.

This is a **schema-wide redesign**, not a safe one-line reseed. A separate public,
gap-free `InvoiceNumber` (and analogous business document numbers) is normally safer
than replacing internal relation keys. The migration should be reviewed before
changing existing live identifiers.

## Read-only inventory

Run `tests/sql/identity-gap-audit.sql` against a backed-up TEST copy after
replacing the exact expected database name. It reports rows and missing values
between the smallest and largest current IDs per identity table; it **cannot**
distinguish deleted rows from failed inserts and does not measure gaps preceding
the first surviving row. It does not update any database.

## All-table mitigation in isolated SQL

`database/049_disable_identity_cache.sql` disables database-level IDENTITY
caching for SQL Server 2017+ so **all IDENTITY tables** avoid large jumps caused
only by restart/failover. `050_verify_identity_cache.sql` verifies the setting.
Both scripts require the exact approved database name; CI applies them only to
`IBDAA_CI`. Do not confuse this mitigation with complete gap-free IDs.

**This does not prevent gaps** from failed INSERT, rolled-back INSERT or
hard deletion. To satisfy the strict requirement on **every internal PK**,
each existing IDENTITY table and its references will need a staged rebuild and
application write-path migration to a serialized, transaction-owned allocator.
This has not been done, and the production database must not receive
unverified schema replacements.
