$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK was not found."
}

dotnet build (Join-Path $projectRoot "ScriptureCompare.sln") -c Debug
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.Core.Tests\ScriptureCompare.Core.Tests.csproj") -c Debug
if ($LASTEXITCODE -ne 0) { throw "Core tests failed." }
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.App.Tests\ScriptureCompare.App.Tests.csproj") -c Debug
if ($LASTEXITCODE -ne 0) { throw "App tests failed." }
