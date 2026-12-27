@echo off
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set REFS=/r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:System.Xaml.dll /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.Web.Extensions.dll
set RES=/resource:src\MainWindow.xaml,MainWindow.xaml /resource:src\icon.ico,icon.ico /resource:src\tienda.txt,tienda.txt
if exist src\tienda.png set RES=%RES% /resource:src\tienda.png,tienda.png
set OPT=/nologo /codepage:65001 /optimize+ /platform:anycpu
if "%1"=="test" (
  "%FW%\csc.exe" %OPT% %REFS% %RES% /target:exe /main:Brisa.Tests /out:tests\BrisaTests.exe src\*.cs tests\Tests.cs
) else (
  "%FW%\csc.exe" %OPT% %REFS% %RES% /target:winexe /main:Brisa.Program /win32icon:src\icon.ico /win32manifest:src\app.manifest /out:Brisa.exe src\*.cs
)
exit /b %ERRORLEVEL%
