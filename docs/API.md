# Sidecar Consolidated API

## `pbi_connect`

- Purpose: Connect + pre-flight checks.
- Inputs:
  - `port?: string`
  - `modelName?: string`
- Outputs include:
  - connection metadata (`port`, `modelName`, `databaseId`, `workspacePath`)
  - pre-flight state (`compatibilityLevel`, `compatibilityWarning`, `localeWarning`, `schemaState`, `pendingTables`)
  - sidecar health (`sidecar.port`, `sidecar.url`, `sidecar.healthy`)

## `pbi_read`

- Purpose: Unified read entry-point.
- Inputs:
  - `scope: "all" | "tables" | "columns" | "relationships" | "measures" | "m_expression" | "health" | "raw_dmv"`
  - `filter?: { table?: string; name?: string; namePattern?: string }`
  - `dmvPreset?: string` (for `raw_dmv`)
- Outputs:
  - `data` object/array based on selected scope
  - `meta.schemaState`, `meta.pendingTables`, `meta.fetchedAt`

## `pbi_write_table`

- Purpose: Idempotent table write operations.
- Inputs:
  - `name: string`
  - `action: "upsert" | "delete" | "rename"`
  - `mExpression?: string`
  - `newName?: string`
  - `description?: string`
  - `isHidden?: boolean`
  - `process?: boolean`
  - `validation?: { skipMValidator?: boolean; allowFactDimRefs?: boolean }`
- Outputs:
  - `action`: `created | updated | no_change | deleted | renamed`
  - `validationWarnings[]`, `validationErrors[]`
  - `error` with `code/message/nextStep` on failure

## `pbi_write_measure`

- Purpose: Batch measure upsert with per-item save and deterministic outcomes.
- Inputs:
  - `measures: object | object[]`
  - `mode?: "upsert" | "create_only" | "update_only"`
  - `validation?: { skipDaxValidator?: boolean; requireDescriptionMinLen?: number; requireFormatString?: boolean; requireDisplayFolder?: boolean }`
- Outputs:
  - aggregate counters: `created`, `updated`, `skipped`, `failed`
  - per-item `outcome` + validation findings

## `pbi_write_relationship`

- Purpose: Tuple-keyed relationship upsert.
- Inputs:
  - `relationships: object | object[]`
  - `mode?: "upsert" | "create_only"`
- Required fields per item:
  - `fromTable`, `fromColumn`, `toTable`, `toColumn`
- Optional fields:
  - `cardinality`, `crossFilterDirection`, `isActive`
- Outputs:
  - aggregate counters + per-item `outcome`
