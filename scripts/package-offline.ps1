param(
    [string]$DependsRoot = "C:\depends"
)

$ErrorActionPreference = "Stop"
$workspace = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $workspace "artifacts"
$dist = Join-Path $workspace "dist"
$fullPublish = Join-Path $artifacts "publish-self-contained"
$offlinePublish = Join-Path $artifacts "publish-offline"
$fixedRuntimeRoot = Join-Path $DependsRoot "WebView2\fixed"

if (-not (Test-Path (Join-Path $fullPublish "MarkdownReader.exe"))) {
    throw "Run scripts\build.ps1 before creating the offline package."
}

$fixedExecutable = Get-ChildItem -Path $fixedRuntimeRoot -Filter msedgewebview2.exe -File -Recurse |
    Sort-Object LastWriteTimeUtc -Descending |
    Select-Object -First 1
if (-not $fixedExecutable) {
    throw "No WebView2 Fixed Version runtime was found under $fixedRuntimeRoot."
}

if (Test-Path $offlinePublish) {
    $resolved = [System.IO.Path]::GetFullPath($offlinePublish)
    if (-not $resolved.StartsWith([System.IO.Path]::GetFullPath($artifacts), [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clear a path outside artifacts: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $offlinePublish | Out-Null
Copy-Item -Path (Join-Path $fullPublish "*") -Destination $offlinePublish -Recurse -Force

$runtimeSource = Split-Path -Parent $fixedExecutable.FullName
$runtimeTarget = Join-Path $offlinePublish "WebView2Runtime\current"
Copy-Item -LiteralPath $runtimeSource -Destination $runtimeTarget -Recurse -Force

Copy-Item -LiteralPath (Join-Path $workspace "docs\OFFLINE-README.txt") -Destination (Join-Path $offlinePublish "README-OFFLINE.txt") -Force

New-Item -ItemType Directory -Force -Path $dist | Out-Null
$zip = Join-Path $dist "MarkdownReader-offline-win-x64.zip"
if (Test-Path $zip) {
    Remove-Item -LiteralPath $zip -Force
}
Compress-Archive -Path (Join-Path $offlinePublish "*") -DestinationPath $zip -CompressionLevel Optimal
Write-Output "Offline package: $zip"
