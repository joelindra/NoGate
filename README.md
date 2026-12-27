# NoGate

Manage Codex Desktop accounts, compare remaining quota, and switch profiles from the Windows tray.

[Releases](https://github.com/joelindra/NoGate/releases) · [Quick start](#quick-start) · [Auto switch](#auto-switch) · [Troubleshooting](#troubleshooting) · [Build from source](#build-from-source)

![NoGate v0.1.4 dashboard with sample accounts, account health counts, the next reset, and two usage windows](docs/nogate-v0.1.4.png)

## Quick start

NoGate v0.1.4 runs on Windows 10 or 11 with .NET Framework 4.8 or later. Install **Codex Desktop** separately and sign in. Microsoft Store detection and launch use Windows PowerShell and the Appx module.

1. Choose an installer or portable build from [GitHub Releases](https://github.com/joelindra/NoGate/releases). If the version you need is unavailable, [build it locally](#build-from-source).
2. Open NoGate. On first launch, the dashboard lists your existing Codex sign-in. **Current account** shows the frontmost managed Codex window when you return to the dashboard.
3. Choose **Add account** and sign in through the separate Codex window. Once sign-in finishes, choose **Refresh usage** if the email has yet to appear.
4. Select a row to preview usage. Choose a [window mode](#window-modes), then click **Open Codex**. Double-clicking a row, pressing **Enter**, or choosing an account in the tray menu also opens it.

| Build | How to run it |
| --- | --- |
| `NoGate-Setup-v0.1.4.exe` | Quit any running copy of NoGate from the tray. Run setup to install for your Windows user in `%LOCALAPPDATA%\Programs\NoGate`. Setup adds a Start menu entry and offers a desktop shortcut. |
| `NoGate.exe` | Place the executable in a writable folder. If you move it later, toggle **Start NoGate with Windows** off and on to update the startup path. |

Both builds share the same local profiles and preferences. Run one copy at a time. The build is unsigned. Compare the download's SHA-256 hash with its entry in the same release's `SHA256SUMS.txt`.

### Application paths

Open **Settings → Application paths**. Detected paths appear in the fields. Hover to read the full path, use **Browse** to override it, or clear a manual entry and save to restore detection.

- **Codex Desktop** uses the newest registered `OpenAI.Codex` package by default. Detection results are cached for up to an hour, or five minutes after a failed lookup. A missing bundled executable triggers a new lookup.
- For a manual installation, select the desktop executable (`Codex.exe` or `ChatGPT.exe`) whose folder contains `resources\codex.exe`. Use a trusted installation that supports separate profile windows.
- **Gemini** provides a launch shortcut in the tray. Account management and usage tracking apply to Codex Desktop.

<details>
<summary>Settings and sample paths</summary>

![Settings with application paths, usage alerts, auto switch delay, themes and portable preferences](docs/settings.png)

</details>

## Window modes

| Mode | What happens when you open an account |
| --- | --- |
| Separate windows | Each additional profile has its own local history and projects. A profile already assigned to the main window stays there. |
| Single-window mode | NoGate checks for active tasks, closes managed windows when needed, and reopens the main window with the selected sign-in. |

> [!IMPORTANT]
> **Single-window mode shares local chats, projects and settings.** Other clients using the main Codex home can also pick up the selected sign-in. Use separate windows when local histories must stay apart.

The toggle applies to the next open action. To restore your original sign-in, finish active tasks, select the original account by email or alias, and choose **Open Codex** in single-window mode. Turning off the toggle alone leaves the current sign-in in place.

## Auto switch

Auto switch is **off by default**. Use only accounts authorized for the same work and follow your service and workspace rules.

1. Enable **Single-window mode**, open the current account, and close other Codex Desktop profile windows.
2. Check the current account and at least one alternative using the boxes beside the account rows. **Space** toggles the selected row. Open each new profile manually once before including it.
3. Enable **Auto switch** in the footer. The number in parentheses counts checked accounts. Each selection is tied to the account's email and workspace.
4. Choose **Settings → Usage & alerts → Auto switch delay (seconds)**. Enter **1–60 seconds** and save. The default is **5 seconds**.

The countdown starts when NoGate confirms that the current account has exhausted its general quota and extra credits, then finds an eligible checked account. To cancel, turn off **Auto switch** in the dashboard or tray.

NoGate rechecks both identities, usage limits and the main window. Stale readings, duplicate accounts, workspace restrictions, unresolved sign-ins and active tasks can prevent a switch. Verification and reopening Codex take additional time. A five-minute cooldown follows an automatic attempt.

**Resume interrupted work manually.** NoGate does not replay messages or purchase credits.

## Dashboard

| To do this | Use this control |
| --- | --- |
| Review all accounts | Click the account counts or **Next reset**. **Account health** includes filtered-out profiles. Double-click a report row to inspect it on the dashboard. |
| Understand a delay | Open **Activity log** and select **Timing** for individual switch phases. The log keeps the newest 250 events, including checks, cancellations, failures and recovery attempts. |
| Organize profiles | Open **••• → Group & avatar** to choose or create a group and select one of 25 pixel avatars. Clear the group field to remove the assignment. |
| Find an account | Search visible names and emails. **Filter / sort** supports groups, plans, names and remaining usage. Drag rows in **Manual order** within the pinned or unpinned section. Filtering leaves auto-switch selections unchanged. |
| Manage a sign-in | Use **•••** to edit an alias, pin a profile or sign in again. Signing in with a different identity replaces that profile's login. |
| Hide identifying details | **Privacy** masks emails, aliases and custom group names. **Unmask** restores the display. The saved data stays on disk. |
| Adjust the interface | **Settings → Dashboard** controls the theme, pixel animations, adaptive checks and keyboard shortcut. On normal exit NoGate remembers window position, size, maximized state, sort order and compact view. |

<details>
<summary>Account health and avatar picker</summary>

![Account health report with sample profiles, status, next reset and last check](docs/health.png)

![Custom account group and 25 pixel avatars](docs/avatars.png)

</details>

## Usage and alerts

The percentage beside an account is the **lowest remaining quota** across its general limits. Extra credits appear separately. When several limits are exhausted, the account's next reset shows the last blocking reset if all those times are known.

**Best account** ranks fresh, usable, unique profiles. The lowest remaining limit contributes 80% of the score and the average contributes 20%. A reset within the next hour can add up to five points.

**History** shows hourly lows for 24 hours or daily lows for seven days. Gaps indicate missing readings. The depletion estimate needs at least three consecutive hourly samples for the same reset time. Its confidence label reflects the length and consistency of that trend. Forecasts never trigger switching.

<details>
<summary>Quota history and estimated depletion time</summary>

![Quota history with simulated hourly readings and a confidence label](docs/quota-history.png)

</details>

### Refresh schedule

The footer shows when the active account was last checked and when its next check is due. **Refresh usage** requests a manual check. Every ten seconds the scheduler checks which accounts are due, with up to two usage requests running in parallel.

| Account or event | Scheduled behavior |
| --- | --- |
| Active | Every minute by default. Set **Active refresh** to 1–120 minutes. With adaptive checks at the one-minute setting, a drop can trigger a follow-up after 30 seconds. |
| Other profiles | At least five minutes or the configured interval, whichever is longer. Adaptive checks raise the minimum to 15 minutes after three unchanged readings. |
| Pending sign-in | Once a minute while a dashboard is visible. |
| Exhausted limit | Recheck shortly after a known reset, at least daily. With auto switch on, the checked current account can still refresh sooner to track extra credits. |
| Failed request | Retry after 5, 15, 30 and then 60 minutes. Previous data may appear as **Cached**. |
| Offline or asleep | Checks pause while Windows reports no network interface. After reconnection or wake, NoGate schedules a refresh and combines repeated wake events. |

Enable **Low quota notifications** in **Settings → Usage & alerts**. The initial threshold defaults to 15%. Further alerts at 10%, 5%, 1% and 0% respect your threshold. NoGate groups quota notifications from the same refresh. **Notify when quota returns** alerts when the same account and workspace regain quota.

## Tray and shortcuts

| Action | Result |
| --- | --- |
| Right-click the tray icon | Open the menu. Single and double left-clicks are disabled. Choose **Dashboard** for the main window or select an account to open it. |
| **Ctrl + Alt + N** | Open the mini dashboard if the shortcut is enabled and available. Use the arrow keys, **Enter** to open, or **Esc** to dismiss. |
| **Compact** / **Expand** | Keep a smaller dashboard open or return to the main window. |
| Close with **X** | Leave NoGate running in the tray. Choose **Quit NoGate** to exit. |

With quota colors enabled, the robot is mint for available quota, orange for low quota, red for exhausted or restricted usage, and gray when a current reading is unavailable.

When both dashboards are hidden, either alert keeps scheduled checks running. Auto switch monitors the current and checked profiles. With both alerts and auto switch off, **Show quota color on tray icon** keeps just the active account refreshing. Turn it off too to pause background quota checks.

<details>
<summary>Tray menu and compact dashboard</summary>

![Right-click menu with sample accounts and remaining usage](docs/tray.png)

![Compact dashboard with sample profiles](docs/compact.png)

</details>

## Settings backup

Choose **Settings → Export** to save display, alert and timing preferences as `NoGate-settings.json`. Use **Import** to review them, then choose **Save settings** or **Cancel**. Check the privacy toggle and countdown before applying a backup.

Accounts, sign-ins, aliases, groups, avatars, executable paths, activity, Windows startup registration and auto-switch permissions stay local. To transfer an account to another PC, sign in there through Codex Desktop.

## Updates and uninstall

Use **Check for updates** in the tray or enable daily checks in Settings. After confirmation, NoGate verifies the stable release's `NoGate.exe` digest and assembly version, keeps the previous executable, and restarts. The app needs a writable folder and an idle manager.

To upgrade with setup, quit NoGate first. Before uninstalling, restore the original sign-in if needed. Uninstall through Windows Settings. Local accounts, preferences, usage history and Codex data remain on disk.

## Local data and recovery

NoGate uses `%USERPROFILE%\.codex\` as the main Codex home. Single-window switching moves the existing `auth.json` between account folders on the same drive while Codex is closed. NoGate verifies the reopened profile before committing the switch.

| Under `%LOCALAPPDATA%\NoGate\` | Contents |
| --- | --- |
| `profiles\` and `default-session\` | Additional Codex homes and the original sign-in while another account uses the main home |
| `profiles.json`, `settings.json`, `window.json`, `single-window` | Profile index, preferences, window layout and mode |
| `usage.dat` and `activity.dat` | Usage history and activity log protected with Windows DPAPI for the current user |
| `main-session.json`, `main-session.json.mirror` and `main-session.json.writing` | Switch checkpoints and a marker that prevents recovery from an outdated copy |
| `release-check` | Timestamp for update checks |

Keep both folders private. **Remove shortcut** leaves the local data intact. **Remove local profile** moves the separate profile, including its chats and sign-in data, to the Recycle Bin after confirmation.

## Troubleshooting

| Symptom | What to try |
| --- | --- |
| A switch stopped midway | Quit Codex Desktop completely, then choose **Retry recovery**. Keep all account folders and journal files intact. NoGate retries every 30 seconds for a limited time and pauses on conflicts. |
| Codex is busy | Let the active task finish and close any prompts. Check **Activity log → Timing** before retrying. |
| A profile needs attention | Open **Account health**, refresh usage, then use **••• → Sign in again** if prompted. A duplicate has the same email and workspace as another profile. |
| A cancelled login remains visible | Leave NoGate open. After the login window stays closed for at least 30 seconds, NoGate can clear a new shortcut if it has no sign-in file or session history. |
| Detection fails after a Store update | Clear any version-specific manual path, save, and reopen Settings. Check that Codex Desktop launches from Start. |
| The mini dashboard shortcut fails | Another app may have registered it. Right-click the tray icon and choose **Dashboard**. |

## Build from source

From the repository root in Windows PowerShell, run the checks and compile the app with the .NET Framework C# compiler.

```powershell
.\tests\check.ps1
.\build.ps1
```

The checks use synthetic profiles. The build embeds `src\NoGate.ico` and writes `bin\NoGate.exe`. Use `.\build.ps1 -Run` to launch it, or `-OutputDirectory` to choose another folder. Rebuilding a running copy at the same path requests a graceful exit and restarts it after replacement. Close open dialogs within 60 seconds.

For packaging, install Inno Setup 6 and run `.\installer\build.ps1`. It writes the installer, portable executable and `SHA256SUMS.txt` to `installer\output\`. The [packaging guide](installer/README.md) covers verification and release publishing. Run the separate installer test only in a disposable Windows account.

## Contributing

Start with the [account and recovery diagrams](docs/architecture.md). For switching changes, use disposable profiles to test both window modes and interrupted recovery. For UI changes, check the minimum window size, privacy mode and long account names.

Review `git status --short` and `git diff --cached` before submitting. Keep build outputs, local settings, sign-ins and diagnostics out of Git. Use synthetic data in screenshots and include the Windows and Codex Desktop versions you tested.

## License

[MIT](LICENSE)
