@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
if not defined SHUDU_BACKEND set "SHUDU_BACKEND=wsl"
if not defined SHUDU_WSL_DISTRO set "SHUDU_WSL_DISTRO=Ubuntu-22.04"
if /i "%SHUDU_BACKEND%"=="wsl" if "%~1"=="" (
  wsl.exe -d "%SHUDU_WSL_DISTRO%" --exec /bin/bash -c "command -v flock >/dev/null"
  if errorlevel 1 (
    echo Check WSL and Ubuntu. See README.md for first-time setup.
    pause
    exit /b 1
  )
)
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
dotnet run --project Shudu.csproj -c Release -- %*
if errorlevel 1 (
  echo See README.md for setup and troubleshooting.
  pause
  exit /b 1
)
