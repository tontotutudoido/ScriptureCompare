@echo off
setlocal
if not exist "%~dp0obj\ui-111-release-tests\bin\ScriptureCompare.exe" (
    echo Build the local UI preview first. See docs/design/inner-menu-2026-12-05/README.md.
    pause
    exit /b 1
)
start "" /d "%~dp0obj\ui-111-release-tests\bin" "%~dp0obj\ui-111-release-tests\bin\ScriptureCompare.exe" --profile-directory "%~dp0local-data\inner-ui-preview-2026-12-05"
endlocal
