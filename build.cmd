@echo off
setlocal
cd /d "%~dp0"
set "NET=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%NET%\MSBuild.exe" exit /b 1
"%NET%\MSBuild.exe" ClawBridge.csproj /nologo /t:Build /v:minimal
if errorlevel 1 exit /b 1
if /i "%~1"=="test" goto test
exit /b 0
:test
"%NET%\csc.exe" /nologo /codepage:65001 /platform:x64 /r:System.Web.Extensions.dll /out:obj\TestPlan.exe src\Bridge.cs src\Environment.cs src\TestPlan.cs
if errorlevel 1 exit /b 1
obj\TestPlan.exe
if errorlevel 1 exit /b 1
python -B src\test_worker.py
exit /b %errorlevel%
