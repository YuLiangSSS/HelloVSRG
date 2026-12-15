@echo off
setlocal EnableExtensions

rem ===================================================================
rem  HelloVSRG - check environment, restore NuGet packages, build, launch
rem
rem  Godot always loads the DLL from the mono/temp/bin/Debug folder
rem  when running from source, and there is no command-line switch
rem  to pick another build configuration. So we build in Release and
rem  copy the artifacts into the Debug folder Godot actually reads.
rem
rem  Note: pressing F5 inside the Godot editor recompiles in Debug and
rem  overwrites this. Just run this script again to restore Release.
rem ===================================================================

cd /d "%~dp0"

rem ---- Edit this if your Godot is somewhere else ----
set "GODOT=D:\Godot Engine - .NET\Godot_v4.7.2-stable_mono_win64.exe"

set "PROJECT=%~dp0HelloVSRG.csproj"
set "OUT=%~dp0.godot\mono\temp\bin"

echo [1/5] Checking .NET 8.0 environment...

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

echo [2/5] Checking Godot...
if not exist "%GODOT%" (
    echo [ERROR] Godot not found:
    echo         %GODOT%
    echo         Open run.bat with Notepad and fix the GODOT path.
    echo.
    pause
    exit /b 1
)
echo       OK: Godot found.
echo.

echo [3/5] Checking NuGet packages...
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

echo [4/5] Building (Release)...
dotnet build "%PROJECT%" -c Release --no-restore --nologo
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. See the messages above.
    echo.
    pause
    exit /b 1
)

echo.
echo       Copying Release output into the Debug folder Godot reads...
if not exist "%OUT%\Debug" mkdir "%OUT%\Debug"
rem Copy every managed/native DLL so package upgrades also reach Godot's Debug folder.
copy /y "%OUT%\Release\*.dll" "%OUT%\Debug\" >nul
if errorlevel 1 (
    echo [ERROR] Copy failed.
    pause
    exit /b 1
)
if exist "%OUT%\Release\HelloVSRG.deps.json" (
    copy /y "%OUT%\Release\HelloVSRG.deps.json" "%OUT%\Debug\HelloVSRG.deps.json" >nul
)
echo.

echo [5/5] Launching...
echo.
"%GODOT%" --path "%~dp0."

endlocal
exit /b 0

:missing_dotnet
echo.
echo [ERROR] The dotnet command was not found.
echo         Install the .NET 8.0 SDK (it includes the runtime) from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run run.bat again.
echo.
pause
exit /b 1

:missing_dotnet8
echo.
echo [ERROR] .NET 8.0 runtime was not found.
echo         Install the .NET 8.0 Runtime (x64) from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run run.bat again.
echo.
pause
exit /b 1

:missing_sdk
echo.
echo [ERROR] No compatible .NET SDK was found.
echo         Install the .NET 8.0 SDK from:
echo         https://dotnet.microsoft.com/download/dotnet/8.0
echo         Then run run.bat again.
echo.
pause
exit /b 1
