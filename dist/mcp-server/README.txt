# Power BI Desktop MCP Server

## What This Is

A standalone MCP (Model Context Protocol) server that enables Claude Desktop and other MCP-compatible AI tools to interact with your Power BI Desktop models.

## Installation

### For Claude Desktop

1. **Copy the executable** from this folder to a permanent location and remove the
   version number from its name:
   ```
   C:\Program Files\PowerBI-MCP\PbiMcpServerAbisSidecar.exe
   ```
   (Or any location you prefer)

2. **Configure Claude Desktop:**
   - Open Claude Desktop
   - Click Settings (gear icon), then the Developer tab
   - Click "Edit Config" button
   - This opens: `%APPDATA%\Claude\claude_desktop_config.json`

3. **Add MCP server configuration:**
   ```json
   {
     "mcpServers": {
       "powerbi-desktop-mcp-server-abis-sidecar": {
         "command": "C:\\Program Files\\PowerBI-MCP\\PbiMcpServerAbisSidecar.exe",
         "args": []
       }
     }
   }
   ```
   **Note:** Use double backslashes (\\) in Windows paths.

4. **Restart Claude Desktop** completely (quit and reopen)

5. **Verify connection:**
   - Look for MCP indicator in Claude Desktop (bottom-right of input box)
   - Open Power BI Desktop with a model
   - Ask Claude: "What Power BI models are available?"

## Usage

1. **Start Power BI Desktop** and open a .pbix file
2. **Open Claude Desktop** (MCP server starts automatically)
3. **Ask Claude about your Power BI model:**
   - "List my available Power BI models"
   - "What tables are in my model?"
   - "Show me all measures"
   - "Run this DAX query: EVALUATE Sales"

## Requirements

- Windows 10/11
- Power BI Desktop (MSI installer version)
- Claude Desktop (or other MCP-compatible AI tool)
- .NET 10 Runtime (included in self-contained build)

## Troubleshooting

### MCP Server Not Starting

- Check the path in `claude_desktop_config.json` is correct
- Verify the executable exists and is accessible
- Ensure .NET 10 Runtime is installed (if not self-contained)
- Check Windows Event Viewer for errors

### "No Power BI instances found"

- Ensure Power BI Desktop is running
- Make sure a .pbix file is open (not just Power BI Desktop)
- Try closing and reopening your PBIX file

### Connection Issues

- Verify Power BI Desktop is the MSI installer version (not Store)
- Check that TOM port discovery is working
- Review Claude Desktop logs for errors

## Files

- **PbiMcpServerAbisSidecar-<version>.exe** - Self-contained MCP server (includes .NET runtime)

## Privacy

This MCP server runs entirely on your local machine. No data is sent to external servers.

## License

GNU Affero General Public License v3.0 (AGPL-3.0), with an additional permission
for the Microsoft Analysis Services libraries. See LICENSE.txt and LICENSE_EXCEPTION.md
in this folder.

Source code: https://github.com/ABISCloud/powerbi-desktop-mcp-server-abis

Copyright (C) 2024 ABIS B.V.

