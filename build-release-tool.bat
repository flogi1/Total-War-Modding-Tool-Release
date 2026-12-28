@echo off
setlocal
rem Builds the release tool to release-tool\TotalWarModTool-Release.exe.
cd /d "%~dp0"
dotnet publish tools\TotalWarModTool.Release -c Release -r win-x64 --self-contained false -o release-tool
set RESULT=%ERRORLEVEL%
if %RESULT%==0 echo Fertig: release-tool\TotalWarModTool-Release.exe
rem Pause only when started by double-click, so the window stays readable.
echo %cmdcmdline% | find /i "%~nx0" >nul && pause
exit /b %RESULT%
