@echo off
setlocal EnableExtensions DisableDelayedExpansion

set "PROFIX_XRAY_DIR=%~dp0xray"
if not exist "%PROFIX_XRAY_DIR%\xraycore.exe" (
    echo The packaged xraycore.exe was not found.
    if not defined PROFIX_GUI pause
    exit /b 1
)
if not exist "%PROFIX_XRAY_DIR%\xray-local.json" (
    echo The local Xray subscription configuration was not found.
    if not defined PROFIX_GUI pause
    exit /b 1
)

"%PROFIX_XRAY_DIR%\xraycore.exe" run --path "%PROFIX_XRAY_DIR%\xray-local.json" --port 18790 --asset-dir "%PROFIX_XRAY_DIR%"
set "XRAY_EXIT=%errorlevel%"
if not "%XRAY_EXIT%"=="0" if not defined PROFIX_GUI pause
exit /b %XRAY_EXIT%
