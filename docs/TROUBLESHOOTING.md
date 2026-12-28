# Troubleshooting

## Error Code -> Next Step

- `ConnectionNotFound` -> Open Power BI Desktop with a loaded PBIX, then retry `pbi_connect`.
- `ConnectionFailed` -> Verify selected port/model is active, then retry `pbi_connect`.
- `CompatibilityBlocked` -> Upgrade model compatibility level to 1567+.
- `SchemaNotMaterialized` -> In Desktop, open Power Query and run **Close & Apply**.
- `ValidationFailed` -> Inspect `validationErrors`, fix rule violations, retry same request.
- `TableNotFound` / `ColumnNotFound` -> Use `pbi_read` to inspect current model names.
- `NameConflict` -> Rename object in request and retry.
- `TomError` -> Review TOM message, then retry the affected item only.
- `ManualActionRequired` -> Execute requested manual Desktop action and rerun read/verify.
- `REPORT_FORMAT_AMBIGUOUS` -> The report folder holds `report.json` and a `definition` folder. Move the one Power BI Desktop no longer saves to out of the folder.
- `PBIR_INCOMPLETE` / `PBIR_INVALID_JSON` -> The message names the missing or broken file. Save the project again in Power BI Desktop, or restore that file.
- `PbirNotSupported` -> `report_write_page` only writes `report.json` reports. Change the page in Power BI Desktop.
- `ReportFormatChanged` -> The snapshot is older than the conversion to PBIR. Copy the report folder before using `force:true`.
- `MODEL_IS_TMDL` in ABIS Desktop -> Update ABIS Desktop, or create `model.bim` with `tmdl_to_model_bim` and select that file.
- `MODEL_CONVERTER_UNAVAILABLE` in ABIS Desktop -> Start the sidecar with its HTTP endpoint on (port 8888 by default).
- `MODEL_CONVERTER_OUTDATED` in ABIS Desktop -> The running sidecar has no `tmdl_to_model_bim`. Install the current build and restart it.
- `OUTPUT_INSIDE_PROJECT_FOLDER` -> Choose an `outputPath` outside the `.Report` and `.SemanticModel` folders.

## Operational Tips

- Prefer one `pbi_read scope:"all"` call for model snapshots.
- Use `mode:"upsert"` to avoid duplicate-write failures.
- Replay-safe behavior is indicated by `skipped`/`no_change` outcomes.
