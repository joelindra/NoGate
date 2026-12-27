# How NoGate manages Codex Desktop accounts

NoGate tracks three separate states. The selected row controls the usage preview. **Current account** follows the frontmost eligible Codex window. `MainSession.Active` records which account occupies the main Codex home, even when its window is closed.

## 1. Add an account

`MainWindow.OpenProfile` passes the first launch to `CodexProvider.Open`, which opens an isolated window regardless of the saved window mode. [Profile storage](../src/ProfileStore.cs) · [Provider dispatch](../src/Providers.cs)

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

`LoginOnly` keeps a newly signed-in window out of **Current account** until an explicit open succeeds. Cleanup checks for a pending switch, an active profile, a running window, a sign-in file, and a local sessions directory. [Login cleanup](../src/AccountTools.cs)

## 2. Route an open request

The button, double-click, Enter key, and tray shortcuts all call `MainWindow.OpenProfile`. Changing the toggle only saves a preference. [Window actions](../src/MainWindow.cs) · [Window routing](../src/CodexLauncher.cs)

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
    Success --> Update[Recheck Current account and refresh usage]
```

Opening the original account can restore the original main sign-in even with single-window mode off. An unsuccessful open leaves the new profile in login-only mode.

## 3. Switch the main session and recover failures

The launcher checks the target identity, queries its rate limits, and looks for active turns in local thread records before closing windows. The journal records each transition in `main-session.json`. Only the sign-in file moves. The main project's databases and chat files stay in place. [Switch orchestration](../src/CodexLauncher.cs) · [Journal and recovery](../src/MainSession.cs)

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

After an interruption, startup and the next open request check for a nonzero journal step. If a managed Codex process is still running, NoGate prompts the user to quit Codex and schedules bounded retries at 30-second intervals. Conflicting files pause retries. Otherwise, `Recover` works backward from the recorded step. `MoveOnce` recognizes a completed move if the app stopped before it wrote the next checkpoint.

## 4. Refresh usage and sign in again

NoGate scans Codex processes once per discovery pass across all profiles. The refresh queue prioritizes the current and selected accounts and checks up to two separate profiles in parallel. Switching cancels queued checks, signals in-flight quota reads to stop and waits for their workers to exit before taking exclusive access to the session. Identity and active task checks still run before sign-in files move. `AccountHome` resolves the current location of each profile's sign-in before NoGate starts the bundled Codex App Server over standard input and output. [Codex RPC client](../src/CodexService.cs) · [Alerts and countdowns](../src/AccountTools.cs)

```mermaid
flowchart TD
    Trigger([Startup, timer, window activation, or Refresh usage]) --> Check{Switch recovery pending?}
    Check -->|Yes| Pause[Pause usage reads until recovery]
    Check -->|No| Queue[Prioritize the current and selected profiles]
    Queue --> Home[Resolve each account home and call account/read]
    Home --> Signed{ChatGPT account available?}
    Signed -->|No account| Required[Show Sign-in required]
    Signed -->|Other account type| Skip[Show that ChatGPT usage does not apply]
    Signed -->|Yes| Limits[Call account/rateLimits/read]
    Limits -->|Authentication error| Required
    Limits -->|Other failure| Missing[Keep a matching cached reading or show Usage unavailable]
    Limits -->|Success| Render[Show remaining limits and local reset countdowns]
    Render --> Alert{Alerts enabled and lowest general quota at or below threshold?}
    Alert -->|Yes| Notify[Notify once per eligible account until quota recovers]
    Alert -->|No| Refresh[Rearm the alert when quota exceeds the threshold]
    Required -->|User chooses Sign in again| Login[Run codex login for the selected profile]
    Login -->|Completion or cancellation| Check
```

## Desktop monitoring and recovery

[Desktop state](../src/DesktopState.cs) handles network availability and the Windows automatic resume message. Repeated events restart a short timer. A reconnect cancels any countdown, invalidates previous check times and schedules a refresh when the UI is idle. The tray and single-window scope still apply. Sorting and window coordinates are stored separately from the portable preferences.

[Session checkpoints](../src/MainSession.cs) write a marker, atomically replace the primary journal and its mirror, then clear the marker. A missing or unreadable primary can fall back to the mirror only when no write is in progress. Both copies contain metadata only. Recovery still requires idle windows and consistent slot contents.

[Activity](../src/Activity.cs) records bounded operational events and stage durations. It resolves profile names at display time and protects the persisted event list with Windows DPAPI. [Settings backup](../src/SettingsBackup.cs) uses a separate, versioned allowlist of primitive options.

[Account health](../src/Overview.cs) uses the same freshness checks as the dashboard. [Usage history](../src/UsageHistory.cs) records the time and reset boundary for the observed minimum. Forecasts use up to six consecutive hourly changes. The confidence indicator is a heuristic based on variation across these rates. No scheduling decision consumes a forecast.
