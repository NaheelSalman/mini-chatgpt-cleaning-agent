using System.Security.Cryptography;
namespace MiniCleaner;

record Storage(string Path,string Kind,long Bytes,long Count,DateTime Latest,string Note,Candidate? Plan=null)
{
    public string Name=>System.IO.Path.GetFileName(Path);
    public string Age=>Count==0?"—":$"{Math.Max(0,(DateTime.UtcNow-Latest).Days)}d";
    public static string Size(long n)
    {
        double x=Math.Abs((double)n);int u=0;
        while(x>=1024 && u<4){x/=1024;u++;}
        return $"{(n<0?"−":"")}{x:0.##} {new[]{"B","KiB","MiB","GiB","TiB"}[u]}";
    }
}
class Scanner(CancellationToken ct)
{
    public int Skipped;
    public long Visited;
    public Action<string,string,long,long>? Detail;
    readonly Stopwatch update=Stopwatch.StartNew();
    int finished,branches;
    string task="Inspecting application storage";
    void Tick(string path)
    {
        if(update.ElapsedMilliseconds<240)return;
        update.Restart();
        Detail?.Invoke(task,$"{Visited:N0} files · {Skipped:N0} skipped · {path}",finished,branches);
    }
    static bool Error(Exception e)=>e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
    static bool Linked(string path)
    {
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if((d.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0) return true;
        return false;
    }
    IEnumerable<FileSystemInfo> Children(string path)
    {
        IEnumerator<FileSystemInfo> it;
        try { it=new DirectoryInfo(path).EnumerateFileSystemInfos().GetEnumerator(); }
        catch(Exception e) when(Error(e)){Skipped++;yield break;}
        using(it)
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo entry;
            try
            {
                if(!it.MoveNext()) break;
                entry=it.Current;
                if((entry.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x440000))!=0){Skipped++;continue;}
            }
            catch(Exception e) when(Error(e)){Skipped++;break;}
            yield return entry;
        }
    }
    Storage Walk(FileSystemInfo item,string kind,string note,Action<Storage>? capture=null,int level=0,bool inArea=false)
    {
        ct.ThrowIfCancellationRequested();
        if(item is FileInfo f)
        {
            Visited++;Tick(f.FullName);
            var info=new Storage(item.FullName,kind,f.Length,1,f.LastWriteTimeUtc,note);
            if(capture!=null&&(f.Length>=100*1024*1024||inArea))capture(info with{Kind="Large file"});
            return info;
        }
        if(capture!=null&&!inArea)inArea=DrivePolicy.Areas.Contains(item.FullName,StringComparer.OrdinalIgnoreCase);
        long size=0,count=0; DateTime latest=DateTime.MinValue;
        if(level<180)
        {
            foreach(var child in Children(item.FullName))
            {
                try
                {
                    var part=Walk(child,kind,note,capture,level+1,inArea);
                    size+=part.Bytes;count+=part.Count;
                    if(part.Latest>latest) latest=part.Latest;
                }
                catch(Exception e) when(Error(e)){Skipped++;}
            }
        }
        else Skipped++;
        var row=new Storage(item.FullName,kind,size,count,latest,note);
        if(size>0) capture?.Invoke(row);
        return row;
    }
    static (string,string) Classify(string name)=>name.ToLowerInvariant() switch
    {
        "sessions" or "archived_sessions" or "generated_images" or "attachments" or "dictation-history" or "visualizations" or "history.jsonl" or "session_index.jsonl" => ("Personal","Review in ChatGPT. Metadata only."),
        "log" or "logs" or "tmp" or ".tmp" or "crashpad" or "sentry" => ("Review","Diagnostics or temporary work. Check in the app."),
        "plugins" or "skills" or "runtimes" or "bin" or "auth.json" or "config.toml" or "memories" or "sqlite" or "secrets" or "automations" or "local storage" or "session storage" or "network" or "partitions" or "web" or ".chatgpt-projects" => ("Protected","Application state or installed components."),
        var n when n.Contains("sqlite")||n.Contains("secret")||n.Contains("project")||n.EndsWith(".db")=>("Protected","Persistent app data."),
        _=>("Unknown","No verified cleanup rule. Left untouched.")
    };
    public List<Storage> Quick(int days,bool busy)
    {
        List<Storage> rows=[];
        var apps=Safety.Roots;
        var roots=apps.Concat([Path.Combine(Safety.Home,".codex"),Path.Combine(Safety.Local,"OpenAI","Codex"),Path.Combine(Safety.Local,"OpenAI","ChatGPT")]).ToList();
        if(Environment.GetEnvironmentVariable("CODEX_HOME") is string custom && Path.IsPathFullyQualified(custom) && custom.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase) && custom.Length>3)
            roots.Add(Path.TrimEndingDirectorySeparator(custom));
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if(!Directory.Exists(root)||Linked(root))continue;
            Detail?.Invoke(task,"Checking "+root,0,0);
            foreach(var entry in Children(root))
            {
                if(roots.Any(r=>r.StartsWith(entry.FullName+"\\",StringComparison.OrdinalIgnoreCase)||r.Equals(entry.FullName,StringComparison.OrdinalIgnoreCase))) continue;
                if(apps.Contains(root)&&entry is DirectoryInfo && entry.Name is "Cache" or "Code Cache")
                {
                    foreach(var sub in Children(entry.FullName)) Add(sub,root);
                }
                else Add(entry,root);
            }
        }
        void Add(FileSystemInfo entry,string root)
        {
            if(!seen.Add(entry.FullName)) return;
            var (kind,note)=Classify(entry.Name);
            var rel=Path.GetRelativePath(root,entry.FullName);
            Candidate? plan=null;
            if(apps.Contains(root)&&Safety.Categories.Contains(rel))
            {
                var eligible=Safety.Preview(root,rel,days);
                plan=busy?null:eligible;
                kind=plan==null?"Review":"Safe";
                note=busy&&eligible!=null?"Stale cache. Close ChatGPT and Codex, then rescan.":plan==null?$"Recent, locked or unverified. Requires {days} days.":"Rebuilt on launch. First load may be slower.";
            }
            var row=Walk(entry,kind,note);
            if(plan!=null&&(plan.Files.Length!=row.Count||plan.Bytes!=row.Bytes))row=row with{Kind="Review",Note="Changed during scan. Check again later."};
            if(row.Count>0) rows.Add(row with {Plan=row.Kind=="Safe"?plan:null});
        }
        return rows.OrderByDescending(x=>x.Bytes).ToList();
    }
    public List<Storage> Disk(string path)
    {
        if(Linked(path))throw new IOException("Linked location skipped.");
        var top=new PriorityQueue<Storage,long>();
        var large=new PriorityQueue<Storage,long>();
        var personal=new PriorityQueue<Storage,long>();
        List<Storage> rows=[];
        task="Listing drive contents";
        Detail?.Invoke(task,path,0,0);
        var entries=Children(path).ToList();
        bool localFiles=DrivePolicy.Areas.Any(a=>DrivePolicy.Within(path,a));
        branches=entries.Count;
        task="Scanning top-level items";
        foreach(var entry in entries)
        {
            if(branches<75||finished==0||update.ElapsedMilliseconds>=200)
            {Detail?.Invoke(task,$"{finished:N0} of {branches:N0} complete  ·  {entry.FullName}",finished,branches);update.Restart();}
            var part=Walk(entry,"Folder","Read-only",s=>{
                if(s.Kind=="Large file")
                {
                    if(DrivePolicy.Areas.Any(a=>DrivePolicy.Within(s.Path,a))&&DrivePolicy.Describe(s.Path,false).CanDelete)
                    {
                        personal.Enqueue(s with{Kind="Personal file"},s.Bytes);
                        if(personal.Count>100)personal.Dequeue();
                    }
                    if(s.Bytes<100*1024*1024)return;
                }
                var queue=s.Kind=="Large file"?large:top;
                queue.Enqueue(s,s.Bytes);if(queue.Count>100)queue.Dequeue();
            },inArea:localFiles);
            rows.Add(part with{Kind=entry is FileInfo?"File":"Folder"});
            finished++;
        }
        Detail?.Invoke(task,$"{finished:N0} items · {Visited:N0} files · {Skipped:N0} skipped",finished,branches);
        return rows.Concat(personal.UnorderedItems.Select(x=>x.Element)).Concat(large.UnorderedItems.Select(x=>x.Element)).Concat(top.UnorderedItems.Select(x=>x.Element with {Kind="Largest"}))
            .OrderByDescending(x=>x.Bytes).ToList();
    }
    // Only user media folders are eligible for content comparison. Never hash AI storage.
    static readonly HashSet<string> Media=new([".jpg",".jpeg",".png",".webp",".mp4",".mkv",".mov",".avi",".mp3",".wav",".flac"],StringComparer.OrdinalIgnoreCase);
    public List<Storage> Duplicates(IEnumerable<string> locations)
    {
        task="Finding media files";Detail?.Invoke(task,"Checking Pictures, Videos and Music",0,0);
        var files=new Dictionary<long,List<string>>();
        var blocked=Safety.Roots.Concat([Path.Combine(Safety.Home,".codex"),Environment.GetEnvironmentVariable("CODEX_HOME")??""])
            .Where(p=>p.Length>0).Select(p=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).ToArray();
        void Collect(string path,int depth)
        {
            if(depth>100||blocked.Any(p=>path.Equals(p,StringComparison.OrdinalIgnoreCase)||path.StartsWith(p+"\\",StringComparison.OrdinalIgnoreCase)))return;
            foreach(var entry in Children(path))
            {
                if(entry is DirectoryInfo) { Collect(entry.FullName,depth+1); continue; }
                if(entry is not FileInfo f || !Media.Contains(f.Extension)||f.Length==0)continue;
                Visited++;Tick(f.FullName);
                if(!files.TryGetValue(f.Length,out var list)) files.Add(f.Length,list=[]);
                list.Add(f.FullName);
            }
        }
        foreach(var path in locations.Distinct(StringComparer.OrdinalIgnoreCase))
            if(path.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase)&&Directory.Exists(path)&&!Linked(path))Collect(path,0);
        List<Storage> result=[];
        var a=new byte[131072];var b=new byte[a.Length];int id=0;
        FileStream Open(string p)
        {
            var stream=File.Open(p,FileMode.Open,FileAccess.Read,FileShare.Read);
            try { Safety.ReadIdentity(stream.SafeFileHandle,p);return stream; }
            catch{stream.Dispose();throw;}
        }
        var groups=files.Values.Where(l=>l.Count>1).ToList();
        task="Comparing media groups";branches=groups.Count;
        Detail?.Invoke(task,$"{branches:N0} matching sizes · hashing and verifying bytes",0,branches);
        foreach(var group in groups)
        {
            var hashes=new Dictionary<string,List<string>>();
            foreach(var p in group.Distinct(StringComparer.OrdinalIgnoreCase))
            try
            {
                using var stream=Open(p);
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int n;
                while((n=stream.Read(a))>0){ct.ThrowIfCancellationRequested();Tick(p);hash.AppendData(a,0,n);}
                var key=Convert.ToHexString(hash.GetHashAndReset());
                if(!hashes.TryGetValue(key,out var matches)) hashes[key]=matches=[];
                matches.Add(p);
            }
            catch(Exception e) when(Error(e)){Skipped++;}
            foreach(var matches in hashes.Values.Where(m=>m.Count>1))
            try
            {
                using var first=Open(matches[0]);bool added=false;
                foreach(var p in matches.Skip(1))
                {
                    using var other=Open(p); first.Position=0;
                    bool same=first.Length==other.Length;
                    while(same&&first.Position<first.Length)
                    {
                        ct.ThrowIfCancellationRequested();
                        Tick(p);int n=first.Read(a);other.ReadExactly(b,0,n);
                        same=a.AsSpan(0,n).SequenceEqual(b.AsSpan(0,n));
                    }
                    if(!same)continue;
                    if(!added){id++;result.Add(Walk(new FileInfo(matches[0]),"Set "+id,"Identical bytes"));added=true;}
                    result.Add(Walk(new FileInfo(p),"Set "+id,"Identical bytes"));
                }
            }
            catch(Exception e) when(Error(e)){Skipped++;}
            finished++;
        }
        Detail?.Invoke(task,$"{result.Count:N0} identical files",finished,branches);
        return result;
    }
}
