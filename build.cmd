@echo off
rem Builds bin\RStickMouse.exe with the C# compiler that ships with Windows (.NET Framework 4.8).
rem No SDK or Visual Studio needed.
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe not found: %CSC%
  exit /b 1
)
if not exist "%~dp0bin" mkdir "%~dp0bin"
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:4 ^
  /out:"%~dp0bin\RStickMouse.exe" ^
  /win32manifest:"%~dp0src\app.manifest" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.ServiceProcess.dll ^
  "%~dp0src\*.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
echo Built %~dp0bin\RStickMouse.exe
