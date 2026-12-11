#requires -Version 7.0
param([Parameter(Mandatory)][string]$KeyPath)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $app = Get-Item -LiteralPath 'App/obj/SetupPublish/ProFix.exe'
    $setup = Get-Item -LiteralPath 'dist/ProFix-Setup.exe'
    if ($app.VersionInfo.FileVersion -ne $setup.VersionInfo.FileVersion -or
        $app.VersionInfo.OriginalFilename -ne 'ProFix.dll') {throw 'Версии ProFix и установщика не совпадают.'}
    $key = [Security.Cryptography.ECDsa]::Create()
    try {
        $encrypted = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $KeyPath).Path)
        $bytes = [Security.Cryptography.ProtectedData]::Unprotect($encrypted, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
        $key.ImportPkcs8PrivateKey($bytes, [ref]$null)
        [Array]::Clear($bytes)
        $pub = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
        if (!(Get-Content 'App/Services/UpdateService.cs' -Raw).Contains('PublicKey = "' + $pub + '"')) {throw 'Неверный ключ подписи.'}
        Copy-Item -LiteralPath $app.FullName -Destination 'dist/ProFix.exe' -Force
        $dest = (Get-Item 'dist/ProFix.exe').FullName
        $stream = [IO.File]::OpenRead($dest)
        try { $sig = $key.SignData($stream, [Security.Cryptography.HashAlgorithmName]::SHA256) } finally { $stream.Dispose() }
        [IO.File]::WriteAllBytes($dest + '.sig', $sig)
    } finally { $key.Dispose() }
    $lines = foreach ($name in @('ProFix.exe','ProFix.exe.sig','ProFix-Setup.exe')) {
        $hash = (Get-FileHash -LiteralPath "dist/$name" -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $name"
    }
    $lines | Set-Content -LiteralPath dist/SHA256SUMS.txt -Encoding ascii
    $lines
} finally { Pop-Location }
