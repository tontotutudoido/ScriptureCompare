param([switch]$IncludeSources)
$ErrorActionPreference = "Stop"

if (-not (Get-Command python -ErrorAction SilentlyContinue)) {
    throw "Python 3.11 or newer is required to verify the fixed native dependencies."
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK is required to build the independent SWORD adapter."
}
python (Join-Path $PSScriptRoot "prepare_runtime.py")
if ($LASTEXITCODE -ne 0) { throw "SWORD native dependency verification failed." }
if ($IncludeSources) {
    python (Join-Path $PSScriptRoot "dependency-notices\fetch_sources.py")
    if ($LASTEXITCODE -ne 0) { throw "SWORD dependency source verification failed." }
}
dotnet publish (Join-Path $PSScriptRoot "SwordExport\SwordExport.csproj") `
    -c Release -r win-x64 --self-contained true --ignore-failed-sources -p:NuGetAudit=false `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false `
    -o (Join-Path $PSScriptRoot "runtime")
if ($LASTEXITCODE -ne 0) { throw "The independent SWORD adapter build failed." }
