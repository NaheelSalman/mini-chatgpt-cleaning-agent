using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using static MiniCleaner.Storage;
namespace MiniCleaner;

public partial class Main:Window
{
    [STAThread]
    public static void MainEntry()
    {
        using var gate=new Mutex(true,@"Local\MiniChatGPTCleaner",out bool first);
        if(!first){MessageBox.Show("Mini Cleaner is already running. To change administrator privileges, exit the current copy from the tray before reopening.");return;}
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        try{new Application().Run(new Main());}
        catch(Exception ex){MessageBox.Show(ex.Message,"Mini Cleaner");}
    }
    readonly Store store;
    readonly Options opt;
    readonly Forms.NotifyIcon tray;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMinutes(1)};
    CancellationTokenSource? job;
    List<Storage> ai=[],disk=[],duplicates=[];
    Dictionary<string,long> before=[];
    Advice advice=new("Checking…");
    string page="AI storage",diskRoot=@"C:\",diskInfo="",dupeInfo="";
    bool alerted,closing;
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Warning="Permanently delete the selected files? This bypasses the Recycle Bin and cannot be undone. Downloads may be needed again.";
    static readonly string[] Kinds=["Safe","Review","Personal","Protected","Unknown"];
    static Brush ColorOf(string kind)=>BrushOf(kind switch{"Safe"=>"#67E6C3","Review"=>"#FFCA76","Personal"=>"#85BBFF","Protected"=>"#C7ADF9",_=>"#A6B7D0"});
    static Brush BrushOf(string s)=>(Brush)new BrushConverter().ConvertFromString(s)!;
    static TextBlock Label(string text,string color="#DDE7F6",double size=13)=>new(){Text=text,Foreground=BrushOf(color),FontSize=size,TextWrapping=TextWrapping.Wrap};
    static Button Btn(string title,Action action,bool accent=false)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,0,5,3),Padding=new Thickness(11,8,11,8)};
        if(accent){b.Background=ColorOf("Safe");b.Foreground=BrushOf("#0C2929");}
        b.Click+=(_,_)=>action();return b;
    }
    public Main()
    {
        InitializeComponent();SetupProgress();
#if FIXTURES
        store=new(Safety.Fixture);
#else
        store=new(Path.Combine(Safety.Local,"MiniChatGPTCleaner"));
#endif
        opt=store.Read<Options>("options");Topmost=opt.Pin;
        var area=SystemParameters.WorkArea;
        Left=opt.Left==-1?area.Right-Width-18:opt.Left;
        Top=opt.Top==-1?area.Bottom-Height-18:opt.Top;
        Fit();
        tray=new(){Text="Mini Cleaner",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!,Visible=true,ContextMenuStrip=new()};
        tray.DoubleClick+=(_,_)=>Reveal();
        tray.ContextMenuStrip.Items.Add("Open Mini Cleaner",null,(_,_)=>Reveal());
        tray.ContextMenuStrip.Items.Add("Scan storage",null,(_,_)=>{Reveal();if(job==null)Quick(null,null);});
        tray.ContextMenuStrip.Items.Add("Exit",null,(_,_)=>Close());
        Loaded+=(_,_)=>{RefreshDrive();timer.Start();Quick(null,null);};
        timer.Tick+=(_,_)=>{RefreshDrive();if(opt.Weekly&&!DrivePolicy.Elevated&&DateTime.UtcNow>=opt.Next&&job==null)Run(Weekly);};
        Closing+=(_,e)=>{if(job!=null){e.Cancel=true;closing=true;job.Cancel();return;}
            timer.Stop();ClearSql();tray.Visible=false;tray.Dispose();store.Save("options",opt);store.Dispose();};
    }
    void Reveal(){Show();Activate();}
    void Minimize(object s,RoutedEventArgs e)=>Hide();
    void Quit(object s,RoutedEventArgs e)=>Close();
    void Drag(object s,MouseButtonEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed)return;
        DragMove();opt.Left=Left;opt.Top=Top;store.Save("options",opt);
    }
    void Fit()
    {
        var a=SystemParameters.WorkArea;
        Left=Math.Clamp(Left,a.Left,Math.Max(a.Left,a.Right-Width));
        Top=Math.Clamp(Top,a.Top,Math.Max(a.Top,a.Bottom-Height));
    }
    void Expand(object s,RoutedEventArgs e)
    {
        bool open=Panel.Visibility!=Visibility.Visible;
        Panel.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        var a=SystemParameters.WorkArea;
        Width=open?Math.Min(1000,a.Width):338;Height=open?Math.Min(714,a.Height):517;
        if(!open){widgetSelection=null;Summary();Left=opt.Left;Top=opt.Top;ContentList.Children.Clear();Map.Children.Clear();Actions.Children.Clear();}
        if(open){opt.Left=Left;opt.Top=Top;}
        Fit();ExpandButton.Content=open?"Collapse  ‹":"Review  ›";
        if(open)ShowPage("Smart Agent");
    }
    void Settings(object s,RoutedEventArgs e)
    {
        if(Panel.Visibility!=Visibility.Visible)Expand(s,e);
        ShowPage("Settings");
    }
    void RefreshDrive()
    {
        var drive=new DriveInfo("C");long free=drive.AvailableFreeSpace;
        double used=1-(double)free/drive.TotalSize;
        Usage.Text=used.ToString("P0")+" used";Free.Text=Size(free)+" free";
        Meter.Width=266*used;Meter.Background=ColorOf(used>.9?"Review":"Safe");
        if(used>.9&&!alerted){Notify("Low space on C:",Free.Text+". Review storage before cleaning.");alerted=true;}
        if(used<.88)alerted=false;
    }
    void Notify(string title,string body)=>tray.ShowBalloonTip(4500,title,body,Forms.ToolTipIcon.Info);
    void Summary()
    {
        var safe=Panel.Visibility==Visibility.Visible&&page=="App caches"?SelectedApps():agentSelection??SafePlans();
        CleanButton.Content="Clean now  ·  "+Size(safe.Sum(x=>x.Bytes));
        CleanButton.IsEnabled=job==null&&safe.Count>0;
        Mode.Text=DrivePolicy.Elevated?"Admin · Manual only":opt.Weekly?"Weekly enabled":"Manual only";
        Link.Text="Avyra  ·  "+advice.Status;Link.ToolTip=advice.Detail;
        Totals.Children.Clear();
        foreach(string k in Kinds)
        {
            var line=new DockPanel{Height=22};
            var bullet=Label("●   ",size:11);bullet.Foreground=ColorOf(k);line.Children.Add(bullet);
            line.Children.Add(Label(k=="Safe"?"Safe to clean":k=="Review"?"Needs review":k));
            var value=Label(Size(AllRows.Where(x=>x.Kind==k).Sum(x=>x.Bytes)));
            value.HorizontalAlignment=HorizontalAlignment.Right;value.FontWeight=FontWeights.SemiBold;line.Children.Add(value);
            Totals.Children.Add(line);
        }
    }
    async void Run(Func<CancellationToken,Task> work)
    {
        if(job!=null)return;
        job=new();ScanButton.Content="Cancel";Summary();Render();StartProgress();
        try{await work(job.Token);}
        catch(OperationCanceledException){Status.Text="Stopped. Any completed deletions are permanent.";store.Log(Status.Text);}
        catch(Exception ex){Status.Text="Stopped · "+ex.Message;Status.ToolTip=ex.Message;}
        finally{StopProgress();job.Dispose();job=null;ScanButton.Content="Scan now";if(closing)Close();else{Summary();RefreshDrive();Render();}}
    }
    void Quick(object? s,RoutedEventArgs? e)
    {
        if(job!=null){Report("Stopping","Waiting for the current operation to finish");job.Cancel();return;}
        Run(ScanAI);
    }
    async Task ScanAI(CancellationToken ct)
    {
        Report("Checking Avyra","Discovering available tools and local safety checks",0,5);
        response=null;
        var scan=TrackedScanner(ct);
        var probe=Advice.Probe(opt.Port,opt.Project,ct);
        Report("Checking active applications","Identifying running ChatGPT and Codex processes",1,6);
        bool busy=await Task.Run(Safety.Active,ct);
        Report("Inspecting AI storage","Checking sessions and verified cache layouts",2,6);
        var nextAI=await Task.Run(()=>scan.Quick(opt.Days,busy),ct);
        Report("Checking package caches","Inspecting download cache layouts and timestamps",3,6);
        var nextDownloads=await Task.Run(()=>Safety.FindDownloads(ct,Report),ct);
        Report("Checking WhatsApp","Validating WebView cache groups and activity",4,6);
        nextDownloads.AddRange(await Task.Run(()=>Safety.WhatsAppCaches(ct),ct));
        Report("Checking Microsoft app caches","Inspecting Teams, Edge and WebView profiles",5,6);
        var nextMicrosoft=await Task.Run(()=>Safety.MicrosoftCaches(ct,Report),ct);
        Report("Preparing recommendations","Comparing storage with the last scan",6,6);
        advice=await probe;
        if(advice.Busy)nextAI=nextAI.Select(r=>r.Plan==null?r:r with{Kind="Review",Plan=null,Note="Avyra detected an active owner."}).ToList();
        busy|=advice.Busy;
        ai=nextAI;downloads=nextDownloads;microsoft=nextMicrosoft;agentSelection=null;
        before=store.Read<Dictionary<string,long>>("ai");
        store.Save("ai",ai.ToDictionary(x=>x.Path,x=>x.Bytes));
        Status.Text=busy?"ChatGPT / Codex paused. Review other eligible files below.":$"{scan.Visited+downloads.Sum(x=>x.Count)+microsoft.Sum(x=>x.Count):N0} files checked · {scan.Skipped:N0} AI entries skipped";
    }
    void ShowPage(string name){page=name;Render();}
    void Render()
    {
        if(Panel.Visibility!=Visibility.Visible)return;
        Summary();
        Nav.Children.Clear();ContentList.Children.Clear();Actions.Children.Clear();
        Scroll.ScrollToTop();Map.Visibility=Visibility.Collapsed;Map.Children.Clear();
        widgetSelection=null;
        foreach(string tab in new[]{"Smart Agent","AI storage","SQL logs","C drive","Duplicates","History","Settings"})
            Nav.Children.Add(Btn(tab,()=>ShowPage(tab),page==tab||(page=="App caches"&&tab=="Smart Agent")));
        TitleLine.Text=page;Subtitle.Text="";
        if(job!=null)
        {
            TitleLine.Text="Operation in progress";Subtitle.Text="Cancel stops the remaining work. Completed deletions are permanent.";
            WorkPanel.Visibility=Visibility.Visible;Scroll.Visibility=Visibility.Collapsed;
            Actions.Children.Add(Btn("Cancel",()=>Quick(null,null)));return;
        }
        switch(page)
        {
            case "App caches":case "Smart Agent":Recommendations();break;
            case "SQL logs":
                try{SqlPage();}
                catch(Exception){Subtitle.Text="SQL support is unavailable on this computer. Local scans and cleanup remain available.";}
                break;
            case "AI storage":
                TitleLine.Text=Size(ai.Sum(x=>x.Bytes))+" in AI storage";
                Subtitle.Text="Age shows the most recent write. Changes compare with the last scan. Select verified caches to review deletion.";
                List<Candidate> selected=[];
                var remove=Btn("Review deletion",()=>Confirm(selected),true);remove.IsEnabled=false;
                foreach(var row in ai.OrderBy(r=>Array.IndexOf(Kinds,r.Kind)))
                {
                    var box=Row(row,before);
                    if(row.Kind=="Personal"){
                        var review=Btn("Review in ChatGPT",OpenApp);review.HorizontalAlignment=HorizontalAlignment.Left;
                        review.Margin=new(0,6,0,0);box.Children.Add(review);
                    }
                    if(row.Plan is Candidate c)
                    {
                        var cb=new CheckBox{Content="Include this cache"};
                        cb.Checked+=(_,_)=>{if(!selected.Contains(c))selected.Add(c);remove.IsEnabled=true;};
                        cb.Unchecked+=(_,_)=>{selected.Remove(c);remove.IsEnabled=selected.Count>0;};
                        box.Children.Add(cb);
                    }
                }
                Actions.Children.Add(remove);
                Actions.Children.Add(Btn("Open ChatGPT",OpenApp));
                break;
            case "C drive":DrivePage();break;
            case "Duplicates":
                Subtitle.Text="Read-only media comparison in C-drive Pictures, Music and Videos. Files with matching sizes are hashed and compared byte for byte. "+dupeInfo;
                Actions.Children.Add(Btn("Find identical media",FindDuplicates,true));
                foreach(var row in duplicates.Take(500))Row(row,null);
                break;
            case "History":
                Subtitle.Text="Latest 1,000 cleanup events · stored locally";
                ContentList.Children.Add(new TextBox{Text=store.History(),TextWrapping=TextWrapping.Wrap,IsReadOnly=true});
                break;
            case "Settings":Preferences();break;
        }
    }
    void OpenApp()
    {
        try
        {
            var id=Directory.Exists(Path.Combine(Safety.Local,"Packages","OpenAI.Codex_2p2nqsd0c76g0"))?"OpenAI.Codex_2p2nqsd0c76g0":"OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0";
            Process.Start("explorer.exe",@"shell:AppsFolder\"+id+"!App");
        }
        catch{MessageBox.Show(this,"Open ChatGPT from the Start menu to review personal items.");}
    }
    StackPanel Row(Storage row,Dictionary<string,long>? old)
    {
        var box=new StackPanel{Margin=new Thickness(10,7,10,7)};
        var head=new DockPanel();
        var kind=Label(row.Kind+"    ");kind.Foreground=ColorOf(row.Kind);head.Children.Add(kind);
        string delta=old!=null&&old.TryGetValue(row.Path,out long prev)&&prev!=row.Bytes?"    "+(prev<row.Bytes?"+":"")+Size(row.Bytes-prev):"";
        var size=Label($"{Size(row.Bytes)}    ·    {row.Age}{delta}");size.FontWeight=FontWeights.SemiBold;head.Children.Add(size);
        box.Children.Add(head);box.Children.Add(Label(row.Path,"#BCCCE2",12));
        if(row.Kind is not ("Folder" or "Largest" or "File")) box.Children.Add(Label(row.Note,"#92A9C8",12));
        if(row.Kind is "Folder" or "Largest"){box.Cursor=Cursors.Hand;box.MouseLeftButtonUp+=(_,_)=>Drive(row.Path);}
        ContentList.Children.Add(new Border{Background=BrushOf("#1B293E"),CornerRadius=new(7),Margin=new(0,0,4,5),Child=box});
        return box;
    }
    Dictionary<string,long> diskBefore=[];
    void Drive(string root)=>Run(async ct=>{
        var scan=TrackedScanner(ct);Report("Starting drive scan",root);
        var result=await Task.Run(()=>scan.Disk(root),ct);
        Report("Preparing drive report","Ranking files and folders and comparing the previous scan",1,1);
        marked.Clear();drivePage=driveView=0;
        diskRoot=root;disk=result;driveScanned=true;
        diskBefore=store.Read<Dictionary<string,long>>("disk:"+root);
        store.Save("disk:"+root,result.DistinctBy(x=>x.Path).Take(250).ToDictionary(x=>x.Path,x=>x.Bytes));
        diskInfo=$"{Size(disk.Where(r=>r.Kind is "File" or "Folder").Sum(r=>r.Bytes))} logical · {scan.Visited:N0} files · {scan.Skipped:N0} skipped. Select a folder tile to explore.";
        Status.Text=$"Scan complete · {scan.Visited:N0} files · {scan.Skipped:N0} skipped";
    });
    void Draw(List<Storage> items,double x,double y,double w,double h,int index)
    {
        if(items.Count==0||w<2||h<2)return;
        var item=items[0];
        if(items.Count==1)
        {
            string[] colors=["#14685F","#34578F","#65569A","#296B86","#855668","#53699B"];
            var tile=Btn(w>65&&h>39?item.Name+"\n"+Size(item.Bytes):"",()=>{if(item.Kind=="Folder")Drive(item.Path);});
            tile.Background=BrushOf(colors[index%colors.Length]);tile.Width=w-2;tile.Height=h-2;tile.Padding=new(3);tile.ToolTip=item.Path+" · "+Size(item.Bytes);
            Canvas.SetLeft(tile,x);Canvas.SetTop(tile,y);Map.Children.Add(tile);return;
        }
        double total=items.Sum(r=>r.Bytes),sum=item.Bytes;int i=1;
        while(i<items.Count-1&&sum<total*.45)sum+=items[i++].Bytes;
        double dx=w>=h?w*sum/total:0,dy=w<h?h*sum/total:0;
        Draw(items[..i],x,y,w>=h?dx:w,w<h?dy:h,index);
        Draw(items[i..],x+dx,y+dy,w-dx,h-dy,index+i);
    }
    void FindDuplicates()=>Run(async ct=>{
        var scan=TrackedScanner(ct);Report("Starting duplicate scan","Checking local media folders");
        duplicates=await Task.Run(()=>scan.Duplicates(new[]{Environment.SpecialFolder.MyPictures,Environment.SpecialFolder.MyVideos,Environment.SpecialFolder.MyMusic}.Select(Environment.GetFolderPath)),ct);
        dupeInfo=$"{duplicates.Count} matches · {scan.Skipped} skipped. Showing up to 500.";
        Status.Text=dupeInfo;
    });


    void Preferences()
    {
        Subtitle.Text="Local safety checks always apply. Weekly cleanup runs while Mini Cleaner is open, including in the tray.";
        var list=ContentList.Children;
        CheckBox Check(string caption,bool state)
        {
            var c=new CheckBox{Content=caption,IsChecked=state};list.Add(c);return c;
        }
        TextBox Field(string caption,string value)
        {
            list.Add(Label(caption,"#AFC6E2"));
            var t=new TextBox{Text=value,Margin=new(0,4,0,9)};list.Add(t);return t;
        }
        var pin=Check("Keep widget on top",opt.Pin);
        using var key=Registry.CurrentUser.OpenSubKey(RunKey);
        var startup=Check("Launch at sign-in",key?.GetValue("MiniChatGPTCleaner")!=null);
        var days=Field("Minimum cache age in days (1–3650)",opt.Days.ToString());
        var weekly=Check("Permanently clean verified caches every 7 days",opt.Weekly);
        list.Add(Label(opt.Weekly?"Next check: "+opt.Next.ToLocalTime().ToString("g"):"Automatic cleanup is off.","#FFCA76"));
        list.Add(Label("Include in weekly cleanup","#67E6C3"));
        var included=Safety.Categories.ToDictionary(x=>x,x=>Check(x,!opt.Excluded.Contains(x)));
        var port=Field("Avyra loopback MCP port (0 to disable)",opt.Port.ToString());
        var project=Field("Avyra project ID (blank uses Pair Programmer for Ask Codex)",opt.Project);
        list.Add(Label(advice.Detail,"#A6B7D0"));
        Actions.Children.Add(Btn("Save settings",()=>{
            if(!int.TryParse(days.Text,out var d)||d is <1 or >3650||!int.TryParse(port.Text,out var p)||p is <0 or >65535)
            { MessageBox.Show(this,"Enter a valid age and port.");return; }
            string[] exclusions=included.Where(k=>k.Value.IsChecked!=true).Select(k=>k.Key).ToArray();
            bool enable=weekly.IsChecked==true;
            bool change=!opt.Weekly||opt.Days!=d||!opt.Excluded.SequenceEqual(exclusions);
            if(enable&&exclusions.Length==included.Count){MessageBox.Show(this,"Select at least one cache category.");return;}
            if(enable&&change&&MessageBox.Show(this,Warning+$"\n\nAllow weekly deletion without further prompts for caches at least {d} days old?\n\n"+
                string.Join("\n",Safety.Categories.Except(exclusions))+"\n\nOnly recognized ChatGPT / Codex app locations on C: are eligible.",
                "Authorize weekly permanent deletion",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try
            {
                using var run=Registry.CurrentUser.CreateSubKey(RunKey);
                if(startup.IsChecked==true)run.SetValue("MiniChatGPTCleaner","\""+Environment.ProcessPath+"\"");
                else run.DeleteValue("MiniChatGPTCleaner",false);
                if(enable&&change)opt.Next=DateTime.UtcNow.AddDays(7);
                opt.Weekly=enable;opt.Days=d;opt.Excluded=exclusions;opt.Pin=Topmost=pin.IsChecked==true;
                opt.Port=p;opt.Project=project.Text.Trim();store.Save("options",opt);ai.Clear();downloads.Clear();microsoft.Clear();agentSelection=null;Quick(null,null);
            }
            catch(Exception ex){opt.Weekly=false;MessageBox.Show(this,ex.Message);}
        },true));
    }
    void Confirm(List<Candidate> chosen)
    {
        if(chosen.Count==0||job!=null)return;
        var items=chosen.ToArray();
        var popup=new Window{Owner=this,Title="Permanent deletion warning",Width=Math.Min(730,SystemParameters.WorkArea.Width),Height=Math.Min(510,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=BrushOf("#101927"),Foreground=Brushes.White};
        StyleReview(popup);
        foreach(var key in new[]{typeof(ComboBox),typeof(ComboBoxItem)})popup.Resources[key]=Resources[key];
        var dock=new DockPanel{Margin=new(20)};
        var message=Label(Warning+"\n\n"+(items.Length>4?$"{items.Length} cache groups · review each group below":string.Join(", ",items.Select(DisplayCategory).Distinct()))+$"\n{items.Sum(x=>x.Files.Length):N0} files   ·   {Size(items.Sum(x=>x.Bytes))} estimated\n","#FFCA76",15);
        DockPanel.SetDock(message,Dock.Top);dock.Children.Add(message);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=Btn("Cancel",()=>popup.DialogResult=false);cancel.IsCancel=true;cancel.IsDefault=true;buttons.Children.Add(cancel);
        var yes=Btn("Delete permanently",()=>popup.DialogResult=true);yes.Background=BrushOf("#AB3643");buttons.Children.Add(yes);
        DockPanel.SetDock(buttons,Dock.Bottom);dock.Children.Add(buttons);
        dock.Children.Add(Manifest(items));
        popup.Content=dock;
        timer.Stop();
        try{if(popup.ShowDialog()==true)Run(ct=>Clean(items,false,ct));}
        finally{timer.Start();}
    }
    async Task Weekly(CancellationToken ct)
    {
        opt.Next=DateTime.UtcNow.AddDays(7);store.Save("options",opt);
        await ScanAI(ct);
        var items=ai.Where(x=>x.Plan!=null&&!opt.Excluded.Contains(x.Plan.Category)).Select(x=>x.Plan!).ToArray();
        await Clean(items,true,ct);
    }
    async Task Clean(Candidate[] items,bool weekly,CancellationToken ct)
    {
        var drive=new DriveInfo("C");
        long start=drive.AvailableFreeSpace;
        int deleted=0,skips=0;
        Report("Checking cleanup permissions","Rechecking approved paths and application activity");
        store.Log((weekly?"Weekly":"Manual")+" · "+items.Length+" approved groups");
        ai.Clear();downloads.Clear();microsoft.Clear();response=null;agentSelection=null;
        var check=await Advice.Probe(opt.Port,opt.Project,ct);
        if(check.Busy)store.Log("Avyra detected an active AI application. AI cleanup paused.");
        await Task.Run(()=>{
            int fileCount=items.Sum(i=>i.Files.Length);
            void Log(string line){store.Log(line);if(line.StartsWith("Deleted"))deleted++;else skips++;
                if(deleted%32==1||deleted+skips>=fileCount)Report("Cleaning verified caches",line,deleted+skips,fileCount);}
            if(items.Length==0)Log("Skipped · no eligible caches or owner active");
            foreach(var c in items)
            {
                ct.ThrowIfCancellationRequested();
                if(!weekly&&Safety.RuleFor(c)!=null)
                {
                    Report("Cleaning "+c.Category,"Checking each verified file",0,c.Files.Length);
                    var result=Safety.RemoveDownloads(c,ct,store.Log,Report);
                    deleted+=result.Deleted;skips+=result.Skipped;
                    store.Log($"{c.Category} · {result.Deleted:N0} deleted · {Size(result.Bytes)} · {result.Skipped:N0} skipped");
                }
                else if(Safety.MicrosoftProfile(c.Root,c.Category) is {} profile)
                {
                    if(weekly){Log("Skipped · manual app cache only");continue;}
                    Report("Cleaning "+profile.Name,"Verifying cache files and app activity");
                    int previous=deleted;
                    try{Safety.Commit(c,line=>{if(line.StartsWith("Deleted"))deleted++;else Log(line);},ct);}
                    finally{store.Log($"{DisplayCategory(c)} · {deleted-previous:N0} files removed · {Path.Combine(c.Root,c.Category)}");}
                }
                else if(!weekly&&Safety.IsWhatsApp(c))Safety.Commit(c,Log,ct);
                else if(check.Busy||Safety.Active()||c.Days!=opt.Days||(weekly&&(!opt.Weekly||opt.Excluded.Contains(c.Category))))
                    Log("Skipped · busy or policy changed · "+c.Category);
                else Safety.Commit(c,Log,ct);
            }
        },ct);
        Report("Measuring free space","Preparing the cleanup report");
        long delta=drive.AvailableFreeSpace-start;
        var summary=$"{deleted} deleted · {skips} issues · C: free space change {Size(delta)}";
        store.Log(summary);Notify("Cleanup report",summary);
        await ScanAI(ct);Status.Text=summary;
    }
}
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
#if FIXTURES
        Tests.Run(args);
#else
        if(args.Length==2&&args[0]=="--review-as-admin"){MiniCleaner.Main.AdministratorReview(args[1]);return;}
        MiniCleaner.Main.MainEntry();
#endif
    }
}
