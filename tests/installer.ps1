# Run in a disposable Windows user account with no installed or running NoGate.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'installer\output'
$portable = Join-Path $output 'NoGate.exe'
$version = [Reflection.AssemblyName]::GetAssemblyName($portable).Version.ToString(3)
$setup = Join-Path $output "NoGate-Setup-v$version.exe"
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{56064FB0-1C39-4C59-8B71-B1825041EF96}_is1'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'NoGate.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'NoGate.lnk'
if ((Test-Path -LiteralPath $registry) -or (Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $desktop) -or
    (Get-Process -Name NoGate -ErrorAction SilentlyContinue)) {
    throw 'Use a test account without an existing NoGate installation, shortcuts or process.'
}
$folder = Join-Path $output ('test-' + [guid]::NewGuid().ToString('N'))
$installed = Join-Path $folder 'NoGate.exe'
$remove = Join-Path $folder 'unins000.exe'
$flags = '/VERYSILENT /NORESTART /SUPPRESSMSGBOXES'
try {
    foreach ($phase in 'Install', 'Reinstall') {
        $process = Start-Process -FilePath $setup -ArgumentList "$flags /DIR=""$folder"" /TASKS=""""" -Wait -PassThru -WindowStyle Hidden
        if ($process.ExitCode -ne 0) { throw "$phase failed with exit code $($process.ExitCode)." }
        if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $portable).Hash) {
            throw 'Installed payload differs from the release asset.'
        }
        if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -ne $version) { throw 'Wrong registered version.' }
        if (!(Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $desktop)) { throw 'Unexpected shortcuts.' }
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
        if ($shortcut.TargetPath -ne $installed) { throw 'Invalid shortcut target.' }
        Write-Output "Passed  $phase v$version, application hash, registration and Start Menu"
    }
} finally {
    if (Test-Path -LiteralPath $remove -PathType Leaf) {
        $process = Start-Process -FilePath $remove -ArgumentList $flags -Wait -PassThru -WindowStyle Hidden
        if ($process.ExitCode -ne 0) { throw "Uninstall failed with exit code $($process.ExitCode)." }
    }
}
if ((Test-Path -LiteralPath $registry) -or (Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $installed)) {
    throw 'Uninstall left an application, shortcut or registration.'
}
Write-Output 'Passed  Uninstall'
