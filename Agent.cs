using System.Windows;
using System.Windows.Controls;
using static MiniCleaner.Storage;

namespace MiniCleaner;
public partial class Main
{
    List<Storage> downloads=[],microsoft=[];
    List<Candidate> SelectedApps()=>AppPlans().Where(c=>agentSelection==null||agentSelection.Contains(c)).ToList();
    List<Candidate> AppPlans()=>microsoft.Where(r=>r.Plan!=null).Select(r=>r.Plan!).ToList();
    void RefreshApps()=>Run(async ct=>{
        Report("Checking Microsoft app caches","Rechecking application activity and cache layouts");
        microsoft=await Task.Run(()=>Safety.MicrosoftCaches(ct,Report),ct);
        if(agentSelection!=null)
        {
            agentSelection.RemoveAll(c=>Safety.MicrosoftProfile(c.Root,c.Category)!=null);
            agentSelection.AddRange(AppPlans());
        }
        FinishText($"{Size(AppPlans().Sum(c=>c.Bytes))} in eligible Microsoft caches");
    });
    string? response;
    List<Candidate>? widgetSelection;
    List<Candidate>? agentSelection;
    IEnumerable<Storage> AllRows=>downloads.Concat(ai).Concat(microsoft);
    List<Candidate> SafePlans()=>AllRows.Where(r=>r.Kind=="Safe"&&r.Plan!=null).Select(r=>r.Plan!).ToList();

    void CleanNow(object sender,RoutedEventArgs e)
    {
        if(!CanStart(true))return;
        if(widgetSelection!=null){Confirm(widgetSelection);return;}
        if(Panel.Visibility!=Visibility.Visible)Expand(sender,e);
        else ShowPage("Smart Agent");
        Confirm(widgetSelection??[]);
    }

    static string DisplayCategory(Candidate c)=>Safety.MicrosoftProfile(c.Root,c.Category) is {} p?Safety.AppLabel(p,c.Category):Safety.IsWhatsApp(c)?"WhatsApp · "+c.Category:c.Category;
    static string? Maintenance(string path)
    {
        string name=Path.GetFileName(path).ToLowerInvariant();
        if(name.EndsWith(".ldf"))return "SQL transaction log. Use SQL logs to check for inactive space. Never delete this file.";
        if(name=="hiberfil.sys")return "Windows hibernation storage. Review power settings if you do not use hibernation.";
        if(name.EndsWith(".vhdx"))return "Virtual disk. Use the owning application's disk management tools to reclaim unused space.";
        if(path.Equals(Path.Combine(Safety.Home,@".nuget\packages"),StringComparison.OrdinalIgnoreCase))return "Installed NuGet packages. Keep for builds and offline restores.";
        if(path.EndsWith(@"\Microsoft\VisualStudio\Packages",StringComparison.OrdinalIgnoreCase))return "Visual Studio installer cache. Review installed workloads in Visual Studio Installer.";
        return null;
    }

    internal static string MakePrompt(IEnumerable<Storage> rows,long free)
    {
        var snapshot=rows.ToList();
        long Mb(long n)=>Math.Max(n,0)/1048576;
        var groups=Safety.Rules.Select(rule=>{
            var row=snapshot.FirstOrDefault(r=>r.Path==rule.Title);
            return rule.Title+" "+Mb(row?.Bytes??0)+" MiB "+(row?.Plan==null?"unavailable":rule.Optional?"manual review":"eligible");
        });
        var whatsapp=snapshot.Where(r=>r.Plan!=null&&Safety.IsWhatsApp(r.Plan)).Sum(r=>r.Bytes);
        var msBytes=snapshot.Where(r=>r.Plan!=null&&Safety.MicrosoftProfile(r.Plan.Root,r.Plan.Category)!=null).Sum(r=>r.Bytes);
        var aiBytes=snapshot.Where(r=>r.Plan!=null&&!Safety.IsWhatsApp(r.Plan)&&Safety.MicrosoftProfile(r.Plan.Root,r.Plan.Category)==null&&Safety.RuleFor(r.Plan)==null).Sum(r=>r.Bytes);
        return "You are Mini Cleaner. Use only the numbers below. Do not call tools, inspect files, give commands or change anything. In at most 65 words, rank eligible caches by benefit and explain redownload costs. Manual review items are excluded. No cleanup has happened. Free on C "+Mb(free)+" MiB. "+string.Join(". ",groups)+". WhatsApp eligible WebView cache "+Mb(whatsapp)+" MiB. Microsoft app caches "+Mb(msBytes)+" MiB. ChatGPT and Codex eligible cache "+Mb(aiBytes)+" MiB.";
    }

    void AskAgent()
    {
        var prompt=MakePrompt(AllRows,new DriveInfo("C").AvailableFreeSpace);
        if(MessageBox.Show(this,prompt+"\n\nRun this read-only Codex prompt through Avyra using "+
            (opt.Project.Length>0?"your configured project":"the Pair Programmer profile")+"? This uses your Codex account.",
            "Smart Agent • Review prompt",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Run(async ct=>{
            Report("Asking Codex through Avyra","Waiting for the read-only storage review");
            var result=await Advice.Probe(opt.Port,opt.Project,ct,prompt);
            ct.ThrowIfCancellationRequested();
            response=result.Status+"  ·  "+result.Detail;
            FinishText(result.Status=="Codex via Avyra"?"Smart Agent review ready.":"Review unavailable. Local checks still apply.");
        });
    }

    void Recommendations()
    {
        bool apps=page=="App caches";
        var all=agentSelection??=SafePlans();
        var selected=widgetSelection=apps?SelectedApps():all;
        var clean=Btn("Clean now",()=>Confirm(selected),true);
        void Update()
        {
            long bytes=selected.Sum(c=>c.Bytes);
            TitleLine.Text=(apps?"Microsoft app caches  ·  ":"")+Size(bytes)+" selected";
            clean.IsEnabled=selected.Count>0;
            clean.Content="Clean now  ·  "+Size(bytes);
            CleanButton.Content="Clean now  ·  "+Size(bytes);
            CleanButton.IsEnabled=running.Count==0&&clean.IsEnabled;
        }
        Update();
        Subtitle.Text="Clean now permanently deletes the checked files after confirmation. No Recycle Bin. Optional items start unchecked.";
        if(!apps&&response!=null)ContentList.Children.Add(new Border{Background=BrushOf("#173C42"),CornerRadius=new(9),Padding=new(12),Margin=new(0,0,4,10),Child=Label(response,"#BFF5EB",14)});
        if(apps)
        {
            Subtitle.Text="Only verified web, code and graphics caches. Cookies, IndexedDB, Service Worker and offline data are excluded. Exit busy apps and refresh.";
            Actions.Children.Add(Btn("All suggestions",()=>ShowPage("Smart Agent")));
            Actions.Children.Add(Btn("Refresh caches",RefreshApps));
        }
        else
        {
            var card=new DockPanel();
            var review=Btn("Review app caches",()=>ShowPage("App caches"));
            DockPanel.SetDock(review,Dock.Right);card.Children.Add(review);
            var info=new StackPanel();
            info.Children.Add(Label("Microsoft app caches","#77EBD1",16));
            info.Children.Add(Label($"{Size(AppPlans().Sum(c=>c.Bytes))} eligible   ·   {Size(microsoft.Where(r=>r.Plan==null).Sum(r=>r.Bytes))} paused","#C3D0E2",13));
            card.Children.Add(info);
            ContentList.Children.Add(new Border{Background=BrushOf("#17383D"),CornerRadius=new(10),Margin=new(0,0,6,10),Padding=new(14),Child=card});
        }
        var recommendations=(apps?microsoft:downloads.Concat(microsoft.Where(x=>x.Plan!=null)).Concat(ai.Where(x=>x.Plan!=null))).OrderBy(x=>x.Kind!="Safe").ThenByDescending(x=>x.Bytes).ToList();
        if(recommendations.Count==0)ContentList.Children.Add(Label(apps?"No supported Microsoft caches found.":"No eligible files found. Check app caches for paused groups."));
        foreach(var row in recommendations)
        {
            var plan=row.Plan;
            string heading=plan==null?row.Path:DisplayCategory(plan);
            var stack=new StackPanel();
            var head=new DockPanel();
            var amount=Label(Size(row.Bytes),row.Kind=="Safe"?"#67E6C3":"#FFCA76",16);
            amount.FontWeight=FontWeights.SemiBold;DockPanel.SetDock(amount,Dock.Right);head.Children.Add(amount);
            if(plan!=null)
            {
                var cb=new CheckBox{Content=heading,IsChecked=selected.Contains(plan),FontSize=14,FontWeight=FontWeights.SemiBold};
                cb.Checked+=(_,_)=>{if(!selected.Contains(plan))selected.Add(plan);if(!all.Contains(plan))all.Add(plan);Update();};
                cb.Unchecked+=(_,_)=>{selected.Remove(plan);if(apps)all.Remove(plan);Update();};
                head.Children.Add(cb);
            }
            else head.Children.Add(Label(heading+"   ·   Paused","#FFCA76",14));
            stack.Children.Add(head);stack.Children.Add(Label(row.Note,"#C3D0E2",12));
            if(plan!=null)stack.Children.Add(Label(Safety.IsWhatsApp(plan)?Path.Combine(plan.Root,plan.Category):Safety.RuleFor(plan)!=null?plan.Root:row.Path,"#94ABCA",11));
            ContentList.Children.Add(new Border{Background=BrushOf("#1C2B41"),CornerRadius=new(9),Margin=new(0,0,4,7),Padding=new(12,9,12,9),Child=stack});
        }
        if(apps){Actions.Children.Add(clean);return;}
        ContentList.Children.Add(Label("Review separately  ·  excluded from cleaning","#FFCA76",15));
        var last=store.Read<Dictionary<string,long>>(@"disk:C:\");
        if(last.Count==0)ContentList.Children.Add(Label("Scan C drive to find database logs, virtual disks and system storage.","#A6B7D0"));
        foreach(var pair in last.Where(x=>Maintenance(x.Key)!=null).OrderByDescending(x=>x.Value))
            Row(new Storage(pair.Key,"Last scan",pair.Value,0,DateTime.MinValue,Maintenance(pair.Key)!),null);
        Actions.Children.Add(clean);
        var ask=Btn("Ask Codex via Avyra",AskAgent);ask.IsEnabled=advice.Status=="Connected"&&Directory.Exists(Path.Combine(Safety.Local,"Packages","OpenAI.Codex_2p2nqsd0c76g0"));
        ask.ToolTip="Optional. Requires Avyra and a signed-in Codex installation. Local cleanup always works independently.";
        ToolTipService.SetShowOnDisabled(ask,true);Actions.Children.Add(ask);
        Actions.Children.Add(Btn("SQL logs",()=>ShowPage("SQL logs")));
        Actions.Children.Add(Btn("Scan C drive",()=>{ShowPage("C drive");if(Selected==null)Drive(@"C:\");}));
    }

    // Keep the full approval manifest navigable without rendering megabytes of text at once.
    static DockPanel Manifest(Candidate[] items)
    {
        var panel=new DockPanel();
        var nav=new WrapPanel();
        var paths=new TextBox{Margin=new(0,5,0,12),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
        var groups=new ComboBox{Width=270,Margin=new(0,0,8,4),ItemsSource=items.Select(c=>$"{DisplayCategory(c)}  ·  {c.Files.Length:N0} files").ToArray()};
        int pageIndex=0;
        var label=Label("");
        void DrawPage()
        {
            var group=items[Math.Max(0,groups.SelectedIndex)];
            int pages=(group.Files.Length+99)/100;
            pageIndex=Math.Clamp(pageIndex,0,pages-1);
            label.Text=$"  {pageIndex+1} / {pages}";
            paths.Text=string.Join(Environment.NewLine,group.Files.Skip(pageIndex*100).Take(100).Select(f=>f.Path));paths.ScrollToHome();
        }
        groups.SelectionChanged+=(_,_)=>{pageIndex=0;DrawPage();};
        nav.Children.Add(groups);nav.Children.Add(Btn("‹",()=>{pageIndex--;DrawPage();}));nav.Children.Add(Btn("›",()=>{pageIndex++;DrawPage();}));nav.Children.Add(label);
        groups.SelectedIndex=0;
        DockPanel.SetDock(nav,Dock.Top);panel.Children.Add(nav);panel.Children.Add(paths);
        return panel;
    }
}
