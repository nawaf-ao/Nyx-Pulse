@echo off
setlocal
pushd "%~dp0"
set "FW=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" exit /b 2
if not exist build mkdir build
"%FW%\csc.exe" /nologo /lib:"%FW%\WPF" /out:build\NyxPulse.exe @core.rsp src\Edition.cs
set "rc=%errorlevel%"
popd
exit /b %rc%
