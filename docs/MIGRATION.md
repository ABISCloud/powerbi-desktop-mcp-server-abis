# Migration Guide: Legacy Tools to `pbi_*`

## Core Replacement Map

- `connect_model` / `test_connection` / `model_info` -> `pbi_connect`
- `list_tables` / `list_columns` / `list_measures` / `list_relationships` / `model_health` / `run_dmv` / `get_powerquery_expression` / `partition_get` -> `pbi_read`
- `smart_table_create` / `table_update` / `update_powerquery_expression` / `table_delete` / `delete_powerquery_table` / `table_refresh` / `partition_refresh` -> `pbi_write_table`
- `measure_create` / `measure_update` / measure-related `batch_write` operations -> `pbi_write_measure`
- `relationship_create` / relationship-related `batch_write` operations -> `pbi_write_relationship`

## Behavior Changes

- Write APIs are idempotent by default (`created`, `updated`, `skipped`, `no_change`).
- Validation runs before TOM submit and returns structured `validationErrors`.
- Errors include deterministic `code` and `nextStep`.
- Table schema materialization is explicitly surfaced with `SchemaNotMaterialized`.
- Per-item write persistence replaces monolithic transaction batching for measure/relationship writes.

## Recommended Rollout

1. Replace all connection probes with `pbi_connect`.
2. Replace all read fan-out calls with one `pbi_read` request using `scope`.
3. Migrate table/measure/relationship writes to their `pbi_write_*` equivalents.
4. Remove references to deprecated tools from agent prompts and scripts.
