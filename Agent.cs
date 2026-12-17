using System.Windows;
using System.Windows.Controls;
using static MiniCleaner.Storage;

namespace MiniCleaner;
public partial class Main
{
    List<Storage> downloads=[];
    string? response;
    List<Candidate>? widgetSelection;
    List<Candidate>? agentSelection;
    IEnumerable<Storage> AllRows=>downloads.Concat(ai);
    List<Candidate> SafePlans()=>AllRows.Where(r=>r.Kind=="Safe"&&r.Plan!=null).Select(r=>r.Plan!).ToList();

    void CleanNow(object sender,RoutedEventArgs e)
    {
        if(job!=null)return;
        if(widgetSelection!=null){Confirm(widgetSelection);return;}
        if(Panel.Visibility!=Visibility.Visible)Expand(sender,e);
        else ShowPage("Smart Agent");
        Confirm(widgetSelection??[]);
    }

    static string DisplayCategory(Candidate c)=>Safety.IsWhatsApp(c)?"WhatsApp · "+c.Category:c.Category;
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
        var aiBytes=snapshot.Where(r=>r.Plan!=null&&!Safety.IsWhatsApp(r.Plan)&&Safety.RuleFor(r.Plan)==null).Sum(r=>r.Bytes);
        return "You are Mini Cleaner. Use only the numbers below. Do not call tools, inspect files, give commands or change anything. In at most 65 words, rank eligible caches by benefit and explain redownload costs. Manual review items are excluded. No cleanup has happened. Free on C "+Mb(free)+" MiB. "+string.Join(". ",groups)+". WhatsApp eligible WebView cache "+Mb(whatsapp)+" MiB. ChatGPT and Codex eligible cache "+Mb(aiBytes)+" MiB.";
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
            Status.Text=result.Status=="Codex via Avyra"?"Smart Agent review ready.":"Review unavailable. Local checks still apply.";
        });
    }

    void Recommendations()
    {
        var selected=widgetSelection=agentSelection??=SafePlans();
        var clean=Btn("Clean now",()=>Confirm(selected),true);
        void Update()
        {
            long bytes=selected.Sum(c=>c.Bytes);
            TitleLine.Text=Size(bytes)+" selected";
            clean.IsEnabled=selected.Count>0;
            clean.Content="Clean now  ·  "+Size(bytes);
            CleanButton.Content="Clean now  ·  "+Size(bytes);
            CleanButton.IsEnabled=clean.IsEnabled;
        }
        Update();
        Subtitle.Text="Clean now permanently deletes the checked files after confirmation. No Recycle Bin. Optional items start unchecked.";
        if(response!=null)ContentList.Children.Add(new Border{Background=BrushOf("#173C42"),CornerRadius=new(9),Padding=new(12),Margin=new(0,0,4,10),Child=Label(response,"#BFF5EB",14)});
        var recommendations=downloads.Concat(ai.Where(x=>x.Plan!=null)).OrderBy(x=>x.Kind!="Safe").ThenByDescending(x=>x.Bytes).ToList();
        if(recommendations.Count==0)ContentList.Children.Add(Label("No eligible files found. Check AI storage for recent or active caches."));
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
                cb.Checked+=(_,_)=>{if(!selected.Contains(plan))selected.Add(plan);Update();};
                cb.Unchecked+=(_,_)=>{selected.Remove(plan);Update();};
                head.Children.Add(cb);
            }
            else head.Children.Add(Label(heading+"   ·   Paused","#FFCA76",14));
            stack.Children.Add(head);stack.Children.Add(Label(row.Note,"#C3D0E2",12));
            if(plan!=null)stack.Children.Add(Label(Safety.IsWhatsApp(plan)?Path.Combine(plan.Root,plan.Category):Safety.RuleFor(plan)!=null?plan.Root:row.Path,"#94ABCA",11));
            ContentList.Children.Add(new Border{Background=BrushOf("#1C2B41"),CornerRadius=new(9),Margin=new(0,0,4,7),Padding=new(12,9,12,9),Child=stack});
        }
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
        Actions.Children.Add(Btn("Scan C drive",()=>{page="C drive";Drive(@"C:\");}));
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
