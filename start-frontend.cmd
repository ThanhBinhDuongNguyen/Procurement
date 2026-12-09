@echo off
setlocal DisableDelayedExpansion
cd /d "%~dp0frontend"
set "NEXT_PUBLIC_PROCUREMENT_MODE=api"
set "PROCUREMENT_API_ORIGIN=http://localhost:5111"
if not exist node_modules call npm ci
if errorlevel 1 exit /b 1
call npm run dev -- -p 3211
if errorlevel 1 pause
