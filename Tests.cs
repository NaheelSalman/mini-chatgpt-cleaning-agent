#if FIXTURES
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Runtime.InteropServices;
namespace MiniCleaner;
static partial class Tests
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool CreateHardLinkW(string newName,string oldName,IntPtr security);
    static void Assert(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    public static void Run(string[] args)
    {
        string root=Safety.Fixture;
        Console.WriteLine(root);
        Directory.CreateDirectory(root);
        DriveCases();
        if(args.Contains("sql"))LogTests.Run();
        string folder=Directory.CreateDirectory(Path.Combine(root,"GPUCache")).FullName;
        string file=Path.Combine(folder,"index");
        void Old()
        {
            var past=DateTime.UtcNow.AddDays(-45);
            File.SetCreationTimeUtc(file,past);File.SetLastWriteTimeUtc(file,past);
            Directory.SetCreationTimeUtc(folder,past);Directory.SetLastWriteTimeUtc(folder,past);
        }
        Candidate? Preview()=>Safety.Preview(root,"GPUCache",30);
        List<string> log=[];
        void Commit(Candidate c)=>Safety.Commit(c,x=>{log.Add(x);Console.WriteLine(x);},default);
        File.WriteAllText(file,"fixture");
        Assert(Preview()==null,"recent file");
        Old();var plan=Preview();Assert(plan!=null,"eligible old fixture");
        Assert(Safety.Preview(root,"sessions",1)==null&&Safety.Preview(root,"..\\GPUCache",1)==null,"deny non-cache paths");
        Safety.SimulatedActive=true;Commit(plan!);Safety.SimulatedActive=false;Assert(File.Exists(file),"process active");
        using(var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))Commit(plan!);
        Assert(File.Exists(file),"exclusive lock");
        File.AppendAllText(file,"!");Old();Commit(plan!);Assert(File.Exists(file),"changed after approval");
        var snapshot=Preview()!;
        string original=Path.Combine(root,"before");
        File.Move(file,original);File.Copy(original,file);Old();
        Commit(snapshot);Assert(File.Exists(file),"replacement with same bytes");
        File.Delete(original);
        using(var canceled=new CancellationTokenSource())
        {
            canceled.Cancel();
            try{Safety.Commit(Preview()!,log.Add,canceled.Token);}catch(OperationCanceledException){}
            Assert(File.Exists(file),"canceled action");
        }
        string personal=Path.Combine(folder,"notes.txt");
        File.WriteAllText(personal,"only a test");Old();Assert(Preview()==null,"unexpected file blocks whole cache");
        File.Move(personal,Path.Combine(root,"notes.txt"));
        string link=Path.Combine(root,"alias");
        Assert(CreateHardLinkW(link,file,0)&&Preview()==null,"multiple hard links");
        File.Delete(link);
        Old();Commit(Preview()!);Assert(!File.Exists(file)&&File.Exists(Path.Combine(root,"notes.txt")),"delete fixture by handle only");
        string media=Directory.CreateDirectory(root+"-media").FullName;
        string junction=Path.Combine(root,"DawnGraphiteCache");
        var junctionInfo=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true};
        foreach(string arg in new[]{"/d","/c","mklink","/J",junction,media})junctionInfo.ArgumentList.Add(arg);
        using(var proc=Process.Start(junctionInfo)!) { proc.WaitForExit();Assert(proc.ExitCode==0,"create disposable junction"); }
        var fakeIndex=Path.Combine(media,"index");
        File.WriteAllText(fakeIndex,"fixture");
        File.SetCreationTimeUtc(fakeIndex,DateTime.UtcNow.AddDays(-45));File.SetLastWriteTimeUtc(fakeIndex,DateTime.UtcNow.AddDays(-45));
        Directory.SetCreationTimeUtc(media,DateTime.UtcNow.AddDays(-45));Directory.SetLastWriteTimeUtc(media,DateTime.UtcNow.AddDays(-45));
        Assert(Safety.Preview(root,"DawnGraphiteCache",30)==null,"skip junction");
        Directory.Delete(junction);File.Delete(fakeIndex);
        File.WriteAllText(Path.Combine(root,"personal.jpg"),"abc");
        foreach(string name in new[]{"one.jpg","two.jpg","three.jpg"})File.WriteAllText(Path.Combine(media,name),name=="three.jpg"?"def":"abc");
        var scanner=new Scanner(default);
        var waCache=Directory.CreateDirectory(Path.Combine(Safety.WhatsAppProfile,"GPUCache")).FullName;
        string indexPath=Path.Combine(waCache,"index");
        string mediaPath=Path.Combine(Safety.WhatsAppProfile,"protected-media.dat");
        File.WriteAllText(indexPath,"temporary index");
        File.WriteAllText(mediaPath,"personal");
        var waPlan=Safety.WhatsAppCaches(default).Single().Plan!;
        Assert(Safety.IsWhatsApp(waPlan)&&waPlan.Files.Length==1,"WhatsApp exact cache root");
        Assert(Safety.Preview(Safety.WhatsAppProfile,"IndexedDB",0)==null,"deny WhatsApp databases");
        Safety.SimulatedActive=true;
        Assert(Safety.WhatsAppCaches(default).Single().Plan==null,"active WhatsApp review only");
        Commit(waPlan);Assert(File.Exists(indexPath),"WhatsApp restart prevents deletion");
        Safety.SimulatedActive=false;
        Commit(waPlan);Assert(!File.Exists(indexPath)&&File.Exists(mediaPath),"preserve WhatsApp media");
        File.Delete(mediaPath);
        for(var d=new DirectoryInfo(waCache);d.FullName!=root;d=d.Parent!)d.Delete();
        var team=Path.Combine(Safety.TeamsWebView,"WV2Profile_tfw");
        var js=Directory.CreateDirectory(Path.Combine(team,@"Code Cache\js")).FullName;
        var cacheData=Directory.CreateDirectory(Path.Combine(team,@"Cache\Cache_Data")).FullName;
        string[] stores=["IndexedDB","Service Worker","Local Storage","Network"];
        foreach(var name in stores)File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(team,name)).FullName,"index"),"private");
        File.WriteAllText(Path.Combine(js,"index"),"temporary");
        File.WriteAllText(Path.Combine(js,"0123456789abcdef_0"),"temporary");
        File.WriteAllText(Path.Combine(cacheData,"index"),"temporary");
        File.WriteAllText(Path.Combine(cacheData,"data_0"),"temporary");
        var plans=Safety.MicrosoftCaches(default).Select(x=>x.Plan!).ToList();
        Assert(plans.Count==2&&plans.Sum(c=>c.Files.Length)==4,"Teams exact code and web cache groups");
        Assert(stores.All(name=>Safety.Preview(team,name,0)==null)&&Safety.Preview(team,@"Code Cache\js",1)==null,"app storage and weekly policy excluded");
        Assert(Safety.Preview(Path.Combine(team,"Service Worker"),@"Cache\Cache_Data",0)==null,"reject nested cache lookalikes");
        Safety.SimulatedActive=true;
        Assert(Safety.MicrosoftCaches(default).Single() is {Plan:null,Count:4},"running Teams shows paused cache size");
        foreach(var group in plans)Commit(group);
        Assert(File.Exists(Path.Combine(js,"index")),"app restart blocks Microsoft cache deletion");
        Safety.SimulatedActive=false;
        File.WriteAllText(Path.Combine(js,"work.txt"),"personal");
        Commit(plans.Single(p=>p.Category==@"Code Cache\js"));
        Assert(File.Exists(Path.Combine(js,"index"))&&Safety.Preview(team,@"Code Cache\js",0)==null,"unknown file protects entire cache");
        File.Delete(Path.Combine(js,"work.txt"));
        foreach(var row in Safety.MicrosoftCaches(default))Commit(row.Plan!);
        Assert(!Directory.EnumerateFiles(js).Any()&&!Directory.EnumerateFiles(cacheData).Any()&&stores.All(name=>File.Exists(Path.Combine(team,name,"index"))),"delete only Teams caches and preserve app storage");
        foreach(var name in stores){File.Delete(Path.Combine(team,name,"index"));Directory.Delete(Path.Combine(team,name));}
        foreach(var path in new[]{js,cacheData}){Directory.Delete(path);Directory.Delete(Path.GetDirectoryName(path)!);}
        for(var d=new DirectoryInfo(team);d.FullName!=root;d=d.Parent!)d.Delete();
        var logSample=new LogInfo("test",Guid.NewGuid(),2,"log",8192,1024,6000,"FULL","NOTHING",false,true);
        var big=logSample with{SizeMB=10240};
        Assert(big.ValidTarget(100)&&big.ValidTarget(1)&&!big.ValidTarget(0)&&!big.ValidTarget(10240),"10 GB log accepts 100 MB and maximum shrink");
        Assert(logSample.Blocked==null&&logSample.Target==4096,"SQL target retains headroom");
        Assert((logSample with{Reuse="LOG_BACKUP"}).Blocked!=null&&(logSample with{TailMB=0}).Blocked!=null
            &&(logSample with{Busy=true}).Blocked!=null&&(logSample with{Supported=false}).Blocked!=null,"SQL guard conditions");
        string cache=Path.Combine(root,@"npm-cache\_cacache\index-v5\00\11");
        Directory.CreateDirectory(cache);
        string target=Path.Combine(cache,new string('a',60));
        File.WriteAllText(target,"temporary download");
        File.WriteAllText(Path.Combine(cache,"notes.txt"),"keep");
        Assert(Safety.FindDownloads(default).Count==0,"recent developer cache excluded");
        void Age()
        {
            File.SetCreationTimeUtc(target,DateTime.UtcNow.AddDays(-10));File.SetLastWriteTimeUtc(target,DateTime.UtcNow.AddDays(-10));
        }
        Age();
        var plan2=Safety.FindDownloads(default).Single().Plan!;
        Assert(plan2.Files.Length==1&&plan2.Files[0].Path==target,"ignore unrelated cache contents");
        Safety.SimulatedActive=true;
        Assert(Safety.RemoveDownloads(plan2,default,Console.WriteLine).Deleted==0,"busy developer tools");
        Safety.SimulatedActive=false;
        File.AppendAllText(target,"changed");Age();
        Assert(Safety.RemoveDownloads(plan2,default,Console.WriteLine).Deleted==0,"changed developer cache blocked");
        var valid=Safety.FindDownloads(default).Single().Plan!;
        using(var lockFile=File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None))
            Assert(Safety.RemoveDownloads(valid,default,Console.WriteLine).Deleted==0,"locked developer cache skipped");
        Assert(Safety.RemoveDownloads(valid,default,Console.WriteLine).Deleted==1&&!File.Exists(target)&&File.Exists(Path.Combine(cache,"notes.txt")),"permanent deletion scoped to verified cache");
        File.Delete(Path.Combine(cache,"notes.txt"));
        for(var d=new DirectoryInfo(cache);d.FullName!=root;d=d.Parent!)d.Delete();
        if(args.Contains("agent"))
        {
            Directory.CreateDirectory(Path.Combine(Safety.Local,"MiniChatGPTCleaner"));
            var prompt=MiniCleaner.Main.MakePrompt([new Storage("npm downloads","Safe",1073741824,1,DateTime.Now,"",valid)],5000000000);
            Assert(!prompt.Contains(root)&&!prompt.Contains("notes.txt"),"no paths in Codex prompt");
            Console.WriteLine(Advice.Probe(37631,"",default,prompt).GetAwaiter().GetResult());
        }
        Assert(scanner.Disk(media).Sum(x=>x.Bytes)==9,"folder totals");
        Assert(scanner.Duplicates([media,root]).Count==2,"hash and byte comparison");
        using(var db=new Store(root)){db.Log("test");db.Save("test",new Options());Assert(db.History().Contains("test")&&!db.Read<Options>("test").Weekly,"SQLite and opt-in defaults");}
        Assert(SqlProfile.Local("localhost")&&SqlProfile.Local(Environment.MachineName+@"\SQLEXPRESS")
            &&!SqlProfile.Local("other-host;Database=test")&&!SqlProfile.Local(Environment.MachineName+@"\bad;Server=other"),"local SQL server validation");
        Assert(Advice.Probe(1,"",default).GetAwaiter().GetResult().Status=="Offline","offline Avyra");
        Console.WriteLine(Advice.Probe(37631,"",default).GetAwaiter().GetResult());
        if(args.Contains("ui"))
        {
            var app=new Application();
            var window=new Main();
            window.Loaded+=async (_,_)=>{
                await Task.Delay(4500);
                void Snap(string name)
                {
                    window.UpdateLayout();
                    var bmp=new RenderTargetBitmap((int)window.Width,(int)window.Height,96,96,PixelFormats.Pbgra32);
                    bmp.Render(window);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                    using var stream=File.Create(Path.Combine("obj",name+".png"));encoder.Save(stream);
                }
                while(window.Running)await Task.Delay(200);
                Snap("widget");window.TestExpand();Snap("dashboard");
                await window.TestParallel(()=>Snap("parallel"));
                string area=DrivePolicy.Areas[0];
                Directory.CreateDirectory(area);
                string file=Path.Combine(area,"Download archive.zip");
                File.WriteAllText(file,"sample");
                string folder=Directory.CreateDirectory(Path.Combine(area,"Family pictures")).FullName;
                File.WriteAllText(Path.Combine(folder,"photo.jpg"),"photo");
                window.TestDrive(area);
                while(window.Running)await Task.Delay(100);
                Snap("drive");
                window.TestProgress();
                await Task.Delay(350);
                Snap("progress");
                while(window.Running)await Task.Delay(100);
                File.Delete(file);File.Delete(Path.Combine(folder,"photo.jpg"));
                Directory.Delete(folder);Directory.Delete(area);window.Close();
            };
            app.Run(window);
        }
        foreach(string name in new[]{"one.jpg","two.jpg","three.jpg"})File.Delete(Path.Combine(media,name));
        Directory.Delete(media);
        foreach(string name in new[]{"notes.txt","personal.jpg","cleaner.db"})File.Delete(Path.Combine(root,name));
        Directory.Delete(folder);
        Directory.Delete(root);
    }
}
public partial class Main
{
    public async Task TestParallel(Action snapshot)
    {
        void Check(bool valid,string label)
        {
            if(!valid)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        async Task WaitUntil(Func<bool> condition)
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while(!condition())await Task.Delay(20,timeout.Token);
        }
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sqlReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ShowPage("C drive");
        Run(async ct=>{
            await Task.Run(async ()=>{
                Report("Drive fixture","Disk only",3,10);
                await release.Task.WaitAsync(ct);
            },ct);
            FinishText("Drive ready");
        },"C drive");
        ShowPage("SQL logs");
        var form=connectionFields;
        Check(form!=null&&Scroll.Visibility==Visibility.Visible,"SQL connection form available during drive scan");
        Run(async ct=>{
            await Task.Run(async ()=>{
                Report("SQL fixture","SQL only",6,10);
                sqlReady.SetResult();
                await Task.Delay(Timeout.Infinite,ct);
            },ct);
        },"SQL logs");
        await sqlReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitUntil(()=>Stage.Text=="SQL fixture");
        Check(running.Count==2&&WorkBar.Value==60&&!TraceBox.Text.Contains("Disk only"),"parallel SQL and drive progress isolated");
        snapshot();
        ShowPage("C drive");
        await WaitUntil(()=>Stage.Text=="Drive fixture");
        Check(WorkBar.Value==30&&!TraceBox.Text.Contains("SQL only"),"drive progress restored after tab switch");
        ShowPage("SQL logs");
        Quick(null,null);
        await WaitUntil(()=>running.Count==1);
        Check(running.ContainsKey("C drive")&&!running["C drive"].Stop.IsCancellationRequested,"cancel SQL without stopping drive scan");
        Check(form==connectionFields&&ContentList.Children.Contains(form!),"SQL form retained across tabs");
        release.SetResult();
        await WaitUntil(()=>!Running);
        Check(page=="SQL logs"&&ContentList.Children.Contains(form!)&&outcomes["C drive"]=="Drive ready","background completion preserves active form");
    }
    public bool Running=>running.Count>0;
    public void TestDrive(string path){page="C drive";Drive(path);}
    public void TestProgress()=>Run(async ct=>{
        Report("Listing drive contents",@"C:\");
        Report("Scanning top-level items",@"3 of 10 complete  ·  C:\Users",3,10);
        Report("Scanning top-level items",@"12,348 files · 5 skipped · C:\Users\Example\Downloads",3,10);
        await Task.Delay(950,ct);
    },"C drive");
    public void TestExpand()=>Expand(this,new RoutedEventArgs());
}
#endif
