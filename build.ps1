param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),
    [switch]$Run
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework 4 compiler was not found.' }

$output = $OutputDirectory
New-Item -ItemType Directory -Force -Path $output | Out-Null
$output = (Resolve-Path -LiteralPath $output).ProviderPath
$target = Join-Path $output 'NoGate.exe'
$staged = Join-Path $output ('NoGate.build-' + [guid]::NewGuid().ToString('N') + '.exe')
$icon = Join-Path $PSScriptRoot 'src\NoGate.ico'
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs' |
    Select-Object -ExpandProperty FullName

function Start-NoGateBuild {
    $app = Start-Process -FilePath $target -WorkingDirectory $output -PassThru
    if (!$app.WaitForInputIdle(15000) -or $app.HasExited) {
        throw 'NoGate did not finish starting.'
    }
    Write-Host "Started NoGate (PID $($app.Id))."
}

try {
    & $compiler /nologo /target:winexe "/win32icon:$icon" "/resource:$icon,NoGate.ico" /optimize+ /warnaserror+ "/out:$staged" `
        /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        /reference:System.Security.dll /reference:System.Management.dll /reference:System.Runtime.Serialization.dll `
        /reference:Microsoft.VisualBasic.dll /reference:System.Web.Extensions.dll $sources
    if ($LASTEXITCODE -ne 0) { throw "The build failed with exit code $LASTEXITCODE." }

    $session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    $running = @(Get-Process -Name NoGate -ErrorAction SilentlyContinue |
        Where-Object { $_.SessionId -eq $session -and $_.Path -eq $target })
    if ($running.Count -gt 1) { throw 'Multiple NoGate processes found. Retry when the profile launch finishes.' }
    if ($running.Count -eq 1) {
        $app = $running[0]
        try {
            $request = [System.Threading.EventWaitHandle]::OpenExisting("Local\NoGate.Update.$($app.Id)")
        } catch [System.Threading.WaitHandleCannotBeOpenedException] {
            throw 'This version needs a one-time Quit NoGate from the tray before updating.'
        }
        try {
            Write-Host 'Waiting for NoGate to finish active operations and close. Close any open dialogs.'
            [void]$request.Set()
            if (!$app.WaitForExit(60000)) { throw 'NoGate is still busy. The existing build was kept.' }
        } finally {
            [void]$request.Reset()
            $request.Dispose()
        }
    }

    try {
        if (Test-Path -LiteralPath $target) { [IO.File]::Replace($staged, $target, "$target.bak") }
        else { [IO.File]::Move($staged, $target) }
    } catch {
        if ($running.Count -eq 1 -and (Test-Path -LiteralPath $target)) { Start-NoGateBuild }
        throw
    }
    if ($running.Count -eq 1 -or $Run) { Start-NoGateBuild }
    Write-Output $target
} finally {
    if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged }
}
