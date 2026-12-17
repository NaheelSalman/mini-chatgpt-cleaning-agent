using System.Management;

namespace MiniCleaner;

static partial class Safety
{
    const string Package="5319275A.WhatsAppDesktop_cv1g1gvanyjgm";
    internal static string WhatsAppFolder=>Path.Combine(CacheBase,"Packages",Package);
    static string WebView=>Path.Combine(WhatsAppFolder,@"LocalCache\EBWebView");
    internal static string WhatsAppProfile=>Path.Combine(WebView,"Default");
    internal static bool WhatsAppCache(string root,string category)=>
        root==WhatsAppProfile&&Categories.Contains(category)
        ||root==WebView&&category is "ShaderCache" or "GrShaderCache";
    internal static bool IsWhatsApp(Candidate c)=>WhatsAppCache(c.Root,c.Category);
    internal static bool WhatsAppActive(bool webView=true)
    {
#if FIXTURES
        return SimulatedActive;
#else
        try
        {
            var processes=Process.GetProcesses();
            try { if(processes.Length==0||processes.Any(p=>p.ProcessName.StartsWith("WhatsApp",StringComparison.OrdinalIgnoreCase)))return true; }
            finally {foreach(var p in processes)p.Dispose();}
            if(!webView)return false;
            using var query=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='msedgewebview2.exe'");
            using var rows=query.Get();
            foreach(ManagementObject row in rows)
            using(row)
            {
                if(row["CommandLine"] is not string cmd || string.IsNullOrWhiteSpace(cmd)
                    ||cmd.Contains(Package,StringComparison.OrdinalIgnoreCase)||cmd.Contains("WhatsApp",StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
        catch{return true;}
#endif
    }

    public static List<Storage> WhatsAppCaches(CancellationToken ct)
    {
        List<Storage> rows=[];
        if(!WhatsAppFolder.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)||!Directory.Exists(WebView))return rows;
        bool active=WhatsAppActive();
        long paused=0,count=0;
        foreach(string name in Categories.Concat(["ShaderCache","GrShaderCache"]))
        {
            ct.ThrowIfCancellationRequested();
            string root=Categories.Contains(name)?WhatsAppProfile:WebView;
            var path=Path.Combine(root,name);
            try
            {
                if(!Directory.Exists(path)||!Plain(path))continue;
                var cache=active?null:Preview(root,name,0);
                if(cache!=null)
                {
                    rows.Add(new("WhatsApp · "+name,"Safe",cache.Bytes,cache.Files.Length,DateTime.FromFileTimeUtc(cache.Files.Max(f=>f.Modified)),
                        "Rebuildable WebView cache. WhatsApp may reload assets. Messages, media and sign-in data stay untouched.",cache));
                }
                else
                {
                    foreach(var f in new DirectoryInfo(path).EnumerateFiles("*",new System.IO.EnumerationOptions{AttributesToSkip=Unsafe,IgnoreInaccessible=true}))
                    {ct.ThrowIfCancellationRequested();paused+=f.Length;count++;}
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){continue;}
        }
        if(count>0)rows.Add(new("WhatsApp · WebView caches","Review",paused,count,DateTime.MinValue,
            active?"Exit WhatsApp including its tray process, then rescan. Cleanup pauses while WebView activity is uncertain.":"Locked or unrecognized cache layout. Left untouched."));
        return rows;
    }
}
