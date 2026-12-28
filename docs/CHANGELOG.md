# Changelog

All notable changes to the ABIS sidecar (`PbiMcpServerAbisSidecar`) are recorded here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Version numbers are
`<BaseVersion>.<BuildNumber>` from the `.version` file, which is also the number in the exe file name.

Entries marked *(plan #n)* refer to an item in the maintainers' work plan.

## [Unreleased]

- **The files that `BUILD_ALL.ps1` writes into `dist` are no longer in the repository.** Four of them
  (`LICENSE.txt`, `LICENSE_EXCEPTION.md`, `README.txt`, `mcp.json.example`) had been committed with the 2.1.0.15
  release. Every build deletes and rewrites them, so `dist/` is now in `.gitignore`.
- **`README.md` says to download the `.zip` file of a release**, which is how the executable is published.
- **`docs/CONTRIBUTING.md`: a release goes to `main` through a pull request.** `main` is protected by a ruleset:
  changes need a pull request and a green build.

## [2.1.0.15] - 2026-12-28

Changes since build 2.1.0.13. This is the first batch of the weakness fix plan ("step A"): small,
self-contained fixes that need no change in abis-core.

### Upgrade notes — behaviour that changes

Read these before rolling the build out.

1. **HTTP requests from a browser are refused.** Any request to the local HTTP endpoint that carries an
   `Origin` header gets HTTP 403. Tools that call the endpoint from outside a browser (abis-core, curl,
   scripts) are not affected. If a browser-based tool must call it, list its origin in
   `POWERBI_MCP_HTTP_ALLOWED_ORIGINS`.
2. **Dates in `run_dax` and `profile_columns` results look different.** They are returned as stored in
   the model, for example `2024-01-01T00:00:00.000`, with no trailing `Z` and no shift. Before, they were
   shifted to UTC (`2023-12-31T23:00:00.000Z` on a CET machine). A consumer that converted the old value
   back to local time must stop doing that.
3. **Model tools run one at a time.** `pbi_read`, `pbi_write_table`, `pbi_write_measure`,
   `pbi_write_relationship` and `report_write_page` used to run in parallel with each other. They now
   queue behind the same lock as every other model tool. A long-running call delays the calls behind it,
   and the per-tool timeout still counts the time spent waiting *(plan #19, not fixed yet)*. A call that
   waits longer than that fails with "could not start within …s"; this also applies to capabilities
   called directly by method name, which used to start at once.
4. **`report_write_page` and `report_rollback` need a report folder.** The path must be `report.json`
   directly inside a folder named `<Name>.Report`. Any other path is refused with `NotAReportFolder`.
5. **`pbi_connect` refuses remote servers.** Only a port, or `localhost`, `127.0.0.1` or `[::1]` with a
   port, is accepted.

### Security

- **The local HTTP endpoint no longer answers web pages** *(plan #1, step 1 of 3)*.
  It used to send `Access-Control-Allow-Origin: *` and answer every CORS preflight, so a web page open in
  the user's browser could call every tool and read the result. Now:
  - a request with an `Origin` header is refused with 403, including the preflight, before the body is read;
  - no CORS header is sent, unless the origin is listed in the new `POWERBI_MCP_HTTP_ALLOWED_ORIGINS`
    setting (comma-separated exact origins, for example `http://localhost:5173`; `*` and `null` are
    ignored), in which case the answer names that one origin;
  - a request body over 32 MB is refused with 413.

  Still open: the endpoint has no authentication and is on by default, so any local process can call it.
- **`pbi_connect` only connects to Power BI Desktop on this machine** *(plan #4)*.
  It used to pass any value containing `:` to the connection, so an agent could be pointed at a remote
  Analysis Services or XMLA endpoint under the user's Windows identity. The check sits in the connection
  manager, so it also covers the legacy connect capability and auto-connect from the cached
  `.pbiagent-config.json`. A refused value returns `InvalidPort` and leaves the current connection alone.
- **Report snapshot and rollback only touch a `<Name>.Report` folder** *(plan #6)*.
  They used to act on whatever folder contained the given path: with `C:\Users\x\Documents\report.json`,
  every write copied the whole Documents folder and a rollback deleted it. Both tools, and the snapshot
  service underneath them, now refuse any folder that is not named `<Name>.Report`.

### Fixed

- **`report_rollback` could delete a report that Power BI Desktop had converted to PBIR.** All snapshots hold
  the older `report.json` format, so restoring one replaced the newer report. It is now refused with
  `ReportFormatChanged` unless `force` is set. `report_write_page` refuses PBIR reports with
  `PbirNotSupported` instead of saying that `report.json` was not found.
- **An unknown model culture was replaced by an empty one.** When a model has a culture the engine refuses,
  the save pipeline replaces it with a supported one. For a language that .NET accepts but does not know,
  such as `xx-ZZ`, it wrote an empty culture instead of `en-US`. This is also why one
  `ModelSanitizerLocaleTests` test failed on macOS: .NET accepts more language codes there than on Windows.
- **The server ended with an error when the HTTP port was already in use.** A second server on the same
  machine works without the HTTP endpoint, as intended, but at shutdown it logged "Fatal error in MCP Server"
  and returned exit code 1.
- **Parallel tool calls could use the model connection at the same time** *(plan #2)*.
  The lock that serializes model access was given out by a `model.` name prefix, which the `pbi_*` tools
  and `report_write_page` do not have. The lock is now the default for every tool; file-only tools opt
  out explicitly. Capabilities called directly by method name take the same lock and wait for it no
  longer than the tool's timeout, so a model operation that hangs cannot leave callers waiting forever.
- **`pbi_connect` could not run when no model was connected** *(plan #13)*.
  The connection check that runs before every tool also blocked `pbi_connect`, the tool its own error
  message tells the user to run. It is now exempt. The file-only tools are exempt too and work with
  Power BI Desktop closed: `report_json`, `report_decode`, `analyze_report_pages`, `theme_validate`,
  `report_rollback`, `graph_infer`, `graph_infer_hints`, `graph_query_lineage` and
  `submit_gap_analysis_feedback`.
- **`run_dax` and `profile_columns` returned dates shifted by the machine's UTC offset** *(plan #11)*.
  See upgrade note 2. Dates are also always written with the Gregorian calendar, whatever the
  machine's regional settings.
- **`report_write_page` wrote numbers in the machine's locale** *(plan #12)*.
  On a German-locale machine a page transparency of 12.5 was written as `12,5D` and a text size as
  `10,5pt`, which Power BI does not accept. Both are now always written with a decimal point.
- **`report_rollback` could destroy the report it was restoring** *(plan #6)*.
  It deleted the report folder and then copied the snapshot back, so a failed copy left nothing. It now
  copies the snapshot to a staging folder first and swaps the folders only when the copy is complete; if
  any step fails, the report folder is left as it was.
- **`table_update_expression` wrote temporary tables into the live model** *(plan #15)*.
  To "validate" the new expression it added a hidden `__ValidationTemp_…` table and saved the model twice,
  outside the normal write path; a failed cleanup left the table behind. The expression is now only
  checked syntactically before the real save, which reports any engine error itself.
- **`pbi_connect` ignored a `port` given as a number.** `{"port": 51234}` was dropped silently and the
  tool connected to whichever instance it discovered. Strings and numbers are both honoured now.
- **Snapshot listing could pick the wrong snapshot.** A report named `Sales.Report` also matched snapshots
  of `Sales.Report.Copy.Report`, and the location was taken from the snapshot's manifest file rather than
  from where the snapshot actually is.
- **`report_write_page` left a snapshot behind for a call it rejected** because of an invalid
  `pageBackground` or `pageWallpaper`. Those arguments are now checked before the snapshot is taken.
- **Two report snapshots taken within the same millisecond shared one folder**, the second copied over the
  first. Snapshot folder names are now always unique.
- **VS Code logged `Failed to set MCP server log level` on every start.** The server advertised the
  logging capability without handling `logging/setLevel`. It now answers `logging/setLevel` and `ping`.

### Changed

- **Report snapshots are capped at 20 per report.** After each new snapshot the oldest ones beyond 20 are
  removed. Only folders this tool created are removed; anything else in `_report_write_backups` is left alone.
- **Snapshots no longer follow junctions or symbolic links** inside the report folder. Only real links are
  skipped; a folder that merely carries the reparse-point attribute, as OneDrive-synced folders can, is
  still copied in full.
- The `pbi_connect` tool description now says that `port` must be a local port.
- **All documentation now lives in `docs/`.** The capability reference, test playbook, live-model audit,
  `API.md`, `MIGRATION.md`, `PRE_FLIGHT.md`, `TROUBLESHOOTING.md` and `VALIDATION_RULES.md` moved there from
  the repository root, and `ABIS_BRIDGE_COMMUNICATION.md` from `src/PbiMcpServer/Services/Abis/`. Only
  `README.md` and `LICENSE` stay at the root. Code comments name these files without a path and were not changed.

### Open-source preparation

- **Every release gets its own number, from one place.** The `.version` file is now the only source of the version.
  `PbiMcpServer.csproj` reads it, where it used to hold a fixed `2.1.0.4`, so the file properties of the executable,
  its file name and the `.mcpb` packages show the same number. `BUILD_ALL.ps1 -VersionSuffix` now adds 1 to the
  build number after the tests pass and before the build. It used to do so after the build.
  `docs/CONTRIBUTING.md` describes the steps of a release.
- **Clearer answers when the server runs without ABIS Desktop.**
  - A tool result larger than 300 KB used to fail with "Cannot save oversize response: ABIS workspace context
    unavailable". The error now gives the size and the limit, says to ask for less at a time, and says that
    ABIS Desktop saves such results to a file.
  - A tool called before a model is connected used to answer "run the PBIAGENT#000 bootstrap". The error now
    starts with what to do: open a `.pbix` file and call `pbi_connect`. The ABIS bootstrap is named after that.
  - The server used to introduce itself to the MCP client as `abis-analyst-architect`, version `3.0.0.0`,
    "works alongside Maxim's Power BI MCP server". It now reports `powerbi-desktop-mcp-server-abis`, the title
    "Power BI Desktop MCP Server" and the version of the build (major.minor.patch, from `PbiMcpServer.csproj`).
- **`README.md` presents ABIS as the add-on.** The section "ABIS: the add-on that fits on top" says what
  ABIS adds, that this server needs no ABIS, and how early adopters ask for a free trial: through the form
  on [abis-cloud.nl](https://abis-cloud.nl) or by email.
- **`README.md` names DBI Analytics as the service partner.** The section "Service partner: DBI Analytics"
  says when to contact [dbi-analytics.de](https://dbi-analytics.de/en) for BI projects. Bugs and ideas stay in the issues.
- **`README.md` links a video that plays.** The old "See it in action" video is private on YouTube. The link now
  goes to the public video "Managed Agentic Power BI Service" of the DBI Analytics channel, and the channel is linked too.
- **A fresh clone ends with 0 failed tests on Windows.** The four report fixtures that existed only on a
  developer machine are committed; they hold made-up names only. The graph tests use a new made-up sample,
  `crystal_report_sample.json`, and no longer write a file into the source folder. The twelve
  `SidecarContractSchemaTests` need the JSON schemas of ABIS Desktop and are skipped with a reason when
  those are not present.
- **`BUILD_ALL.ps1` accepts skipped tests and names the failed ones.** It used to stop when a test was
  skipped, and it did not say which test had failed. The `README.txt` it writes no longer has broken
  characters, and gives the real name of the executable.
- **Package versions are locked.** Both projects have a `packages.lock.json`, and the build check on GitHub
  restores with `--locked-mode`. The server project names `win-x64` as its runtime, so that publishing does
  not change the lock file.
- **`README.md` and `docs/CONTRIBUTING.md` match what a newcomer sees.** Corrected: the name of the built
  executable and the link to the install steps. Added: how to check the SDK version, what to do when
  PowerShell refuses to run scripts, the skipped tests, and how to update a package.
- **The projects target .NET 10.** .NET 8 went out of support in November 2026, and the released
  executable contains the .NET runtime. Both projects moved from `net8.0-windows` to `net10.0-windows`
  (the Crystal contract tests from `net8.0` to `net10.0`), and the build check on GitHub uses the
  .NET 10 SDK. Building from source now needs the .NET 10 SDK.
- **No package with a known vulnerability is left.** `System.IO.Packaging` is pinned to 8.0.1 (ClosedXML
  brought in 8.0.0, two High advisories) and `Microsoft.Identity.Client` to 4.61.3 (the Analysis Services
  libraries brought in an older one). The vulnerable `System.Net.Http` and
  `System.Text.RegularExpressions` 4.3.0 that xunit brought in are gone with .NET 10. `JsonSchema.Net`
  is fixed at 7.4.0 where it floated at `7.*`. Both projects now report vulnerabilities in indirect
  packages too, and the build check on GitHub fails when one is found.
- **Package restore runs without warnings.** The reference to `UglyToad.PdfPig` is removed. No code used
  it, it caused four `NU1603` warnings on every restore, and that package id is not the official PdfPig
  package.
- **The license is the GNU AGPL version 3, and the file now holds its real text.** `LICENSE` differed
  from the official text in 45 places. It is now the unchanged text from the Free Software Foundation.
  `docs/LICENSE_EXCEPTION.md` adds a permission to pass on builds that contain Microsoft's Analysis
  Services libraries, which are not open source. `BUILD_ALL.ps1` puts both files next to the executable
  and into each `.mcpb` package.
- **A fresh clone builds again.** Five files the build needs were never in git and existed only on
  developer machines: `Config/BPARules.json`, `Config/powerquery-context-rules.json`,
  `Assets/Graph/Hints/crystal-rpt-v1.json`, and `autodoc_enrichment_config.json` and
  `domain_documentation.json` under `Services/Documentation/Metadata/`. They were taken back out of
  build 2.1.0.14 and committed. `.gitignore` now names every JSON file the build needs.
- **The built-in business dictionary is empty.** `business_semantics.json` held table and column
  descriptions written for one specific model. It now ships with no entries.
  `gxp_documentation_config.json` was embedded but read by no code and is no longer part of the build.
- **Running the tests no longer deletes the Claude Desktop config** *(plan #9)*. The detector tests wrote
  to and deleted `%APPDATA%\Claude\claude_desktop_config.json`. They now use a file in a temporary folder
  and assert real outcomes.
- **Running the tests no longer touches the ABIS Desktop metafiles.** Two tests created and deleted a
  workspace folder in the real `%APPDATA%\app_abis_desktop\metafiles`, and some server tests searched it for a
  saved Power BI connection. The path now comes from one place, `AbisMetafilesFolder`, and the test project
  points it at a temp folder before the first test. The path the server uses is unchanged.
- **This server is no longer mistaken for another vendor's.** A config entry named `powerbi-desktop`, the
  name the install guide used to recommend for this server, made it report that another Power BI MCP
  server was installed and suggest using that one. The name was removed from the detection list, and the
  install guides now use `powerbi-desktop-mcp-server-abis-sidecar`.
- Examples in documentation and tests use neutral names.
- New: `docs/CONTRIBUTING.md`, `docs/SECURITY.md`, `docs/CODE_OF_CONDUCT.md`,
  `docs/THIRD_PARTY_NOTICES.md`, issue and pull request templates, and a build check for pull requests.
  `README.md` was rewritten.

### Removed

- Two debug statements that wrote to a hard-coded developer path
  on every expression validation.

### Added

- **The report tools read PBIR reports.** Power BI Desktop now saves projects in the enhanced report format
  (PBIR), with one file per page and visual and no `report.json` in the report folder.
  `report_json`, `report_decode` and `analyze_report_pages` read both formats and say which one they found
  (`sourceFormat`). They also accept the `<Name>.Report` folder and the `.pbip` file as the path. Reports
  saved as `report.json` work as before. If a report folder holds both formats, the tools stop with
  `REPORT_FORMAT_AMBIGUOUS` instead of guessing.
- **`report_pbir_to_legacy`** converts a PBIR report into one `report.json`, for programs that only read that
  layout. The result is the same as the one ABIS Desktop makes, which a test checks. It never writes into
  the project. Bookmarks and measures defined in the report itself are not included; the tool says so.
- **`tmdl_to_model_bim`** converts a model saved as TMDL into `model.bim`, for programs that need that file,
  such as ABIS Desktop. It works on the saved files, with Power BI Desktop closed. TMDL does not store the
  data type of a calculated column, so those columns have none in the result; the tool says how many.
  ABIS Desktop calls it by itself over the HTTP endpoint when it imports or refreshes a TMDL project, so it
  needs a running sidecar that has this tool.
- **`export_model_bim`** saves the model that is open in Power BI Desktop as `model.bim`. It also works for a
  `.pbix`, and includes the data types of calculated columns.
- `POWERBI_MCP_HTTP_ALLOWED_ORIGINS` setting (see Security).
- 145 tests covering the HTTP endpoint, the model lock, the connection check, connection targets, report
  snapshots, time-zone and locale independence, and `table_update_expression`. They include
  `report_write_page` and `report_rollback` called end to end against real folders, and the lock being
  given back after a failed or timed-out tool. Twelve of the fixes were broken on purpose in a scratch
  copy to confirm that a test fails for each.

---

Earlier builds are not recorded in this file. See the release notes in [README.md](../README.md) and the
git history.
