@echo off
setlocal EnableExtensions

rem ===================================================================
rem  HelloVSRG - build a Windows x64 release into .\build
rem
rem  Double-click this file. It checks the .NET 8 environment, restores
rem  NuGet packages, exports the Godot project, and copies the runtime
rem  data directories next to the exported executable.
rem
rem  The export is written to a temporary folder first, so a failed
rem  export does not destroy the previous build.
rem ===================================================================

cd /d "%~dp0"

rem ---- Edit this if your Godot is somewhere else ----
set "GODOT=D:\Godot Engine - .NET\Godot_v4.7.2-stable_mono_win64.exe"

set "PROJECT=%~dp0HelloVSRG.csproj"
set "BUILD=%~dp0build"
set "STAGE=%TEMP%\HelloVSRG_build_stage"
set "LOG=%BUILD%\build.log"

echo [1/6] Checking .NET 8.0 environment...

where dotnet >nul 2>&1
if errorlevel 1 goto :missing_dotnet

dotnet --list-runtimes 2>nul | findstr /C:"Microsoft.NETCore.App 8." >nul
if errorlevel 1 goto :missing_dotnet8

set "HAS_DOTNET_SDK="
for /f "tokens=1 delims=." %%V in ('dotnet --list-sdks 2^>nul') do (
    if %%V GEQ 8 set "HAS_DOTNET_SDK=1"
)
if not defined HAS_DOTNET_SDK goto :missing_sdk

echo       OK: .NET 8.0 runtime detected.
echo.

echo [2/6] Checking Godot and export templates...
if not exist "%GODOT%" (
    echo [ERROR] Godot not found:
    echo         %GODOT%
    echo         Open build.bat with Notepad and fix the GODOT path.
    echo.
    pause
    exit /b 1
)

set "TEMPLATES=%APPDATA%\Godot\export_templates\4.7.2.stable.mono"
if not exist "%TEMPLATES%\windows_release_x86_64.exe" (
    echo [ERROR] The Godot 4.7.2 .NET export template is missing.
    echo         Open the project in the Godot editor and use
    echo         Editor - Manage Export Templates - Download and Install.
    echo.
    pause
    exit /b 1
)
echo       OK: Godot and export template found.
echo.

echo [3/6] Restoring NuGet packages...
rem dotnet restore is incremental: it verifies project.assets.json and the
rem global package cache, then downloads only what is missing.
dotnet restore "%PROJECT%" --nologo --verbosity minimal
if errorlevel 1 (
    echo.
    echo [ERROR] NuGet restore failed. See the messages above.
    echo.
    pause
    exit /b 1
)
echo       OK: NuGet packages are restored.
echo.

echo [4/6] Exporting Windows x64 release...
echo       This can take a minute; details go to build\build.log.
if not exist "%BUILD%" mkdir "%BUILD%"
if errorlevel 1 goto :build_dir_failed

rem Keep Godot from scanning its own output directory as project assets.
if not exist "%BUILD%\.gdignore" type nul > "%BUILD%\.gdignore"

if exist "%STAGE%" rmdir /s /q "%STAGE%"
if exist "%STAGE%" goto :stage_failed
mkdir "%STAGE%"
if errorlevel 1 goto :stage_failed

"%GODOT%" --headless --path "%~dp0." --export-release "Windows Desktop" "%STAGE%\HelloVSRG.exe" > "%LOG%" 2>&1
if errorlevel 1 goto :export_failed
if not exist "%STAGE%\HelloVSRG.exe" goto :export_failed
if not exist "%STAGE%\HelloVSRG.pck" goto :export_failed
if not exist "%STAGE%\data_HelloVSRG_windows_x86_64" goto :export_failed
echo       OK: Export completed.
echo.

echo [5/6] Updating build output and game data...
move /y "%STAGE%\HelloVSRG.exe" "%BUILD%\HelloVSRG.exe" >nul
if errorlevel 1 goto :copy_failed

move /y "%STAGE%\HelloVSRG.pck" "%BUILD%\HelloVSRG.pck" >nul
if errorlevel 1 goto :copy_failed

robocopy "%STAGE%\data_HelloVSRG_windows_x86_64" "%BUILD%\data_HelloVSRG_windows_x86_64" /MIR /NFL /NDL /NJH /NJS /NP >nul
if errorlevel 8 goto :copy_failed

if not exist "%BUILD%\Cache" mkdir "%BUILD%\Cache"

if exist "%~dp0Mapset" (
    robocopy "%~dp0Mapset" "%BUILD%\Mapset" /MIR /NFL /NDL /NJH /NJS /NP >nul
    if errorlevel 8 goto :copy_failed
)
if exist "%~dp0Skin" (
    robocopy "%~dp0Skin" "%BUILD%\Skin" /MIR /NFL /NDL /NJH /NJS /NP >nul
    if errorlevel 8 goto :copy_failed
)
if exist "%~dp0HudAssets" (
    robocopy "%~dp0HudAssets" "%BUILD%\HudAssets" /MIR /NFL /NDL /NJH /NJS /NP >nul
    if errorlevel 8 goto :copy_failed
)
if exist "%STAGE%" rmdir /s /q "%STAGE%"
echo       OK: Build folder updated.
echo.

echo [6/6] Done.
echo.
echo   EXE: %BUILD%\HelloVSRG.exe
echo   PCK: %BUILD%\HelloVSRG.pck
echo   Data: %BUILD%\data_HelloVSRG_windows_x86_64
echo.
echo   Keep the whole build folder together when distributing the game.
echo.
pause
exit /b 0

:missing_dotnet
echo.
echo [ERROR] The dotnet command was not found.
echo         Install the .NET 8.0 SDK (it includes the runtime) from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run build.bat again.
echo.
pause
exit /b 1

:missing_dotnet8
echo.
echo [ERROR] .NET 8.0 runtime was not found.
echo         Install the .NET 8.0 Runtime (x64) from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run build.bat again.
echo.
pause
exit /b 1

:missing_sdk
echo.
echo [ERROR] No compatible .NET SDK was found.
echo         Install the .NET 8.0 SDK from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run build.bat again.
echo.
pause
exit /b 1

:build_dir_failed
echo.
echo [ERROR] Could not create the build directory:
echo         %BUILD%
echo.
pause
exit /b 1

:stage_failed
echo.
echo [ERROR] Could not prepare the temporary export directory:
echo         %STAGE%
echo.
pause
exit /b 1

:export_failed
echo.
echo [ERROR] Godot export failed. See the log for details:
echo         %LOG%
echo.
pause
exit /b 1

:copy_failed
echo.
echo [ERROR] Could not update the build folder. It may be in use.
echo         Close the running game and try again.
echo.
pause
exit /b 1
