@echo off
setlocal
rem Builds GlassDesk.exe with the C# compiler that is already part of Windows (.NET Framework 4.x).
rem No downloads or installs needed.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Could not find the .NET Framework C# compiler.
  pause
  exit /b 1
)
set "OUT=build"
if /i "%~2"=="--stage" set "OUT=build\staging"
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /win32icon:assets\GlassDesk.ico /win32manifest:assets\win32\GlassDesk.manifest /resource:assets\logo.png,GlassDesk.logo.png ^
 /resource:assets\scenes\morning.jpg,GlassDesk.scene.morning.jpg /resource:assets\scenes\day.jpg,GlassDesk.scene.day.jpg /resource:assets\scenes\sunset.jpg,GlassDesk.scene.sunset.jpg /resource:assets\scenes\night.jpg,GlassDesk.scene.night.jpg ^
 /resource:assets\lang\zh.txt,GlassDesk.lang.zh.txt /resource:assets\lang\es.txt,GlassDesk.lang.es.txt /resource:assets\lang\ru.txt,GlassDesk.lang.ru.txt ^
 /out:"%OUT%\GlassDesk.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.Runtime.Serialization.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)
copy /y assets\GlassDesk.exe.config "%OUT%\GlassDesk.exe.config" >nul || exit /b 1
echo Built %OUT%\GlassDesk.exe
if /i not "%~1"=="--no-run" start "" "%~dp0%OUT%\GlassDesk.exe"
