$ErrorActionPreference = "Stop"

$projectRoot = $PSScriptRoot
$releaseRoot = Join-Path $projectRoot "release"
$publishRoot = Join-Path $releaseRoot "ScriptureCompare-Windows-x64"
$zipPath = Join-Path $releaseRoot "ScriptureCompare-Windows-x64.zip"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK was not found. Install the SDK, not only the Runtime."
}

Write-Host "Running core tests..."
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.Core.Tests\ScriptureCompare.Core.Tests.csproj") -c Release
if ($LASTEXITCODE -ne 0) {
    throw "Core tests failed. Publishing has been stopped."
}

if (Test-Path $publishRoot) {
    Remove-Item $publishRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null

Write-Host "Publishing the self-contained Windows x64 app..."
dotnet publish (Join-Path $projectRoot "src\ScriptureCompare.App\ScriptureCompare.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $publishRoot
if ($LASTEXITCODE -ne 0) {
    throw "The Windows publish command failed. No release ZIP was generated."
}

$publishedBible = Join-Path $publishRoot "CHI_US_corrected.spb"
if (-not (Test-Path $publishedBible)) {
    Copy-Item (Join-Path $projectRoot "data\CHI_US_corrected.spb") $publishedBible -Force
}
$guide = Join-Path $projectRoot "首次使用.txt"
if (Test-Path $guide) {
    Copy-Item $guide (Join-Path $publishRoot "First-Use.txt") -Force
}

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Compress-Archive -Path (Join-Path $publishRoot "*") -DestinationPath $zipPath -CompressionLevel Optimal

if (-not (Test-Path (Join-Path $publishRoot "ScriptureCompare.exe"))) {
    throw "Portable build failed: ScriptureCompare.exe was not generated."
}
if (-not (Test-Path $publishedBible)) {
    throw "Portable build failed: CHI_US_corrected.spb was not included."
}

Write-Host "Complete: $zipPath"
