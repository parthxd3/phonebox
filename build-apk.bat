@echo off
rem Builds the XDDocK Android app: dist\XDDocK-<version>.apk
rem Signed with your own key when XDDOCK_STORE_FILE, XDDOCK_STORE_PASSWORD, XDDOCK_KEY_ALIAS and XDDOCK_KEY_PASSWORD
rem are set (see docs\RELEASING.md); otherwise with the Android debug key, which installs fine for your own phones.
setlocal EnableExtensions
cd /d "%~dp0"

rem Java 17 to 23: Gradle 8.11 cannot run on newer Java (Android Studio may bundle Java 25).
set "PICKED="
for /f "usebackq delims=" %%j in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\find-jdk.ps1"`) do set "PICKED=%%j"
if not defined PICKED (echo A JDK from 17 to 23 is needed: winget install Microsoft.OpenJDK.21 & goto :fail)
set "JAVA_HOME=%PICKED%"
echo Using Java from %JAVA_HOME%

rem The Android SDK: ANDROID_HOME, then Android Studio's default folder.
if not defined ANDROID_HOME if defined ANDROID_SDK_ROOT set "ANDROID_HOME=%ANDROID_SDK_ROOT%"
if not defined ANDROID_HOME if exist "%LOCALAPPDATA%\Android\Sdk" set "ANDROID_HOME=%LOCALAPPDATA%\Android\Sdk"
if not defined ANDROID_HOME (echo The Android SDK was not found: install Android Studio, or set ANDROID_HOME. & goto :fail)
if not exist android\local.properties (
  powershell -NoProfile -Command "Set-Content -Encoding ascii android\local.properties ('sdk.dir=' + ($env:ANDROID_HOME -replace '\\','/'))"
)

for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'agent\XDDocK.Agent\XDDocK.Agent.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "VERSION=%%v"
if not defined VERSION (echo Could not read the version from XDDocK.Agent.csproj & goto :fail)

echo ==^> Building the Android app (%VERSION%)
pushd android
call "%~dp0android\gradlew.bat" assembleRelease --console=plain
set "RESULT=%ERRORLEVEL%"
popd
if not "%RESULT%"=="0" goto :fail

if not exist dist mkdir dist
copy /y "android\app\build\outputs\apk\release\app-release.apk" "dist\XDDocK-%VERSION%.apk" >nul || goto :fail
echo.
echo Done: dist\XDDocK-%VERSION%.apk
endlocal & exit /b 0

:fail
echo.
echo FAILED
endlocal & exit /b 1
