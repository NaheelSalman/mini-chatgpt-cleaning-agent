namespace MiniCleaner;

record DriveEntry(Stamp Identity,bool Folder);
record DrivePlan(Storage[] Roots,DriveEntry[] Entries,bool Administrator)
{
    public long Bytes=>Entries.Where(e=>!e.Folder).Sum(e=>e.Identity.Size);
}
static partial class Safety
{
    internal static bool GeminiActive()
    {
#if FIXTURES
        return SimulatedActive;
#else
        try
        {
            using var q=new System.Management.ManagementObjectSearcher("SELECT Name,CommandLine FROM Win32_Process WHERE Name LIKE '%gemini%' OR Name LIKE '%antigravity%' OR Name='node.exe'");
            using var rows=q.Get();
            foreach(System.Management.ManagementObject row in rows)
            using(row)
            {
                if(!string.Equals(row["Name"] as string,"node.exe",StringComparison.OrdinalIgnoreCase))return true;
                if(row["CommandLine"] is not string cmd||string.IsNullOrWhiteSpace(cmd)||cmd.Contains("gemini-cli",StringComparison.OrdinalIgnoreCase)||cmd.Contains("antigravity",StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
        catch{return true;}
#endif
    }
    static DrivePlan Collect(Storage[] roots,Handles pins,bool commit,bool admin,CancellationToken ct,Action<string,int>? progress)
    {
        var apps=roots.Where(x=>DrivePolicy.Installed(x.Path)).Select(x=>Path.Combine(DrivePolicy.Programs,Path.GetRelativePath(DrivePolicy.Programs,x.Path).Split('\\')[0])).Distinct().ToArray();
#if !FIXTURES
        if(apps.Length>0)
        {
            try
            {
                using var query=new System.Management.ManagementObjectSearcher("SELECT ExecutablePath FROM Win32_Process");
                using var processes=query.Get();
                foreach(System.Management.ManagementObject process in processes)
                using(process)
                    if(process["ExecutablePath"] is string exe&&apps.Any(root=>DrivePolicy.Within(exe,root)))
                        throw new IOException("Close the installed application before removing its components.");
            }
            catch(System.Management.ManagementException){throw new IOException("Unable to verify application activity.");}
        }
#endif
        if(roots.Any(x=>DrivePolicy.IsGemini(x.Path))&&GeminiActive())throw new IOException("Close Gemini and Antigravity first. Their activity must be verifiably idle.");
        if(roots.Length==0)throw new IOException("Select an item first.");
        List<DriveEntry> entries=[];
        HashSet<string> parents=new(StringComparer.OrdinalIgnoreCase);
        var ordered=roots.OrderBy(r=>r.Path.Length).ThenBy(x=>x.Path,StringComparer.Ordinal).ToArray();
        var selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes=0,count=0;
        void Visit(string path,bool folder,int depth)
        {
            ct.ThrowIfCancellationRequested();
            if(depth>128)throw new IOException("Folder nesting is too deep. Select a smaller folder.");
            var risk=admin?DrivePolicy.Review(path,folder):DrivePolicy.Describe(path,folder);
            if(!risk.CanDelete)throw new IOException($"{risk.Reason}  {path}");
            var stamp=pins.Pin(path,folder,folder&&commit);
            if(!admin&&File.GetAttributes(path).HasFlag(FileAttributes.Hidden))throw new IOException("Hidden item blocked: "+path);
            if(!admin&&DrivePolicy.Within(path,@"C:\Temp")&&Math.Max(stamp.Created,stamp.Modified)>=DateTime.UtcNow.AddDays(-1).ToFileTimeUtc())
                throw new IOException("C:\\Temp contains recent work. Only items older than 24 hours can be removed.");
            if(folder)
            {
                foreach(var child in new DirectoryInfo(path).EnumerateFileSystemInfos().OrderBy(x=>x.Name,StringComparer.Ordinal))
                    Visit(child.FullName,child is DirectoryInfo,depth+1);
            }
            else{bytes+=stamp.Size;count++;}
            entries.Add(new(stamp,folder));
            if(entries.Count%64==1)progress?.Invoke(path,entries.Count);
        }
        foreach(var row in ordered)
        {
            ct.ThrowIfCancellationRequested();
            bool folder=row.Kind is "Folder" or "Largest";
            if(!(admin?DrivePolicy.Review(row.Path,folder):DrivePolicy.Describe(row.Path,folder)).CanDelete)throw new IOException("Protected path: "+row.Path);
            if(!selected.Add(row.Path))throw new IOException("Repeated selection.");
            for(var p=Directory.GetParent(row.Path);p?.Parent!=null;p=p.Parent)
            {
                if(selected.Contains(p.FullName))throw new IOException("Select a folder or its contents, not both.");
                if(parents.Add(p.FullName))pins.Pin(p.FullName,true);
            }
            long oldBytes=bytes,oldCount=count;
            int start=entries.Count;
            Visit(row.Path,folder,0);
            var latest=entries.Skip(start).Where(x=>!x.Folder).Select(e=>DateTime.FromFileTimeUtc(e.Identity.Modified)).DefaultIfEmpty(DateTime.MinValue).Max();
            if(count-oldCount!=row.Count||bytes-oldBytes!=row.Bytes||latest!=row.Latest)
                throw new IOException($"Changed since scan. Rescan {row.Path}.");
        }
        return new(ordered,entries.ToArray(),admin);
    }
    public static DrivePlan PrepareDrive(Storage[] roots,CancellationToken ct,Action<string,int>? progress=null)
    {
        bool admin=DrivePolicy.Elevated;
        using var pins=new Handles(false,admin);
        return Collect(roots,pins,false,admin,ct,progress);
    }
    public static void DeleteDrive(DrivePlan approved,CancellationToken ct,Action<string,int> progress)
    {
        if(approved.Administrator!=DrivePolicy.Elevated)throw new IOException("Permission level changed. Review the selection again.");
        using var pins=new Handles(true,approved.Administrator);
        var check=Collect(approved.Roots,pins,true,approved.Administrator,ct,null);
        if(!check.Entries.SequenceEqual(approved.Entries))throw new IOException("Contents changed after review. Rescan before deleting.");
        int done=0;
        foreach(var entry in check.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var saved=entry.Identity;
            var handle=pins.Opened[saved.Path];
            var now=Inspect(handle,saved.Path,entry.Folder,approved.Administrator);
            // Removing children changes the parent's timestamp. The pinned directory
            // must still be the same object and Windows only removes it when empty.
            if(now.Volume!=saved.Volume||now.Id!=saved.Id||(!entry.Folder&&now!=saved))
                throw new IOException("Changed during deletion: "+saved.Path);
            int delete=1;
            if(!SetFileInformationByHandle(handle,4,ref delete,4))
                throw new IOException($"Windows declined removal ({System.Runtime.InteropServices.Marshal.GetLastWin32Error()}): {saved.Path}");
            handle.Dispose();
            progress(saved.Path,++done);
        }
    }
}
