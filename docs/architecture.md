# Current application architecture

ASP.NET Core MVC controllers and Razor views call current application services using one SQL Server connection setting, `AtelierDb`. The current runtime uses SQL commands and stored procedures; the EF read context is a CI read-mapping fixture, not a second registered runtime data layer.

- One current authentication cookie and database-validated identity.
- Numeric user identity identifies the cashier and register; no separate terminal configuration.
- Product, category, customer, material, purchase, inventory, order, payment, tailoring, quality control and delivery workflows use the current schema.
- Persist order-item snapshots, financial records and stock movements. Preserve transactional, retry, authorization and historical-data protections.
- Render A4 and 80mm RDLC documents from the XSD-defined dataset.
- English and Arabic use the same UI and local styles.

The current CI schema reaches 29 tables. The test archive and SQL overlays in `tests/fresh-v13` are isolated acceptance fixtures, not production installation instructions. No migrations or external imports are executed automatically during application startup.

See the [current run/publish instructions](../README.md) and the [client SRS](IBDAA-Atelier-SRS-2026-11-10.md).
