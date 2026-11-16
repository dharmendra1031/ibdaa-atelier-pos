# IBDAA Product Setup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make Admin product setup and POS selection follow IBDAA's separate size, color, and measurement concepts without duplicate validation paths.

**Architecture:** Keep existing category/product/size tables. Add product colors and measurement input type with order snapshots. Use one shared product identity rule for create/edit, and keep POS API and order validation consistent. Import public website options into TEST with explicit source matching and a backup.

**Tech Stack:** ASP.NET Core 10, EF Core SQL Server, vanilla JS, guarded SQL migrations, Node contract tests, SQL smoke checks.

**Spec:** `docs/IBDAA-Atelier-SRS-2026-11-10.md`, sections 4.3–4.5 and 7.1–7.2; public IBDAA product API inspected 2026-11-16.

## Global Constraints

- Preserve historical order item snapshots and numeric identities.
- Keep migrations guarded and apply only to backed-up `IBDAA_TEST`.
- Avoid parallel legacy and new validation paths.

## Review Focus

- Existing order snapshots remain readable after schema migration.
- Duplicate product create and edit both reject the same natural key.
- Product options are never applied to the wrong product when names differ.
- POS rejects inactive/mismatched size and color on save.
- Required numeric and text fields are validated consistently in browser and server.

---

### Task 1: Unified catalogue rules

- [x] Add failing tests for duplicate edit and setup readiness.
- [x] Implement shared duplicate rule; remove old create-only check.
- [x] Add database uniqueness protection after duplicate preflight.
- [x] Verify build and targeted tests.

### Task 2: Product options and snapshots

- [x] Add failing tests for color and measurement type persistence.
- [x] Add guarded migration, models, Admin setup, POS API and order validation.
- [x] Verify SQL migration on TEST backup and smoke checks.

### Task 3: POS presentation and public catalogue data

- [x] Add failing tests for size/color/measurement dialog and invoice snapshots.
- [x] Render distinct controls and selected values.
- [x] Extend repeat-safe website import for options, match existing data safely.
- [x] Verify browser flow, targeted tests, and database counts.
