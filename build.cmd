@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 /target:winexe /unsafe /win32icon:CornerMeter.ico /out:CornerMeter.exe Meters.cs Panel.cs Corner.cs
if errorlevel 1 pause
