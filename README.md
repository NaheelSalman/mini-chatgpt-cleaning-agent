# Mini Cleaner · Codex storage cleanup for Windows

**Codex taking up space on C:? See what grew before you delete anything.**

A long-running Codex workspace can accumulate session history, generated images, attachments, logs and caches. Deleting the whole `.codex` folder can cost you conversations, credentials and configuration. Mini Cleaner shows which categories consume space, how they changed since the last scan, and what you can safely review for cleanup.

- **Find the growth.** Compare ChatGPT and Codex storage by category, size and age.
- **Keep your work.** Sessions, attachments, memories and generated files stay out of automatic cleanup.
- **Clean verified caches.** Review exact paths, close the owning app, then choose permanent removal. If nothing qualifies, the widget shows zero.
- **Investigate a full drive.** Check developer downloads, installed applications and large files when AI storage alone doesn't explain the problem.

Built by NaheelSalman with GPT-6.3 Astra (Medium) for Windows x64.

**[Download the latest release](https://github.com/NaheelSalman/mini-chatgpt-cleaning-agent/releases/latest)** · [Noncommercial license](LICENSE)

![Mini Cleaner showing a drive scan with example activity](preview.png)

## Start locally

The desktop widget, file analysis, duplicate detection and manual cleanup work without an AI account, Avyra or SQL Server. The Smart Agent dashboard uses built-in rules. **Ask Codex via Avyra** is an optional second opinion. SQL inspection runs only when requested.

**Deletion is permanent.** Always review the path list and keep backups. No disk scan authorizes deletion.

## Run

Open **dist/MiniCleaner.exe** on a machine with .NET Desktop Runtime 10 x64. **dist/MiniCleaner-Setup.exe** includes its own runtime and installs for the current user. Both builds are unsigned. Run one copy at a time. Close the portable version before installing.

Drag the header to move the widget. The dash hides it in the tray, and × exits. Double-click the tray icon to restore. Review opens the dashboard. The gear controls startup, always-on-top, retention, exclusions and Avyra.

## Parallel scans

You can inspect SQL logs while scanning C, compare duplicates and run a quick storage scan at the same time. A dot marks each busy tab. Switch tabs to see elapsed time, progress and the task's activity. Choose **Cancel** on that tab to stop only that task. Background completion leaves the active form in place.

Smart Agent, AI storage and Microsoft app caches share one storage task because they update the same results. Each scanner runs once at a time. Permanent deletion and SQL log shrinking require scans to finish or be canceled first. Weekly cleanup waits until the app is idle. Exiting cancels all active work and waits for it to finish.

## Smart Agent

Open Review to see the ranked cleanup list. **Clean now** also works from the widget. It opens one confirmation with category totals and a paged list of exact file paths. **Delete permanently** bypasses the Recycle Bin. Cancel has no effect on files.

- Verified npm, NuGet HTTP and pip downloads more than 24 hours old are preselected when their package managers are idle. Cleaning can require internet access on future builds. Installed dependencies and virtual environments stay in place.
- The Downloads copy of codex.msix and older crash dumps are optional and unchecked. Select them only if you no longer need the installer or debugging evidence.
- Developer downloads, installers and crash dumps are manual only. The weekly setting applies solely to eligible ChatGPT and Codex caches.
- The last C-drive scan supplies separate maintenance suggestions for SQL transaction logs, installed NuGet packages, hibernation, virtual disks and Visual Studio installer storage. These have no deletion action.

## Microsoft app caches

The startup scan checks known Teams, Edge, Outlook, OneDrive, Copilot and Visual Studio profile locations on C. Choose **Smart Agent → Review app caches** for a Microsoft-only selection. Exit busy apps, then use **Refresh caches** to recheck them without scanning the drive. The widget's combined total includes eligible Microsoft caches.

**Clean now** shows a permanent deletion manifest before removal. These groups have no age minimum and are excluded from weekly cleanup. Only validated Chromium web, compiled code and graphics cache files qualify. The app leaves the surrounding LocalCache folder, IndexedDB, cookies, Service Worker data and offline storage alone. Apps may reload resources after cleaning. Unsupported layouts or uncertain activity stay out of the cleanup queue.

## WhatsApp Desktop

The Windows Store version of WhatsApp is checked during every local scan. Exit WhatsApp, including the tray process, and scan again to enable cleanup. The cleaner only accepts identified WebView HTTP, code, shader and GPU cache groups in the default profile plus rotated application diagnostics older than 24 hours. It skips unrecognized layouts, locked files and uncertain process activity. Verified WebView groups can include recently used assets. WhatsApp may download them again. Messages, sessions, storage databases, service workers, media and downloads are outside the deletion rules. Weekly cleanup does not include WhatsApp.

## SQL Server transaction logs

Open **Review → SQL logs → Connect and scan**. Windows authentication is the default. For SQL authentication enter your authorized login and password. Encryption defaults to Optional with Trust server certificate unchecked. Server name accepts this computer's name, localhost, a dot, or a local named instance. Keep **<default>** to use the login's default database and inspect accessible user databases, or type one database name. Optional encryption permits unencrypted traffic after login. Choose Mandatory when the instance has an appropriate certificate. The password stays in memory for this session. Sign out or exit to discard it. SQL inspection is independent of Avyra. Only accessible, online user databases are inspected. Try .\SQLEXPRESS or (localdb)\MSSQLLocalDB for local named instances.

| Server capability | Available actions |
| --- | --- |
| SQL Server 2022 and newer | Inspect and request low-priority shrink when eligible |
| SQL Server 2016 SP2 through 2019 with the required log metadata | Inspect and request a one-time shrink only when other sessions are disconnected |
| Earlier versions or insufficient metadata permissions | Read allocated log sizes where supported. No shrink |

Detailed inspection requires server activity visibility. Shrink also requires database ownership or sysadmin rights. The legacy query paths were tested on isolated SQL Server 2025 LocalDB. Older server builds and TLS configurations have not been individually verified.

A log file's allocated size is not the reclaimable amount. Use a one-time shrink after abnormal growth and verified backups. Avoid recurring shrink and regrowth. An active request, open transaction, required backup or other reuse wait prevents the operation. The cleaner rechecks the same log file immediately before execution. Enter a **Target MB** from 1 to just below the current log size. For example, enter **100** to request a 100 MB log from a 10 GB allocation. **Maximum shrink** requests 1 MB. **Suggested** restores the app's starting value. Review the target before confirming. A small target may force costly regrowth. SQL Server can release only unused virtual log files at the end and decides the final size. The report compares the target and actual sizes.

The operation uses DBCC SHRINKFILE with the selected integer target. SQL Server 2022 and later use WAIT_AT_LOW_PRIORITY with ABORT_AFTER_WAIT = SELF. Use a maintenance window for older servers. Brief locks and performance impact remain possible. No connections are forcibly closed and no recovery settings change. There is no raw log deletion, automatic log backup, weekly shrink or bulk shrink. Rescan after any timeout or cancellation. See [Microsoft's SQL Server shrink guidance](https://learn.microsoft.com/en-us/sql/t-sql/database-console-commands/dbcc-shrinkfile-transact-sql?view=sql-server-ver16).

## Review and clean

- The startup scan reads file metadata. The dashboard compares each category with the previous scan. Age is time since the newest file write. No conversation text is parsed. Personal items open ChatGPT for review at the app level.
- Exit ChatGPT and Codex, including background instances, and scan again before cleaning. Unknown process state blocks cleanup. A zero safe total is expected with an active app, recent files or an unfamiliar cache layout.
- For ChatGPT and Codex app data, only recognized Chromium GPU, shader, HTTP and code cache groups in known ChatGPT and Codex locations on C are eligible. The complete group must pass the age and layout checks. Cache files can be regenerated, with possible slower first launches and network transfers.
- Select eligible groups and inspect the full file list. Confirmation permanently deletes files, bypassing the Recycle Bin. No undo is available. Closing or canceling during a run stops remaining work. Earlier deletions stand.
- Weekly cleanup is off by default. Enabling it explicitly authorizes permanent deletion of eligible included categories every seven days, initially with a 30-day minimum age. The app checks while running, including in the tray. A missed check runs when reopened. Active owners or unverifiable files cause skips.
- History shows the most recent 1,000 events. C-drive free-space change is measured before and after cleanup. Other programs writing to disk can affect it. Logical file sizes can differ from allocated space.
- Settings, previous scan totals by path and history stay in %LOCALAPPDATA%\MiniChatGPTCleaner\cleaner.db. These persist across upgrades and uninstall.

## Administrator deletion

Open **Review → C drive** in normal mode. Select files or entire folders, or open a folder and choose **Delete this folder…**. If any item requires administrator access, Mini Cleaner warns you before asking Windows for approval. A separate administrator window checks the entire selection again, including hidden descendants. Review the paths, count and size, then type **DELETE** and choose **Delete permanently**. Cancel before that final step to leave the files untouched. The main app stays in normal mode and scheduled cleanup never uses this approval.

**Removing system files can prevent startup and destroy data.** Use SQL logs for database maintenance. Windows access controls remain in force. Drive roots, links, offline placeholders, busy applications, read-only or locked files and changed selections can still block removal. No ownership changes, process termination or permission resets occur.

## Storage tools

Open **Review → C drive** and scan the drive or choose a personal folder. Use **Personal files** for the largest 100 candidate files, or browse direct contents, large files and largest folders. Use **Delete…** for one item, or check items and choose **Delete selected**. The Selected items view shows the current group. Changing folders or starting another drive scan clears selections after the scan completes.

The scanner uses local rules for common Windows, database and application directories. Unknown files carry a warning rather than a claim that they are disposable. Removal is manual, permanent and separate from weekly cleanup. An explicit exception allows manual removal of your profile's **.gemini** directory. Choose **Open a folder → User profile** and locate .gemini. Exit Gemini and Antigravity first. Removing this folder can permanently erase agent histories, instructions, connections and configuration. Other protection checks still apply. **Review → C drive → Open a folder → Installed apps** lets you manually remove individual components under your own AppData\Local\Programs. Removing Code.exe, resources or locales can break VS Code. Prefer the Windows uninstaller to remove an entire installation. Selected other local application data can be reviewed manually. System files, protected databases, other users' profiles and sensitive stores require administrator review.

You can also remove items under the current user's local Downloads, Desktop, Documents, Pictures, Videos and Music directories, plus C:\Temp items older than 24 hours. Keep a separate backup of anything you need.

Review the exact paths and types before accepting. A folder includes all descendants. Links, locked files, changed contents and unavailable entries can prevent the entire selection from passing preflight. The app holds every entry open during verification. Very large folders may need to be split if Windows runs out of resources. Once deletion starts, cancellation or an error can leave partial results. Completed deletions cannot be reversed. If a file is in use, close its application and choose **Retry** in the review window. For Copilot, exit the background app as well. Windows approval cannot release another application's locks. Returning to the selection keeps your scan, scroll position and remaining checks. After deletion the listing removes completed items. Scan again for exact totals.

The widget and expanded dashboard show live progress. The expanded panel has a timer, current path or step, and up to 120 recent activity lines. Percentages refer to the current phase. Drive scans count completed top-level items, so a single deep folder can take a long time. An animated bar appears while the total is unknown.

The C-drive scan itself is read-only. It skips inaccessible entries, reparse points and offline placeholders. Hard links can contribute to logical totals more than once. The treemap shows up to 16 large direct entries. Click folders to drill down. Lists include up to 100 large files of at least 100 MiB and 100 largest folders. Parent sizes include their children.

Duplicate scanning is opt-in and read-only. It compares common image, video and audio formats under local Pictures, Videos and Music folders on C. It skips known AI storage and uses size, SHA-256 and byte comparison. Up to 500 matches are displayed.

## Avyra

The default endpoint is loopback HTTP on port 37631 at /mcp. Set the port to 0 to disable it. The app checks the server identity and discovers tools directly or through the Avyra catalog bridge. Background scans perform discovery only when the project ID is blank. Enter an authorized project ID to enable available read-only process checks and advisory support. Desktop process checks require Avyra permissions. The **Ask Codex via Avyra** button previews a generated prompt and asks for confirmation before sending it. It uses the configured project or the Pair Programmer profile. Avyra executes the installed OpenAI.Codex package CLI in an ephemeral read-only session with shell tools disabled. This uses the signed-in Codex account and can consume usage. The prompt contains category totals and free space. No scan paths or conversation content are sent to Avyra. Model output is displayed as advice. The local cleanup engine owns all permanent deletion and never executes model-generated commands. A positive process match can block cleanup. Local safety checks always apply, even when Avyra is unavailable.

## Build and test

Install the .NET 10 SDK on Windows and run `dotnet run -c Release` for a local build. No installer tooling is needed for this route.

Run .\build.ps1 in PowerShell with the .NET 10 SDK and Inno Setup 6 installed. The script builds and runs the fixture-only test executable, publishes the portable binary and packages a separate self-contained build. Test mode replaces eligible cleanup roots with a unique temporary folder. Production builds contain no test-mode runtime switch. For the optional SQL integration test, run the Debug fixture executable with the argument **sql** on a machine with SQL Server 2022 or newer LocalDB. This creates an isolated, randomly named instance, tests a busy and an idle connection, then drops the disposable database and removes the instance.
