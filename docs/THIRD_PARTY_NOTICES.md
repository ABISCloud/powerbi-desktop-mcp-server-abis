# Third-party notices

This project uses the components below. Each one remains under its own license.

## Files included in this repository

| File | Source | License |
|---|---|---|
| `src/PbiMcpServer/Config/BPARules.json` | Best Practice Rules from [microsoft/Analysis-Services](https://github.com/microsoft/Analysis-Services/tree/master/BestPracticeRules), Copyright (c) Microsoft Corporation | MIT |
| `src/PbiMcpServer/Assets/Schemas/reportThemeSchema-2.153.json` | Report theme JSON schema from [microsoft/powerbi-desktop-samples](https://github.com/microsoft/powerbi-desktop-samples/tree/main/Report%20Theme%20JSON%20Schema), Copyright (c) Microsoft Corporation | MIT |

## NuGet packages

| Package | License |
|---|---|
| `Microsoft.AnalysisServices.NetCore.retail.amd64` and `Microsoft.AnalysisServices.AdomdClient.NetCore.retail.amd64` | [Microsoft license terms](https://go.microsoft.com/fwlink/?linkid=852989) (not open source) |
| `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Http` | MIT |
| `ClosedXML` | MIT |
| `JsonSchema.Net` | MIT |
| `xunit`, `Moq`, `coverlet.collector`, `Microsoft.NET.Test.Sdk` (tests only) | Apache-2.0, BSD-3-Clause, MIT, MIT |

The released executable also contains the .NET 10 runtime (MIT) and the packages these depend on.

The two Microsoft Analysis Services packages are not compatible with the AGPL on their own. The [additional permission](LICENSE_EXCEPTION.md) covers them.
