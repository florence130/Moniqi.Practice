@echo off
chcp 65001 >nul
if not exist "%~dp0Builds\PracticeConsole\MoniqiConsole.exe" (
  echo 请先运行 Tools\build-practice-console.ps1，或解压发布包并打开 MoniqiConsole.exe。
  pause
  exit /b 1
)
start "" "%~dp0Builds\PracticeConsole\MoniqiConsole.exe" %*
