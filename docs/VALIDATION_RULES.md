# Validation Rules

## M Validation (MV-1 .. MV-8)

- `MV-1`: Reject `JoinKind.Left` (use `JoinKind.LeftOuter`).
- `MV-2`: Reject `JoinKind.Right` (use `JoinKind.RightOuter`).
- `MV-3`: For `FACT_*`, reject direct `DIM_*|FACT_*|Bridge_*` references unless opt-in enabled.
- `MV-4`: For `FACT_*` sourced from `raw_*`, reject `Table.SelectColumns(...)`.
- `MV-5`: Reject surrogate key names matching `[A-Z]\w*Key` (prefer `idt_*`).
- `MV-6`: Warn when `FACT_*` appears to drop columns from referenced `raw_*` sources.
- `MV-7`: Warn when `DIM_*` appears to omit `idt_*` surrogate key.
- `MV-8`: Warn when expression references model-style table names not present in current model snapshot.

## DAX Reference Validation

- Empty expression -> error.
- Unknown `'Table'[Column]` table references -> error.
- Unknown `[Measure]` references -> error.
- Validation runs before TOM submit in `pbi_write_measure`.

## Relationship Validation

- `fromTable`, `fromColumn`, `toTable`, `toColumn` must all exist.
- `ManyToMany` requires `crossFilterDirection = "Both"`.
