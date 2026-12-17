using System.Management;
using System.Text.RegularExpressions;

namespace MiniCleaner;

static partial class Safety
{
    internal record AppProfile(string Name,string Root,string[] Owners,bool WebView);
    internal static string TeamsWebView=>Path.Combine(CacheBase,@"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView");
    static IEnumerable<AppProfile> MicrosoftProfiles()
    {
        if(!CacheBase.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase))yield break;
        var microsoft=Path.Combine(CacheBase,"Microsoft");
        foreach(var profile in new[]{"WV2Profile_tfw","Default","WV2Profile_tfl"})
            yield return new("Teams",Path.Combine(TeamsWebView,profile),["ms-teams","ms-teams_modulehost","Teams"],true);
        yield return new("Outlook",Path.Combine(microsoft,@"Olk\EBWebView\Default"),["olk","outlook"],true);
        yield return new("OneDrive",Path.Combine(microsoft,@"OneDrive\EBWebView\Default"),["OneDrive"],true);
        yield return new("Copilot",Path.Combine(microsoft,@"Copilot\User Data\Default"),["copilotapp","Copilot"],true);
        foreach(var dir in ProfilesBelow(Path.Combine(microsoft,@"Edge\User Data"),@"\A(Default|Profile [1-9][0-9]*)\z"))
            yield return new("Edge",dir,["msedge"],false);
        foreach(var dir in ProfilesBelow(Path.Combine(microsoft,@"VisualStudio\WebView2Cache"),@"\A[0-9]{4}\z"))
            yield return new("Visual Studio",Path.Combine(dir,@"EBWebView\Default"),["devenv","ServiceHub.Host.dotnet.x64"],true);
    }
    static string[] ProfilesBelow(string parent,string pattern)
    {
        try
        {
            if(!Directory.Exists(parent)||!Plain(parent))return [];
            return Directory.GetDirectories(parent).Where(p=>Regex.IsMatch(Path.GetFileName(p),pattern)).ToArray();
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return [];}
    }
    internal static AppProfile? MicrosoftProfile(string root,string category)
        =>Categories.Contains(category)&&root.StartsWith(CacheBase+"\\",StringComparison.OrdinalIgnoreCase)
            ?MicrosoftProfiles().FirstOrDefault(p=>p.Root==root):null;

    // An embedded browser can outlive its owning app. Never log its command line.
    static HashSet<string> BusyProfiles(AppProfile[] profiles)
    {
        var busy=new HashSet<string>();
#if FIXTURES
        if(SimulatedActive)foreach(var p in profiles)busy.Add(p.Name);
#else
        try
        {
            var processes=Process.GetProcesses();
            try
            {
                if(processes.Length==0)throw new IOException();
                var names=processes.Select(x=>x.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach(var p in profiles)if(p.Owners.Any(names.Contains))busy.Add(p.Name);
            }
            finally{foreach(var process in processes)process.Dispose();}
            if(profiles.Any(p=>p.WebView&&!busy.Contains(p.Name)))
            {
                using var q=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='msedgewebview2.exe'");
                using var list=q.Get();
                foreach(ManagementObject row in list)
                using(row)
                {
                    var cmd=row["CommandLine"] as string;
                    foreach(var p in profiles.Where(p=>p.WebView))
                        if(string.IsNullOrWhiteSpace(cmd)||cmd.Contains(Path.GetDirectoryName(p.Root)!,StringComparison.OrdinalIgnoreCase)
                            ||p.Owners.Any(n=>cmd.Contains(n+".exe",StringComparison.OrdinalIgnoreCase)))busy.Add(p.Name);
                }
            }
        }
        catch{foreach(var p in profiles)busy.Add(p.Name);}
#endif
        return busy;
    }
    internal static string AppLabel(AppProfile profile,string category)
    {
        var name=category switch{@"Cache\Cache_Data"=>"Web cache",@"Code Cache\js"=>"Code cache · JS",
            @"Code Cache\wasm"=>"Code cache · WebAssembly","GPUCache"=>"GPU cache",_=>category};
        return profile.Name+" · "+name;
    }
    internal static List<Storage> MicrosoftCaches(CancellationToken ct,Action<string,string,long,long>? report=null)
    {
        List<Storage> rows=[];
        var profiles=MicrosoftProfiles().Where(p=>Directory.Exists(p.Root)).ToArray();
        if(profiles.Length==0)return rows;
        var busy=BusyProfiles(profiles);
        int checkedCount=0;
        foreach(var profile in profiles)
        {
            ct.ThrowIfCancellationRequested();
            report?.Invoke("Checking Microsoft app caches",profile.Name+" · "+Path.GetFileName(profile.Root),++checkedCount,profiles.Length);
            long paused=0,count=0;
            foreach(var category in Categories)
            {
                ct.ThrowIfCancellationRequested();
                var path=Path.Combine(profile.Root,category);
                try
                {
                    if(!Directory.Exists(path)||!Plain(path))continue;
                    Candidate? plan=busy.Contains(profile.Name)?null:Preview(profile.Root,category,0);
                    if(plan!=null)
                    {
                        rows.Add(new(path,"Safe",plan.Bytes,plan.Files.Length,DateTime.FromFileTimeUtc(plan.Files.Max(f=>f.Modified)),
                            "Rebuildable files only. The next launch may reload assets. Sign-ins and offline storage stay in place.",plan));
                        continue;
                    }
                    foreach(var file in new DirectoryInfo(path).EnumerateFiles("*",new System.IO.EnumerationOptions{AttributesToSkip=Unsafe,IgnoreInaccessible=true}))
                    {
                        ct.ThrowIfCancellationRequested();
                        paused+=file.Length;
                        count++;
                    }
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
            }
            if(count>0)rows.Add(new(profile.Name+" · "+Path.GetFileName(profile.Root)+" · App caches","Review",paused,count,DateTime.MinValue,
                busy.Contains(profile.Name)?$"Exit {profile.Name}, including its tray process, then refresh. Cleanup waits until app and browser activity can be verified."
                    :"Cache layout, file access or file identity could not be verified. Left untouched."));
        }
        return rows;
    }
}
