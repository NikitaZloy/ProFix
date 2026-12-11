#requires -Version 7.0
param(
    [string]$Dotnet = 'dotnet',
    [ValidatePattern('^$|^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}$')]
    [string]$ProFixRepository = 'NikitaZloy/ProFix'
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $publish = @('-c','Release','-r','win-x64','--self-contained','true',
        '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:SatelliteResourceLanguages=ru%3Ben','-p:DebugType=none','-p:NuGetAudit=false','-v:q','-clp:ErrorsOnly')
    & $Dotnet publish App/ProFix.csproj @publish "-p:ProFixRepository=$ProFixRepository" -o App/obj/SetupPublish
    if ($LASTEXITCODE) {throw 'Не удалось собрать ProFix.'}
    & ./Setup/Build-Payload.ps1
    & $Dotnet publish Setup/ProFix.Setup.csproj @publish -o dist
    if ($LASTEXITCODE) {throw 'Не удалось собрать установщик.'}
    & ./Setup/Test-Installation.ps1
    Get-FileHash -LiteralPath 'dist/ProFix-Setup.exe' -Algorithm SHA256
} finally {
    Pop-Location
}
