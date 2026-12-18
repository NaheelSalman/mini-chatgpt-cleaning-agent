using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MiniCleaner;
public partial class Main
{
    const string StorageArea="Smart Agent";
    static string Area(string tab)=>tab is "AI storage" or "App caches"?StorageArea:tab;
    sealed class Operation(string area,bool exclusive)
    {
        public readonly string Area=area;
        public readonly bool Exclusive=exclusive;
        public readonly CancellationTokenSource Stop=new();
        public readonly Stopwatch Clock=Stopwatch.StartNew();
        public readonly Queue<string> Lines=[];
        public string Stage="Starting", Detail="Preparing the task…",Result="";
        public double? Percent;
        public int Revision;
    }
    // Only the dispatcher owns this map. Task.Run carries the originating operation
    // across awaits so late progress can never attach to a replacement scan.
    readonly Dictionary<string,Operation> running=[];
    readonly Dictionary<string,string> outcomes=[];
    readonly AsyncLocal<Operation?> origin=new();
    readonly DispatcherTimer activityClock=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(200)};
    Operation? displayed;
    int revision;
    bool Exclusive=>running.Values.Any(o=>o.Exclusive);
    Operation? Selected=>running.GetValueOrDefault(Area(page));
    void SetupProgress()=>activityClock.Tick+=(_,_)=>PaintProgress();
    void FinishText(string text)
    {
        if(origin.Value is {} op)op.Result=text;
        else Status.Text=text;
    }
    void Report(string stage,string detail="",long done=0,long total=0)
    {
        var op=origin.Value;
        if(op==null)return;
        lock(op)
        {
            var line=stage==op.Stage&&detail.Length>0?detail:stage+(detail.Length>0?"  ·  "+detail:"");
            op.Stage=stage;op.Detail=detail;
            op.Percent=total>0?Math.Clamp(done*100.0/total,0,100):null;
            op.Lines.Enqueue($"{op.Clock.Elapsed:mm\\:ss}  {line}");
            while(op.Lines.Count>120)op.Lines.Dequeue();
            op.Revision++;
        }
    }
    void PaintProgress()
    {
        var visible=Panel.Visibility==Visibility.Visible?Selected:null;
        var op=visible??running.GetValueOrDefault(StorageArea)??running.Values.FirstOrDefault();
        TinyProgress.Visibility=op==null?Visibility.Collapsed:Visibility.Visible;
        if(op==null){displayed=null;return;}
        lock(op)
        {
            var percent=op.Percent;
            string label=percent.HasValue?$"{Math.Floor(percent.Value):0}%":"Working…";
            TinyProgress.IsIndeterminate=!percent.HasValue;
            TinyProgress.Value=percent??0;
            string prefix=running.Count>1?$"{running.Count} active · ":"";
            Status.Text=prefix+op.Area+" · "+(op.Stop.IsCancellationRequested?"Stopping…":op.Stage+(percent.HasValue?"  "+label:""));
            Status.ToolTip=Status.Text;
            if(visible==null)return;
            TimeLabel.Text=op.Clock.Elapsed.ToString(@"hh\:mm\:ss")+" elapsed";
            if(displayed==op&&revision==op.Revision)return;
            displayed=op;revision=op.Revision;
            WorkBar.IsIndeterminate=!percent.HasValue;WorkBar.Value=percent??0;
            Pulse.Visibility=percent.HasValue?Visibility.Visible:Visibility.Collapsed;
            Percent.Text=label;Stage.Text=op.Stage;WorkDetail.Text=op.Detail;
            TraceBox.Text=string.Join(Environment.NewLine,op.Lines);
            TraceBox.ScrollToEnd();
        }
    }
    void Cancel(Operation op)
    {
        if(!running.ContainsValue(op)||op.Stop.IsCancellationRequested)return;
        op.Stop.Cancel();
        PaintProgress();
    }
    void UpdateControls()
    {
        var target=Panel.Visibility==Visibility.Visible?Selected:running.GetValueOrDefault(StorageArea)??running.Values.FirstOrDefault();
        ScanButton.Content=target==null?"Scan now":"Cancel "+(target.Area==StorageArea?"scan":target.Area);
        ScanButton.IsEnabled=target!=null||(!Exclusive&&!running.ContainsKey(StorageArea));
        if(running.Count>0)CleanButton.IsEnabled=false;
        foreach(Button tab in Nav.Children)
        {
            if(tab.Tag is not string name)continue;
            bool active=running.ContainsKey(Area(name));
            tab.Content=active?name+"  •":name;
            tab.ToolTip=active?name+" running. Open for progress and cancellation.":outcomes.GetValueOrDefault(Area(name));
        }
        PaintProgress();
    }
    bool CanStart(bool exclusive=false)
    {
        if(closing)return false;
        if(!Exclusive&&(!exclusive||running.Count==0))return true;
        Notice(this,"Wait for active work","Cleanup and log shrink need exclusive access. Finish or cancel the running tasks first.\n\nActive · "+string.Join(", ",running.Keys));
        return false;
    }
    async void Run(Func<CancellationToken,Task> work,string area=StorageArea,bool exclusive=false)
    {
        if(running.ContainsKey(area)||!CanStart(exclusive))return;
        var op=new Operation(area,exclusive);
        running.Add(area,op);
        activityClock.Start();
        try
        {
            if(Area(page)==area)Render();

            UpdateControls();
            origin.Value=op;
            await work(op.Stop.Token);
        }
        catch(OperationCanceledException){op.Result=op.Exclusive?"Stopped. Completed changes are permanent.":"Scan canceled.";}
        catch(Exception ex){op.Result="Stopped · "+ex.Message;}
        finally
        {
            origin.Value=null;
            running.Remove(area);
            op.Stop.Dispose();
            outcomes[area]=op.Result.Length==0?"Finished":op.Result;
            if(running.Count==0)activityClock.Stop();
            if(closing){if(running.Count==0)Close();}
            else
            {
                RefreshDrive();
                // Completing a background tab must not recreate an active form.
                if((Area(page)==area||op.Exclusive&&page=="Duplicates")&&Panel.Visibility==Visibility.Visible)Render();
                else if(Panel.Visibility!=Visibility.Visible)Summary();
                else if(area==StorageArea){Summary();CleanButton.IsEnabled=false;}
                else if(page is "Smart Agent" or "AI storage" or "App caches")
                    CleanButton.IsEnabled=running.Count==0&&widgetSelection?.Count>0;
                if(running.Count==0){Status.Text=area+" · "+outcomes[area];Status.ToolTip=Status.Text;}
                UpdateControls();
            }
        }
    }
    void Quick(object? s,RoutedEventArgs? e)
    {
        var target=Panel.Visibility==Visibility.Visible?Selected:running.GetValueOrDefault(StorageArea)??running.Values.FirstOrDefault();
        if(target!=null){Cancel(target);return;}
        Run(ScanAI);
    }
    Scanner TrackedScanner(CancellationToken ct)=>new(ct){Detail=Report};
}
