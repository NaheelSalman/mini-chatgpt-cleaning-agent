global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniCleaner;

record Stamp(string Path, uint Volume, ulong Id, long Size, long Created, long Modified);
record Candidate(string Category, string Root, Stamp[] Files, Stamp[] Folders, int Days)
{
    public long Bytes => Files.Sum(f => f.Size);
}
static partial class Safety
{
    public static readonly string[] Categories = ["GPUCache","DawnGraphiteCache","DawnWebGPUCache","Cache\\Cache_Data","Code Cache\\js","Code Cache\\wasm"];
    public static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
#if FIXTURES
    public static readonly string Fixture = Path.Combine(Path.GetTempPath(),"MiniCleaner-"+Guid.NewGuid().ToString("N"));
    public static bool SimulatedActive;
    public static string[] Roots => [Fixture];
    public static bool Active() => SimulatedActive;
#else
    public static string[] Roots => new[]{"OpenAI.Codex_2p2nqsd0c76g0","OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0"}
        .SelectMany(pkg => new[]{"Codex","ChatGPT"}.Select(name => Path.Combine(Local,"Packages",pkg,"LocalCache","Roaming",name)))
        .Concat([Path.Combine(Roaming,"Codex"),Path.Combine(Roaming,"ChatGPT")])
        .Where(p=>p.StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase) && Directory.Exists(p)).ToArray();
    public static bool Active()
    {
        try
        {
            var processes=Process.GetProcesses();
            try { return processes.Length==0 || processes.Any(p=>Owner(p.ProcessName)); }
            finally { foreach(var p in processes) p.Dispose(); }
        }
        catch { return true; }
    }
#endif
    public static bool Owner(string name) => name.Contains("ChatGPT",StringComparison.OrdinalIgnoreCase)
        || name.Contains("Codex",StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint Attr,CL,CH,AL,AH,ML,MH,Volume,SH,SL,Links,IH,IL;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr sa,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder buffer,uint length,uint flags);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle h,int type,ref int value,uint length);

    public const FileAttributes Unsafe = FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System|FileAttributes.Encrypted|FileAttributes.SparseFile|(FileAttributes)0x440000;
    static long Join(uint hi,uint lo)=>((long)hi<<32)|lo;
    static Stamp Inspect(SafeFileHandle h,string path,bool folder,bool manualAdmin=false)
    {
        var buf=new StringBuilder(1024);
        if(h.IsInvalid||!GetFileInformationByHandle(h,out var i))throw new IOException("Unable to verify file identity. "+path);
        if(GetFinalPathNameByHandleW(h,buf,1024,0) is 0 or >=1024||!string.Equals(buf.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The final path could not be verified. "+path);
        var blocked=(FileAttributes)i.Attr & (manualAdmin?FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x440000:Unsafe);
        if(blocked!=0)throw new IOException($"Unsupported file attributes ({blocked}). {path}");
        if(((i.Attr&16)!=0)!=folder)throw new IOException("Item type changed. "+path);
        if(!folder&&i.Links!=1)throw new IOException("Multiple hard links. "+path);
        if(!folder&&(i.Attr&1)!=0)throw new IOException("Read-only file. "+path);
        return new(path,i.Volume,(ulong)Join(i.IH,i.IL),Join(i.SH,i.SL),Join(i.CH,i.CL),Join(i.MH,i.ML));
    }
    public static Stamp ReadIdentity(SafeFileHandle h,string path)=>Inspect(h,path,false);

    // Keep directory handles open without delete sharing. Delete only through the validated file handle.
    sealed class Handles(bool commit,bool manualAdmin=false,bool manualReview=false):IDisposable
    {
        public readonly Dictionary<string,SafeFileHandle> Opened=new(StringComparer.OrdinalIgnoreCase);
        public Stamp Pin(string path,bool dir,bool deleteDirectory=false)
        {
            if (!manualReview&&Opened.Count>=8192) throw new IOException("Too many entries to lock together. Select a smaller group.");
            if(Opened.ContainsKey(path))throw new IOException("Repeated or overlapping path.");
            var h=CreateFileW(path,commit&&(!dir||deleteDirectory)?0x10080u:0x80u,dir?3u:commit?0u:7u,0,3,0x02200000,0);
            if(h.IsInvalid)
            {
                int error=Marshal.GetLastWin32Error();
                h.Dispose();
                if(error==5)throw new UnauthorizedAccessException("Windows denied access to "+path);
                if(error is 32 or 33)throw new BusyEntry(path,error);
                throw new IOException($"{new System.ComponentModel.Win32Exception(error).Message} ({error})\n{path}");
            }
            Opened.Add(path,h);
            return Inspect(h,path,dir,manualAdmin);
        }
        public void Dispose(){foreach(var h in Opened.Values) h.Dispose();}
    }
    static Candidate Check(string root,string category,int days,Handles handles)
    {
        if(WhatsAppCache(root,category)||MicrosoftProfile(root,category)!=null ? days!=0 : (!Roots.Contains(root) || !Categories.Contains(category) || days is <1 or >3650)) throw new IOException("Outside cleanup policy");
        string path=Path.Combine(root,category);
        if(Environment.GetEnvironmentVariable("CODEX_HOME") is string custom && !string.IsNullOrWhiteSpace(custom))
        {
            string home=Path.TrimEndingDirectorySeparator(Path.GetFullPath(custom));
            if((path+"\\").StartsWith(home+"\\",StringComparison.OrdinalIgnoreCase) ||
                (home+"\\").StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Overlapping Codex home");
        }
        var folders=new List<Stamp>();
        var files=new List<Stamp>();
        var cutoff=DateTime.UtcNow.AddDays(-days).ToFileTimeUtc();
        for(var d=new DirectoryInfo(path);d.Parent!=null;d=d.Parent)
        {
            var stamp=handles.Pin(d.FullName,true);
            if(d.FullName==path) folders.Add(stamp);
        }
        bool simple=category.StartsWith("Code Cache");
        foreach(var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            if(simple && entry.Name=="index-dir" && entry is DirectoryInfo index)
            {
                folders.Add(handles.Pin(index.FullName,true));
                foreach(var sub in index.EnumerateFileSystemInfos())
                {
                    if(sub.Name!="the-real-index") throw new IOException("Unknown index");
                    files.Add(handles.Pin(sub.FullName,false));
                }
                continue;
            }
            if(!Regex.IsMatch(entry.Name,simple?@"\A(index|[a-f0-9]{16}_[01s])\z":@"\A(index|data_[0-3]|f_[0-9a-f]{6})\z"))
                throw new IOException("Unknown cache layout");
            files.Add(handles.Pin(entry.FullName,false));
        }
        if(!files.Any(f=>Path.GetFileName(f.Path)=="index") || files.Concat(folders).Any(f=>Math.Max(f.Created,f.Modified)>=cutoff))
            throw new IOException("Recent or incomplete cache");
        return new(category,root,files.OrderBy(f=>f.Path,StringComparer.Ordinal).ToArray(),folders.ToArray(),days);
    }
    public static Candidate? Preview(string root,string category,int days)
    {
        try { using var h=new Handles(false); return Check(root,category,days,h); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    public static void Commit(Candidate expected,Action<string> log,CancellationToken ct)
    {
        string label=Path.Combine(expected.Root,expected.Category);
        try
        {
            using var handles=new Handles(true);
            bool wa=IsWhatsApp(expected);
            var profile=MicrosoftProfile(expected.Root,expected.Category);
            if(profile!=null&&BusyProfiles([profile]).Count!=0)throw new IOException(profile.Name+" is active or activity is uncertain");
            if(wa&&WhatsAppActive())throw new IOException("WhatsApp is active");
            var current=Check(expected.Root,expected.Category,expected.Days,handles);
            if(!current.Files.SequenceEqual(expected.Files)||!current.Folders.SequenceEqual(expected.Folders))
                throw new IOException("Contents changed");
            var timer=new Stopwatch();
            foreach(var file in current.Files)
            {
                ct.ThrowIfCancellationRequested();
                var h=handles.Opened[file.Path];
                if(Inspect(h,file.Path,false)!=file)throw new IOException("File changed");
                if(profile!=null)
                {
                    // The entire group stays exclusively pinned throughout removal.
                    if(!timer.IsRunning||timer.ElapsedMilliseconds>=200)
                    {
                        if(BusyProfiles([profile]).Count!=0)throw new IOException(profile.Name+" opened during cleanup");
                        timer.Restart();
                    }
                }
                else if(wa?WhatsAppActive(false):Active())throw new IOException("App active");
                int delete=1;
                if(!SetFileInformationByHandle(h,4,ref delete,4))
                {
                    log($"Failed ({Marshal.GetLastWin32Error()})   {file.Path}");
                    return;
                }
                h.Dispose();
                log($"Deleted   {file.Path}   ({file.Size:N0} bytes)");
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
        { log($"Skipped   {label}   ·   {e.Message}"); }
    }
}
