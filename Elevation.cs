using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MiniCleaner;

public partial class Main
{
    // Only roots cross the boundary. The helper never accepts a deletion plan,
    // a confirmation flag or a command from the unelevated application.
    internal record RequestedRoot(string Path,bool Folder);
    record Result(int Removed,bool Approved,string? Error);
    [DllImport("kernel32.dll")]
    internal static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint processId);

    internal static NamedPipeServerStream Channel(string name)
    {
        var acl=new PipeSecurity();
        using var user=WindowsIdentity.GetCurrent();
        acl.AddAccessRule(new PipeAccessRule(user.User!,PipeAccessRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),
            PipeAccessRights.ReadWrite,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,acl);
    }

    async Task<int?> RequestAdministrator(Storage[] selection,string reason,CancellationToken ct)
    {
        string summary=string.Join("\n",selection.Take(6).Select(x=>x.Path));
        if(selection.Length>6)summary+=$"\n… and {selection.Length-6} more";
        if(MessageBox.Show(this,$"{reason}\n\n{summary}\n\nRequest Windows administrator approval to review the entire selection? Folders include all descendants. You will see the full list before permanent deletion.",
            "Administrator approval required",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return null;
#if FIXTURES
        await Task.CompletedTask;
        return null;
#else
        ct.ThrowIfCancellationRequested();
        string nonce=Guid.NewGuid().ToString("N");
        using var pipe=Channel("MiniCleaner-"+nonce);
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory};
        start.ArgumentList.Add("--review-as-admin");start.ArgumentList.Add(nonce);
        Report("Waiting for Windows approval","Only this selection will be sent to the administrator review.");
        Process? helper;
        try{helper=await Task.Run(()=>Process.Start(start),ct);}
        catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223){return null;}
        using var child=helper??throw new IOException("Could not open administrator review.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var connect=pipe.WaitForConnectionAsync(timeout.Token);
        if(await Task.WhenAny(connect,child.WaitForExitAsync(timeout.Token))!=connect)
            throw new IOException("Administrator review could not start.");
        await connect;
        if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var id)||id!=child.Id)
            throw new IOException("Unexpected review process. No selection sent.");
        var roots=selection.Select(s=>new RequestedRoot(s.Path,Folder(s))).ToArray();
        using var writer=new StreamWriter(pipe,leaveOpen:true){AutoFlush=true};
        using var reader=new StreamReader(pipe,leaveOpen:true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(roots));
        Report("Administrator review","Check the complete list in the administrator window. Cancel there to stop.");
        using var stop=ct.Register(()=>{try{pipe.Dispose();}catch(IOException){}});
        var line=await reader.ReadLineAsync();
        var result=line==null?null:JsonSerializer.Deserialize<Result>(line);
        if(result==null)throw new IOException("Administrator review closed. Rescan to confirm the current contents.");
        if(result.Error!=null)
        {
            store.Log($"Administrator review stopped · {result.Removed:N0} removed · {result.Error}");
            MessageBox.Show(this,$"{result.Error}\n\n{result.Removed:N0} entries removed. Rescan to verify the remaining files.",
                "Administrator review stopped",MessageBoxButton.OK,MessageBoxImage.Warning);
            if(!result.Approved){Status.Text="Review stopped. Nothing deleted.";return null;}
        }
        return result.Approved?result.Removed:null;
#endif
    }

    internal static Storage[] ParseRoots(string json)
    {
        var roots=JsonSerializer.Deserialize<RequestedRoot[]>(json)??[];
        if(roots.Length==0||roots.Any(x=>x==null||string.IsNullOrEmpty(x.Path)||!DrivePolicy.AdminPath(x.Path)))throw new IOException("Invalid review request.");
        return roots.Select(x=>new Storage(x.Path,x.Folder?"Folder":"File",0,0,DateTime.MinValue,"")).ToArray();
    }

#if !FIXTURES
    internal static void AdministratorReview(string nonce)
    {
        if(!DrivePolicy.Elevated||!Guid.TryParseExact(nonce,"N",out _))return;
        using var pipe=new NamedPipeClientStream(".","MiniCleaner-"+nonce,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
        try
        {
            pipe.Connect(10000);
            using var input=new StreamReader(pipe,leaveOpen:true);
            using var output=new StreamWriter(pipe,leaveOpen:true){AutoFlush=true};
            var app=new Application();
            var host=new Window{Title="Mini Cleaner · Administrator",Width=550,Height=235,Background=BrushOf("#101927"),
                WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize};
            var content=new StackPanel{Margin=new(20)};
            var status=Label("Preparing protected folder review…","#E5F4FF",16);
            var bar=new ProgressBar{IsIndeterminate=true,Height=9,Margin=new(0,14,0,14)};
            using var cancel=new CancellationTokenSource();
            var ct=cancel.Token;
            content.Children.Add(status);content.Children.Add(bar);
            content.Children.Add(Btn("Cancel",cancel.Cancel));
            host.Content=content;
            bool finished=false;
            host.Closing+=(_,e)=>{if(!finished){e.Cancel=true;cancel.Cancel();}};
            host.Loaded+=async (_,_)=>{
                int removed=0;bool approved=false;string? failure=null;
                try
                {
                    using var start=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    start.CancelAfter(TimeSpan.FromSeconds(15));
                    var roots=ParseRoots(await input.ReadLineAsync(start.Token)??"");
                    async Task Monitor()
                    {
                        try{await input.ReadLineAsync(ct);}catch(Exception){}
                        if(!finished)cancel.Cancel();
                    }
                    _=Monitor();
                    var plan=await Task.Run(()=>Safety.PrepareElevatedReview(roots,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if(!ConfirmDrive(plan,host,ct))return;
                    approved=true;
                    status.Text="Rechecking approved files…";
                    bar.IsIndeterminate=false;bar.Maximum=plan.Entries.Length;
                    await Task.Run(()=>Safety.DeleteDrive(plan,ct,(_,n)=>{
                        removed=n;
                        if(n==1||n%100==0||n==plan.Entries.Length)
                            host.Dispatcher.InvokeAsync(()=>{bar.Value=n;status.Text=$"Removed {n:N0} of {plan.Entries.Length:N0} entries";});
                    }),ct);
                }
                catch(OperationCanceledException){if(approved)failure="Operation canceled. Completed deletions are permanent.";}
                catch(Exception e){failure=e.Message;}
                finally
                {
                    finished=true;
                    try{await output.WriteLineAsync(JsonSerializer.Serialize(new Result(removed,approved,failure)));}
                    catch(IOException){}
                    cancel.Cancel();host.Close();
                }
            };
            app.Run(host);
        }
        catch(Exception e){MessageBox.Show(e.Message,"Administrator review unavailable");}
    }
#endif
}
