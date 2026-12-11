@echo off
setlocal EnableExtensions DisableDelayedExpansion

set "PROFIX_ENGINE_DIR=%~dp0."
set "PROFIX_XRAY_LAUNCHER=%~dp0Start-OpenAI-Proxy.cmd"
set "PROFIX_XRAY_DIR=%~dp0xray"
powershell.exe -NoLogo -NoProfile -Command ^
    "$ErrorActionPreference='Stop';" ^
    "$listener=Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 18790 -State Listen -ErrorAction SilentlyContinue;" ^
    "if ($listener) {" ^
    "  $owner=Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue;" ^
    "  if ($owner.Name -eq 'xraycore') { exit 0 }; throw 'Port 18790 is already occupied by another application.';" ^
    "};" ^
    "foreach ($file in 'xraycore.exe','xray-local.json') { if (-not (Test-Path -LiteralPath (Join-Path $env:PROFIX_XRAY_DIR $file) -PathType Leaf)) { throw ('Packaged Xray file is missing: ' + $file) } };" ^
    "if ($env:PROFIX_GUI) { Start-Process -FilePath $env:PROFIX_XRAY_LAUNCHER -WorkingDirectory $env:PROFIX_ENGINE_DIR -WindowStyle Hidden } else { Start-Process -FilePath $env:PROFIX_XRAY_LAUNCHER -WorkingDirectory $env:PROFIX_ENGINE_DIR };" ^
    "$deadline=(Get-Date).AddSeconds(10);" ^
    "do { $listener=Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort 18790 -State Listen -ErrorAction SilentlyContinue; if ($listener) { $owner=Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue; if ($owner.Name -eq 'xraycore') { exit 0 }; throw 'Port 18790 was taken by another application.' }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $deadline);" ^
    "throw 'Xray did not open port 18790.'"
if errorlevel 1 (
    if not defined PROFIX_GUI pause
    exit /b 1
)

powershell.exe -NoLogo -NoProfile -Command ^
    "$proxyApp=Get-CimInstance Win32_Process -Filter 'Name = ''ChatGPT.exe''' | Where-Object { $_.CommandLine -like '*--proxy-server=http://127.0.0.1:18790*' -and $_.CommandLine -notmatch '--type=' };" ^
    "if ($proxyApp) { exit 0 }; exit 1"
if not errorlevel 1 (
    if defined PROFIX_CODEX_STATUS echo already>"%PROFIX_CODEX_STATUS%"
    echo ChatGPT Desktop is already configured to use Xray.
    exit /b 0
)

if not defined PROFIX_GUI echo Checking ChatGPT Desktop before launch.
powershell.exe -NoLogo -NoProfile -Command ^
    "if (-not (Get-Process -Name ChatGPT -ErrorAction SilentlyContinue)) { exit 0 };" ^
    "if ($env:PROFIX_CODEX_STATUS) { Set-Content -LiteralPath $env:PROFIX_CODEX_STATUS -Value 'waiting' -Encoding ascii };" ^
    "Write-Host 'Waiting for ChatGPT to exit. Open ChatGPT and choose File - Exit, or quit it from the tray.';" ^
    "$deadline=(Get-Date).AddMinutes(3);" ^
    "while (Get-Process -Name ChatGPT -ErrorAction SilentlyContinue) { if ((Get-Date) -ge $deadline) { exit 1 }; Start-Sleep -Seconds 1 }"
if errorlevel 1 (
    echo ChatGPT did not exit within 3 minutes.
    if not defined PROFIX_GUI pause
    exit /b 2
)

if defined PROFIX_CODEX_STATUS echo starting>"%PROFIX_CODEX_STATUS%"
set "HTTP_PROXY=http://127.0.0.1:18790"
set "HTTPS_PROXY=%HTTP_PROXY%"
set "NO_PROXY=localhost,127.0.0.1,::1"
powershell.exe -NoLogo -NoProfile -Command ^
    "$ErrorActionPreference='Stop';" ^
    "$package=Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1;" ^
    "if (-not $package) { throw 'OpenAI.Codex package was not found.' };" ^
    "$exe=Join-Path $package.InstallLocation 'app\ChatGPT.exe';" ^
    "if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'ChatGPT.exe was not found in the Codex package.' };" ^
    "Start-Process -FilePath $exe -ArgumentList ('--proxy-server=' + $env:HTTP_PROXY) -ErrorAction Stop;" ^
    "$deadline=(Get-Date).AddSeconds(10);" ^
    "do { $proxyApp=Get-CimInstance Win32_Process -Filter 'Name = ''ChatGPT.exe''' | Where-Object { $_.CommandLine -like '*--proxy-server=http://127.0.0.1:18790*' -and $_.CommandLine -notmatch '--type=' }; if ($proxyApp) { exit 0 }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $deadline);" ^
    "throw 'ChatGPT started without the proxy flag.'"
if errorlevel 1 (
    if not defined PROFIX_GUI pause
    exit /b 1
)
echo ChatGPT Desktop started with the Xray proxy.
