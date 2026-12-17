# NoGate Windows installer

Setup installs NoGate for the current Windows user under `%LOCALAPPDATA%\Programs\NoGate`. It adds a Start menu shortcut, offers a desktop shortcut and registers an uninstaller in Windows Settings. Only the application and license are packaged alongside Inno Setup's uninstaller.

## Build

Use Windows PowerShell, the .NET Framework compiler and [Inno Setup 6](https://jrsoftware.org/isinfo.php). This release was built with Inno Setup 6.7.3. Run these commands from the repository root.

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
| `NoGate-Setup-v0.1.1.exe` | Interactive setup for Windows 10 and 11 |
| `NoGate.exe` | Portable application and required in-app update asset |
| `SHA256SUMS.txt` | SHA-256 hashes for both executables |

## Verify

Run the installer test in a disposable Windows account without a running copy, existing installation or NoGate shortcuts. The test performs a real installation and reinstall in a temporary folder, verifies the installed binary, shortcut and registered version, then runs the uninstaller.

```powershell
.\tests\installer.ps1
Get-FileHash -Algorithm SHA256 .\installer\output\*.exe
```

Before release, also try the interactive wizard, optional desktop shortcut and launch option. Setup requires NoGate to quit from the tray. Uninstall keeps user profiles, preferences and usage data. It removes the startup value only when it points to the installed executable.

## Publish a release

1. Set `AssemblyVersion` in [VersionInfo.cs](../src/VersionInfo.cs) with a zero revision. For example, `0.1.1.0` maps to `v0.1.1`. Update the version in both guides.
2. Build and verify the assets. Keep the `AppId` in [NoGate.iss](NoGate.iss) stable across upgrades.
3. Attach all three files to a matching stable [GitHub release](https://github.com/joelindra/NoGate/releases). The updater expects `NoGate.exe` and its SHA-256 digest in GitHub release metadata.
4. Keep generated files, compiler tools and signing material out of Git. The release assets are intentionally ignored.

Setup blocks installing older versions over newer executables. The Windows Apps entry reflects the last installer version. In-app updates replace only the application binary.
