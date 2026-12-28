# Build Power BI Desktop MCP Server - Complete Build Script
# Builds, tests, publishes, and packages the MCP server for Claude Desktop
# Also builds MSI installer for Power BI Desktop automation
# Combines BUILD_ALL.ps1 and BUILD_MCPB.ps1 functionality with test execution

param(
    [switch]$SkipTests = $false,
    [switch]$SkipMcpb = $false,
    [string]$Version = "",
    [switch]$FullOnly = $false,
    [switch]$ReadOnlyOnly = $false,
    [switch]$VersionSuffix = $false
)

$ErrorActionPreference = "Stop"

# Validate mutually exclusive parameters
if ($FullOnly -and $ReadOnlyOnly) {
    Write-Host "ERROR: -FullOnly and -ReadOnlyOnly are mutually exclusive flags." -ForegroundColor Red
    Write-Host "  You cannot specify both flags at the same time." -ForegroundColor Red
    Write-Host "  Use -FullOnly to build only the full package, or -ReadOnlyOnly to build only the read-only package." -ForegroundColor Yellow
    Write-Host "  Omit both flags to build both packages (default behavior)." -ForegroundColor Yellow
    exit 1
}

Write-Host "===============================================================" -ForegroundColor Cyan
Write-Host "  Building Power BI Desktop MCP Server (Complete Build)" -ForegroundColor Cyan
Write-Host "===============================================================" -ForegroundColor Cyan
Write-Host ""

# Use $PSScriptRoot to ensure paths are always relative to the script location
$scriptRoot = $PSScriptRoot
$projectPath = Join-Path $scriptRoot "src\PbiMcpServer\PbiMcpServer.csproj"
$mcpServerTestProjectPath = Join-Path $scriptRoot "src\PbiMcpServer.Tests\PbiMcpServer.Tests.csproj"
$outputDir = Join-Path $scriptRoot "dist\mcp-server"
$mcpbOutputDir = Join-Path $scriptRoot "dist\mcpb"
$tempPackageDir = Join-Path $scriptRoot "dist\mcpb-temp"

# Helper function to get project version
function Get-ProjectVersion {
    param([string]$ProjectPath)
    
    if (-not (Test-Path $ProjectPath)) {
        return $null
    }
    
    $projectContent = Get-Content $ProjectPath -Raw
    if ($projectContent -match '<Version>([^<]+)</Version>') {
        $version = $matches[1].Trim()
        return $version
    }
    
    return $null
}

# Step 1: Clean previous builds
Write-Host "Step 1: Cleaning previous builds..." -ForegroundColor Cyan

# Clean old installer folder (if not locked)
if (Test-Path "dist\installer") {
    try {
        Remove-Item "dist\installer" -Recurse -Force -ErrorAction Stop
        Write-Host "  Removed old installer folder" -ForegroundColor Green
    } catch {
        Write-Host "  Warning: Could not remove dist\installer (may be locked)" -ForegroundColor Yellow
        Write-Host "    Close File Explorer and try deleting manually" -ForegroundColor Gray
    }
}


# Clean MCP server output
if (Test-Path $outputDir) {
    Remove-Item $outputDir -Recurse -Force -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

# Clean MCPB output
if (Test-Path $mcpbOutputDir) {
    Remove-Item $mcpbOutputDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Clean temp package directory
if (Test-Path $tempPackageDir) {
    Remove-Item $tempPackageDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "  Clean completed" -ForegroundColor Green
Write-Host ""

# Step 2: Restore packages
Write-Host "Step 2: Restoring NuGet packages..." -ForegroundColor Cyan
dotnet restore $projectPath
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: Failed to restore packages for PbiMcpServer" -ForegroundColor Red
    exit 1
}
if (Test-Path $mcpServerTestProjectPath) {
    dotnet restore $mcpServerTestProjectPath
    if ($LASTEXITCODE -ne 0) {
        Write-Host "ERROR: Failed to restore packages for PbiMcpServer.Tests" -ForegroundColor Red
        exit 1
    }
}
Write-Host "[OK] Packages restored" -ForegroundColor Green
Write-Host ""

# Step 3: Run tests (unless skipped)
if (-not $SkipTests) {
    Write-Host "Step 3: Running tests..." -ForegroundColor Cyan
    Write-Host "  Running all test projects (Phase 0, Phase 1, Phase 2)..." -ForegroundColor Gray
    
    $allTestsPassed = $true
    $testResults = @()
    
    # Run PbiMcpServer.Tests (includes Phase 0, Phase 1, Phase 2, and Write Engine V2 tests)
    if (Test-Path $mcpServerTestProjectPath) {
        Write-Host "  Running PbiMcpServer.Tests (Phase 0: Validation & Safety, Phase 1: Read Capabilities, Phase 2: Write Capabilities & Write Engine V2)..." -ForegroundColor Gray
        # Windows PowerShell turns anything a program writes to stderr into an error. With "Stop" that would
        # end this script at the first failing test, before it can say which one failed.
        $ErrorActionPreference = "Continue"
        $testOutput = dotnet test $mcpServerTestProjectPath --configuration Release --verbosity normal 2>&1 | Tee-Object -Variable testOutputLines
        $testExitCode = $LASTEXITCODE
        $ErrorActionPreference = "Stop"
        # Extract test count from output (try even if test failed)
        $outputText = $testOutputLines | Out-String
        $total = 0
        $passed = 0
        $skipped = 0
        $parseSuccess = $false
        
        if ($outputText -match "Total tests:\s+(\d+)\s+Passed:\s+(\d+)(?:\s+Skipped:\s+(\d+))?") {
            $total = [int]$matches[1]
            $passed = [int]$matches[2]
            $skipped = if ($matches[3]) { [int]$matches[3] } else { 0 }
            $parseSuccess = $true
        }
        
        if ($testExitCode -ne 0) {
            Write-Host "ERROR: PbiMcpServer.Tests failed" -ForegroundColor Red
            $testOutputLines | ForEach-Object { "$_" } | Where-Object { $_ -match '^\s+Failed \S+\.\S|error [A-Z]+\d+' } |
                Select-Object -Unique | ForEach-Object { Write-Host "  $($_.Trim())" -ForegroundColor Red }
            $allTestsPassed = $false
            # Always populate all fields for consistent output formatting
            $testResults += @{ Project = "PbiMcpServer.Tests"; Status = "Failed"; Total = $total; Passed = $passed; Skipped = $skipped }
        } else {
            # Tests passed (exit code is 0) - exit code is authoritative
            if ($parseSuccess) {
                # Skipped tests are allowed: they need something outside this repository and say so.
                if (($passed + $skipped) -lt $total) {
                    Write-Host "ERROR: Not all tests passed: $passed/$total (Skipped: $skipped)" -ForegroundColor Red
                    $allTestsPassed = $false
                    $testResults += @{ Project = "PbiMcpServer.Tests"; Status = "Failed"; Total = $total; Passed = $passed; Skipped = $skipped }
                } else {
                    $testResults += @{ Project = "PbiMcpServer.Tests"; Status = "Passed"; Total = $total; Passed = $passed; Skipped = $skipped }
                }
            } else {
                # Parsing failed but exit code is 0 - tests passed, just couldn't parse output
                Write-Host "WARNING: Failed to parse test output - using exit code as authoritative source" -ForegroundColor Yellow
                Write-Host "  Test output format may have changed or output was incomplete." -ForegroundColor Yellow
                Write-Host "  Output preview:" -ForegroundColor Yellow
                $testOutputLines | Select-Object -First 10 | ForEach-Object { Write-Host "    $_" -ForegroundColor Gray }
                Write-Host "  Tests passed (exit code: 0) - continuing build" -ForegroundColor Green
                # Tests passed, so mark as passed with unknown counts
                $testResults += @{ Project = "PbiMcpServer.Tests"; Status = "Passed"; Total = 0; Passed = 0; Skipped = 0; Reason = "Output parsing failed, but exit code indicates success" }
            }
        }
    } else {
        Write-Host "  Warning: Test project not found at $mcpServerTestProjectPath" -ForegroundColor Yellow
    }
    
    # Display test summary
    Write-Host ""
    Write-Host "  Test Summary:" -ForegroundColor Cyan
    foreach ($result in $testResults) {
        if ($result.Status -eq "Passed") {
            if ($result.Total) {
                $skippedText = if ($result.Skipped -gt 0) { " (Skipped: $($result.Skipped))" } else { "" }
                Write-Host "    [OK] $($result.Project): $($result.Passed)/$($result.Total) tests passed$skippedText" -ForegroundColor Green
            } else {
                Write-Host "    [OK] $($result.Project): All tests passed" -ForegroundColor Green
            }
        } else {
            $skippedText = if ($result.Skipped -gt 0) { " (Skipped: $($result.Skipped))" } else { "" }
            Write-Host "    [FAIL] $($result.Project): $($result.Passed)/$($result.Total) tests passed$skippedText - BUILD FAILED" -ForegroundColor Red
        }
    }
    
    if (-not $allTestsPassed) {
        Write-Host ""
        Write-Host "ERROR: Not all tests passed - Build stopped!" -ForegroundColor Red
        Write-Host "  Every test must pass or be skipped with a reason. See docs\CONTRIBUTING.md, section 'Skipped tests'." -ForegroundColor Yellow
        Write-Host "  Fix the failing tests before continuing." -ForegroundColor Yellow
        exit 1
    }
    
    Write-Host ""
    Write-Host "[OK] No test failed" -ForegroundColor Green
} else {
    Write-Host "Step 3: Skipping tests (--SkipTests specified)" -ForegroundColor Yellow
}
Write-Host ""

# Step 3.5: Determine the version. This happens after the tests, so that a failed test uses up no number,
# and before the build, because PbiMcpServer.csproj reads the same .version file.
Write-Host "Step 3.5: Determining version..." -ForegroundColor Cyan

# Determine version to use
$versionToUse = $null
$incrementBuildNumber = $false

# Try to get version from .version file first (if it exists)
$versionFile = Join-Path $PSScriptRoot ".version"
if (Test-Path $versionFile) {
    try {
        $versionContent = Get-Content $versionFile -Raw | ConvertFrom-Json
        $baseVersion = $versionContent.BaseVersion.Trim()
        $buildNumber = $versionContent.BuildNumber
        
        # Only increment build number if VersionSuffix flag is used (before constructing version)
        if ($VersionSuffix) {
            $buildNumber = $buildNumber + 1
            $versionContent.BuildNumber = $buildNumber
            $versionContent | ConvertTo-Json | Out-File -FilePath $versionFile -Encoding UTF8 -NoNewline
            $incrementBuildNumber = $true
            Write-Host "  Base Version: $baseVersion" -ForegroundColor Gray
            Write-Host "  Build Number: $($buildNumber - 1) (incremented to $buildNumber)" -ForegroundColor Gray
        } else {
            Write-Host "  Base Version: $baseVersion" -ForegroundColor Gray
            Write-Host "  Build Number: $buildNumber (not incremented, use -VersionSuffix to auto-increment)" -ForegroundColor Gray
        }
        
        # Construct version: Use first 3 parts of BaseVersion + BuildNumber as 4th part
        # Example: BaseVersion "2.0.9.0" + BuildNumber 3 = "2.0.9.3"
        $versionParts = $baseVersion -split '\.'
        if ($versionParts.Length -ge 3) {
            # Take first 3 parts (Major.Minor.Patch) and append BuildNumber
            $major = $versionParts[0]
            $minor = $versionParts[1]
            $patch = $versionParts[2]
            $versionToUse = "$major.$minor.$patch.$buildNumber"
        } elseif ($versionParts.Length -eq 2) {
            # BaseVersion has 2 parts, append 0 for patch and then BuildNumber
            $versionToUse = "$baseVersion.0.$buildNumber"
        } elseif ($versionParts.Length -eq 1) {
            # BaseVersion has 1 part, append 0.0 for minor.patch and then BuildNumber
            $versionToUse = "$baseVersion.0.0.$buildNumber"
        } else {
            # Fallback: use BaseVersion as-is
            $versionToUse = $baseVersion
        }
        
        Write-Host "  Full Version: $versionToUse" -ForegroundColor Green
    } catch {
        Write-Host "  WARNING: Failed to read or parse version file: $($_.Exception.Message)" -ForegroundColor Yellow
        Write-Host "  Falling back to project version" -ForegroundColor Gray
    }
}

# Fallback to project version if .version file not available or failed
if (-not $versionToUse) {
    $projectVersion = if ($Version) { $Version } else { Get-ProjectVersion -ProjectPath $projectPath }
    
    if (-not $projectVersion) {
        Write-Host "  WARNING: Version not found in project file and not provided as parameter" -ForegroundColor Yellow
        Write-Host "  Using default version: 1.0.0.0" -ForegroundColor Yellow
        $versionToUse = "1.0.0.0"
    } else {
        # Ensure version has 4 parts (add .0 if needed)
        $versionParts = $projectVersion -split '\.'
        if ($versionParts.Length -eq 3) {
            $versionToUse = "$projectVersion.0"
        } elseif ($versionParts.Length -eq 2) {
            $versionToUse = "$projectVersion.0.0"
        } elseif ($versionParts.Length -eq 1) {
            $versionToUse = "$projectVersion.0.0.0"
        } else {
            $versionToUse = $projectVersion
        }
        Write-Host "  Project Version: $versionToUse" -ForegroundColor Green
    }
}
Write-Host ""

# Step 4: Build MCP Server
Write-Host "Step 4: Building MCP Server..." -ForegroundColor Cyan
dotnet build $projectPath --configuration Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: Failed to build PbiMcpServer" -ForegroundColor Red
    exit 1
}
Write-Host "[OK] Build completed" -ForegroundColor Green
Write-Host ""

# Step 5: Publish self-contained MCP server
Write-Host "Step 5: Publishing MCP Server (self-contained, single-file)..." -ForegroundColor Cyan
Write-Host "  Using single-file deployment with native DLL extraction enabled" -ForegroundColor Gray
Write-Host "  Optimizations: Compression enabled, Trimming disabled, ReadyToRun enabled, Debug symbols disabled" -ForegroundColor Gray
# The single-file analyzer would add a package to packages.lock.json that depends on the SDK version.
dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $outputDir `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:IncludeAllContentForSelfExtract=true `
    /p:SatelliteResourceLanguages= `
    /p:EnableCompressionInSingleFile=true `
    /p:SelfContained=true `
    /p:PublishTrimmed=false `
    /p:PublishReadyToRun=true `
    /p:EnableSingleFileAnalyzer=false `
    /p:DebugType=none `
    /p:DebugSymbols=false

if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: Failed to publish MCP Server" -ForegroundColor Red
    exit 1
}
Write-Host "[OK] MCP Server published successfully" -ForegroundColor Green
Write-Host ""

# Step 5.5: Always apply version suffix to executable
Write-Host "Step 5.5: Applying version suffix to executable..." -ForegroundColor Cyan

$originalExe = "$outputDir\PbiMcpServerAbisSidecar.exe"
if (-not (Test-Path $originalExe)) {
    Write-Host "ERROR: Published executable not found at $originalExe" -ForegroundColor Red
    exit 1
}

# Create versioned executable and replace the original
$versionedExe = "$outputDir\PbiMcpServerAbisSidecar-$versionToUse.exe"
try {
    Move-Item -Path $originalExe -Destination $versionedExe -Force -ErrorAction Stop
    
    # Validate that the versioned executable was created successfully
    if (-not (Test-Path $versionedExe)) {
        Write-Host "ERROR: Failed to create versioned executable at $versionedExe" -ForegroundColor Red
        Write-Host "  Original executable may have been lost. Check $originalExe" -ForegroundColor Yellow
        exit 1
    }
    
    Write-Host "  Created versioned executable: $(Split-Path $versionedExe -Leaf)" -ForegroundColor Green
    Write-Host "[OK] Version suffix applied" -ForegroundColor Green
    Write-Host ""
} catch {
    Write-Host "ERROR: Failed to move executable to versioned name: $_" -ForegroundColor Red
    Write-Host "  Original executable location: $originalExe" -ForegroundColor Yellow
    Write-Host "  Target location: $versionedExe" -ForegroundColor Yellow
    exit 1
}

# Step 6: Create documentation files
Write-Host "Step 6: Creating documentation..." -ForegroundColor Cyan

# Create README
$readme = @'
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

'@

$readme | Out-File -FilePath "$outputDir\README.txt" -Encoding UTF8

# The AGPL requires that every copy of the program comes with the license text.
Copy-Item -Path (Join-Path $scriptRoot "LICENSE") -Destination "$outputDir\LICENSE.txt" -Force
Copy-Item -Path (Join-Path $scriptRoot "docs\LICENSE_EXCEPTION.md") -Destination "$outputDir\LICENSE_EXCEPTION.md" -Force

# Create example mcp.json
$exampleConfig = @"
{
  "mcpServers": {
    "powerbi-desktop-mcp-server-abis-sidecar": {
      "command": "C:\\Program Files\\PowerBI-MCP\\PbiMcpServerAbisSidecar.exe",
      "args": []
    }
  }
}
"@

$exampleConfig | Out-File -FilePath "$outputDir\mcp.json.example" -Encoding UTF8

Write-Host "[OK] Documentation created" -ForegroundColor Green
Write-Host ""

# Step 7: Build .mcpb packages (unless skipped)
if (-not $SkipMcpb) {
    Write-Host "Step 7: Building .mcpb packages..." -ForegroundColor Cyan
    
    # Use the same version that was used for the executable (Step 3.5)
    # This ensures package manifest version matches the executable version
    if (-not $versionToUse) {
        Write-Host "  WARNING: Version not determined in Step 3.5" -ForegroundColor Yellow
        Write-Host "  Falling back to project version..." -ForegroundColor Yellow
        $projectVersion = if ($Version) { $Version } else { Get-ProjectVersion -ProjectPath $projectPath }
        
        if (-not $projectVersion) {
            Write-Host "  WARNING: Version not found in project file and not provided as parameter" -ForegroundColor Yellow
            Write-Host "  Using default version: 1.0.0.0" -ForegroundColor Yellow
            $versionToUse = "1.0.0.0"
        } else {
            # Ensure version has 4 parts (normalize like in Step 3.5)
            $versionParts = $projectVersion -split '\.'
            if ($versionParts.Length -eq 3) {
                $versionToUse = "$projectVersion.0"
            } elseif ($versionParts.Length -eq 2) {
                $versionToUse = "$projectVersion.0.0"
            } elseif ($versionParts.Length -eq 1) {
                $versionToUse = "$projectVersion.0.0.0"
            } else {
                $versionToUse = $projectVersion
            }
            Write-Host "  Project Version (normalized): $versionToUse" -ForegroundColor Green
        }
    }
    
    # Use versionToUse for consistency (matches executable version from Step 3.5)
    $packageVersion = $versionToUse
    Write-Host "  Package Version: $packageVersion (matches executable version)" -ForegroundColor Green
    
    # Create output directory
    New-Item -ItemType Directory -Path $mcpbOutputDir -Force | Out-Null
    
    # Generate manifest function
    function New-McpbManifest {
        param(
            [string]$Version,
            [bool]$ReadOnly
        )
        
        if ($ReadOnly) {
            $description = "MCP Server for Power BI Desktop (Read-Only) - Enables Claude Desktop and other MCP-compatible AI tools to interact with your Power BI Desktop models. View and analyze models, run DAX queries, and inspect metadata."
        } else {
            $description = "MCP Server for Power BI Desktop - Enables Claude Desktop and other MCP-compatible AI tools to interact with your Power BI Desktop models. Features model discovery, DAX query execution, measure management, and full model access."
        }
        
        $manifest = @{
            manifest_version = "0.3"
            name = "powerbi-desktop-mcp-abis-sidecar"
            version = $Version
            description = $description
            author = @{
                name = "ABIS B.V."
            }
            server = @{
                type = "binary"
                entry_point = "PbiMcpServerAbisSidecar.exe"
                mcp_config = @{
                    command = '${__dirname}/PbiMcpServerAbisSidecar.exe'
                    args = @()
                }
            }
        }
        
        return ($manifest | ConvertTo-Json -Depth 10)
    }
    
    # Create package function
    function New-McpbPackage {
        param(
            [string]$PackageName,
            [string]$ManifestJson,
            [string]$SourceExe,
            [string]$OutputDir
        )
        
        # Create temporary package directory
        $tempDir = "$tempPackageDir\$PackageName"
        if (Test-Path $tempDir) {
            Remove-Item $tempDir -Recurse -Force
        }
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
        
        # Copy executable
        Copy-Item -Path $SourceExe -Destination "$tempDir\PbiMcpServerAbisSidecar.exe" -Force
        Copy-Item -Path (Join-Path $scriptRoot "LICENSE") -Destination "$tempDir\LICENSE.txt" -Force
        Copy-Item -Path (Join-Path $scriptRoot "docs\LICENSE_EXCEPTION.md") -Destination "$tempDir\LICENSE_EXCEPTION.md" -Force
        
        # Write manifest
        $ManifestJson | Out-File -FilePath "$tempDir\manifest.json" -Encoding UTF8 -NoNewline
        
        # Create ZIP archive
        $zipPath = "$OutputDir\$PackageName.mcpb"
        if (Test-Path $zipPath) {
            Remove-Item $zipPath -Force
        }
        
        # Use .NET compression to create ZIP
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory($tempDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
        
        # Clean up temp directory
        Remove-Item $tempDir -Recurse -Force
        
        return $zipPath
    }
    
    # Validate package function
    function Test-McpbPackage {
        param([string]$PackagePath)
        
        if (-not (Test-Path $PackagePath)) {
            return @{ IsValid = $false; Message = "Package file does not exist" }
        }
        
        # Check if it's a valid ZIP
        try {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $zip = [System.IO.Compression.ZipFile]::OpenRead($PackagePath)
            
            $hasManifest = $false
            $hasExe = $false
            
            foreach ($entry in $zip.Entries) {
                if ($entry.Name -eq "manifest.json") {
                    $hasManifest = $true
                    
                    # Validate manifest JSON
                    $stream = $entry.Open()
                    $reader = New-Object System.IO.StreamReader($stream)
                    $manifestContent = $reader.ReadToEnd()
                    $reader.Close()
                    $stream.Close()
                    
                    try {
                        $manifest = $manifestContent | ConvertFrom-Json
                        if (-not $manifest.version) {
                            $zip.Dispose()
                            return @{ IsValid = $false; Message = "manifest.json missing version" }
                        }
                    } catch {
                        $zip.Dispose()
                        return @{ IsValid = $false; Message = "manifest.json is invalid JSON: $_" }
                    }
                }
                if ($entry.Name -eq "PbiMcpServerAbisSidecar.exe") {
                    $hasExe = $true
                }
            }
            
            $zip.Dispose()
            
            if (-not $hasManifest) {
                return @{ IsValid = $false; Message = "Package missing manifest.json" }
            }
            if (-not $hasExe) {
                return @{ IsValid = $false; Message = "Package missing PbiMcpServerAbisSidecar.exe" }
            }
            
            return @{ IsValid = $true; Message = "Valid" }
        } catch {
            return @{ IsValid = $false; Message = "Invalid ZIP file: $_" }
        }
    }
    
    # Use the versioned executable (created in Step 5.5)
    $mcpServerExe = "$outputDir\PbiMcpServerAbisSidecar-$versionToUse.exe"
    if (-not (Test-Path $mcpServerExe)) {
        Write-Host "  [ERROR] Versioned executable not found: $mcpServerExe" -ForegroundColor Red
        exit 1
    }
    $packagesCreated = @()
    
    # Create full version (unless ReadOnlyOnly is specified)
    if (-not $ReadOnlyOnly) {
        Write-Host "  Creating full version package..." -ForegroundColor Yellow
        $fullManifest = New-McpbManifest -Version $packageVersion -ReadOnly $false
        $fullPackageName = "powerbi-desktop-mcp-abis-sidecar-$packageVersion"
        $fullPackagePath = New-McpbPackage -PackageName $fullPackageName -ManifestJson $fullManifest -SourceExe $mcpServerExe -OutputDir $mcpbOutputDir
        $packagesCreated += $fullPackagePath
        Write-Host "    [OK] Created: $fullPackageName.mcpb" -ForegroundColor Green
    }
    
    # Create read-only version (unless FullOnly is specified)
    if (-not $FullOnly) {
        Write-Host "  Creating read-only version package..." -ForegroundColor Yellow
        $readOnlyManifest = New-McpbManifest -Version $packageVersion -ReadOnly $true
        $readOnlyPackageName = "powerbi-desktop-mcp-abis-sidecar-readonly-$packageVersion"
        $readOnlyPackagePath = New-McpbPackage -PackageName $readOnlyPackageName -ManifestJson $readOnlyManifest -SourceExe $mcpServerExe -OutputDir $mcpbOutputDir
        $packagesCreated += $readOnlyPackagePath
        Write-Host "    [OK] Created: $readOnlyPackageName.mcpb" -ForegroundColor Green
    }
    
    Write-Host ""
    
    # Validate packages
    Write-Host "  Validating packages..." -ForegroundColor Yellow
    $allValid = $true
    foreach ($package in $packagesCreated) {
        $result = Test-McpbPackage -PackagePath $package
        if ($result.IsValid) {
            Write-Host "    [OK] $(Split-Path $package -Leaf): Valid" -ForegroundColor Green
        } else {
            Write-Host "    [ERROR] $(Split-Path $package -Leaf): $($result.Message)" -ForegroundColor Red
            $allValid = $false
        }
    }
    
    if (-not $allValid) {
        Write-Host ""
        Write-Host "ERROR: Package validation failed" -ForegroundColor Red
        exit 1
    }
    
    Write-Host "[OK] .mcpb packages created and validated" -ForegroundColor Green
} else {
    Write-Host "Step 7: Skipping .mcpb package creation (--SkipMcpb specified)" -ForegroundColor Yellow
}
Write-Host ""

# Step 8: Removed - MSI Installer build removed
Write-Host "Step 8: Skipped (MSI installer removed from project)" -ForegroundColor Gray
Write-Host ""

# Step 9: Clean up temp directory
if (Test-Path $tempPackageDir) {
    Remove-Item $tempPackageDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Step 10: Show results
Write-Host "===============================================================" -ForegroundColor Green
Write-Host "  Build Complete!" -ForegroundColor Green
Write-Host "===============================================================" -ForegroundColor Green
Write-Host ""

# Show versioned executable (always created now)
$versionedExes = Get-ChildItem $outputDir -Filter "PbiMcpServerAbisSidecar-*.exe" -File | Sort-Object Name -Descending
if ($versionedExes) {
    $latestVersioned = $versionedExes[0]
    Write-Host "MCP Server:" -ForegroundColor Cyan
    Write-Host "  Location: $($latestVersioned.FullName)" -ForegroundColor White
    $mcpServerSizeMB = [math]::Round($latestVersioned.Length / 1MB, 2)
    Write-Host ('  Size: ' + $mcpServerSizeMB.ToString() + ' MB') -ForegroundColor White
    Write-Host ""
} else {
    # Fallback to original if no versioned found (shouldn't happen, but just in case)
    $mcpServerFile = "$outputDir\PbiMcpServerAbisSidecar.exe"
    if (Test-Path $mcpServerFile) {
        $mcpServerInfo = Get-Item $mcpServerFile
        Write-Host "MCP Server:" -ForegroundColor Cyan
        Write-Host "  Location: $($mcpServerInfo.FullName)" -ForegroundColor White
        $mcpServerSizeMB = [math]::Round($mcpServerInfo.Length / 1MB, 2)
        Write-Host ('  Size: ' + $mcpServerSizeMB.ToString() + ' MB') -ForegroundColor White
        Write-Host ""
    }
}

Write-Host "Files in dist\mcp-server:" -ForegroundColor Yellow
Get-ChildItem $outputDir -File | ForEach-Object {
    $sizeMB = [math]::Round($_.Length / 1MB, 2)
    $isVersioned = $_.Name -match 'PbiMcpServerAbisSidecar-\d+\.\d+\.\d+\.\d+\.exe'
    if ($isVersioned) {
        Write-Host "  - $($_.Name) ($sizeMB MB)" -ForegroundColor Green
    } else {
        Write-Host "  - $($_.Name) ($sizeMB MB)" -ForegroundColor White
    }
}
Write-Host ""

if (-not $SkipMcpb -and (Test-Path $mcpbOutputDir)) {
    Write-Host "Packages in dist\mcpb:" -ForegroundColor Yellow
    Get-ChildItem $mcpbOutputDir -File | ForEach-Object {
        $sizeMB = [math]::Round($_.Length / 1MB, 2)
        Write-Host "  - $($_.Name) ($sizeMB MB)" -ForegroundColor White
        Write-Host "    Location: $($_.FullName)" -ForegroundColor Gray
    }
    Write-Host ""
}


Write-Host "Next Steps:" -ForegroundColor Yellow
if ($versionedExes) {
    $exeName = $versionedExes[0].Name
    Write-Host "  1. Copy $exeName to a permanent location" -ForegroundColor White
} else {
    Write-Host "  1. Copy PbiMcpServerAbisSidecar-*.exe to a permanent location" -ForegroundColor White
}
Write-Host "  2. Configure Claude Desktop mcp.json (see README.txt)" -ForegroundColor White
if (-not $SkipMcpb) {
    Write-Host "  3. Or double-click a .mcpb file to install in Claude Desktop" -ForegroundColor White
    Write-Host "  4. Restart Claude Desktop" -ForegroundColor White
} else {
    Write-Host "  3. Restart Claude Desktop" -ForegroundColor White
}
Write-Host ""
