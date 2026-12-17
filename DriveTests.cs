#if FIXTURES
namespace MiniCleaner;
static partial class Tests
{
    static void TestReview(DrivePlan plan)
    {
        var app=new System.Windows.Application();
        var owner=new System.Windows.Window{Width=600,Height=300};
        owner.Show();
        _=owner.Dispatcher.InvokeAsync(()=>{
            var popup=app.Windows.OfType<System.Windows.Window>().Single(w=>w!=owner);
            var dock=(System.Windows.Controls.DockPanel)popup.Content;
            var actions=dock.Children.OfType<System.Windows.Controls.WrapPanel>().Single();
            var field=actions.Children.OfType<System.Windows.Controls.TextBox>().Single();
            var remove=actions.Children.OfType<System.Windows.Controls.Button>().Last();
            Assert(!remove.IsEnabled&&field.ActualHeight>=44,"confirmation starts disabled with aligned field");
            field.Text="DELETE";
            Assert(remove.IsEnabled,"full confirmation enables delete");
            popup.UpdateLayout();
            var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)dock.ActualWidth+48,(int)dock.ActualHeight+48,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(dock);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var stream=File.Create(Path.Combine("obj","review.png"));
            encoder.Save(stream);
            popup.Close();
        },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert(!Main.ConfirmDrive(plan,owner,default),"closing administrator dialog cancels");
        owner.Close();
    }
    static void DriveCases()
    {
        string restricted=Directory.CreateDirectory(Path.Combine(Safety.Fixture,".restricted")).FullName;
        string hidden=Path.Combine(restricted,"settings.dat");
        File.WriteAllText(hidden,"disposable");
        File.SetAttributes(hidden,FileAttributes.Hidden|FileAttributes.System);
        var special=new Scanner(default).Disk(Safety.Fixture).Single(r=>r.Kind=="Folder"&&r.Path==restricted);
        Assert(!DrivePolicy.Review(restricted,true).CanDelete,"standard mode blocks restricted folder");
        Assert(DrivePolicy.Selectable(restricted,true).CanDelete&&!DrivePolicy.Selectable(@"C:\",true).CanDelete,"normal mode selects protected folder but not drive root");
        try{Safety.PrepareDrive([special],default);throw new Exception("Missed elevation");}catch(ElevationRequired){}
        try{Safety.PrepareElevatedReview([special],default);throw new Exception("Non-admin review");}catch(UnauthorizedAccessException){}
        Assert(File.Exists(hidden),"normal review needs explicit administrator approval");
        DrivePolicy.TestAdmin=true;
        Assert(DrivePolicy.Review(restricted,true).CanDelete&&!DrivePolicy.Describe(restricted,true).CanDelete
            &&!DrivePolicy.Review(@"C:\",true).CanDelete&&!DrivePolicy.Review(@"C:\Windows",true).CanDelete,"admin fixture scope and normal rules isolated");
        var request=System.Text.Json.JsonSerializer.Serialize(new[]{new Main.RequestedRoot(restricted,true)});
        var name="MiniCleaner-test-"+Guid.NewGuid().ToString("N");
        using var server=Main.Channel(name);
        using var client=new System.IO.Pipes.NamedPipeClientStream(".",name,System.IO.Pipes.PipeDirection.InOut,System.IO.Pipes.PipeOptions.Asynchronous,System.Security.Principal.TokenImpersonationLevel.Anonymous);
        var waiting=server.WaitForConnectionAsync();
        client.Connect(3000);
        Assert(waiting.Wait(3000)&&Main.GetNamedPipeClientProcessId(server.SafePipeHandle,out var id)&&id==Environment.ProcessId,"review channel verifies process identity");
        using var writer=new StreamWriter(server,leaveOpen:true){AutoFlush=true};
        using var reader=new StreamReader(client,leaveOpen:true);
        writer.WriteLine(request);
        var elevatedPlan=Safety.PrepareElevatedReview(Main.ParseRoots(reader.ReadLine()!),default);
        Assert(elevatedPlan.Entries.Length==2&&elevatedPlan.Roots[0].Count==1,"administrator independently inspects entire folder");
        DrivePolicy.TestAdmin=false;
        try{Safety.DeleteDrive(elevatedPlan,default,(_,_)=>{});throw new Exception("Permission mismatch allowed");}catch(IOException){}
        Assert(File.Exists(hidden),"administrator token required at commit");
        DrivePolicy.TestAdmin=true;
        try
        {
            using(var locked=File.Open(hidden,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                try{Safety.PrepareElevatedReview(Main.ParseRoots(request),default);throw new Exception("Missed lock before confirmation");}
                catch(BusyEntry e){Assert(e.Message.Contains(hidden)&&e.Message.Contains("32"),"lock diagnostic before confirmation includes path and Windows code");}
                try{Safety.DeleteDrive(elevatedPlan,default,(_,_)=>{});throw new Exception("Locked file allowed");}catch(IOException){}
            }
            Assert(File.Exists(hidden),"administrator respects exclusive locks");
            elevatedPlan=Safety.PrepareElevatedReview(Main.ParseRoots(request),default);
            Assert(elevatedPlan.Entries.Length==2,"retry after lock release without new scan");
            if(Environment.GetCommandLineArgs().Contains("review-ui"))TestReview(elevatedPlan);
            Safety.DeleteDrive(elevatedPlan,default,(_,_)=>{});
            Assert(!Directory.Exists(restricted),"administrator removal of hidden fixture tree");
        }
        finally{DrivePolicy.TestAdmin=false;}
        string editor=Path.Combine(DrivePolicy.Programs,"Microsoft VS Code");
        Directory.CreateDirectory(Path.Combine(editor,"resources"));
        File.WriteAllText(Path.Combine(editor,"Code.exe"),"fixture");
        File.WriteAllText(Path.Combine(editor,"resources","app.js"),"fixture");
        var components=new Scanner(default).Disk(editor).Where(s=>s.Kind is "Folder" or "File").ToArray();
        Assert(components.Length==2&&components.All(x=>DrivePolicy.Describe(x.Path,x.Kind=="Folder").CanDelete),"review installed program components");
        Assert(!DrivePolicy.Describe(DrivePolicy.Programs,true).CanDelete&&!DrivePolicy.Describe(Path.Combine(editor,"backup.ldf"),false).CanDelete,"protect program root and SQL files");
        Safety.DeleteDrive(Safety.PrepareDrive(components,default),default,(_,_)=>{});
        Assert(!Directory.EnumerateFileSystemEntries(editor).Any(),"manual installed file and folder removal");
        for(var d=new DirectoryInfo(editor);d.FullName!=Safety.Fixture;d=d.Parent!)d.Delete();
        string gemini=DrivePolicy.Gemini;
        Directory.CreateDirectory(gemini);
        string marker=Path.Combine(gemini,".migrated");
        File.WriteAllText(marker,"test");
        var gemRow=new Scanner(default).Disk(Safety.Fixture).Single(x=>x.Kind=="Folder"&&x.Path==gemini);
        Assert(DrivePolicy.Describe(gemini,true).CanDelete&&!DrivePolicy.Describe(Path.Combine(Safety.Fixture,".config"),true).CanDelete,"specific Gemini opt-in");
        var gemPlan=Safety.PrepareDrive([gemRow],default);
        Safety.SimulatedActive=true;
        try{Safety.DeleteDrive(gemPlan,default,(_,_)=>{});throw new Exception("Active Gemini was not protected");}catch(IOException){}
        Safety.SimulatedActive=false;
        Assert(File.Exists(marker),"active Gemini protected");
        Safety.DeleteDrive(gemPlan,default,(_,_)=>{});
        Assert(!Directory.Exists(gemini),"fixture Gemini folder removable");
        string root=DrivePolicy.Areas[0];
        Directory.CreateDirectory(root);
        string folder=Directory.CreateDirectory(Path.Combine(root,"old exports")).FullName;
        string file=Path.Combine(folder,"sample.txt");
        string other=Path.Combine(root,"single.txt");
        File.WriteAllText(file,"old");File.WriteAllText(other,"another");
        var scan=new Scanner(default);
        int updates=0;scan.Detail=(_,_,_,_)=>updates++;
        Storage[] Rows()=>scan.Disk(root).Where(x=>x.Kind is "File" or "Folder").ToArray();
        void Block(Action action,string reason)
        {
            try{action();}catch(Exception e) when(e is IOException or ElevationRequired){Assert(File.Exists(file)&&File.Exists(other),reason);return;}
            throw new Exception("Did not stop "+reason);
        }
        var rows=Rows();
        Assert(updates>=3,"progress events");
        Assert(scan.Disk(root).Any(row=>row.Kind=="Personal file"&&row.Path==file),"personal results view");
        Assert(DrivePolicy.Describe(@"C:\Windows\Installer",true) is {CanDelete:false} w&&w.Reason.Contains("repair"),"Windows Installer warning");
        Assert(!DrivePolicy.Describe(@"C:\Program Files\Microsoft SQL Server\file.ldf",false).CanDelete,"database protection");
        Assert(!DrivePolicy.Describe(root,true).CanDelete,"user library root blocked");
        Block(()=>Safety.PrepareDrive([..rows,scan.Disk(folder).Single(x=>x.Kind=="File")],default),"overlapping selections");
        var plan=Safety.PrepareDrive(rows,default);
        using(var h=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Block(()=>Safety.DeleteDrive(plan,default,(_,_)=>{}),"locked entry stops entire group");
        string backup=Path.Combine(folder,"db.bak");
        File.WriteAllText(backup,"fixture");
        Block(()=>Safety.PrepareDrive(Rows(),default),"protected backup inside selected folder");
        File.Delete(backup);
        string alias=Path.Combine(folder,"hardlink.txt");
        Assert(CreateHardLinkW(alias,other,0),"make hard link");
        Block(()=>Safety.PrepareDrive(Rows(),default),"nested hard link");
        File.Delete(alias);
        string junction=Path.Combine(folder,"redirect");
        var make=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"/d","/c","mklink","/J",junction,root})make.ArgumentList.Add(arg);
        using(var p=Process.Start(make)!){p.WaitForExit();Assert(p.ExitCode==0,"make fixture junction");}
        Block(()=>Safety.PrepareDrive(Rows(),default),"nested junction");
        Directory.Delete(junction);
        var previous=Safety.PrepareDrive(Rows(),default);
        File.AppendAllText(file,"modified");
        Block(()=>Safety.DeleteDrive(previous,default,(_,_)=>{}),"changed after approval");
        var valid=Safety.PrepareDrive(Rows(),default);
        try{Safety.DeleteDrive(valid,new CancellationToken(true),(_,_)=>{});}catch(OperationCanceledException){}
        Assert(File.Exists(file)&&File.Exists(other),"cancellation");
        var single=Safety.PrepareDrive([Rows().Single(x=>x.Path==other)],default);
        var listing=rows.ToList();
        var checkedRows=rows.ToDictionary(x=>x.Path);
        Main.UpdateListing(listing,checkedRows,[]);
        Assert(listing.Count==2&&checkedRows.Count==2,"failed removal keeps scan and checks");
        Safety.DeleteDrive(single,default,(_,_)=>{});
        Main.UpdateListing(listing,checkedRows,single.Roots);
        Assert(listing.Single().Path==folder&&checkedRows.ContainsKey(folder)&&checkedRows.Count==1,"successful removal retains unrelated rows and checks");
        Assert(!File.Exists(other)&&File.Exists(file),"single file only");
        File.WriteAllText(other,"another");
        int done=0;
        Safety.DeleteDrive(Safety.PrepareDrive(Rows(),default),default,(_,n)=>done=n);
        Assert(done==3&&!Directory.Exists(folder)&&!File.Exists(other),"multiple selections remove folder and contents");
        Directory.Delete(root);
    }
}
#endif
