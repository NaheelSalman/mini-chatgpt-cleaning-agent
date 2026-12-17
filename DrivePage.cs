using System.Windows;
using System.Windows.Controls;
using static MiniCleaner.Storage;

namespace MiniCleaner;
public partial class Main
{
    readonly Dictionary<string,Storage> marked=new(StringComparer.OrdinalIgnoreCase);
    int drivePage,driveView;
    const int Batch=40;
    bool driveScanned;
    static bool Folder(Storage x)=>x.Kind is "Folder" or "Largest";
    void DrivePage()
    {
        CleanButton.IsEnabled=false;
        TitleLine.Text=diskRoot;TitleLine.TextTrimming=TextTrimming.CharacterEllipsis;TitleLine.ToolTip=diskRoot;
        Subtitle.Text=diskInfo.Length==0?"Scan C: or open a personal folder. Read each warning before selecting anything.":diskInfo;
        if(DrivePolicy.Elevated)Subtitle.Text="ADMINISTRATOR  ·  Manual deletion can remove protected files. "+Subtitle.Text;
        else Subtitle.Text+="  Protected items ask for Windows approval only when you delete.";
        var toolbar=new WrapPanel();
        var locations=new ComboBox{Width=155,Padding=new(5),Margin=new(0,0,7,7)};
        locations.Items.Add("Open a folder…");
        var places=DrivePolicy.Areas.Append(Safety.Home).Append(DrivePolicy.Programs).Where(Directory.Exists).ToArray();
        foreach(var loc in places)locations.Items.Add(loc==Safety.Home?"User profile":loc==DrivePolicy.Programs?"Installed apps":Path.GetFileName(loc));
        locations.SelectedIndex=0;
        locations.SelectionChanged+=(_,_)=>{if(locations.SelectedIndex>0)Drive(places[locations.SelectedIndex-1]);};
        toolbar.Children.Add(locations);
        var direct=disk.Where(x=>x.Kind is "Folder" or "File").ToList();
        if(driveScanned&&DrivePolicy.Selectable(diskRoot,true).CanDelete)
        {
            var current=new Storage(diskRoot,"Folder",direct.Sum(x=>x.Bytes),direct.Sum(x=>x.Count),direct.Select(x=>x.Latest).DefaultIfEmpty(DateTime.MinValue).Max(),"");
            var removeFolder=Btn("Delete this folder…",()=>ReviewDrive([current]));
            removeFolder.Foreground=BrushOf("#FFB6BE");
            toolbar.Children.Add(removeFolder);
        }
        Actions.Children.Add(Btn("Scan C drive",()=>Drive(@"C:\"),true));
        if(disk.Any(x=>x.Kind=="Personal file"))Actions.Children.Add(Btn("Personal files",()=>{driveView=4;drivePage=0;Render();}));
        if(Directory.GetParent(diskRoot) is DirectoryInfo parent)Actions.Children.Add(Btn("Up",()=>Drive(parent.FullName)));
        var delete=Btn("Delete selected",()=>ReviewDrive(marked.Values.ToArray()));
        delete.Background=BrushOf("#AB3643");
        var clear=Btn("Clear",()=>{marked.Clear();Render();});
        void Count()
        {
            delete.IsEnabled=clear.IsEnabled=marked.Count!=0;
            delete.Content=marked.Count==0?"Delete selected":$"Delete {marked.Count}  ·  {Size(marked.Values.Sum(x=>x.Bytes))}";
        }
        Count();
        Actions.Children.Add(delete);Actions.Children.Add(clear);
        ContentList.Children.Add(toolbar);
        if(disk.Count==0)
        {
            ContentList.Children.Add(Label("What can I remove?","#67E6C3",16));
            ContentList.Children.Add(Label("Choose items inside your Downloads, Desktop, Documents, Pictures, Music or Videos folders, or old items in C:\\Temp. Choose Installed apps to review per-user installations. Manual removal may break the app. Deletion bypasses the Recycle Bin.","#C2D3EF"));
            return;
        }
        var tiles=disk.Where(r=>r.Kind is "File" or "Folder"&&r.Bytes>0).Take(16).ToList();
        if(tiles.Count>0)
        {
            Map.Visibility=Visibility.Visible;Map.Height=103;
            Draw(tiles,0,0,Math.Max(240,Width-383),103,0);
        }
        var filter=new ComboBox{ItemsSource=new[]{"Direct contents","Largest folders","Large files ≥ 100 MiB","Selected items","Personal files · top 100"},SelectedIndex=driveView,Width=168,Padding=new(5),Margin=new(0,0,5,7)};
        filter.SelectionChanged+=(_,_)=>{driveView=filter.SelectedIndex;drivePage=0;Render();};
        toolbar.Children.Add(filter);
        var source=driveView switch{
            1=>disk.Where(r=>r.Kind=="Largest"),
            2=>disk.Where(r=>r.Kind=="Large file"),
            3=>marked.Values.AsEnumerable(),
            4=>disk.Where(r=>r.Kind=="Personal file"),
            _=>disk.Where(r=>r.Kind is "File" or "Folder")};
        var all=source.ToList();
        int pages=Math.Max(1,(all.Count+Batch-1)/Batch);
        drivePage=Math.Clamp(drivePage,0,pages-1);
        if(pages>1)
        {
            var prev=Btn("‹",()=>{drivePage--;Render();});prev.IsEnabled=drivePage>0;toolbar.Children.Add(prev);
            toolbar.Children.Add(Label($" {drivePage+1} / {pages}   "));
            var next=Btn("›",()=>{drivePage++;Render();});next.IsEnabled=drivePage+1<pages;toolbar.Children.Add(next);
        }
        if(all.Count==0)ContentList.Children.Add(Label("No items in this view. Choose another view above."));
        foreach(var row in all.Skip(drivePage*Batch).Take(Batch))
        {
            var policy=DrivePolicy.Selectable(row.Path,Folder(row));
            var card=new StackPanel();
            var head=new DockPanel();
            var size=Label(Size(row.Bytes),"#E4EDFC",14);size.FontWeight=FontWeights.SemiBold;
            DockPanel.SetDock(size,Dock.Right);head.Children.Add(size);
            var name=Label(row.Name,"#F1F6FF",14);name.FontWeight=FontWeights.SemiBold;
            var cb=new CheckBox{IsChecked=marked.ContainsKey(row.Path),IsEnabled=policy.CanDelete,Margin=new(0,4,9,0),ToolTip=policy.Reason};
            System.Windows.Automation.AutomationProperties.SetName(cb,"Select "+row.Path);
            cb.Checked+=(_,_)=>{
                if(!policy.CanDelete||marked.Keys.Any(p=>DrivePolicy.Within(row.Path,p)||DrivePolicy.Within(p,row.Path)))
                {
                    cb.IsChecked=false;Status.Text="Choose a folder or its contents, not both.";return;
                }
                marked[row.Path]=row;Count();
            };
            cb.Unchecked+=(_,_)=>{marked.Remove(row.Path);Count();};
            head.Children.Add(cb);head.Children.Add(name);card.Children.Add(head);
            string change=diskBefore.TryGetValue(row.Path,out long was)&&was!=row.Bytes?"  ·  "+(was<row.Bytes?"+":"")+Size(row.Bytes-was):"";
            card.Children.Add(Label($"{row.Path}  ·  {row.Count:N0} {(row.Count==1?"file":"files")}{change}","#A8BEDB",12));
            card.Children.Add(Label((policy.CanDelete?"Data loss risk  ·  ":"Protected  ·  ")+policy.Reason,policy.CanDelete?"#FFCB86":"#B9B8F6",12));
            var buttons=new WrapPanel{Margin=new(0,6,0,0)};
            if(Folder(row))buttons.Children.Add(Btn("Open folder",()=>Drive(row.Path)));
            if(policy.CanDelete)
            {
                var single=Btn("Delete…",()=>ReviewDrive([row]));single.Foreground=BrushOf("#FFB6BE");
                buttons.Children.Add(single);
            }
            if(row.Path.EndsWith(".ldf",StringComparison.OrdinalIgnoreCase))buttons.Children.Add(Btn("SQL logs",()=>ShowPage("SQL logs")));
            card.Children.Add(buttons);
            ContentList.Children.Add(new Border{Child=card,Padding=new(12,10,12,8),CornerRadius=new(9),Margin=new(0,0,5,7),Background=BrushOf("#1B293E")});
        }
    }
    static bool ConfirmDrive(DrivePlan plan,Window owner,CancellationToken ct)
    {
        var popup=new Window{Owner=owner,Title="Review permanent deletion",Width=Math.Min(760,SystemParameters.WorkArea.Width),Height=Math.Min(610,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=BrushOf("#101927"),Foreground=System.Windows.Media.Brushes.White};
        var dock=new DockPanel{Margin=new(20)};
        var warning=plan.Administrator?"ADMINISTRATOR · System and application files can be removed. This can prevent startup or destroy databases.\n":"";
        var header=Label(warning+$"Permanently remove {plan.Entries.Count(x=>!x.Folder):N0} files and {plan.Entries.Count(x=>x.Folder):N0} folders ({Size(plan.Bytes)})?\nThis bypasses the Recycle Bin. There is no undo.","#FFBC85",16);
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var actions=new WrapPanel{Margin=new(0,10,0,0)};
        var cancel=Btn("Cancel",()=>popup.DialogResult=false);cancel.IsCancel=true;cancel.IsDefault=true;
        var proceed=Btn("Delete permanently",()=>popup.DialogResult=true);proceed.Background=BrushOf("#AE3544");proceed.IsEnabled=false;
        var acknowledge=new CheckBox{Content=plan.Roots.Any(x=>DrivePolicy.Installed(x.Path))?"I understand the app may stop working.":plan.Roots.Any(x=>DrivePolicy.IsGemini(x.Path))?"I accept Gemini history and settings loss.":"I understand these files will be lost.",Margin=new(0,7,16,0)};
        if(plan.Administrator)
        {
            var typed=new TextBox{Width=110,Margin=new(8,0,16,0),MaxLength=6};
            typed.TextChanged+=(_,_)=>proceed.IsEnabled=typed.Text=="DELETE";
            actions.Children.Add(Label("Type DELETE to confirm","#FFBC85",14));
            actions.Children.Add(typed);
        }
        else
        {
            acknowledge.Checked+=(_,_)=>proceed.IsEnabled=true;
            acknowledge.Unchecked+=(_,_)=>proceed.IsEnabled=false;
            actions.Children.Add(acknowledge);
        }
        actions.Children.Add(cancel);actions.Children.Add(proceed);
        DockPanel.SetDock(actions,Dock.Bottom);dock.Children.Add(actions);
        var notes=plan.Roots.Select(x=>x.Path+"\n"+DrivePolicy.Review(x.Path,Folder(x)).Reason);
        var types=plan.Entries.Where(x=>!x.Folder).GroupBy(e=>DrivePolicy.Review(e.Identity.Path,false).Reason)
            .Select(g=>$"{g.Count():N0} files  ·  {g.Key}");
        var paths=plan.Entries.Select(x=>(x.Folder?"Folder  ":"File  ")+x.Identity.Path);
        dock.Children.Add(new TextBox{Text=string.Join("\n\n",notes)+"\n\n"+string.Join("\n",types)+"\n\nALL INCLUDED PATHS\n"+string.Join("\n",paths),
            Margin=new(0,13,0,0),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        popup.Content=dock;
        using var cancelDialog=ct.Register(()=>popup.Dispatcher.InvokeAsync(()=>{if(popup.IsVisible)popup.Close();}));
        return popup.ShowDialog()==true;
    }
    void ReviewDrive(Storage[] selection)
    {
        if(selection.Length==0||job!=null)return;
        Run(async ct=>{
            int removed=0;
            bool approved=false,usedApproval=false;
            long free=new DriveInfo("C").AvailableFreeSpace;
            try
            {
                Report("Checking the selection","Inspecting contents, links and protected files");
                var plan=await Task.Run(()=>Safety.PrepareDrive(selection,ct,(path,n)=>Report("Checking the selection",$"{n:N0} entries · {path}")),ct);
                ct.ThrowIfCancellationRequested();
                if(!ConfirmDrive(plan,this,ct)){Status.Text="Canceled. No files were removed.";return;}
                approved=true;
                Report("Rechecking approved paths","Checking for changes and locked files");
                var throttle=Stopwatch.StartNew();
                await Task.Run(()=>Safety.DeleteDrive(plan,ct,(path,n)=>{
                    removed=n;
                    if(n==1||n==plan.Entries.Length||throttle.ElapsedMilliseconds>=160)
                    {Report("Permanently deleting",$"{n:N0} of {plan.Entries.Length:N0} · {path}",n,plan.Entries.Length);throttle.Restart();}
                }),ct);
                Status.Text=$"{removed:N0} entries removed. C: free space change {Size(new DriveInfo("C").AvailableFreeSpace-free)}.";
                Notify("C drive",Status.Text);
            }
            catch(UnauthorizedAccessException ex) when(!DrivePolicy.Elevated&&removed==0)
            {
                approved=false;
                ct.ThrowIfCancellationRequested();
                var outcome=await RequestAdministrator(selection,ex.Message,ct);
                if(outcome==null){Status.Text="Administrator review stopped. Nothing deleted.";return;}
                approved=true;
                usedApproval=true;removed=outcome.Value;
                Status.Text=$"{removed:N0} entries removed with approval. Free space change {Size(new DriveInfo("C").AvailableFreeSpace-free)}.";
                Notify("C drive",Status.Text);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                Status.Text=$"Stopped · {removed:N0} removed. Review the selection.";
                MessageBox.Show(this,e.Message+$"\n\n{removed:N0} entries already removed. Rescan before trying again.","Deletion stopped",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally
            {
                if(approved)
                {
                    store.Log($"{(DrivePolicy.Elevated||usedApproval?"Administrator":"Manual")} drive removal · {removed:N0} entries removed · requested "+string.Join(" | ",selection.Select(s=>s.Path)));
                    driveScanned=false;disk.Clear();marked.Clear();duplicates.Clear();dupeInfo="";
                    diskInfo="Results cleared after the removal attempt. Scan again for current sizes.";
                }
            }
        });
    }
}
