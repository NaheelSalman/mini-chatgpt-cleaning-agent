using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static MiniCleaner.Storage;

namespace MiniCleaner;

public partial class Main
{
    static void StyleReview(Window window)
    {
        window.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/MiniCleaner;component/ReviewTheme.xaml",UriKind.Relative)});
        window.FontFamily=new System.Windows.Media.FontFamily("Segoe UI");
        window.FontSize=14;
        window.UseLayoutRounding=true;
        window.Background=BrushOf("#101927");
        window.Foreground=BrushOf("#EDF4FF");
    }
    static Window ReviewWindow(Window owner,string title,int width,int height,out DockPanel dock)
    {
        var w=new Window{Title=title,Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(width,SystemParameters.WorkArea.Width),Height=Math.Min(height,SystemParameters.WorkArea.Height),
            MinWidth=Math.Min(560,SystemParameters.WorkArea.Width),MinHeight=Math.Min(340,SystemParameters.WorkArea.Height)};
        StyleReview(w);
        w.Content=dock=new DockPanel{Margin=new(24)};
        return w;
    }
    static void Place(DockPanel panel,UIElement child,Dock edge)
    {
        DockPanel.SetDock(child,edge);panel.Children.Add(child);
    }
    static Button DialogButton(string title,Action action)
    {
        var button=Btn(title,action);
        button.Margin=new(8,0,0,0);
        return button;
    }
    static bool ShowReview(Window popup,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var stop=ct.Register(()=>popup.Dispatcher.InvokeAsync(()=>{if(popup.IsVisible)popup.Close();}));
        return popup.ShowDialog()==true;
    }
    static bool Notice(Window owner,string title,string message,string? next=null,CancellationToken ct=default)
    {
        var popup=ReviewWindow(owner,title,620,398,out var dock);
        var heading=Label(title,"#F2F6FF",22);heading.FontWeight=FontWeights.SemiBold;
        Place(dock,heading,Dock.Top);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var back=DialogButton("Back to selection",()=>popup.DialogResult=false);
        back.IsCancel=true;row.Children.Add(back);
        if(next!=null)
        {
            var go=DialogButton(next,()=>popup.DialogResult=true);
            go.Background=BrushOf("#61E3C4");go.Foreground=BrushOf("#0C2627");row.Children.Add(go);
        }
        Place(dock,row,Dock.Bottom);
        dock.Children.Add(new TextBox{Text=message,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
            Margin=new(0,16,0,20),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        return ShowReview(popup,ct);
    }
    static async Task<DrivePlan?> CheckReview(Window owner,Func<DrivePlan> prepare,CancellationToken ct)
    {
        while(true)
        {
            try{return await Task.Run(prepare,ct);}
            catch(BusyEntry e)
            {
                if(!Notice(owner,"File in use",e.Advice+"\n\n"+e.Message+"\n\nNothing was removed. Your selection is saved.","Retry",ct))return null;
            }
        }
    }
    internal static bool ConfirmDrive(DrivePlan plan,Window owner,CancellationToken ct)
    {
        var popup=ReviewWindow(owner,"Review permanent deletion",820,650,out var dock);
        var head=new StackPanel();
        int folders=plan.Entries.Count(x=>x.Folder),files=plan.Entries.Length-folders;
        head.Children.Add(Label(plan.Administrator?"ADMINISTRATOR REVIEW":"MANUAL REVIEW","#6DE6C6",12));
        var title=Label($"Permanently delete {Size(plan.Bytes)}?","#F2F6FF",24);title.FontWeight=FontWeights.SemiBold;
        title.Margin=new(0,4,0,4);head.Children.Add(title);
        head.Children.Add(Label($"{files:N0} {(files==1?"file":"files")}   ·   {folders:N0} {(folders==1?"folder":"folders")}   ·   No Recycle Bin or undo","#FFC188",15));
        Place(dock,head,Dock.Top);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=DialogButton("Cancel",()=>popup.DialogResult=false);cancel.IsCancel=true;
        var proceed=DialogButton("Delete permanently",()=>popup.DialogResult=true);
        proceed.SetResourceReference(Button.BackgroundProperty,"Danger");proceed.IsEnabled=false;
        if(plan.Administrator)
        {
            var label=Label("Type DELETE to confirm","#D7E5F7",14);
            label.VerticalAlignment=VerticalAlignment.Center;label.Margin=new(0,0,12,0);
            var typed=new TextBox{Width=128,Height=44,FontFamily=new System.Windows.Media.FontFamily("Consolas"),FontSize=17,
                TextAlignment=TextAlignment.Center,Margin=new(0,0,12,0),MaxLength=6};
            AutomationProperties.SetLabeledBy(typed,label);
            typed.TextChanged+=(_,_)=>proceed.IsEnabled=typed.Text=="DELETE";
            actions.Children.Add(label);actions.Children.Add(typed);
            popup.ContentRendered+=(_,_)=>typed.Focus();
        }
        else
        {
            var accept=new CheckBox{Content="I understand these files will be lost.",MinHeight=44,Margin=new(0,0,16,0)};
            accept.Checked+=(_,_)=>proceed.IsEnabled=true;
            accept.Unchecked+=(_,_)=>proceed.IsEnabled=false;
            actions.Children.Add(accept);
        }
        actions.Children.Add(cancel);actions.Children.Add(proceed);
        Place(dock,actions,Dock.Bottom);
        var notes=plan.Roots.Select(x=>x.Path+"\n"+DrivePolicy.Describe(x.Path,Folder(x)).Reason);
        var types=plan.Entries.Where(x=>!x.Folder).GroupBy(e=>DrivePolicy.Describe(e.Identity.Path,false).Reason)
            .Select(g=>$"{g.Count():N0} files  ·  {g.Key}");
        var paths=plan.Entries.Select(x=>(x.Folder?"Folder    ":"File        ")+x.Identity.Path);
        var warning=plan.Administrator?"Removing system files may prevent startup or destroy databases.\n\n":"";
        var details=new TextBox{Text=warning+string.Join("\n\n",notes)+"\n\n"+string.Join("\n",types)+"\n\nALL INCLUDED PATHS\n\n"+string.Join("\n",paths),
            Margin=new(0,16,0,20),IsReadOnly=true,VerticalContentAlignment=VerticalAlignment.Top,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        AutomationProperties.SetName(details,"Risks and included paths");
        dock.Children.Add(details);
        return ShowReview(popup,ct);
    }
}
