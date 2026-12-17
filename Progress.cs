using System.Windows;
using System.Windows.Threading;

namespace MiniCleaner;
public partial class Main
{
    readonly Stopwatch elapsed=new();
    readonly DispatcherTimer activityClock=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly Queue<string> activity=[];
    string lastStage="";
    void SetupProgress()
    {
        activityClock.Tick+=(_,_)=>TimeLabel.Text=elapsed.Elapsed.ToString(@"hh\:mm\:ss")+" elapsed";
    }
    void StartProgress()
    {
        elapsed.Restart();activity.Clear();lastStage="";TimeLabel.Text="Starting…";
        activityClock.Start();TinyProgress.Visibility=Visibility.Visible;
        Report("Starting","Preparing the task…");
    }
    void StopProgress()
    {
        elapsed.Stop();activityClock.Stop();
        TinyProgress.Visibility=WorkPanel.Visibility=Visibility.Collapsed;
        Scroll.Visibility=Visibility.Visible;
    }
    void Report(string stage,string detail="",long done=0,long total=0)
    {
        if(job==null)return;
        if(!Dispatcher.CheckAccess())
        {
            var owner=job;
            Dispatcher.InvokeAsync(()=>{if(job==owner)Report(stage,detail,done,total);});
            return;
        }
        bool known=total>0;
        double percent=known?Math.Clamp(done*100.0/total,0,100):0;
        WorkBar.IsIndeterminate=TinyProgress.IsIndeterminate=!known;
        WorkBar.Value=TinyProgress.Value=percent;
        Pulse.Visibility=known?Visibility.Visible:Visibility.Collapsed;
        Percent.Text=known?$"{Math.Floor(percent):0}%":"Working…";
        Stage.Text=stage;WorkDetail.Text=detail;
        Status.Text=known?$"{stage}  ·  {Math.Floor(percent):0}%":stage;
        string line=stage==lastStage&&detail.Length>0?detail:stage+(detail.Length>0?"  ·  "+detail:"");
        lastStage=stage;
        activity.Enqueue($"{elapsed.Elapsed:mm\\:ss}  {line}");
        while(activity.Count>120)activity.Dequeue();
        TraceBox.Text=string.Join(Environment.NewLine,activity);
        TraceBox.ScrollToEnd();
    }
    Scanner TrackedScanner(CancellationToken ct)=>new(ct){Detail=Report};
}
