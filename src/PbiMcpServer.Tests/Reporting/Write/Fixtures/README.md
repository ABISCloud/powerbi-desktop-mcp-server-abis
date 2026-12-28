# Fixtures — synthetic, unverified against real Power BI Desktop output

None of the `.json` files in this folder came from a real Desktop-authored `.pbip`/`report.json`. As of
this writing, no such sample exists anywhere in this repository, and Power BI's report.json format has no
officially published schema (unlike the theme JSON, which does — see `reportThemeSchema-2.153.json`).

These fixtures exist purely so the report-write unit tests (`ReportJsonDocumentEditorTests`,
`ReportVisualJsonBuilderTests`, `ReportWriteValidatorTests`, `ReportJsonAnalyzerRegressionTests`) have a
realistic, stable baseline to run against without needing a live Desktop connection. They prove **internal
self-consistency** between the writer (`ReportVisualJsonBuilder`/`ReportJsonDocumentEditor`) and the reader
(`ReportJsonAnalyzer`/`ReportWriteValidator`) — they do **not** prove Power BI Desktop will load or render
these visuals correctly. That proof only comes from the manual Desktop verification gate described in
the `report_write_page` design plan.

- `empty_report.json` — minimal valid report.json, zero sections.
- `report_with_existing_page.json` — one section, no visuals yet; exercises "upsert into an existing page."
- `report_with_all_visual_types.json` — one section with one `card`, one `slicer`, and one
  `clusteredColumnChart` already present (matching what `report_write_page` itself produces); exercises
  deterministic-id de-duplication on re-run.
- `master_reference_report.json` — broader synthetic reference: multiple pages, page-level filters, and
  visual shapes beyond the 3 that `report_write_page` supports (`table`, `lineChart`, `pieChart`), used only
  as a regression baseline for `ReportJsonAnalyzer` so its behavior doesn't silently drift. Never cite this
  file as evidence that generated visuals will render correctly in Desktop.
