param(
    [string]$DependsRoot = "C:\depends"
)

$ErrorActionPreference = "Stop"

$dotnetVersion = "10.0.404"
$nodeVersion = "24.23.0"
$webViewVersion = "158.0.4370.61"

$dotnetRoot = Join-Path $DependsRoot "DotNet"
$nodeRoot = Join-Path $DependsRoot "Node"
$nugetRoot = Join-Path $DependsRoot "NuGet"
$webViewRoot = Join-Path $DependsRoot "WebView2"

$dotnetSdk = Join-Path $dotnetRoot "sdk\dotnet.exe"
$nodeExe = Join-Path $nodeRoot "node-v$nodeVersion-win-x64\node.exe"
$fixedRuntimeExecutable = Join-Path $webViewRoot "fixed\$webViewVersion\Microsoft.WebView2.FixedVersionRuntime.$webViewVersion.x64\msedgewebview2.exe"

New-Item -ItemType Directory -Force -Path $dotnetRoot, $nodeRoot, $nugetRoot, $webViewRoot | Out-Null

if (-not (Test-Path $dotnetSdk)) {
    $archive = Join-Path $dotnetRoot "dotnet-sdk-$dotnetVersion-win-x64.zip"
    if (-not (Test-Path $archive)) {
        curl.exe -L --fail --retry 3 -o $archive "https://builds.dotnet.microsoft.com/dotnet/Sdk/$dotnetVersion/dotnet-sdk-$dotnetVersion-win-x64.zip"
    }

    $extractRoot = Join-Path $dotnetRoot "sdk"
    New-Item -ItemType Directory -Force -Path $extractRoot | Out-Null
    tar -xf $archive -C $extractRoot
}

if (-not (Test-Path $nodeExe)) {
    $archive = Join-Path $nodeRoot "node-v$nodeVersion-win-x64.zip"
    if (-not (Test-Path $archive)) {
        curl.exe -L --fail --retry 3 -o $archive "https://nodejs.org/dist/v$nodeVersion/node-v$nodeVersion-win-x64.zip"
    }

    tar -xf $archive -C $nodeRoot
}

$npmCache = Join-Path $nodeRoot "npm-cache"
$frontendDependencies = Join-Path $nodeRoot "MarkdownReader"
New-Item -ItemType Directory -Force -Path $npmCache, $frontendDependencies, (Join-Path $nugetRoot "packages"), (Join-Path $nugetRoot "http-cache") | Out-Null

$evergreenInstaller = Join-Path $webViewRoot "MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
if (-not (Test-Path $evergreenInstaller)) {
    curl.exe -L --fail --retry 3 -o $evergreenInstaller "https://go.microsoft.com/fwlink/?linkid=2124703"
}

if (-not (Test-Path $fixedRuntimeExecutable)) {
    $cab = Join-Path $webViewRoot "Microsoft.WebView2.FixedVersionRuntime.$webViewVersion.x64.cab"
    if (-not (Test-Path $cab)) {
        curl.exe -L --fail --retry 3 -o $cab "https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/fb04cb1e-4719-4b6d-adbd-c0733f160944/Microsoft.WebView2.FixedVersionRuntime.$webViewVersion.x64.cab"
    }

    $extractRoot = Join-Path $webViewRoot "fixed\$webViewVersion"
    New-Item -ItemType Directory -Force -Path $extractRoot | Out-Null
    expand.exe -F:* $cab $extractRoot | Out-Null
}

Write-Output "Dependencies are ready under $DependsRoot."
