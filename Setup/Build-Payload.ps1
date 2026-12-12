$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$release = $root
$fallback = Join-Path $root 'App/Assets/Fallback'
$obj = Join-Path $PSScriptRoot 'obj'
$stage = Join-Path $obj ('payload-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stage | Out-Null

function Copy-PayloadFile([string]$source, [string]$relative) {
    $target = Join-Path $stage $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target
}

function Copy-PayloadTree([string]$source, [string]$relative) {
    foreach ($file in Get-ChildItem -LiteralPath $source -File -Recurse) {
        if ($file.Name -in @('xray-local.json', '.gitignore', '.gitkeep')) { continue }
        Copy-PayloadFile $file.FullName (Join-Path $relative ([IO.Path]::GetRelativePath($source, $file.FullName)))
    }
}

try {
    foreach ($file in @('LICENSE', 'NOTICE')) {
        Copy-PayloadFile (Join-Path $release $file) $file
    }
    Copy-PayloadFile (Join-Path $root 'App/obj/SetupPublish/ProFix.exe') 'ProFix.exe'
    Copy-PayloadFile (Join-Path $PSScriptRoot 'Запуск.txt') 'Запуск.txt'
    Copy-PayloadTree (Join-Path $root 'App/Assets/Licenses') 'Assets/Licenses'
    Copy-PayloadFile (Join-Path $release 'App/Assets/Screenshots/hd_phototv.png') 'Assets/Screenshots/hd_phototv.png'
    foreach ($file in @('Launch-Personal-Codex.cmd', 'Open-Codex-Desktop-via-Xray.cmd', 'Start-OpenAI-Proxy.cmd')) {
        $relative = 'engine/' + $file
        Copy-PayloadFile (Join-Path $release $relative) $relative
        $script = Join-Path $stage $relative
        $lines = Get-Content -LiteralPath $script | Where-Object { $_ -notmatch '^if defined T2_NETWORK_GUI ' }
        [IO.File]::WriteAllLines($script, [string[]]$lines, [Text.UTF8Encoding]::new($false))
    }
    foreach ($file in @('telegram/TgWsProxy.exe', 'telegram/tgwsproxy_version.txt', 'xray/xraycore.exe', 'xray/geosite.dat', 'xray/geoip.dat')) {
        Copy-PayloadFile (Join-Path $release "engine/$file") "engine/$file"
    }
    Copy-PayloadTree (Join-Path $release 'engine/licenses') 'engine/licenses'
    [IO.File]::WriteAllLines((Join-Path $stage 'Uninstall-ProFix.cmd'), [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'Uninstall-ProFix.cmd')), [Text.Encoding]::ASCII)
    [IO.File]::WriteAllText((Join-Path $stage 'Uninstall-ProFix.ps1'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Uninstall-ProFix.ps1')), [Text.UTF8Encoding]::new($true))

    $spotifyDomains = Get-Content -LiteralPath (Join-Path $root 'App/Assets/Spotify/zapret-domains.txt')
    foreach ($generation in @(1, 2)) {
        $source = if ($generation -eq 1) { 'zapret-fallback.zip' } else { 'zapret2-fallback.zip' }
        $temporary = Join-Path $obj ('zapret-' + [Guid]::NewGuid().ToString('N'))
        try {
            Expand-Archive -LiteralPath (Join-Path $fallback $source) -DestinationPath $temporary
            $strategyRoot = (Get-ChildItem -LiteralPath $temporary -Filter 'service.bat' -Recurse | Select-Object -First 1).DirectoryName
            if (!$strategyRoot) { throw "No service.bat in $source" }
            $target = if ($generation -eq 1) { 'data/zapret' } else { 'data/zapret/v2' }
            Copy-PayloadTree $strategyRoot $target
            $userList = Join-Path $stage "$target/lists/list-general-user.txt"
            $existing = if (Test-Path -LiteralPath $userList) { Get-Content -LiteralPath $userList }
            $missing = @($spotifyDomains | Where-Object { $_ -notin $existing })
            if ($missing.Count) {
                Add-Content -LiteralPath $userList -Value (@('', '# ProFix: Spotify') + $missing) -Encoding utf8
            }
        } finally {
            if ((Test-Path -LiteralPath $temporary) -and (Resolve-Path -LiteralPath $temporary).Path.StartsWith($obj + '\')) {
                Remove-Item -LiteralPath $temporary -Recurse -Force
            }
        }
    }

    $profile = 'general.bat'
    if (!(Test-Path -LiteralPath (Join-Path $stage "data/zapret/v2/$profile"))) { throw 'Missing general.bat' }
    @{
        zapretGeneration = 2
        enableZapret = $true
        enableTgWsProxy = $true
        skipZapretOnBoot = $true
        autoUpdates = $true
        zapret2OfferShown = $true
        theme = 'Dark'
        newYearAtmosphere = $true
        newYearSpectrum = $true
        discordRpcEnabled = $false
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'data/settings.json') -Encoding utf8
    @{
        CurrentConfig = $profile
        FavoriteConfigs = @()
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'data/zapret_configs_v2.json') -Encoding utf8
    Set-Content -LiteralPath (Join-Path $stage 'data/.onboarded') -Value '1' -Encoding ascii

    $tempZip = Join-Path $obj ('payload-' + [Guid]::NewGuid().ToString('N') + '.zip')
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $tempZip, [IO.Compression.CompressionLevel]::Fastest, $false)
    Move-Item -LiteralPath $tempZip -Destination (Join-Path $obj 'Payload.zip') -Force
    Get-Item -LiteralPath (Join-Path $obj 'Payload.zip') | Select-Object Name, Length
} finally {
    if ((Test-Path -LiteralPath $stage) -and (Resolve-Path -LiteralPath $stage).Path.StartsWith($obj + '\')) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
