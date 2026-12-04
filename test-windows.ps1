$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK was not found."
}

& (Join-Path $projectRoot "tools\sword\build-sword.ps1")

dotnet build (Join-Path $projectRoot "ScriptureCompare.sln") -c Debug --ignore-failed-sources -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.Core.Tests\ScriptureCompare.Core.Tests.csproj") -c Debug --no-restore
if ($LASTEXITCODE -ne 0) { throw "Core tests failed." }
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.App.Tests\ScriptureCompare.App.Tests.csproj") -c Debug --no-restore
if ($LASTEXITCODE -ne 0) { throw "App tests failed." }
