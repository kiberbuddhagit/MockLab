@echo off
cd /d "%~dp0"
call npm --prefix web ci && node web/build.mjs
if errorlevel 1 (
  echo Build failed
  pause
  exit /b 1
)
echo Done. See artifacts
pause
