# Contributing

Thank you for your interest in this project. This page takes you from a fresh clone to your first pull request.

## Ways to help

- **Report a bug.** Use the bug report form under [Issues](https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis/issues). The tool name, what you asked for and the error text are usually enough.
- **Suggest a tool or an improvement.** Open an issue first, so we can agree on the approach before you write code.
- **Improve the documentation.** Corrections and clearer wording are always welcome and need no prior issue.
- **Fix something.** Issues labelled `good first issue` are small and self-contained.

## Set up

You need:

- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Power BI Desktop, to try your change against a real model
- An editor: Visual Studio 2026, Rider, or VS Code with the C# Dev Kit

**Develop on Windows.** The build produces a Windows executable for Power BI Desktop, which exists on Windows only, and both projects target `net10.0-windows`. On macOS or Linux you can compile the code and run most of the tests by adding `-p:EnableWindowsTargeting=true` to `dotnet build` and `dotnet test` (checked on macOS). The server itself and a few Windows-only tests do not run there, so a pull request written there needs a test run on Windows before it can be merged.

```powershell
git clone https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis.git
```

```powershell
cd powerbi-desktop-mcp-server-abis
```

```powershell
dotnet build src\PbiMcpServer\PbiMcpServer.csproj
```

```powershell
dotnet test src\PbiMcpServer.Tests\PbiMcpServer.Tests.csproj
```

A fresh clone ends with 0 failed tests.

### Skipped tests

The twelve tests in `SidecarContractSchemaTests` compare our payloads with the JSON schemas of ABIS Desktop. Those schemas are not part of this repository, so the tests are skipped when they are not on your machine. You do not need them. If you have them, set `ABIS_SIDECAR_SCHEMA_DIR` to their folder and the tests run.

A test of your own that needs something outside this repository should do the same: skip with a reason, not fail. `SidecarContractFactAttribute` shows how.

## Try your change

1. Build the project.
2. In your MCP client's config, point `command` at `src\PbiMcpServer\bin\Debug\net10.0-windows\PbiMcpServerAbisSidecar.exe`. The [README](../README.md#️-install-in-three-steps) shows the config for each client.
3. Open a `.pbix` file in Power BI Desktop, restart the client and call your tool.

Use a model you can afford to break. Write tools change the open model.

Logs are in `%LOCALAPPDATA%\PbiMcpServer\Logs`. The server writes only protocol messages to standard output, so use the logger, never `Console.WriteLine`, for diagnostics.

## How the code is organised

| Folder | Contents |
|---|---|
| `src/PbiMcpServer/Program.cs` | Creates the services and registers every tool |
| `src/PbiMcpServer/Bootstrap` | MCP protocol handling over stdio and HTTP |
| `src/PbiMcpServer/Capabilities` | One class per tool |
| `src/PbiMcpServer/Services` | Logic the tools share |
| `src/PbiMcpServer/Services/Metadata/ToolMetadataService.cs` | Name, description and input schema of each tool, as the client sees them |
| `src/PbiMcpServer.Tests` | xUnit tests, in the same folder structure as the code |

### Add or update a package

Both projects have a `packages.lock.json` with the exact version and hash of every package. After you change a `PackageReference`, run this and commit the changed lock files:

```powershell
dotnet restore src\PbiMcpServer.Tests\PbiMcpServer.Tests.csproj --force-evaluate
```

The build check on GitHub fails when the lock files do not match the project files.

### Add a tool

1. Add a class in the matching folder under `Capabilities`. Copy a small existing one, such as a tool in `Capabilities/Write/Hierarchy`.
2. Register it in `Program.cs` with `server.RegisterCapability(...)`.
3. Describe it in `ToolMetadataService.cs`. The description is what the AI reads to decide when to call the tool, so write it for that reader.
4. Add tests. The hierarchy, perspective and role tests show how to run a tool against an in-memory model without Power BI Desktop.
5. Add a line to `docs/CHANGELOG.md` under "Unreleased".

## Pull requests

- Branch from `main` and keep one topic per pull request.
- Add or update tests for what you change. `dotnet test` must pass.
- Follow the style of the surrounding code. `.editorconfig` holds the formatting rules.
- Describe what changed and how you tested it, including whether you tried it against Power BI Desktop.
- Never include customer data: no `.pbix` files, no real table or column names from a customer model, no connection strings, no log files. Use made-up names such as `Sales` and `Product` in tests and examples.

A maintainer will review your pull request. Small ones are reviewed fastest.

## Publish a release (maintainers)

Every release has its own number, for example `2.1.0.15`. It comes from the `.version` file: `BaseVersion` (`2.1.0`) plus `BuildNumber` (`15`).

1. Start on an up-to-date `main` without local changes. For new features or breaking changes, raise `BaseVersion` in `.version` first.
2. Run `.\BUILD_ALL.ps1 -VersionSuffix`. It runs the tests, adds 1 to `BuildNumber` and builds the executable and the `.mcpb` packages with that number. Without `-VersionSuffix` the number stays the same, which is right for a trial build.
3. In `docs/CHANGELOG.md`, put the entries under "Unreleased" below a new heading with the number and the date.
4. Commit `.version` and the changelog on a branch, open a pull request and merge it when the build is green. `main` is protected, so nobody pushes to it directly.
5. Create a release on GitHub with the tag `v<number>` on `main`, for example `v2.1.0.15`. Attach a `.zip` with the executable and its license files, the `.mcpb` package and the SHA-256 checksums. Never commit these files.

Never use a number twice, also not when you replace a broken release.

## License of contributions

The project is licensed under AGPL-3.0 with an [additional permission](LICENSE_EXCEPTION.md) for the Microsoft Analysis Services libraries. By sending a pull request you agree that your contribution is published under the same license and the same permission.

## Questions

Open an issue, or write to [dave@abis-cloud.nl](mailto:dave@abis-cloud.nl).
