namespace MiniCleaner;

record DriveRisk(bool CanDelete,string Reason);
static class DrivePolicy
{
    public static bool Within(string path,string parent)=>path.Equals(parent,StringComparison.OrdinalIgnoreCase)
        ||path.StartsWith(Path.TrimEndingDirectorySeparator(parent)+"\\",StringComparison.OrdinalIgnoreCase);
#if FIXTURES
    internal static string[] Areas=>[Path.Combine(Safety.Fixture,"UserFiles")];
#else
    internal static readonly string[] Areas=new[]{"Downloads","Documents","Desktop","Pictures","Music","Videos"}
        .Select(name=>Path.Combine(Safety.Home,name)).Append(@"C:\Temp")
        .Where(p=>p.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)).ToArray();
#endif
#if FIXTURES
    internal static string Gemini=>Path.Combine(Safety.Fixture,".gemini");
#else
    internal static readonly string Gemini=Path.Combine(Safety.Home,".gemini");
#endif
    internal static string UserLocal=>
#if FIXTURES
        Path.Combine(Safety.Fixture,"AppData","Local");
#else
        Safety.Local;
#endif
    internal static string Programs=>Path.Combine(UserLocal,"Programs");
    internal static bool Installed(string path)=>Within(path,Programs)&&!path.Equals(Programs,StringComparison.OrdinalIgnoreCase);
    internal static bool IsGemini(string path)=>Within(path,Gemini);
    static readonly (string Prefix,string Note)[] Protected=[
        (@"Windows\WinSxS","Windows component store. Removing components can prevent Windows updates, repair or startup. Use Windows Storage settings."),
        (@"Windows\Installer","Windows Installer repair and patch files. Removing them can break updates, repair and uninstall."),
        (@"Windows\System32\DriverStore","Staged device drivers. Deletion can prevent devices from working or reinstalling."),
        (@"Windows\System32\config","Windows registry hives. Deletion can prevent sign-in and startup."),
        (@"Windows\System32","Core system programs, drivers and services. Deletion can prevent Windows from starting."),
        (@"Windows\SoftwareDistribution","Windows Update downloads and metadata. Changes can interrupt servicing. Use Windows Storage settings."),
        (@"Windows\Temp","Windows and installer work files. Removing active files can break installs. Use Temporary files in Storage settings."),
        (@"Windows\assembly","Shared .NET assemblies. Removing them can break several applications at once."),
        ("Windows","Operating system files and configuration. Removing them can make Windows unbootable."),
        ("Windows.old","A previous Windows installation and possibly old profiles. Cleaning it can remove rollback options. Use Storage settings."),
        ("Boot","Boot configuration and startup files. Deletion can prevent startup."),
        ("Recovery","Windows recovery tools. Deletion may prevent startup repair or reset."),
        ("System Volume Information","System-managed restore and volume data. Removing it can lose restore points."),
        ("$Recycle.Bin","Deleted files you may still recover. Review them in the Recycle Bin."),
        ("Documents and Settings","Compatibility link to user profiles. Following it could affect personal files."),
        ("OneDriveTemp","Temporary synchronization data. Deletion may interrupt OneDrive transfers."),
        ("inetpub","IIS web server files, sites or logs. Removing them can take sites offline or erase diagnostics."),
        ("MSOCache","Office installation source files. Removal can prevent repair without installation media."),
        ("PerfLogs","Performance diagnostics. Deletion loses troubleshooting history."),
        ("SWSetup","Often contains OEM driver installers. Removal may lose offline driver recovery options."),
        ("system.sav","May contain manufacturer setup and recovery material. Verify with the computer vendor."),
        ("SQL2022","May contain SQL Server setup media. Verify that it is not needed for repair or setup."),
        ("Python312","Python interpreter and libraries. Removal can break scripts. Use the Python installer."),
        (@"ProgramData\BlueStacks_nxt","BlueStacks emulator state. Removal can erase virtual devices, apps and saved games. Use BlueStacks settings."),
        (@"ProgramData\Microsoft\VisualStudio","Visual Studio installer state or packages. Deletion can break repair. Modify workloads in Visual Studio Installer."),
        ("ProgramData","Shared application configuration and data for all users. Removing it can reset applications or erase shared records."),
        (@"Program Files\Microsoft SQL Server","SQL Server engine or database storage. Deletion can stop services or destroy records. Inspect logs under SQL logs."),
        (@"Program Files\dotnet","Shared .NET SDKs and runtimes. Removal can break builds and installed programs."),
        (@"Program Files\WindowsApps","Microsoft Store packages. Deletion can break installed apps and their updates."),
        ("Program Files","Installed application binaries and dependencies. Use Settings → Apps to uninstall."),
        ("Program Files (x86)","Installed 32-bit programs and shared libraries. Manual removal can break applications."),
        ("pagefile.sys","Windows virtual memory and dump support. Disabling it can cause memory allocation failures."),
        ("hiberfil.sys","Hibernation and Fast Startup state. Use Windows power settings to manage it."),
        ("swapfile.sys","Windows-managed paging storage. Manual removal can destabilize applications.")
    ];
    // Only the manual drive review uses this override. Automatic scans always use Describe.
#if FIXTURES
    internal static bool TestAdmin;
    internal static bool Elevated=>TestAdmin;
#else
    internal static bool Elevated
    {
        get
        {
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(user).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
    }
#endif
    internal static bool AdminPath(string path)
    {
        if(!path.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)||path.Length<=3||path.AsSpan(3).Contains(':')
            ||Path.GetFullPath(path)!=path||path[3..].Split('\\').Any(p=>p.Length==0||p.EndsWith('.')||p.EndsWith(' ')))return false;
#if FIXTURES
        if(!Within(path,Safety.Fixture)||path==Safety.Fixture)return false;
#endif
        return !Within(Environment.ProcessPath??"",path);
    }
    // Selection is not authorization. Normal-mode commits still require Describe.
    internal static DriveRisk Selectable(string path,bool folder)
    {
        if(!AdminPath(path))return new(false,"Drive roots, invalid paths and the running cleaner cannot be removed.");
        var rule=Review(path,folder);
        return rule.CanDelete?rule:new(true,"Administrator approval required. "+rule.Reason);
    }
    public static DriveRisk Review(string path,bool folder)
    {
        var normal=Describe(path,folder);
        if(!Elevated||!AdminPath(path))return normal;
        return normal.CanDelete?normal:new(true,"Administrator override. "+normal.Reason+" Permanent deletion can cause data loss or make Windows unbootable.");
    }
    public static DriveRisk Describe(string path,bool folder)
    {
        DriveRisk Stop(string reason)=>new(false,reason);
        if(!path.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)||path.Length<=3||path.AsSpan(3).Contains(':')
            ||Path.GetFullPath(path)!=path)return Stop("Drive roots and nonstandard paths cannot be removed.");
        var parts=path[3..].ToLowerInvariant().Split('\\');
#if FIXTURES
        if(Within(path,Safety.Fixture))parts=Path.GetRelativePath(Safety.Fixture,path).ToLowerInvariant().Split('\\');
#endif
        var name=parts[^1];
        var ext=Path.GetExtension(name);
        if(parts.Any(x=>x.Length==0||x.EndsWith('.')||x.EndsWith(' ')))return Stop("Ambiguous Windows path. Skipped.");
        if(!folder)
        {
            string? warning=ext switch{
                ".ldf"=>"SQL Server transaction log. Deletion can prevent recovery or startup. Use SQL logs.",
                ".mdf" or ".ndf"=>"Possible SQL Server database file. Removal can destroy tables and records.",
                ".db" or ".sqlite" or ".sqlite3" or ".mdb" or ".accdb"=>"Local database. Deleting it can erase records, conversations or saved state.",
                ".bak" or ".trn" or ".backup"=>"Possible recovery backup. Losing it may break a restore chain.",
                ".vhd" or ".vhdx" or ".vmdk" or ".vdi"=>"Virtual disk. Deletion can erase a VM, container volumes or a Linux filesystem. Use its management tool.",
                ".pst" or ".ost"=>"Mail store. Deletion can erase archived or unsynchronized messages.",
                ".pfx" or ".pem" or ".key" or ".kdbx"=>"Potential key, certificate or password vault. Losing it can permanently block access.",
                _=>null};
            if(warning!=null)return Stop(warning);
        }
        if(Environment.GetEnvironmentVariable("CODEX_HOME") is string custom&&custom.Length>0&&Within(path,Path.GetFullPath(custom)))
            return Stop("Configured Codex storage. Use AI storage to review conversations and settings.");
        if(parts.Contains(".codex")||parts.Contains("openai.codex_2p2nqsd0c76g0"))return Stop("Codex sessions, credentials or local state. Use AI storage for controlled cache cleanup.");
        if(parts.Contains("5319275a.whatsappdesktop_cv1g1gvanyjgm"))return Stop("WhatsApp messages, login state and caches. Smart Agent can remove verified caches after WhatsApp exits.");
        if(parts.Contains(".git"))return Stop("Repository history, branches and unpushed commits could be lost.");
        if(parts.Any(p=>p is ".ssh" or ".gnupg" or ".aws" or ".azure" or ".kube" or ".env"))return Stop("Credentials or environment settings. Removal may break access or deployments.");
        if(parts.Any(p=>p.StartsWith("onedrive")||p is "dropbox" or "google drive" or "icloudphotos"))return Stop("Synced storage. Deletions may propagate to other devices. Use the sync client's space-saving controls.");
        if(parts.Contains(".nuget"))return Stop("NuGet packages and configuration. Deleting can break offline builds. Smart Agent handles HTTP cache separately.");
        if(Installed(path))
        {
            string app=Path.GetRelativePath(Programs,path).Split('\\')[0];
            if(app.Equals("MiniChatGPTCleaner",StringComparison.OrdinalIgnoreCase)||Within(Environment.ProcessPath??"",path))
                return Stop("Mini Cleaner is running here. Close it and use its uninstaller.");
            string damage=name switch{
                "code.exe"=>"The VS Code launcher will be lost. Shortcuts and the code command may stop working.",
                "locales"=>"Removing language resources can break translations or prevent the application from starting.",
                "resources"=>"Removing bundled application code and assets can break startup and built-in features.",
                _=>"This is part of an installed application. Removing it can break startup, features, updates or uninstall."
            };
            return new(true,app+" · "+damage+" Close the app first. Use Settings → Apps to uninstall it completely.");
        }
        if(parts.Contains(".vscode"))return Stop("VS Code extensions or workspace configuration. Manage them from VS Code.");
        if(parts.Contains("appdata"))
        {
            if(parts.Contains("service worker"))return Stop("Service workers may contain offline app content and background registrations. Removing them can lose offline access or disrupt notifications.");
            if(parts.Contains("indexeddb"))return Stop("Local application database. Removing it can lose offline data and unsynced work.");
            if(parts.Contains("code cache")||parts.Contains("cache")||parts.Contains("gpucache"))return Stop("Use Review app caches for verified cache files. Removing the entire folder can also erase unverified application data.");
            if(parts.Contains("d3dscache"))return Stop("DirectX shader cache. Games may stutter while rebuilding it. Use Windows Temporary files to clear the shader cache.");
            if(parts.Contains("crashdumps"))return Stop("Crash dumps help diagnose failures. Smart Agent offers older dumps separately.");
            if(parts.Contains("package cache"))return Stop("Installer packages used for repair, upgrade and uninstall. Missing files can break maintenance.");
            if(parts.Contains("ms-playwright")||parts.Contains("ms-playwright-go"))return Stop("Playwright browser builds. Automated tests can fail until the browsers are reinstalled.");
            if(parts.Contains("code"))return Stop("VS Code user settings, extension state and unsaved editor backups may be lost.");
            if(parts.Contains("postman"))return Stop("Postman workspaces, local requests and environment settings may contain unsynced changes.");
            if(parts.Contains("minichatgptcleaner"))return Stop("Mini Cleaner settings, size comparisons and removal history. Deletion would reset the cleaner.");
            if(parts.Contains("avyra")||parts.Any(x=>x.StartsWith("avyra.mcp.")))return Stop("Avyra agent files and local configuration. Removing them could interrupt automation or disconnect tools.");
            if(parts.Contains("claude")||parts.Contains("anthropicclaude"))return Stop("Claude desktop storage. Removing local settings or session data may reset the app or sign you out.");
            if(parts.Contains("docker"))return Stop("Docker storage. Deletion can destroy images, containers and volumes. Use Docker Desktop.");
            if(parts.Contains("npm-cache")||parts.Contains("pip")||parts.Contains("nuget"))return Stop("Package manager data. Smart Agent scans known download caches without removing installed dependencies.");
            if(parts.Contains("chrome")||parts.Contains("edge")||parts.Contains("firefox"))return Stop("Browser data can include saved sessions, profiles, passwords and bookmarks. Use the browser's clearing options.");
            if(parts.Contains("temp"))return Stop("Temporary application work. Removing active files can lose unsaved edits or interrupt installation. Use Windows Storage settings.");
            if(parts.Contains("packages"))return Stop("Store app data can include local databases and sign-in sessions. Removing it can reset applications.");
            if(Within(path,UserLocal)&&!Within(path,Programs)&&Path.GetRelativePath(UserLocal,path).Contains('\\')
                &&!parts.Any(p=>p is "microsoft" or "openai" or "credentials" or "connecteddevicesplatform" or "comms" or "identityservice" or "isolatedstorage" or "google" or "bravesoftware" or "mozilla" or "microsoftedge" ||p.StartsWith('.')))
                return new(true,"Local application data. Removal can reset settings, sign you out, or erase unsynced changes. Close the app and verify your backup.");
            return Stop("Application settings and saved state. Deletion can reset software or lose unsynchronized work.");
        }
        foreach(var rule in Protected)
            if(Within(path,@"C:\"+rule.Prefix))return Stop(rule.Note);
        if(IsGemini(path))
            return new(true,"Gemini / Antigravity data. Removing it can erase local conversations, instructions, sign-in state, MCP settings and agent history. Close both apps and back up what you need.");
        if(parts.Any(x=>x.StartsWith('.')))return Stop("Hidden application or configuration data. Its purpose cannot be verified safely.");
        var area=Areas.FirstOrDefault(a=>Within(path,a));
        if(area==null||path.Equals(area,StringComparison.OrdinalIgnoreCase))
        {
            if(parts[0]=="users")return Stop("User profiles, libraries or private application storage. Open your own library to review individual items.");
            return Stop("No verified purpose for this location. It could contain software or shared data. Inspect it before making changes.");
        }
        if(parts.Contains("node_modules"))return Stop("Installed JavaScript dependencies. Deleting can break a project until packages are restored.");
        if(parts.Any(p=>p is "venv" or "site-packages"))return Stop("Python environment. Removal can break dependent projects.");
        if(folder)
        {
            string loss=Path.GetFileName(area).ToLowerInvariant() switch{
                "pictures" or "videos" or "music"=>"You could lose original photos, recordings or other media.",
                "documents"=>"You could lose documents, project work and earlier revisions.",
                "downloads"=>"Check for downloaded archives, installers and attachments you cannot retrieve again.",
                "desktop"=>"Check for original documents and projects as well as shortcuts.",
                "temp"=>"Old temporary files may still be needed by an installer or an unfinished export.",
                _=>"Review the contents for originals, backups and unfinished work."};
            return new(true,"All files and subfolders will be removed. "+loss);
        }
        return new(true,ext switch{
            ".exe" or ".msi" or ".msix" or ".apk"=>"Program or installer. Deleting loses this copy and may break a portable program. It does not uninstall an installed app.",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz"=>"Archive. Its contents may be the only copy of a backup or project.",
            ".doc" or ".docx" or ".pdf" or ".xlsx" or ".xls" or ".pptx" or ".csv"=>"Document or business records. All edits in this copy will be lost.",
            ".jpg" or ".jpeg" or ".png" or ".mp4" or ".mov" or ".mkv" or ".mp3" or ".wav"=>"Media. Removing this copy could lose the original photo, recording or project asset.",
            ".cs" or ".py" or ".js" or ".sql" or ".ps1" or ".ts" or ".cpp"=>"Source or script. Uncommitted work may be lost and dependent tools may stop working.",
            ".tmp" or ".part" or ".crdownload"=>"Temporary or partial file. Deleting can interrupt an installation or discard download progress.",
            ".lnk"=>"Shortcut. The target is kept, but this shortcut will be lost.",
            _=>"Purpose unknown. Deleting permanently removes this copy. Verify its contents and backup first."});
    }
}
