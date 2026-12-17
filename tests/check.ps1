$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$src = Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' | Select-Object -ExpandProperty FullName
$icon = Join-Path $root 'src\NoGate.ico'
$exe = Join-Path $env:TEMP ("NoGate-check-" + [guid]::NewGuid().ToString("N") + ".exe")
try {
    & $compiler /nologo /target:exe /main:NoGate.MainWindow "/resource:$icon,NoGate.ico" /warnaserror+ "/out:$exe" `
        /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll `
        /reference:System.Management.dll /reference:System.Runtime.Serialization.dll `
        /reference:Microsoft.VisualBasic.dll /reference:System.Web.Extensions.dll $src (Join-Path $PSScriptRoot 'Checks.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    & $exe
    if ($LASTEXITCODE -ne 0) { throw 'Checks failed.' }
} finally {
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
