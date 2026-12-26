param(
    [string]$DependsRoot = "C:\depends",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$workspace = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $DependsRoot "DotNet\sdk\dotnet.exe"
$nodeRoot = Join-Path $DependsRoot "Node\node-v24.23.0-win-x64"
$frontendDependencies = Join-Path $DependsRoot "Node\MarkdownReader"
$frontendNodeModules = Join-Path $frontendDependencies "node_modules"
$frontendProject = Join-Path $workspace "src\MarkdownReader.Web"
$frontendLink = Join-Path $frontendProject "node_modules"
$artifacts = Join-Path $workspace "artifacts"
$dist = Join-Path $workspace "dist"
$litePublish = Join-Path $artifacts "publish-lite"
$fullPublish = Join-Path $artifacts "publish-self-contained"

& (Join-Path $PSScriptRoot "setup-dependencies.ps1") -DependsRoot $DependsRoot
& (Join-Path $PSScriptRoot "generate-icon.ps1")

$env:DOTNET_ROOT = Split-Path -Parent $dotnet
$env:NUGET_PACKAGES = Join-Path $DependsRoot "NuGet\packages"
$env:NUGET_HTTP_CACHE_PATH = Join-Path $DependsRoot "NuGet\http-cache"
$env:DOTNET_CLI_HOME = Join-Path $DependsRoot "DotNet\home"
$env:npm_config_cache = Join-Path $DependsRoot "Node\npm-cache"
$env:PATH = "$nodeRoot;$env:DOTNET_ROOT;$env:PATH"

New-Item -ItemType Directory -Force -Path $frontendDependencies | Out-Null
Copy-Item -LiteralPath (Join-Path $frontendProject "package.json") -Destination (Join-Path $frontendDependencies "package.json") -Force
& (Join-Path $nodeRoot "npm.cmd") install --prefix $frontendDependencies --no-audit --no-fund
Copy-Item -LiteralPath (Join-Path $frontendDependencies "package-lock.json") -Destination (Join-Path $frontendProject "package-lock.json") -Force

if (-not (Test-Path $frontendLink)) {
    New-Item -ItemType Junction -Path $frontendLink -Target $frontendNodeModules | Out-Null
}

Push-Location $frontendProject
try {
    & (Join-Path $nodeRoot "npm.cmd") run build
}
finally {
    Pop-Location
}

& $dotnet restore (Join-Path $workspace "MarkdownReader.slnx")
& $dotnet restore (Join-Path $workspace "src\MarkdownReader.App\MarkdownReader.App.csproj") -r win-x64
& $dotnet build (Join-Path $workspace "MarkdownReader.slnx") -c Release --no-restore

if (-not $SkipTests) {
    & $dotnet test (Join-Path $workspace "tests\MarkdownReader.Core.Tests\MarkdownReader.Core.Tests.csproj") -c Release --no-build
}

foreach ($publishPath in @($litePublish, $fullPublish)) {
    if (Test-Path $publishPath) {
        $resolved = [System.IO.Path]::GetFullPath($publishPath)
        if (-not $resolved.StartsWith([System.IO.Path]::GetFullPath($artifacts), [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to clear publish path outside artifacts: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

& $dotnet publish (Join-Path $workspace "src\MarkdownReader.App\MarkdownReader.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained false `
    --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -o $litePublish

& $dotnet publish (Join-Path $workspace "src\MarkdownReader.App\MarkdownReader.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -o $fullPublish

Get-ChildItem -Path $litePublish, $fullPublish -Filter "Microsoft.Web.WebView2.*.xml" -File |
    Remove-Item -Force

Copy-Item -LiteralPath (Join-Path $workspace "docs\PORTABLE-README.txt") -Destination (Join-Path $litePublish "README.txt") -Force
Copy-Item -LiteralPath (Join-Path $workspace "docs\PORTABLE-README.txt") -Destination (Join-Path $fullPublish "README.txt") -Force
Copy-Item -LiteralPath (Join-Path $workspace "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $litePublish "THIRD-PARTY-NOTICES.md") -Force
Copy-Item -LiteralPath (Join-Path $workspace "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $fullPublish "THIRD-PARTY-NOTICES.md") -Force

New-Item -ItemType Directory -Force -Path $dist | Out-Null
$liteZip = Join-Path $dist "MarkdownReader-lite-win-x64.zip"
$fullZip = Join-Path $dist "MarkdownReader-self-contained-win-x64.zip"
foreach ($zip in @($liteZip, $fullZip)) {
    if (Test-Path $zip) {
        Remove-Item -LiteralPath $zip -Force
    }
}

Compress-Archive -Path (Join-Path $litePublish "*") -DestinationPath $liteZip -CompressionLevel Optimal
Compress-Archive -Path (Join-Path $fullPublish "*") -DestinationPath $fullZip -CompressionLevel Optimal

Write-Output "Build complete."
Write-Output "Lite: $liteZip"
Write-Output "Self-contained: $fullZip"
