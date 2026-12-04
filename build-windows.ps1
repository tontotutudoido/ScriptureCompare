param(
    [string]$SevenZip = "",
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
if (-not (Get-Command python -ErrorAction SilentlyContinue)) {
    throw "Python 3.11 or newer was not found."
}
$buildArguments = @((Join-Path $PSScriptRoot "installer\build_release.py"))
if ($SevenZip) { $buildArguments += @("--sevenzip", $SevenZip) }
if ($SkipTests) { $buildArguments += "--skip-tests" }
python @buildArguments
if ($LASTEXITCODE -ne 0) {
    throw "The Windows release build failed. Review the step log shown above."
}
