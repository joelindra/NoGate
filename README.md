# NoGate

**Manage Codex Desktop accounts and track usage from the Windows system tray.**

NoGate lets you sign in to several accounts, compare remaining usage, and choose which account to open. Keep separate windows for separate workspaces, or switch the account in your main Codex window to keep local projects and recent chats in view.

NoGate is an independent community project. Codex Desktop is the only working integration. Gemini and Claude appear as **Coming Soon** in the interface.

<img width="1326" height="887" alt="image" src="https://github.com/user-attachments/assets/45262dd3-6b1a-49e0-b454-3966a7edf2a0" />

> [!IMPORTANT]
> **Single-window mode shares local history.** The selected account uses the main Codex home, including its local chats, projects, and settings. Other Codex clients using that home can also pick up the selected sign-in. Use separate windows when you need separate local histories.

## Build and run

You need Windows, the Microsoft Store installation of Codex Desktop, Windows PowerShell with the Appx module, and the .NET Framework 4.x C# compiler (`csc.exe`). The build script looks in the standard 64-bit and 32-bit Framework directories.

Download or clone the source, open Windows PowerShell in the folder containing `build.ps1`, and run the following commands.

```powershell
.\build.ps1
.\bin\NoGate.exe
```

The script compiles the WinForms application using the framework libraries and embeds the app icon. You can also build to a different folder with `.\build.ps1 -OutputDirectory .\out`. Rebuilding a running copy automatically quits and restarts that copy after compilation succeeds. Close any open dialogs within 60 seconds. If NoGate stays busy, the existing build remains in place. Use `.\build.ps1 -Run` to launch even when NoGate was closed.

## Application paths

Open **Settings → Application paths**. Detected executables appear directly in the fields with an **Auto-detected** label. Hover to see the full path. Paste a local executable path or choose **Browse** to override it. Clear a manual path to restore detection. Saving settings keeps automatic paths dynamic.

- **Codex Desktop** defaults to the newest registered `OpenAI.Codex` package. NoGate reuses the bundled CLI path for up to an hour, unless the file disappears or NoGate restarts. After a failed lookup, it waits five minutes before trying detection again.
- For a manual installation, select the trusted desktop executable (`Codex.exe` or `ChatGPT.exe`) with a sibling `resources\codex.exe`. Store installations still use Windows package activation. Other builds launch directly and must support Codex profile isolation. Clear a version-specific path after a Store update if it stops working.
- **Gemini** and **Claude** add launch shortcuts to the tray menu when found in supported Windows packages, App Paths registry entries or common installation folders, or when specified manually. They do not enable account switching or usage tracking.

NoGate checks usage at startup and tracks the last check for each account. Pending new sign-ins can refresh once a minute while the manager is visible. **Refresh usage** bypasses the usage interval.

## Add your first account

1. Open NoGate. The first entry represents your original Codex sign-in. NoGate displays the email when Codex returns it.
2. Choose **Add account**. A separate Codex window opens for sign-in, even when single-window mode is enabled. The main window stays open.
3. Complete the Codex sign-in prompts. Return to NoGate and wait for the temporary account name to change to your email. Choose **Refresh usage** to check manually.
4. Select the account to preview its usage. Choose the window mode you want, then click **Open Codex**. Double-clicking a row, pressing Enter, or choosing an account from the tray also opens it.

**Current use** tracks the frontmost managed Codex window when you return to NoGate. A new login window is excluded until you activate its account. Selecting a row only changes the preview.

## Choose a window mode

| Mode | What happens when you choose **Open Codex** |
| --- | --- |
| Separate windows | NoGate opens or focuses the selected profile with its own local data. An account already using the main window stays there. |
| Single-window mode | NoGate checks the selected sign-in and looks for active tasks. When changing accounts, it closes managed windows and restarts the main Codex window with the selected sign-in. |

The toggle saves your preference. It takes effect on the next open action. Finish active tasks before switching. To restore your original sign-in, select the row labeled **Default profile** and choose **Open Codex**. Turning off the toggle alone does not restore the previous sign-in.

## Accounts and usage

- **Search accounts** matches the displayed name. **Filter / sort** filters by subscription plan and sorts by email or remaining quota.
- **Remaining usage** shows the limits Codex reports, local reset times, and countdowns. The percentage in an account row is the lowest remaining general limit. **Usage unavailable** means NoGate could not obtain a reading.
- **Settings** controls the refresh interval, email masking, startup with Windows, minimizing to the tray, and low-quota notifications. New installations refresh every 10 minutes by default. Choose 5–120 minutes. Older intervals under 5 minutes are raised to 5. Optional alerts default to a 15% threshold and keep usage checks running in the tray.
- **Sign in again** in the account menu starts the bundled Codex login flow. Complete it in your browser or press Esc in NoGate to cancel. Signing in with a different identity replaces that profile's login.
- **Duplicate account** means the reported email and workspace name match another entry. Review the existing account before removing an extra shortcut.
- **Remove shortcut** keeps the profile on disk. **Remove local profile** asks for confirmation and sends the separate profile, including local chats and sign-in data, to the Windows Recycle Bin. Switch away from that profile and close its window first.

Closing NoGate with **X** sends it to the tray. Double-click the tray icon to reopen it. **Close idle profile processes** checks separate profiles for background processes with no visible window or detected active task.

## Local data and recovery

NoGate relies on Codex's file-backed ChatGPT sign-in for single-window switching. It moves the existing `auth.json` between account folders while Codex is closed. The folders must be on the same drive. NoGate records the steps in a local journal and commits the change after checking the reopened profile.

| Location | Contents |
| --- | --- |
| `%USERPROFILE%\.codex\` | Main Codex home, local history, and the sign-in currently assigned to it |
| `%LOCALAPPDATA%\NoGate\profiles\` | Individual Codex homes and desktop data for additional profiles |
| `%LOCALAPPDATA%\NoGate\default-session\` | Original sign-in while another account occupies the main home |
| `%LOCALAPPDATA%\NoGate\` | Account index, preferences, window-mode flag, and switch journal |

Treat both directories as private. Email masking affects the NoGate display. It does not encrypt files. Before removing NoGate or its data, restore the original sign-in and check it in Codex.

### Troubleshooting

| Symptom | What to do |
| --- | --- |
| A switch stopped midway | NoGate attempts to roll back a failed restart. If recovery is pending, quit Codex Desktop completely, reopen NoGate, and retry **Open Codex**. Keep the journal and account folders intact. |
| A task is still active | Let the current turn finish and retry. NoGate checks local activity before closing managed windows. |
| A cancelled login remains in the list | Leave NoGate visible. After it observes the login window closed for at least 30 seconds, it can remove a new unsigned shortcut with no session history. Files remain on disk. |
| Account details are missing | Check the connection, refresh usage, and use **Sign in again** if Codex requests authentication. |
| A Desktop update breaks launching | Open Codex from the Start menu and verify that the Store package works. NoGate depends on the package layout, bundled CLI, and local state formats, which can change. |

## Codex low-level design (LLD)

NoGate tracks three separate states. The selected row controls the usage preview. **Current use** follows the frontmost eligible Codex window. `MainSession.Active` records which account occupies the main Codex home, even when its window is closed.

### 1. Add an account

`MainWindow.OpenProfile` passes the first launch to `CodexProvider.Open`, which opens an isolated window regardless of the saved window mode. [Profile storage](src/ProfileStore.cs) · [Provider dispatch](src/Providers.cs)

```mermaid
flowchart TD
    Add([Add account]) --> Pending{Switch recovery pending?}
    Pending -->|Yes| Wait[Recover the previous switch first]
    Pending -->|No| Save[Save a new profile ID in profiles.json]
    Save --> Flags[Set LoginOnly and AwaitingLogin]
    Flags --> Open[Launch Codex with separate home and desktop folders]
    Open --> Check[Poll account/read while NoGate is visible]
    Check --> Email{Email returned?}
    Email -->|Yes| Record[Clear AwaitingLogin and display email]
    Record --> Match{Email and workspace match another entry?}
    Match -->|Yes| Duplicate[Flag the duplicate for review]
    Match -->|No| Ready[Ready for Open Codex]
    Email -->|No| Cancel{Sign-in required and window closed for at least 30 seconds?}
    Cancel -->|No| Check
    Cancel -->|Yes| Safe{Cleanup checks pass?}
    Safe -->|Yes| Remove[Remove the shortcut and keep local files]
    Safe -->|No| Keep[Keep the profile and retry later]
```

`LoginOnly` keeps a newly signed-in window out of **Current use** until an explicit open succeeds. Cleanup checks for a pending switch, an active profile, a running window, a sign-in file, and a local sessions directory. [Login cleanup](src/AccountTools.cs)

### 2. Route an open request

The button, double-click, Enter key, and tray shortcuts all call `MainWindow.OpenProfile`. Changing the toggle only saves a preference. [Window actions](src/MainWindow.cs) · [Window routing](src/CodexLauncher.cs)

```mermaid
flowchart TD
    Open([Open Codex]) --> Guard[Check for a known duplicate and recover any pending switch]
    Guard --> Login{LoginOnly profile?}
    Login -->|Yes| Valid{Signed in and distinct from saved identities?}
    Valid -->|No| Stop[Stop and show the reason]
    Valid -->|Yes| Mode
    Login -->|No| Mode{Single-window mode or default profile?}
    Mode -->|No| Location{Selected account occupies the main home?}
    Location -->|No| Separate[Open or focus the separate window]
    Location -->|Yes| Main[Open or focus the main window]
    Mode -->|Yes| Same{Selected account already in the main home?}
    Same -->|Yes| Idle[In single-window mode, check and close other profiles]
    Idle --> Main
    Same -->|No| Switch[Run the main-session switch below]
    Switch -->|Committed| Success
    Main --> Success[Clear LoginOnly after success and focus the window]
    Separate --> Success
    Success --> Update[Recheck Current use and refresh usage]
```

Opening **Default profile** can restore the original main sign-in even with single-window mode off. An unsuccessful open leaves the new profile in login-only mode.

### 3. Switch the main session and recover failures

The launcher checks the target identity, queries its rate limits, and looks for active turns in local thread records before closing windows. The journal records each transition in `main-session.json`. Only the sign-in file moves. The main project's databases and chat files stay in place. [Switch orchestration](src/CodexLauncher.cs) · [Journal and recovery](src/MainSession.cs)

```mermaid
flowchart TD
    Start([Change the main account]) --> Check{Session checks pass and tasks idle?}
    Check -->|No| Abort[Report the issue before closing windows]
    Check -->|Yes| Close[Close managed windows and check for a restart]
    Close --> Begin[BeginSwitch checks drive and file locations]
    Begin --> One[Step 1 · Record target and original file presence]
    One --> Park[Move the outgoing sign-in to its slot if present]
    Park --> Two[Step 2 · Move the target sign-in into the main home]
    Two --> Three[Step 3 · Verify identity, open Codex, verify again]
    Three --> Commit{Identity and file checks pass?}
    Commit -->|Yes| Done[Commit target as Active and reset to step 0]
    Commit -->|No| Rollback[Close the failed main window and attempt recovery]
    Failure([Error during a journaled move or launch]) --> Rollback
    Rollback --> Restore[Return the incoming sign-in and restore the previous state]
    Restore -->|Consistent| Reopen[Reset to step 0 and reopen the main window if previously running]
    Restore -->|Conflicting files| Halt[Stop recovery and preserve the pending journal]
```

After an interruption, startup and the next open request check for a nonzero journal step. If a managed Codex process is still running, NoGate asks the user to quit Codex before retrying. Otherwise, `Recover` works backward from the recorded step. `MoveOnce` recognizes a completed move if the app stopped before it wrote the next checkpoint.

### 4. Refresh usage and sign in again

Quota reads and switching share a session lock. `AccountHome` resolves the current location of each profile's sign-in before NoGate starts the bundled Codex App Server over standard input and output. [Codex RPC client](src/CodexService.cs) · [Alerts and countdowns](src/AccountTools.cs)

```mermaid
flowchart TD
    Trigger([Startup, timer, window activation, or Refresh usage]) --> Check{Switch recovery pending?}
    Check -->|Yes| Pause[Pause usage reads until recovery]
    Check -->|No| Home[Resolve the account home and call account/read]
    Home --> Signed{ChatGPT account available?}
    Signed -->|No account| Required[Show Sign-in required]
    Signed -->|Other account type| Skip[Show that ChatGPT usage does not apply]
    Signed -->|Yes| Limits[Call account/rateLimits/read]
    Limits -->|Authentication error| Required
    Limits -->|Other failure| Missing[Show Usage unavailable]
    Limits -->|Success| Render[Show remaining limits and local reset countdowns]
    Render --> Alert{Alerts enabled and lowest general quota at or below threshold?}
    Alert -->|Yes| Notify[Notify once per eligible account until quota recovers]
    Alert -->|No| Refresh[Rearm the alert when quota exceeds the threshold]
    Required -->|User chooses Sign in again| Login[Run codex login for the selected profile]
    Login -->|Completion or cancellation| Check
```

## Contributing

Build from a clean checkout and describe the Windows and Codex Desktop versions you tested. For changes to switching, use disposable profiles and check both window modes, cancelled sign-in, and recovery after interruption. For UI changes, check the minimum window size and long account names.

The [provider catalog](src/Providers.cs) connects the [WinForms interface](src/MainWindow.cs) to the [Codex launcher](src/CodexLauncher.cs) and [usage service](src/CodexService.cs). The [session journal](src/MainSession.cs) handles account transitions and recovery.

Before submitting a pull request, review `git status --short` and `git diff --cached`. Use synthetic data in screenshots and reports. Keep account folders, authentication files, chat transcripts, and raw diagnostics private.

## License

NoGate is distributed under the [MIT License](LICENSE).
