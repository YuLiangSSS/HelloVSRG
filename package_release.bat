@echo off
setlocal EnableExtensions

rem Build a clean Windows x64 release zip from an existing .\build folder.
rem This does not modify .\build; it only writes HelloVSRG-Windows-x64-Release.zip.

cd /d "%~dp0"

echo [1/1] Packaging clean release zip...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package_release.ps1" -BuildDir "%~dp0build" -OutputZip "%~dp0build\HelloVSRG-Windows-x64-Release.zip"
if errorlevel 1 (
    echo.
    echo [ERROR] Clean release packaging failed.
    echo.
    pause
    exit /b 1
)

echo.
echo [DONE] Clean release zip is ready in the build folder.
echo.
pause
exit /b 0
