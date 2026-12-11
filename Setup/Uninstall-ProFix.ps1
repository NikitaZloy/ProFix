$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$prefix = $root + '\'
$marker = Join-Path $root '.profix-install'
$manifest = Join-Path $root '.profix-files'
if (!(Test-Path -LiteralPath $marker) -or [IO.File]::ReadAllText($marker) -ne 'ProFix') {
    throw 'Не удалось подтвердить папку установки ProFix.'
}
foreach ($process in @(Get-Process -Name ProFix -ErrorAction SilentlyContinue)) {
    if (!$process.Path -or $process.Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Закройте ProFix через трей и повторите удаление.'
    }
}
Add-Type -AssemblyName System.Windows.Forms
$answer = [System.Windows.Forms.MessageBox]::Show(
    'Удалить ProFix? Папка data с настройками и ваш профиль Xray останутся в папке установки.',
    'ProFix', [System.Windows.Forms.MessageBoxButtons]::YesNo, [System.Windows.Forms.MessageBoxIcon]::Question)
if ($answer -ne [System.Windows.Forms.DialogResult]::Yes) { exit 0 }

$appPath = Join-Path $root 'ProFix.exe'
$files = foreach ($relative in Get-Content -LiteralPath $manifest -Encoding UTF8) {
    $target = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (!$target.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'В списке установленных файлов указан некорректный путь.'
    }
    if ($target -ne $marker -and (Test-Path -LiteralPath $target -PathType Leaf)) { $target }
}
foreach ($target in $files) {
    Remove-Item -LiteralPath $target -Force
}
foreach ($where in @('DesktopDirectory', 'Programs')) {
    $folder = [Environment]::GetFolderPath($where)
    if (!$folder) { continue }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($name in @('ProFix.lnk', 'ProFix (установленный).lnk')) {
        $link = Join-Path $folder $name
        if ((Test-Path -LiteralPath $link) -and $shell.CreateShortcut($link).TargetPath -eq $appPath) {
            Remove-Item -LiteralPath $link -Force
        }
    }
}
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ProFix'
if ((Test-Path -LiteralPath $key) -and (Get-ItemProperty -LiteralPath $key).InstallLocation -eq $root) {
    Remove-Item -LiteralPath $key
}
Remove-Item -LiteralPath $manifest -Force
