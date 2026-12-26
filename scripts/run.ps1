param(
    [string]$DependsRoot = "C:\depends",
    [string[]]$Arguments = @()
)

$workspace = Split-Path -Parent $PSScriptRoot
$environment = Join-Path $DependsRoot "WebView2\fixed\158.0.4370.61\Microsoft.WebView2.FixedVersionRuntime.158.0.4370.61.x64"
$executable = Join-Path $workspace "src\MarkdownReader.App\bin\Debug\net10.0-windows10.0.19041.0\MarkdownReader.exe"

$env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = $environment
& $executable @Arguments
