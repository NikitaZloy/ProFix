$ErrorActionPreference = 'Stop'
$obj = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'obj')).Path
$assembly = [Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'bin/Release/net8.0-windows/win-x64/ProFix-Setup.dll')).Path)
$engine = $assembly.GetType('ProFix.Setup.InstallerEngine',$true)
$requestType = $assembly.GetType('ProFix.Setup.InstallRequest',$true)
$progressType = [System.Progress[int]].GetGenericTypeDefinition().MakeGenericType($assembly.GetType('ProFix.Setup.InstallProgress',$true))
$progress = [Activator]::CreateInstance($progressType)
$install = $engine.GetMethod('Install',[Reflection.BindingFlags]'Static,NonPublic')
$id = [Guid]::NewGuid().ToString('N')
$sandbox = [IO.Path]::Combine($obj,'Проверка ProFix ' + $id)
$destination = [IO.Path]::Combine($sandbox,'Приложение ProFix')
function Invoke-TestInstall {
    $request = [Activator]::CreateInstance($requestType,[object[]]@($destination,$false,$false))
    $result = $install.Invoke($null,[object[]]@($request,$progress,$false))
    if ($result) { throw $result }
}
try {
    Invoke-TestInstall
    $exe = Join-Path $destination 'ProFix.exe'
    $source = Join-Path (Split-Path -Parent $PSScriptRoot) 'App/obj/SetupPublish/ProFix.exe'
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $source).Hash) { throw 'Unexpected app binary' }
    $key = Join-Path $destination 'engine/xray/xray-local.json'
    if ((Test-Path -LiteralPath $key) -or (Test-Path -LiteralPath (Join-Path $destination 'engine/zapret'))) { throw 'Unexpected private profile' }
    $settings = Join-Path $destination 'data/settings.json'
    $options = Get-Content -Raw -LiteralPath $settings | ConvertFrom-Json
    if ($options.autoUpdates -ne $true) { throw 'New installations must check for updates' }
    foreach ($path in @($options.zapretPath, $options.tgWsProxyPath)) {
        if (!$path.StartsWith($destination + '\') -or !(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Component missing: $path" }
    }
    $config = Get-Content -Raw -LiteralPath (Join-Path $destination 'data/zapret_configs_v2.json') | ConvertFrom-Json
    if ($config.CurrentConfig -ne 'general.bat' -or !(Test-Path -LiteralPath (Join-Path $destination 'data/zapret/v2/general.bat'))) {throw 'Bad default strategy'}
    $spotifyDomains = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../App/Assets/Spotify/zapret-domains.txt')
    foreach ($relative in @('data/zapret', 'data/zapret/v2')) {
        $strategyRoot = Join-Path $destination $relative
        $userList = Get-Content -LiteralPath (Join-Path $strategyRoot 'lists/list-general-user.txt')
        foreach ($domain in $spotifyDomains) {
            if ($domain -notin $userList) { throw "Spotify domain missing for ${relative}: $domain" }
        }
        $strategies = @(Get-ChildItem -LiteralPath $strategyRoot -Filter 'general*.bat' -File)
        if (!$strategies.Count) { throw "No strategies in $relative" }
        foreach ($strategy in $strategies) {
            $profiles = (Get-Content -Raw -LiteralPath $strategy.FullName) -split '--new\b'
            $hasHttpsRule = $profiles | Where-Object {
                $_ -match '--filter-tcp=[^\s]*\b443\b' -and (
                    $_ -match '--hostlist="%LISTS%list-general-user\.txt"' -or
                    $_ -notmatch '--(hostlist|ipset)(=|-domains=|-auto=)')
            }
            if (!$hasHttpsRule) { throw "Spotify HTTPS has no profile in ${relative}/$($strategy.Name)" }
        }
        "PASS Spotify host list and HTTPS profiles for $($strategies.Count) strategies in $relative"
    }
    $manifest = Get-Content -LiteralPath (Join-Path $destination '.profix-files')
    if ($manifest -match '^(data[\\/]|.*xray-local.json)') {throw 'Uninstaller would remove user data'}
    # Inspect before Install expands component locations into absolute local paths.
    $zip = $engine.GetMethod('OpenPayload',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@())
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.Name -notmatch '\.(json|txt|bat|cmd|ps1)$') { continue }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $contents = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($contents -match 'T2 4G|T2_NETWORK_GUI|[a-z]:\\+Users\\+[^\\]+\\+') {
                throw "Personal settings in $($entry.FullName)"
            }
        }
    } finally { $zip.Dispose() }
    'PASS clean installation, defaults, component paths, executable hash and privacy'
    $options.theme = 'Light'
    $options.autoUpdates = $false
    $options | ConvertTo-Json | Set-Content -LiteralPath $settings
    [IO.File]::WriteAllText($key,"{}")
    Invoke-TestInstall
    if ((Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).autoUpdates -ne $false) { throw 'Upgrade reset the update preference' }
    if (!(Test-Path -LiteralPath $key) -or (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).theme -ne 'Light') { throw 'Upgrade lost user data' }
    'PASS reinstall with settings preserved, OS registration skipped'
} finally {
    if ((Test-Path -LiteralPath $sandbox) -and (Resolve-Path -LiteralPath $sandbox).Path -eq [IO.Path]::Combine($obj,'Проверка ProFix ' + $id)) {
        Remove-Item -LiteralPath $sandbox -Recurse -Force
    }
}
