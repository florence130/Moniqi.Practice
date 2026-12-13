@echo off
if exist "%~dp0Builds\PracticeConsole\MoniqiConsole.exe" (
  start "" "%~dp0Builds\PracticeConsole\MoniqiConsole.exe" %*
  exit /b 0
)
echo Missing Builds\PracticeConsole\MoniqiConsole.exe - run Tools\build-practice-console.ps1 first.
pause
exit /b 1
