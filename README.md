# 🚀 Power BI Desktop MCP Server

### Talk to your Power BI model. It answers, and it can do the work.

Ever wished you could just say *"explain this model"*, *"show me the lineage of my Power Query tables"* or *"write descriptions for every measure"*? That is what this project is for.

The Power BI Desktop MCP Server is an open-source bridge between Power BI Desktop and AI assistants such as Claude and GitHub Copilot. Your assistant can read the model you have open, run DAX, check it against best-practice rules and change it, right on your own machine.

We are BI engineers at [ABIS](https://abis-cloud.nl) and [DBI Analytics](https://dbi-analytics.de/) in Munich. We built this for our own daily work, and we are opening it up because it gets better with every person who uses it, breaks it and improves it. **You are very welcome here**, whether you want to try it, report a bug or build the next tool with us. 👋

- 🎥 **See it in action:** [Managed Agentic Power BI Service by DBI Analytics](https://www.youtube.com/watch?v=lo-qPdlR8ww) · more on the [DBI Analytics YouTube channel](https://www.youtube.com/@DBIAnalytics)
- 📦 **Version:** 2.1.0 · **License:** [AGPL-3.0](LICENSE)
- 🪟 **Windows only**, like Power BI Desktop itself. You need Windows to use it and to build the executable.
- 🌱 **Add-on:** [ABIS Cloud](https://abis-cloud.nl) adds a knowledge graph, data lineage and audit trails on top. [Free trial for early adopters](#-free-trial-for-early-adopters), on request
- 🤝 **Service partner:** [DBI Analytics](https://dbi-analytics.de/en) for Power BI and Fabric projects. See [when to contact them](#-service-partner-dbi-analytics)

## 🌟 What you can do with it

Open a `.pbix` file, connect your assistant, and ask in plain language:

| | Try saying |
|---|---|
| 🔍 **Explore** | "List all tables and their relationships" · "Show the Power Query code behind Customers" |
| 📊 **Query** | "Run `EVALUATE TOPN(10, Sales)`" · "Profile the columns of the Product table" |
| ✅ **Review** | "Run a best-practice analysis" · "Which measures have no description?" |
| ✏️ **Change** | "Create a measure Total Revenue as `SUM(Sales[Revenue])`" · "Relate Sales[ProductID] to Product[ID]" |
| 📝 **Document** | "Write descriptions for all undocumented columns" · "Export the model as TMDL" |
| 🔐 **Secure and translate** | "Create a role that filters Sales by region" · "Add German translations for all table names" |

## 🧩 Capability snapshot

| Area | Status |
|---|---|
| Find and connect to running models | ✅ |
| Read tables, columns, measures, relationships, Power Query | ✅ |
| Create, change and delete tables, columns, measures, relationships | ✅ |
| Hierarchies, perspectives, security roles, translations | ✅ |
| DAX and DMV queries, column profiling | ✅ |
| Best-practice analysis with the [Microsoft BPA rules](https://github.com/microsoft/Analysis-Services/tree/master/BestPracticeRules) | ✅ |
| Partitions, named expressions, transactions, traces | ✅ |
| TMDL, TMSL and `model.bim` export, also from saved TMDL files | ✅ |
| Read report pages and visuals (`report.json` and PBIR), validate themes | ✅ |
| Write report pages (`report.json` only) | 🧪 experimental |
| Calculation groups, user-defined functions | ⏳ planned |

About 90 tools in total. Five of them cover most everyday work:

| Tool | Purpose |
|---|---|
| `pbi_connect` | Connect to a running Power BI Desktop model and check its state |
| `pbi_read` | Read tables, columns, measures, relationships, Power Query code, model health |
| `pbi_write_table` | Create, change, rename or delete a table |
| `pbi_write_measure` | Create or change measures, with a check of the DAX references |
| `pbi_write_relationship` | Create or change relationships |

Reference: [docs/API.md](docs/API.md) · [docs/VALIDATION_RULES.md](docs/VALIDATION_RULES.md) · [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md)

## 📋 What you need

| Requirement | Details |
|---|---|
| Windows 10 or 11 | Power BI Desktop runs on Windows only |
| Power BI Desktop | The version from the [Microsoft download page](https://www.microsoft.com/en-us/download/details.aspx?id=58494). The Microsoft Store version is not supported |
| An MCP client | Claude Desktop, Claude Code, VS Code with GitHub Copilot, or another one |
| .NET 10 SDK | Only if you build from source |

## ⚙️ Install in three steps

### 1. Get the executable

Download the `.zip` file of the latest release from the [Releases page](https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis/releases) and unzip it, or [build the executable from source](#️-build-from-source). Remove the version number from the name of the executable, so that the path in the next step stays the same after an update, and put it in a folder that stays (`C:\Program Files` asks for administrator rights; any other folder works too), for example:

```
C:\Program Files\PowerBI-MCP\PbiMcpServerAbisSidecar.exe
```

### 2. Tell your MCP client where it is

**Claude Desktop:** open Settings, then Developer, then Edit Config, and add:

```json
{
  "mcpServers": {
    "powerbi-desktop-mcp-server-abis-sidecar": {
      "command": "C:\\Program Files\\PowerBI-MCP\\PbiMcpServerAbisSidecar.exe",
      "args": ["--no-http"]
    }
  }
}
```

Then quit and reopen Claude Desktop.

**Claude Code:**

```powershell
claude mcp add powerbi-desktop-mcp-server-abis-sidecar "C:\Program Files\PowerBI-MCP\PbiMcpServerAbisSidecar.exe" -- --no-http
```

**VS Code with GitHub Copilot:** create `.vscode/mcp.json` in your workspace:

```json
{
  "servers": {
    "powerbi-desktop-mcp-server-abis-sidecar": {
      "command": "C:\\Program Files\\PowerBI-MCP\\PbiMcpServerAbisSidecar.exe",
      "args": ["--no-http"]
    }
  }
}
```

`--no-http` switches off the local HTTP endpoint, which only ABIS Desktop needs. See [Security and privacy](#-security-and-privacy).

### 3. Check that it works

1. Open a `.pbix` file in Power BI Desktop and wait until the model has loaded.
2. Ask your assistant: "Which Power BI models are open?"

If it answers with your model, you are done. 🎉 If not, see [Troubleshooting](#-troubleshooting).

## 🔒 Security and privacy

The server runs on your machine and talks to the Analysis Services instance that Power BI Desktop starts locally. It makes no connection to the internet and collects no usage data. What you should know before you use it:

- **It can change your model.** Changes are applied to the open model and are kept when you save in Power BI Desktop. Keep a backup of important files, or work on a copy.
- **Your assistant sees what the tools return.** Table names, DAX results and Power Query code go to the AI service you use, under that service's own privacy terms.
- **Local HTTP endpoint.** Unless you start it with `--no-http`, the server also listens on `http://127.0.0.1:8888` so that ABIS Desktop can call the same tools. It is reachable from this machine only and refuses requests from web pages, but it has no login: any program running on your machine can call it.
- **Log files.** Requests and results, which can include model data, are written as plain text to `%LOCALAPPDATA%\PbiMcpServer\Logs`. The files are not removed automatically.
- **ABIS Desktop.** At startup the server looks for ABIS Desktop on `http://127.0.0.1:8765`. If it is running, the server sends it a record of each tool call. If not, nothing is sent.

Found a security problem? Please report it privately: see [docs/SECURITY.md](docs/SECURITY.md).

## 🌱 ABIS: the add-on that fits on top

**[ABIS Cloud: Power BI MCP server with knowledge graph, data lineage and audit trails](https://abis-cloud.nl)** is the add-on built for this server. This server works on the one model you have open. ABIS (Artificial Business Intelligence Services) adds what a whole BI landscape needs.

### What does ABIS add?

- 🕸️ **A knowledge graph** of your models, reports and sources, so an assistant can answer "what breaks if I change this?"
- 🧬 **Data lineage** across models, not only inside one file.
- 📜 **Audit trails and governance rules** for every change an assistant makes, designed with the EU AI Act in mind.
- 🏠 **Self-hosted.** ABIS Desktop runs on your own machine, next to Power BI Desktop.

### How does it work with this server?

There is nothing to set up. When ABIS Desktop runs on the same machine, this server finds it by itself and extra features switch on: best-practice findings are stored in an ABIS workspace, and a tool result larger than 300 KB is saved to a file there, where your assistant can read it.

### Do I need ABIS?

No. This server is complete without it: no account, no license key, no cloud service. One limit without ABIS today: a tool result larger than 300 KB is not returned at all. Ask for less at a time, for example one table instead of the whole model.

### 🎁 Free trial for early adopters

ABIS is available by invite and on request. Early adopters get a free trial: ask for it through the form on **[abis-cloud.nl](https://abis-cloud.nl/#free-trial)**, or write to [dave@abis-cloud.nl](mailto:dave@abis-cloud.nl?subject=ABIS%20early-adopter%20trial). Tell us in a line or two what you work on, and we will get back to you.

## 🤝 Service partner: DBI Analytics

**[DBI Analytics: Power BI, Microsoft Fabric and agentic BI consulting from Munich](https://dbi-analytics.de/en)** is the service partner of this project. The team works with this server every day and builds reporting for companies in Germany, Austria and Switzerland.

### When should I contact DBI Analytics?

- 📊 You need people for a BI project: Power BI models and reports, Microsoft Fabric, Snowflake.
- 🤖 You want AI assistants in your BI team's daily work, with rules for what they may change.
- 🧭 You want a second opinion on a model before it grows.

For a service request, book a free first call on [dbi-analytics.de](https://dbi-analytics.de/en). Bugs and ideas for this server belong in the [issues](https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis/issues), where everyone can see them.

## 🛠️ Build from source

Windows is the development environment: the build produces a Windows executable, and the server only works next to Power BI Desktop. You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Check with `dotnet --list-sdks` that a version starting with `10.` is listed. An older SDK stops with error `NETSDK1045`.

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

To create the single-file executable that users install:

```powershell
.\BUILD_ALL.ps1
```

The result is `dist\mcp-server\PbiMcpServerAbisSidecar-<version>.exe`, plus two `.mcpb` packages in `dist\mcpb`. Each run first deletes what is in these two folders. Add `-SkipTests` for a faster run.

If PowerShell says that running scripts is disabled on this system, start it like this:

```powershell
powershell -ExecutionPolicy Bypass -File .\BUILD_ALL.ps1
```

Twelve tests are reported as skipped. That is normal: see [Skipped tests](docs/CONTRIBUTING.md#skipped-tests).

On macOS or Linux you can compile the code and run most of the tests by adding `-p:EnableWindowsTargeting=true` to `dotnet build` and `dotnet test` (checked on macOS). The server itself and a few Windows-only tests do not run there.

To try your own build in an MCP client, point `command` at `src\PbiMcpServer\bin\Debug\net10.0-windows\PbiMcpServerAbisSidecar.exe`.

### Repository layout

```
src/
  PbiMcpServer/            The server
    Program.cs             Entry point: creates the services and registers every tool
    Bootstrap/             MCP protocol over stdio and HTTP
    Capabilities/          One class per tool, grouped by area
    Services/              Logic behind the tools (model access, analysis, documentation)
    Infrastructure/        Logging, validation, error handling
    Config/                Rule files built into the executable
  PbiMcpServer.Tests/      Unit tests (xUnit)
docs/                      Reference, change log, contributor guides
BUILD_ALL.ps1              Build, test and package
.version                   Version number: base version and build number of the last release
```

### Settings

| Setting | Effect |
|---|---|
| `--no-http` | Do not open the local HTTP endpoint |
| `--http-port <port>` or `POWERBI_MCP_HTTP_PORT` | Use another port than 8888 |
| `POWERBI_MCP_HTTP_ALLOWED_ORIGINS` | Web origins that may call the HTTP endpoint, comma-separated. Empty by default |
| `REPORTING_CRUD_ENABLED=true` | Switch on the experimental tools that write report pages (`report_write_page`, `report_rollback`) |
| `ABIS_MCP_BRIDGE_URL` | Address of ABIS Desktop, if it is not on the default port |
| `PBI_MCP_DEBUG_LOGS` | Write extra debug logs |

## 🩺 Troubleshooting

| Problem | What to check |
|---|---|
| "No Power BI instances found" | Power BI Desktop is running, a `.pbix` file is open and fully loaded, and it is not the Microsoft Store version |
| The server does not start | The path in your client's config is correct, backslashes are doubled (`\\`) in JSON, and you restarted the client after the change |
| The assistant does not see the model | Open the model first, then ask. With several files open, ask the assistant to list the open models and pick one |
| A tool reports an error code | Look it up in [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) |

Logs are in `%LOCALAPPDATA%\PbiMcpServer\Logs`. Please attach the relevant lines when you [open an issue](https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis/issues), after removing anything confidential.

## 💬 Join us

This project is young, and there is plenty of room to leave your mark. We would love your help, and you do not need to be a C# expert to give it:

- 🐛 **Found a bug?** [Tell us](https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis/issues). The tool name and the error text are enough to start.
- 💡 **Have an idea?** Open an issue and describe what you were trying to do in Power BI. Real use cases shape the roadmap.
- 🧪 **Tried it on your model?** Tell us what worked and what did not. Testers are as valuable as coders.
- 🧑‍💻 **Want to code?** [docs/CONTRIBUTING.md](docs/CONTRIBUTING.md) takes you from clone to first pull request, including how to add a new tool in five steps.

Every question is welcome, and we answer. Write to Dave at [dave@abis-cloud.nl](mailto:dave@abis-cloud.nl), or follow [DBI Analytics on LinkedIn](https://www.linkedin.com/company/dbi-analytics).

We want this to be a friendly place for everyone: please read our short [code of conduct](docs/CODE_OF_CONDUCT.md). What changed in each version is in [docs/CHANGELOG.md](docs/CHANGELOG.md).

Let's build the future of AI-powered BI together.

## 📄 License

Copyright (C) 2024-2026 ABIS B.V., Herengracht 551, 1017 BW Amsterdam, The Netherlands · [abis-cloud.nl](https://abis-cloud.nl)

This program is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License, version 3, as published by the Free Software Foundation. It comes without any warranty. See [LICENSE](LICENSE) for the full text.

In short:

- You may use it for free, also at work and for customers.
- If you change it or build it into your own software and pass that on, or let others use it over a network, you must publish your source code under the same license.
- A program that only starts the server and talks to it over MCP is not affected.

The server needs Microsoft's Analysis Services libraries, which are not open source. An [additional permission](docs/LICENSE_EXCEPTION.md) allows you to pass on builds that contain them. Components from other authors keep their own licenses: see [docs/THIRD_PARTY_NOTICES.md](docs/THIRD_PARTY_NOTICES.md).

This project is not affiliated with or endorsed by Microsoft. Power BI and Analysis Services are trademarks of Microsoft Corporation.

---

Built with ❤️ by engineers, for engineers.
