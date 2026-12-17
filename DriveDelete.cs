namespace MiniCleaner;

sealed class BusyEntry(string path,int error):IOException($"Windows lock {error}\n{path}")
{
    public string Advice=>path.Contains(@"\Microsoft\Copilot\",StringComparison.OrdinalIgnoreCase)||path.EndsWith(@"\Microsoft\Copilot",StringComparison.OrdinalIgnoreCase)
        ?"Save your work and exit Microsoft Copilot, including its tray app. Check for copilotapp.exe in Task Manager if it stays open. Then retry."
        :"Close the app using this item, including any background windows, then retry.";
}
sealed class ElevationRequired(string reason):UnauthorizedAccessException(reason);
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
    static DrivePlan Collect(Storage[] roots,Handles pins,bool commit,bool admin,CancellationToken ct,Action<string,int>? progress,bool freshReview=false)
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
        var verified=new List<Storage>();
        var selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes=0,count=0;
        void Visit(string path,bool folder,int depth)
        {
            ct.ThrowIfCancellationRequested();
            if(depth>128)throw new IOException("Folder nesting is too deep. Select a smaller folder.");
            if(!DrivePolicy.AdminPath(path))throw new IOException("Path cannot be removed: "+path);
            var risk=admin?DrivePolicy.Review(path,folder):DrivePolicy.Describe(path,folder);
            if(!admin&&(!risk.CanDelete||(File.GetAttributes(path)&(FileAttributes.Hidden|FileAttributes.System))!=0))
                throw new ElevationRequired("Protected item: "+path+"\n"+risk.Reason);
            if(!risk.CanDelete)throw new IOException($"{risk.Reason}  {path}");
            var stamp=pins.Pin(path,folder,folder&&commit);

            if(!admin&&DrivePolicy.Within(path,@"C:\Temp")&&Math.Max(stamp.Created,stamp.Modified)>=DateTime.UtcNow.AddDays(-1).ToFileTimeUtc())
                throw new ElevationRequired("Recent temporary work may still be in use.");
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
            if(!DrivePolicy.AdminPath(row.Path))throw new IOException("Drive root, invalid path or cleaner in use: "+row.Path);
            if(!admin&&!DrivePolicy.Describe(row.Path,folder).CanDelete)
                throw new ElevationRequired(DrivePolicy.Describe(row.Path,folder).Reason);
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
            if(!freshReview&&(count-oldCount!=row.Count||bytes-oldBytes!=row.Bytes||latest!=row.Latest))
                throw new IOException($"Changed since scan. Rescan {row.Path}.");
            verified.Add(row with{Count=count-oldCount,Bytes=bytes-oldBytes,Latest=latest});
        }
        return new(verified.ToArray(),entries.ToArray(),admin);
    }
    internal static DrivePlan PrepareElevatedReview(Storage[] roots,CancellationToken ct)
    {
        if(!DrivePolicy.Elevated)throw new UnauthorizedAccessException("Administrator approval required.");
        using var pins=new Handles(true,true,manualReview:true);
        return Collect(roots,pins,true,true,ct,null,true);
    }
    public static DrivePlan PrepareDrive(Storage[] roots,CancellationToken ct,Action<string,int>? progress=null)
    {
        bool admin=DrivePolicy.Elevated;
        using var pins=new Handles(true,admin,manualReview:true);
        return Collect(roots,pins,true,admin,ct,progress);
    }
    public static void DeleteDrive(DrivePlan approved,CancellationToken ct,Action<string,int> progress)
    {
        if(approved.Administrator!=DrivePolicy.Elevated)throw new IOException("Permission level changed. Review the selection again.");
        using var pins=new Handles(true,approved.Administrator,manualReview:true);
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
