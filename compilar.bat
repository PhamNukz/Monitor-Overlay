@echo off
rem Compila MonitorOverlay.exe con el compilador que ya trae Windows. No hay que instalar nada.
cd /d "%~dp0"
set EXTRA=/out:MonitorOverlay.exe
if "%1"=="prueba" set EXTRA=/define:PRUEBA /out:Prueba.exe
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /target:winexe /unsafe /optimize+ /win32icon:icono.ico %EXTRA% /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Web.Extensions.dll MonitorOverlay.cs
exit /b %errorlevel%
