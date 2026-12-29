@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe ^(.NET Framework 4^) not found.
    pause
    exit /b 1
)
if not exist "server\LAR-Hub.cs" (
    echo [ERROR] server\LAR-Hub.cs not found.
    pause
    exit /b 1
)
set "ICON_ARG="
if exist "server\lar-icon.ico" set "ICON_ARG=/win32icon:server\lar-icon.ico"
echo Building standalone LAR-Hub.exe (v1.0.5)...
"%CSC%" /nologo /target:winexe /utf8output /codepage:65001 /optimize+ %ICON_ARG% ^
  /out:"LAR-Hub.exe" ^
  /res:"hub\index.html",hub.index.html ^
  /res:"hub\hub.css",hub.hub.css ^
  /res:"hub\hub.js",hub.hub.js ^
  /res:"hub\logo.png",hub.logo.png ^
  /res:"catalog.json",hub.catalog.json ^
  /r:System.Windows.Forms.dll ^
  /r:System.Drawing.dll ^
  /r:System.Web.Extensions.dll ^
  "server\LAR-Hub.cs"
echo.
if errorlevel 1 (
    echo [ERROR] Build failed. See messages above.
    pause
    exit /b 1
)
echo [OK] Done! LAR-Hub.exe built successfully.
pause
