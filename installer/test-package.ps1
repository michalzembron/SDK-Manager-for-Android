param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../artifacts").Path
$base = "$root\SDK-Manager-for-Android-v$Version"
$app = 'SDK Manager for Android'
$target = Join-Path $root ("test-" + [guid]::NewGuid().ToString('N'))
$programs = Join-Path ([Environment]::GetFolderPath('Programs')) $app
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) "$app.lnk"
$hadDesktopLink = Test-Path -LiteralPath $desktopLink
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\SdkManagerForAndroid'
if ((Test-Path $key) -or (Test-Path -LiteralPath $programs) -or (Test-Path -LiteralPath $target)) {
    throw 'Test requires a clean user profile without an existing installation.'
}

$portable = "$target-portable"
Expand-Archive -LiteralPath "$base-win-x64.zip" -DestinationPath $portable
try {
    # NSIS requires /D to be the last argument and unquoted, even for paths with spaces.
    $install = Start-Process -FilePath "$base-Setup.exe" -ArgumentList "/S /D=$target" -WindowStyle Hidden -PassThru -Wait
    if ($install.ExitCode) { throw "Setup failed: $($install.ExitCode)" }
    $entry = Get-ItemProperty $key
    if ($entry.InstallLocation -ne $target -or $entry.DisplayVersion -ne $Version) { throw 'Incorrect installation details' }
    if (!(Test-Path -LiteralPath "$programs\$app.lnk")) { throw 'Missing shortcut' }
    if ($entry.DesktopShortcut -or (Test-Path -LiteralPath $desktopLink) -ne $hadDesktopLink) {
        throw 'Silent setup should leave desktop shortcuts alone.'
    }
    foreach ($file in @("$app.exe", 'LICENSE', 'THIRD-PARTY-NOTICES.txt')) {
        if ((Get-FileHash -LiteralPath "$target\$file").Hash -ne (Get-FileHash -LiteralPath "$portable\$file").Hash) {
            throw "Mismatch between installer and ZIP: $file"
        }
    }
} finally {
    if (Test-Path -LiteralPath "$target\Uninstall.exe") {
        $uninstall = Start-Process -FilePath "$target\Uninstall.exe" -ArgumentList '/S' -WindowStyle Hidden -PassThru -Wait
        if ($uninstall.ExitCode) { throw "Uninstall failed: $($uninstall.ExitCode)" }
    }
    foreach ($file in @("$app.exe", 'LICENSE', 'THIRD-PARTY-NOTICES.txt')) {
        Remove-Item -LiteralPath "$portable\$file"
    }
    [IO.Directory]::Delete($portable)
}
if ((Test-Path $key) -or (Test-Path -LiteralPath $programs) -or (Test-Path -LiteralPath $target)) {
    throw 'Uninstall left files or registry entries behind.'
}
if ((Test-Path -LiteralPath $desktopLink) -ne $hadDesktopLink) { throw 'Uninstall changed the desktop shortcut.' }
Write-Output 'Installation, ZIP comparison and uninstall passed.'
