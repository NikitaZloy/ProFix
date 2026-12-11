@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PROFIX_GUI=1"
set "PROFIX_CODEX_STATUS=%~dp0codex-%~1.status"
call "%~dp0Open-Codex-Desktop-via-Xray.cmd" > "%~dp0codex-%~1.log" 2>&1
echo %errorlevel% > "%~dp0codex-%~1.tmp"
move /y "%~dp0codex-%~1.tmp" "%~dp0codex-%~1.exit" > nul
