# POS bug fixes — deployment checklist

These fixes are implemented on `pos-fix`. Production database is not modified by GitHub CI.

## Database migration order
1. Take a verified backup of the approved test database.
2. Apply `051_product_image_soft_delete.sql` followed by `052_verify_product_image_soft_delete.sql`.
3. Apply `053_print_terminal_cashier.sql` followed by `054_verify_print_terminal_cashier.sql`.
4. Test old/new invoices, print queues, image galleries, category activation, payment recovery.
5. Deploy the updated website with required database migrations. Keep the print-agent executable in sync with the earlier attempt-number API changes.

Migration files require setting `@ExpectedDatabase` to an approved database name. CI runs them only against disposable `IBDAA_CI`. Production database was not modified.

## Printer setup
Existing print terminals have no assigned cashier after migration and therefore fail closed.
Admin opens Shop Settings and assigns each active terminal to an active Cashier account.
Each cashier sees only their server-authorized terminal. It is not taken from a browser
query string or local storage. The print agent must still authenticate using its
existing per-terminal secret. Cashier account assignment limits requests to that
account; it is not an additional physical PC authentication factor.

## Image numbering
Product image removal becomes a soft-delete, retaining `ProductImageId`, while
inactive pictures no longer appear in POS or the catalog. The image file is deleted
after committing the change. **This does not guarantee gap-free SQL IDENTITY values**,
because failed inserts or transaction rollbacks can still skip values.

## Billing
Payment requests return `replayed` for idempotent retries. Replays skip automatic
printing. The amount due on an older invoice is refreshed before opening payment,
and the server still performs the final balance check at save time.
