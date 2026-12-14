# Catalogue data quality — manual review, 14 December 2026

Baseline: development `30d1b4bfa1a5ed97afcd4746e15ca11dd315bdb7`. This is a read-only diagnostic, NOT a migration, startup task, or automatic merge. Historical source docs describe earlier test imports, not the current database contents. The production and local database datasets were not accessed for this review.

## Run
Open SSMS with the intended V2 database selected and a read-only user. Run [catalogue-data-audit.sql](sql/catalogue-data-audit.sql). It returns six result sets, including database identity, candidate duplicates, same-scope conflicts, configuration details, colour flags and FK references. Export result sets for review. Do not export customer names or booked measurement values. SQL was reviewed against catalogue-v2.sql and application-v2.sql; execution against a database remains pending.

## Review rules

| Finding | Decision |
|---|---|
| Same English and Arabic labels and input type | Candidate only. Compare scope, unit, method, requiredness, limits and choices. |
| Same English label but different Arabic or type | Keep separate until tailor/owner confirms semantics. |
| Two candidate IDs in one product/category | Review both configurations and all chart references before any change. |
| Historic order measurement or colour references | Retain ID, mapping and booked snapshot. Never delete or renumber. |
| Colour label in the wrong language | Correct a verified translation on the existing ID only, subject to unique name check and impact review. Do not infer a colour from photo or hex. |
| Long descriptive colour label | Review whether it is a real shade/pattern or imported description. Do not truncate silently. |
| Same Arabic label or same hex | Not sufficient evidence for merging. |

Current reference picker already groups exact bilingual measurement labels/type, and new measurement creation reuses the matching identity. This is presentation/reuse, not data consolidation. Existing mappings and order snapshots remain unchanged. No automatic merge, global translation, schema change, new service, or production deployment was performed.

For an approved future correction, record ID, original labels, proposed labels, reason, owner/tailor approval, reference counts, backup and rollback plan; then test on a copy and rerun this report. Existing historical invoices and booked measurements must stay unchanged. Do not add a database cleanup migration until the report and exact mappings have been reviewed.
