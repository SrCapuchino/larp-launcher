@echo off
rem Compila LarpLauncher.exe en ..\dist. Necesita el compilador de C# moderno (Roslyn), que viene con
rem Visual Studio o sus Build Tools; si no lo encuentra, usa el de .NET Framework 4 que trae Windows.
setlocal
set "HERE=%~dp0"
set "OUT=%HERE%..\dist"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC="
for %%V in (18 2022 2019) do for %%E in (BuildTools Community Professional Enterprise) do (
  if not defined CSC if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\%%V\%%E\MSBuild\Current\Bin\Roslyn\csc.exe" set "CSC=%ProgramFiles(x86)%\Microsoft Visual Studio\%%V\%%E\MSBuild\Current\Bin\Roslyn\csc.exe"
  if not defined CSC if exist "%ProgramFiles%\Microsoft Visual Studio\%%V\%%E\MSBuild\Current\Bin\Roslyn\csc.exe" set "CSC=%ProgramFiles%\Microsoft Visual Studio\%%V\%%E\MSBuild\Current\Bin\Roslyn\csc.exe"
)
if not defined CSC (echo No encuentro el compilador Roslyn de Visual Studio o Build Tools. & exit /b 1)
if not exist "%OUT%" mkdir "%OUT%"

set "ICON=%HERE%assets\logo.ico"
set "SRC="%HERE%LarpLauncher.cs" "%HERE%Partidas.cs" "%HERE%Hardware.cs" "%HERE%GameSettings.cs" "%HERE%Analysis.cs" "%HERE%Gui.cs" "%HERE%MainWindow.cs" "%HERE%Pages.cs" "%HERE%Mods.cs" "%HERE%ModsPage.cs" "%HERE%Stats.cs" "%HERE%StatsPage.cs" "%HERE%Motor.cs""
set "REFS=/r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:"%FW%\System.Xaml.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll /r:System.Management.dll"
set "OPTS=/nologo /langversion:latest /target:winexe /optimize+ /platform:anycpu /codepage:65001 /win32manifest:"%HERE%app.manifest" /resource:"%HERE%ui\Theme.xaml",LarpLauncher.Theme.xaml /resource:"%HERE%mods\catalog.json",LarpLauncher.mods.json"

if not exist "%ICON%" (
  rem Primera vez: compila sin icono, deja que el propio launcher dibuje su logo en .ico y vuelve a compilar.
  "%CSC%" %OPTS% /out:"%OUT%\LarpLauncher.exe" %REFS% %SRC%
  if errorlevel 1 (echo ERROR al compilar & exit /b 1)
  "%OUT%\LarpLauncher.exe" --icono "%ICON%"
  if not exist "%ICON%" (echo ERROR: no se ha creado el icono & exit /b 1)
)
"%CSC%" %OPTS% /win32icon:"%ICON%" /out:"%OUT%\LarpLauncher.exe" %REFS% %SRC%
if errorlevel 1 (echo ERROR al compilar & exit /b 1)
copy /y "%HERE%LEEME.txt" "%OUT%\LEEME.txt" >nul
echo OK: %OUT%\LarpLauncher.exe
