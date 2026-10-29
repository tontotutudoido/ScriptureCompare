$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK was not found."
}

dotnet build (Join-Path $projectRoot "ScriptureCompare.sln") -c Debug
dotnet run --project (Join-Path $projectRoot "tests\ScriptureCompare.Core.Tests\ScriptureCompare.Core.Tests.csproj") -c Debug
