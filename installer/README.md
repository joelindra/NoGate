# NoGate Windows installer

For installation and first use, see the [quick start](../README.md#quick-start). This guide covers building, verifying and publishing the Windows installer.

Setup installs NoGate for the current Windows user under `%LOCALAPPDATA%\Programs\NoGate`. It adds a Start menu shortcut, offers a desktop shortcut and registers an uninstaller in Windows Settings. The package contains the application, license and Inno Setup uninstaller.

## Build

Use Windows PowerShell, the .NET Framework C# compiler and [Inno Setup 6](https://jrsoftware.org/isinfo.php). The v0.1.4 build used Inno Setup 6.7.3. Run these commands from the repository root.

```powershell
.\tests\check.ps1
.\installer\build.ps1
```

The script finds `ISCC.exe` via the `ISCC` environment variable, PATH, local build tools or the standard Inno Setup 6 install folders. You can also provide a path explicitly.

```powershell
.\installer\build.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

The build compiles a fresh payload into `installer\staging`. It reads the assembly version from that payload and checks the compiled installer's version before generating checksums.

| File in `installer\output` | Purpose |
| --- | --- |
| `NoGate-Setup-v0.1.4.exe` | Interactive setup for Windows 10 and 11 |
| `NoGate.exe` | Portable application and required in-app update asset |
| `SHA256SUMS.txt` | SHA-256 hashes for both executables |

## Verify

Older installers can remain in `installer\output`. Verify the two files listed in the current build's manifest. This check detects mismatched or modified outputs. For downloaded files, use the manifest from the same release.

```powershell
$output = Join-Path (Get-Location) 'installer\output'
$version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $output 'NoGate.exe')).Version.ToString(3)
$files = @("NoGate-Setup-v$version.exe", 'NoGate.exe')
$manifest = Get-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt')
foreach ($name in $files) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $output $name) -Algorithm SHA256).Hash
    if ($manifest -notcontains "$hash  $name") { throw "Missing or mismatched checksum for $name" }
    Write-Output "Verified $name"
}
```

### Test installation separately

Run the installer test in a **disposable Windows account** without a running copy, existing installation or NoGate shortcuts. It performs a real installation and reinstall in a temporary folder, verifies the installed binary, shortcut and registered version, then runs the uninstaller.

```powershell
.\tests\installer.ps1
```

Before release, also try the interactive wizard, optional desktop shortcut and launch option. Setup requires NoGate to quit from the tray. Uninstall keeps user profiles, preferences and usage data. It removes the startup value only when it points to the installed executable.

## Publish a release

1. Set `AssemblyVersion` in [VersionInfo.cs](../src/VersionInfo.cs) with a zero revision. For example, `0.1.4.0` maps to `v0.1.4`. Update the version in both guides.
2. Build and verify the assets. Keep the `AppId` in [NoGate.iss](NoGate.iss) stable across upgrades.
3. Attach the matching installer, `NoGate.exe` and `SHA256SUMS.txt` to a stable [GitHub release](https://github.com/joelindra/NoGate/releases) with the same version tag. The updater expects the portable executable and its SHA-256 digest in GitHub release metadata.
4. Keep generated files, compiler tools and signing material out of Git. The release assets are intentionally ignored.

Setup blocks installing older versions over newer executables. The Windows Apps entry reflects the last installer version. In-app updates replace only the application binary.
