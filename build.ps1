param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework 4 compiler was not found.' }

$output = $OutputDirectory
New-Item -ItemType Directory -Force -Path $output | Out-Null
$target = Join-Path $output 'NoGate.exe'
$icon = Join-Path $PSScriptRoot 'src\NoGate.ico'
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs' |
    Select-Object -ExpandProperty FullName

& $compiler /nologo /target:winexe "/win32icon:$icon" "/resource:$icon,NoGate.ico" /optimize+ /warnaserror+ "/out:$target" `
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    /reference:System.Management.dll /reference:System.Runtime.Serialization.dll `
    /reference:Microsoft.VisualBasic.dll /reference:System.Web.Extensions.dll $sources
if ($LASTEXITCODE -ne 0) { throw "The build failed with exit code $LASTEXITCODE." }
Write-Output $target
