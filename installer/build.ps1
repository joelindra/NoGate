[CmdletBinding()]
param(
    [string]$Compiler = $env:ISCC
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Compiler) {
    $command = Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $Compiler = @(
        $command.Source
        "$root\bin\tools\inno\tools\ISCC.exe"
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        ([Environment]::GetFolderPath('ProgramFilesX86') + '\Inno Setup 6\ISCC.exe')
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Install Inno Setup 6 or specify -Compiler with the path to ISCC.exe.'
}

# Keep packaging separate from a running development build.
$payload = Join-Path $PSScriptRoot 'staging'
$output = Join-Path $PSScriptRoot 'output'
& (Join-Path $root 'build.ps1') -OutputDirectory $payload
$app = Join-Path $payload 'NoGate.exe'
$version = [Reflection.AssemblyName]::GetAssemblyName($app).Version
if ($version.Revision -ne 0) { throw 'Use a three-part release version with revision zero.' }
$tag = 'v' + $version.ToString(3)
$setup = Join-Path $output "NoGate-Setup-$tag.exe"
New-Item -Path $output -ItemType Directory -Force | Out-Null
& $Compiler '/Q' "/DPayloadDir=$payload" "/DAppVersion=$($version.ToString(3))" (Join-Path $PSScriptRoot 'NoGate.iss')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup)) { throw 'Installer compilation failed.' }
if ([version](Get-Item -LiteralPath $setup).VersionInfo.FileVersion -ne $version) {
    throw 'Installer and application versions differ.'
}
$portable = Join-Path $output 'NoGate.exe'
Copy-Item -LiteralPath $app -Destination $portable -Force
$hashes = foreach ($file in $setup, $portable) {
    '{0}  {1}' -f (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $file -Leaf)
}
Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Value $hashes -Encoding Ascii
Write-Output $setup
Write-Output $hashes
