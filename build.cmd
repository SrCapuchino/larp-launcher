@echo off
rem Compila LarpLauncher.exe en ..\dist con el compilador de C# que ya trae Windows (.NET Framework 4).
setlocal
set "HERE=%~dp0"
set "OUT=%HERE%..\dist"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
  /out:"%OUT%\LarpLauncher.exe" /win32manifest:"%HERE%app.manifest" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll ^
  "%HERE%LarpLauncher.cs" "%HERE%MainForm.cs" "%HERE%Partidas.cs" "%HERE%Ui.cs"
if errorlevel 1 (echo ERROR al compilar & exit /b 1)
copy /y "%HERE%LEEME.txt" "%OUT%\LEEME.txt" >nul
echo OK: %OUT%\LarpLauncher.exe
