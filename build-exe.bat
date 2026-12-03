@echo off
rem Builds the XDDocK PC app for Windows into dist\:
rem   XDDocKAgent-<version>-win-x64.exe        one self-contained file, no .NET runtime needed to run it
rem   XDDocK-<version>-win-x64-setup.exe        an installer as well, when Inno Setup 6 is installed
setlocal EnableExtensions
cd /d "%~dp0"

set "PATH=%ProgramFiles%\dotnet;%PATH%"
dotnet --list-sdks 2>nul | findstr /b "10." >nul
if errorlevel 1 (
  echo The .NET 10 SDK is needed to build the PC app.
  choice /m "Install it now with winget"
  if errorlevel 2 goto :fail
  winget install --id Microsoft.DotNet.SDK.10 -e --accept-source-agreements --accept-package-agreements || goto :fail
)

for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'agent\XDDocK.Agent\XDDocK.Agent.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "VERSION=%%v"
if not defined VERSION (echo Could not read the version from XDDocK.Agent.csproj & goto :fail)

set "OUT=%TEMP%\xddock-exe-%RANDOM%%RANDOM%"
echo ==^> Publishing XDDocKAgent.exe (%VERSION%)
dotnet publish agent\XDDocK.Agent -c Release -f net10.0-windows10.0.19041.0 -r win-x64 --self-contained true -p:PublishSingleFile=true -o "%OUT%" --nologo -v q || goto :fail

if not exist dist mkdir dist
copy /y "%OUT%\XDDocKAgent.exe" "dist\XDDocKAgent-%VERSION%-win-x64.exe" >nul || goto :fail
echo Done: dist\XDDocKAgent-%VERSION%-win-x64.exe

rem The installer is optional: it needs Inno Setup 6 (winget install JRSoftware.InnoSetup).
powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-windows-installer.ps1 -Exe "%OUT%\XDDocKAgent.exe" -Version %VERSION% -OutDir dist 2>nul
if errorlevel 1 (echo No installer built: install Inno Setup 6 for one ^(winget install JRSoftware.InnoSetup^).) else (echo Done: dist\XDDocK-%VERSION%-win-x64-setup.exe)

rmdir /s /q "%OUT%"
endlocal & exit /b 0

:fail
if defined OUT if exist "%OUT%" rmdir /s /q "%OUT%"
echo.
echo FAILED
endlocal & exit /b 1
