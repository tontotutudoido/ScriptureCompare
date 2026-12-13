@echo off
setlocal
if not exist "%~dp0obj\image-preview-fix\bin\ScriptureCompare.exe" (
    echo Build the current preview first. See docs/validation/image-usability-2026-12-06/README.md.
    pause
    exit /b 1
)
start "" /d "%~dp0obj\image-preview-fix\bin" "%~dp0obj\image-preview-fix\bin\ScriptureCompare.exe" --profile-directory "%~dp0local-data\phase1-final-preview-2026-12-06"
endlocal
