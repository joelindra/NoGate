# NoGate

**Switch Codex Desktop accounts and check remaining usage from the Windows tray.**

[Releases](https://github.com/joelindra/NoGate/releases) · [Installation](#installation) · [Usage and alerts](#usage-and-alerts) · [Troubleshooting](#troubleshooting) · [Build from source](#build-from-source)

NoGate is an independent community project. Version 0.1.1 adds a Windows installer, a pixel-art dashboard, and faster window discovery across multiple profiles. The dashboard shows each account's remaining limits and reset times. You choose when to switch. Gemini is available as an optional launch shortcut.

![NoGate v0.1.1 dashboard with sample accounts and two quota windows](docs/nogate-v0.1.1.png)

> [!IMPORTANT]
> **Single-window mode shares local history.** The selected account uses the main Codex home, including local chats, projects and settings. Other clients using that home can pick up the selected sign-in. Choose separate windows for separate local histories.

## Installation

Use Windows 10 or 11 with .NET Framework 4.8 or later. Install Codex Desktop separately and sign in. The Microsoft Store installation uses Windows PowerShell and its Appx module for detection and launching.

1. Get **NoGate-Setup-v0.1.1.exe** from the [release assets](https://github.com/joelindra/NoGate/releases) when available, or [build the installer locally](installer/README.md).
2. If NoGate is running, right-click its tray icon and select **Quit NoGate**. You can leave Codex open.
3. Run setup. Choose whether to create a desktop shortcut, then click **Install**. Leave **Launch NoGate** checked to open the manager.

Setup installs for the current Windows user in `%LOCALAPPDATA%\Programs\NoGate` and adds a Start menu entry. It requires no administrator access.

**Portable option** — Place `NoGate.exe` in a writable folder and open it directly. Both versions use the same per-user accounts and preferences. Run one copy at a time. If you move a portable copy with automatic startup enabled, turn **Start NoGate with Windows** off and back on from the new location.

This build is unsigned. Windows may display an unknown publisher warning. Check the SHA-256 hash against the matching release's `SHA256SUMS.txt` before running a download.

## Application paths

Open **Settings → Application paths**. Detected executables appear directly in the fields with an **Auto-detected** label. Hover to see the full path. Paste a local executable path or choose **Browse** to override it. Clear a manual path to restore detection. Saving settings keeps automatic paths dynamic.

- **Codex Desktop** defaults to the newest registered `OpenAI.Codex` package. NoGate reuses the bundled CLI path for up to an hour, unless the file disappears or NoGate restarts. After a failed lookup, it waits five minutes before trying detection again.
- For a manual installation, select the trusted desktop executable (`Codex.exe` or `ChatGPT.exe`) with a sibling `resources\codex.exe`. Store installations still use Windows package activation. Other builds launch directly and must support Codex profile isolation. Clear a version-specific path after a Store update if it stops working.
- **Gemini** adds a tray shortcut. Only select trusted executables.

NoGate checks usage at startup and tracks the last check for each account. Pending new sign-ins can refresh once a minute while the manager is visible. **Refresh usage** bypasses the usage interval.

## Add your first Codex account

1. Open NoGate. The first entry represents your original Codex sign-in. NoGate displays the email when Codex returns it.
2. Choose **Add account**. A separate Codex window opens for sign-in, even when single-window mode is enabled. The main window stays open.
3. Complete the Codex sign-in prompts. Return to NoGate and wait for the temporary account name to change to your email. Choose **Refresh usage** to check manually.
4. Select the account to preview its usage. Choose the window mode you want, then click **Open Codex**. Double-clicking a row, pressing Enter, or choosing an account from the tray also opens it.

**Current account** tracks the frontmost managed Codex window when you return to NoGate. A new login window is excluded until you activate its account. Selecting a row only changes the preview.

## Choose a window mode

| Mode | What happens when you choose **Open Codex** |
| --- | --- |
| Separate windows | NoGate opens or focuses the selected profile with its own local data. An account already using the main window stays there. |
| Single-window mode | NoGate checks the selected sign-in and looks for active tasks. When changing accounts, it closes managed windows and restarts the main Codex window with the selected sign-in. |

The toggle saves your preference. It takes effect on the next open action. Finish active tasks before switching. To restore your original sign-in, select your original account by its email or alias and choose **Open Codex**. Turning off the toggle alone does not restore the previous sign-in.

## Usage and alerts

The account list shows the lowest remaining percentage across general limits. Select an account to see each window, its local reset time, and the countdown. **Best account** marks the highest remaining general quota among fresh, usable, unique accounts. Ties favor the current account, then pinned accounts.

| Check | Timing |
| --- | --- |
| Active account | Every minute by default. Set **Settings → Active refresh (minutes)** to 1–120. Saved intervals survive upgrades. |
| Other accounts | Every five minutes or the configured interval, whichever is longer. |
| Pending sign-in | Once a minute while the manager is visible. |
| Limit reset | Recheck shortly after a reported reset. Exhausted limits with a known reset wait until then, up to one day. |
| Usage request failure | Retry after 5, 15, 30 and then 60 minutes. A matching previous reading may appear as cached. |

A local timer checks which accounts are due every ten seconds. NoGate checks up to two profiles in parallel, starting with the current and selected accounts. **Open Codex** cancels queued reads and waits for in-flight reads before changing the session. Offline checks pause when Windows reports no network interface.

- **Account actions** (•••) lets you edit aliases, pin accounts and sign in again. Press Esc to cancel a new browser login. Signing in with another identity replaces that profile's login.
- **Search accounts** matches visible names and unmasked emails. **Filter / sort** supports plans, names and remaining usage. Pinned accounts stay first.
- **Low quota notifications** use a 15% threshold by default. **Notify when quota returns** alerts when a zero balance becomes available for the same account and workspace.
- **Duplicate account** means the reported email and workspace match an existing entry. **Remove shortcut** keeps local data. **Remove local profile** moves the separate profile, including chats and sign-in data, to the Recycle Bin after confirmation.

### Tray controls

Left-click for quick switching, double-click to open the manager, or right-click for the full menu. Closing the window with **X** leaves NoGate in the tray. **Close idle profile processes** checks separate profiles for background processes without visible windows or active tasks.

With the manager hidden or minimized, either quota alert keeps scheduled checks running. With both alerts off, only the active account refreshes if tray quota color is enabled. Turning that option off too pauses background checks. Green indicates available quota, amber indicates the alert threshold, and red indicates exhaustion or restrictions.

## Updates and uninstall

Right-click the tray icon and select **Check for updates**. Daily GitHub checks are optional. After confirmation, NoGate verifies the stable release asset's SHA-256 against GitHub metadata and checks its assembly version. It keeps the previous executable alongside the new one and restarts automatically. This requires an idle manager and a writable application folder.

You can also quit NoGate and run a newer installer. To remove the installed application, restore your original sign-in in Codex if desired, quit NoGate, then choose **Windows Settings → Apps → NoGate → Uninstall**. Uninstalling leaves account data, cached usage, preferences and Codex history on the computer.

## Local data and recovery

NoGate relies on Codex's file-backed ChatGPT sign-in for single-window switching. It moves the existing `auth.json` between account folders while Codex is closed. The folders must be on the same drive. NoGate records the steps in a local journal and commits the change after checking the reopened profile.

| Location | Contents |
| --- | --- |
| `%USERPROFILE%\.codex\` | Main Codex home, local history, and the sign-in currently assigned to it |
| `%LOCALAPPDATA%\NoGate\profiles\` | Individual Codex homes and desktop data for additional profiles |
| `%LOCALAPPDATA%\NoGate\default-session\` | Original sign-in while another account occupies the main home |
| `%LOCALAPPDATA%\NoGate\` | Account index, preferences, window-mode flag, and switch journal |

Treat both directories as private. Windows DPAPI protects the usage cache for the current user. NoGate ignores cached readings older than seven days. Email masking affects the NoGate display. It does not encrypt files. Before removing NoGate or its data, restore the original sign-in and check it in Codex.

### Troubleshooting

| Symptom | What to do |
| --- | --- |
| A switch stopped midway | NoGate attempts to roll back a failed restart. If recovery is pending, quit Codex Desktop completely, quit NoGate from the tray, reopen it, and retry **Open Codex**. Keep the journal and account folders intact. |
| A task is still active | Let the current turn finish and retry. NoGate checks local activity before closing managed windows. |
| A cancelled login remains in the list | Leave NoGate visible. After it observes the login window closed for at least 30 seconds, it can remove a new unsigned shortcut with no session history. Files remain on disk. |
| Account details are missing | Check the connection, refresh usage, and use **Sign in again** if Codex requests authentication. |
| A Desktop update breaks launching | Open Codex from the Start menu and verify that the Store package works. NoGate depends on the package layout, bundled CLI, and local state formats, which can change. |

## Build from source

Open Windows PowerShell at the repository root. The build uses the .NET Framework C# compiler in the standard Framework64 or Framework directory and embeds the NoGate icon.

```powershell
.\build.ps1 -Run
.\tests\check.ps1
.\installer\build.ps1
```

The first command builds and opens `bin\NoGate.exe`. Omit `-Run` to build without starting a closed copy. Rebuilding a running copy requests a graceful exit and restarts it after replacement. Close any dialogs within 60 seconds. Use `-OutputDirectory` to choose another build folder.

The second command runs checks with synthetic profiles. The third requires Inno Setup 6 and writes release assets to `installer\output`. See the [packaging guide](installer/README.md) for prerequisites, installer testing and release instructions.

[Account management and recovery diagrams](docs/architecture.md) explain profile isolation, window routing and the session journal.

## Contributing

Build from a clean checkout and describe the Windows and Codex Desktop versions you tested. For changes to switching, use disposable profiles and check both window modes, cancelled sign-in, and recovery after interruption. For UI changes, check the minimum window size and long account names.

The [provider catalog](src/Providers.cs) connects the [WinForms interface](src/MainWindow.cs) to the [Codex launcher](src/CodexLauncher.cs) and [usage service](src/CodexService.cs). The [session journal](src/MainSession.cs) handles account transitions and recovery.

Before submitting a pull request, review `git status --short` and `git diff --cached`. Use synthetic data in screenshots and reports. Keep account folders, authentication files, chat transcripts, and raw diagnostics private.

## License

NoGate is distributed under the [MIT License](LICENSE).
