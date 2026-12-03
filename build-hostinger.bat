@echo off
rem Builds dist\XDDocK-web-<version>.zip: the XDDocK website (landing page, live demo panel, settings demo and the
rem pairing page) for Hostinger. Upload the zip in hPanel > File Manager > public_html and choose Extract.
setlocal EnableExtensions
cd /d "%~dp0"

where python >nul 2>nul || (echo Python 3 is needed: winget install Python.Python.3.12 & goto :fail)
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'agent\XDDocK.Agent\XDDocK.Agent.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "VERSION=%%v"
if not defined VERSION (echo Could not read the version from XDDocK.Agent.csproj & goto :fail)

set "SITE=%TEMP%\xddock-site-%RANDOM%%RANDOM%"
set "ZIP=%~dp0dist\XDDocK-web-%VERSION%.zip"
echo ==^> Assembling the website (%VERSION%)
python tools\pages\build.py "%SITE%" || goto :fail

rem Apache settings for Hostinger: no folder listings, UTF-8, and caching for the static files.
> "%SITE%\.htaccess" (
  echo Options -Indexes
  echo AddDefaultCharset UTF-8
  echo AddType application/javascript .js
  echo AddType application/json .json
  echo DirectoryIndex index.html
  echo ^<IfModule mod_expires.c^>
  echo   ExpiresActive On
  echo   ExpiresByType text/html "access plus 0 seconds"
  echo   ExpiresByType application/javascript "access plus 1 day"
  echo   ExpiresByType text/css "access plus 1 day"
  echo   ExpiresByType image/x-icon "access plus 7 days"
  echo ^</IfModule^>
  echo ^<IfModule mod_headers.c^>
  echo   Header set X-Content-Type-Options "nosniff"
  echo   Header set Referrer-Policy "strict-origin-when-cross-origin"
  echo ^</IfModule^>
)

if not exist dist mkdir dist
if exist "%ZIP%" del /q "%ZIP%"
echo ==^> Zipping
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path (Join-Path $env:SITE '*') -DestinationPath $env:ZIP -Force" || goto :fail
rem Compress-Archive leaves out files whose names start with a dot: add .htaccess on its own.
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; $z=[IO.Compression.ZipFile]::Open($env:ZIP,'Update'); try { if (-not $z.GetEntry('.htaccess')) { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $env:SITE '.htaccess'), '.htaccess') | Out-Null } } finally { $z.Dispose() }" || goto :fail
rmdir /s /q "%SITE%"

echo.
echo Done: %ZIP%
echo Upload it to public_html in Hostinger's File Manager and extract it there.
endlocal & exit /b 0

:fail
if defined SITE if exist "%SITE%" rmdir /s /q "%SITE%"
echo.
echo FAILED
endlocal & exit /b 1
