@echo off
setlocal
if not exist "%~dp0obj\ui-design-build\bin\ScriptureCompare.exe" (
    echo Build the local UI preview first. See docs/design/main-window-2026-12-05/README.md.
    pause
    exit /b 1
)
start "" /d "%~dp0obj\ui-design-build\bin" "%~dp0obj\ui-design-build\bin\ScriptureCompare.exe" --profile-directory "%~dp0local-data\ui-design-preview-latest"
endlocal
