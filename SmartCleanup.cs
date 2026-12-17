using System.Management;
using System.Text.RegularExpressions;
namespace MiniCleaner;

record Rule(string Title,string Root,string Pattern,string Reason,int Days,bool Optional=false)
{
    public readonly Regex Layout=new(@"\A(?:"+Pattern+@")\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
}

static partial class Safety
{
#if FIXTURES
    static string CacheBase=>Fixture;
#else
    static string CacheBase=>Local;
#endif
    public static Rule[] Rules => Catalog.All;
    static class Catalog
    {
    internal static readonly Rule[] All=[
        new("npm downloads",Path.Combine(CacheBase,@"npm-cache\_cacache"),
            @"(?:content-v2\\sha512\\[a-f0-9]{2}\\[a-f0-9]{2}\\[a-f0-9]{124}|index-v5\\[a-f0-9]{2}\\[a-f0-9]{2}\\[a-f0-9]{60})",
            "Downloaded package cache. Future installs may need internet access.",1),
        new("NuGet HTTP cache",Path.Combine(CacheBase,@"NuGet\v3-cache"),
            @"[0-9a-f]{40}\$[^\\:]+\\(?:list_|nupkg_|vuln_|repository_signatures_|service_index)[^\\:]*\.dat",
            "Download responses only. Installed packages stay in place.",1),
        new("pip downloads",Path.Combine(CacheBase,@"pip\Cache\http-v2"),
            @"(?:[a-f0-9]\\){5}[a-f0-9]{56}(?:\.body)?",
            "Python download cache. Environments and installed packages stay in place.",1),
        new("Crash reports",Path.Combine(CacheBase,"CrashDumps"),@"[^\\:]+\.exe(?:\(\d+\))?\.\d+\.dmp",
            "Optional. Keep these if you are investigating a crash.",7,true),
#if FIXTURES
        new("Codex installer",Path.Combine(Fixture,"Downloads"),@"codex\.msix",
#else
        new("Codex installer",Path.Combine(Home,"Downloads"),@"codex\.msix",
#endif
            "Optional. Remove only if you no longer need this offline installer.",1,true),
        new("WhatsApp · rotated logs",Path.Combine(WhatsAppFolder,@"LocalState\rotatedLogs"),@"applog\.txt\.[0-9]{12}",
            "Old diagnostic logs only. Current logs, sessions and media are excluded.",1)
    ];
    }
    public static Rule? RuleFor(Candidate c)=>Rules.FirstOrDefault(r=>r.Title==c.Category&&r.Root==c.Root);
    static bool Allowed(Rule rule,string path)
    {
        if(!Path.IsPathFullyQualified(path)||!path.StartsWith(rule.Root+"\\",StringComparison.OrdinalIgnoreCase)
           ||!rule.Layout.IsMatch(path[(rule.Root.Length+1)..])||Path.GetFullPath(path)!=path)return false;
        if(Environment.GetEnvironmentVariable("CODEX_HOME") is string home&&!string.IsNullOrWhiteSpace(home)
            &&path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(home))+"\\",StringComparison.OrdinalIgnoreCase))return false;
        return true;
    }
    static bool Old(Stamp stamp,int days)=>Math.Max(stamp.Created,stamp.Modified)<DateTime.UtcNow.AddDays(-days).ToFileTimeUtc();

    // Process command lines are tested in memory only. Long-running npx servers are
    // separate from npm installs. Recently written cache entries are always excluded.
    public static HashSet<string> BusyRules()
    {
        var busy=new HashSet<string>();
#if FIXTURES
        if(SimulatedActive)busy.UnionWith(Rules.Select(r=>r.Title));
#else
        try
        {
            using var query=new ManagementObjectSearcher("SELECT Name,CommandLine FROM Win32_Process WHERE Name='node.exe' OR Name='dotnet.exe' OR Name='NuGet.exe' OR Name='MSBuild.exe' OR Name='pip.exe' OR Name='pip3.exe' OR Name='python.exe' OR Name='python3.exe' OR Name='WerFault.exe' OR Name='AppInstaller.exe'");
            using var rows=query.Get();
            foreach(ManagementObject p in rows)
            using(p)
            {
                var process=((string)p["Name"]).ToLowerInvariant();
                var cmd=p["CommandLine"] as string;
                bool Matches(string pattern)=>string.IsNullOrEmpty(cmd)||Regex.IsMatch(cmd,pattern,RegexOptions.IgnoreCase);
                if(process=="node.exe"&&Matches(@"npm-cli\.js|pacote\\|cacache\\"))busy.Add(Rules[0].Title);
                if(process is "nuget.exe" or "msbuild.exe"||process=="dotnet.exe"&&Matches(@"\b(restore|build|test|run|publish|pack|nuget|add|msbuild)\b"))busy.Add(Rules[1].Title);
                if(process.StartsWith("pip")||process.StartsWith("python")&&Matches(@"\bpip[0-9]?\b"))busy.Add(Rules[2].Title);
                if(process=="werfault.exe")busy.Add(Rules[3].Title);
                if(process=="appinstaller.exe")busy.Add(Rules[4].Title);
            }
        }
        catch {busy.UnionWith(Rules.Select(x=>x.Title));}
#endif
        if(Directory.Exists(WhatsAppFolder)&&WhatsAppActive())busy.Add("WhatsApp · rotated logs");
        return busy;
    }

    static bool Plain(string path)
    {
        for(var d=new DirectoryInfo(path);d.Parent!=null;d=d.Parent)
            if((d.Attributes&Unsafe)!=0)return false;
        return true;
    }
    public static List<Storage> FindDownloads(CancellationToken ct,Action<string,string,long,long>? report=null)
    {
        List<Storage> rows=[];
        var busy=BusyRules();
        int step=0;
        var clock=Stopwatch.StartNew();
        foreach(var rule in Rules)
        {
            ct.ThrowIfCancellationRequested();
            report?.Invoke("Checking "+rule.Title,rule.Root,step++,Rules.Length);
            if(!rule.Root.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)||!Directory.Exists(rule.Root))continue;
            try
            {
                if(!Plain(rule.Root))continue;
                List<Stamp> files=[];
                int skipped=0;
                var opts=new System.IO.EnumerationOptions{RecurseSubdirectories=!rule.Optional,MaxRecursionDepth=10,AttributesToSkip=Unsafe,IgnoreInaccessible=true};
                foreach(string p in Directory.EnumerateFiles(rule.Root,"*",opts))
                {
                    ct.ThrowIfCancellationRequested();
                    if(clock.ElapsedMilliseconds>300){report?.Invoke("Checking "+rule.Title,$"{files.Count:N0} verified · {p}",step-1,Rules.Length);clock.Restart();}
                    if(!Allowed(rule,p))continue;
                    try
                    {
                        using var h=new Handles(false);
                        var f=h.Pin(p,false);
                        if(Old(f,rule.Days))files.Add(f);else skipped++;
                    }
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException){skipped++;}
                }
                if(files.Count==0)continue;
                var plan=new Candidate(rule.Title,rule.Root,files.ToArray(),[],rule.Days);
                var pause=busy.Contains(rule.Title);
                var note=rule.Reason+$"  •  {files.Count:N0} files older than {rule.Days}d";
                if(skipped>0)note+=$"  •  {skipped:N0} newer or unavailable";
                if(pause)note="Busy or activity uncertain. Rescan later. "+note;
                rows.Add(new(rule.Title,pause||rule.Optional?"Review":"Safe",plan.Bytes,files.Count,
                    DateTime.FromFileTimeUtc(files.Max(f=>f.Modified)),note,pause?null:plan));
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
            {rows.Add(new(rule.Title,"Review",0,0,DateTime.MinValue,"Unavailable. Left untouched."));}
        }
        return rows.OrderByDescending(x=>x.Bytes).ToList();
    }

    // This is manual-only. The weekly job cannot call it. No path from a model
    // or shell is accepted. Reopen each approved file exclusively by handle.
    public static (int Deleted,int Skipped,long Bytes) RemoveDownloads(Candidate plan,CancellationToken ct,Action<string> issue,Action<string,string,long,long>? report=null)
    {
        var rule=RuleFor(plan)??throw new IOException("Unknown category");
        int deleted=0,skipped=0;
        long bytes=0;
        var watch=Stopwatch.StartNew();
        bool busy=BusyRules().Contains(rule.Title);
        foreach(var file in plan.Files)
        {
            if(ct.IsCancellationRequested)
            {
                issue($"Canceled {plan.Category} · {deleted:N0} deleted · {skipped:N0} skipped");
                ct.ThrowIfCancellationRequested();
            }
            if((deleted+skipped)%128==0)report?.Invoke("Cleaning "+plan.Category,file.Path,deleted+skipped,plan.Files.Length);
            if(watch.ElapsedMilliseconds>1000){busy=BusyRules().Contains(rule.Title);watch.Restart();}
            if(busy){issue("Skipped remaining files. Activity detected or uncertain.");skipped+=plan.Files.Length-deleted-skipped;break;}
            try
            {
                if(!Allowed(rule,file.Path)||!Old(file,rule.Days))throw new IOException("Outside approved policy");
                using var h=new Handles(true);
                var actual=h.Pin(file.Path,false);
                if(actual!=file||!Plain(Path.GetDirectoryName(file.Path)!))throw new IOException("File or folder changed");
                int flag=1;
                if(!SetFileInformationByHandle(h.Opened[file.Path],4,ref flag,4))throw new IOException("Windows refused deletion");
                deleted++;bytes+=file.Size;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
            {if(++skipped<=10)issue($"Skipped {file.Path} · {e.Message}");}
        }
        return (deleted,skipped,bytes);
    }
}
