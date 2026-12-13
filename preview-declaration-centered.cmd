@echo off
setlocal
set "SC_CENTERED_PREVIEW=%~dp0obj\centered-declaration-tests\bin\ScriptureCompare.exe"
if not exist "%SC_CENTERED_PREVIEW%" (
  echo Preview build not found. Rebuild the centered declaration preview first.
  exit /b 1
)
start "" /D "%~dp0" "%SC_CENTERED_PREVIEW%" --profile-directory "%~dp0local-data\declaration-centered-preview-2026-12-06"
