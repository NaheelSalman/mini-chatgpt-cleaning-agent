using System.Security;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.SqlClient;

namespace MiniCleaner;
public partial class Main
{
    SqlProfile? sqlProfile;
    SecureString? sqlSecret;
    List<LogInfo> sqlResults=[];
    string sqlFeedback="Connect to inspect logs. No database changes are made during inspection.";
    static string PreferredLogin()
    {
        try{return File.ReadAllText(Path.Combine(Safety.Local,"MiniChatGPTCleaner","sql-user.txt")).Trim();}
        catch{return "";}
    }
    string serverName=Environment.MachineName,loginName=PreferredLogin();
    string databaseName="";
    bool windowsAuth=PreferredLogin().Length==0,mandatory,trust;
    void ClearSql()
    {
        sqlProfile=null;sqlSecret?.Dispose();sqlSecret=null;
        sqlResults.Clear();
        sqlFeedback="Signed out. Password cleared.";
    }

    Border? connectionFields;
    Button? connectButton;
    void ConnectionForm(UIElementCollection list)
    {
        if(connectionFields!=null&&connectButton!=null)
        {
            list.Add(connectionFields);
            Actions.Children.Add(connectButton);
            return;
        }
        var fields=new Grid();
        fields.ColumnDefinitions.Add(new(){Width=new GridLength(158)});
        fields.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        void Add(string caption,Control input)
        {
            int i=fields.RowDefinitions.Count;
            fields.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var label=Label(caption,"#B6C9DF");
            label.VerticalAlignment=VerticalAlignment.Center;
            input.Margin=new(0,3,0,3);input.MinHeight=30;
            System.Windows.Automation.AutomationProperties.SetName(input,caption);
            Grid.SetRow(label,i);Grid.SetRow(input,i);Grid.SetColumn(input,1);
            fields.Children.Add(label);fields.Children.Add(input);
        }
        var server=new TextBox{Text=serverName,MaxLength=128,ToolTip=@"Local computer name or local computer\instance"};
        var auth=new ComboBox{ItemsSource=new[]{"SQL Server Authentication","Windows Authentication"},SelectedIndex=windowsAuth?1:0,Padding=new(6)};
        var login=new TextBox{Text=loginName,MaxLength=128};
        var password=new PasswordBox{MaxLength=128,Padding=new(6),Background=BrushOf("#202E44"),Foreground=BrushOf("#FFFFFF"),CaretBrush=BrushOf("#FFFFFF"),BorderBrush=BrushOf("#384A64")};
        var database=new TextBox{Text=databaseName.Length==0?"<default>":databaseName,MaxLength=128,ToolTip="Keep <default> for all accessible user databases, or type one database name."};
        var encrypt=new ComboBox{ItemsSource=new[]{"Optional","Mandatory"},SelectedIndex=mandatory?1:0,Padding=new(6)};
        var trustServer=new CheckBox{Content="Trust server certificate",IsChecked=trust,VerticalContentAlignment=VerticalAlignment.Center};
        void UpdateAuth()
        {
            login.IsEnabled=password.IsEnabled=auth.SelectedIndex==0;
            if(!password.IsEnabled)password.Clear();
        }
        auth.SelectionChanged+=(_,_)=>UpdateAuth();UpdateAuth();
        Add("Server name",server);Add("Authentication",auth);Add("User name",login);Add("Password",password);
        Add("Database name",database);Add("Encrypt",encrypt);Add("",trustServer);
        list.Add(connectionFields=new Border{Background=BrushOf("#19283C"),CornerRadius=new(10),Padding=new(13,8,13,8),Child=fields});

        void Connect()
        {
            if(running.ContainsKey("SQL logs")||!CanStart())return;
            serverName=server.Text.Trim();loginName=login.Text.Trim();windowsAuth=auth.SelectedIndex==1;
            mandatory=encrypt.SelectedIndex==1;trust=trustServer.IsChecked==true;
            databaseName=database.Text.Trim();
            if(databaseName=="<default>")databaseName="";
            if(!SqlProfile.Local(serverName)){MessageBox.Show(this,@"Enter the local server name or local server\instance.");return;}
            SqlCredential? credential=null;
            if(!windowsAuth)
            {
                using var secret=password.SecurePassword;
                if(loginName.Length==0||secret.Length==0){MessageBox.Show(this,"Enter your SQL user name and password.");return;}
                sqlSecret=secret.Copy();sqlSecret.MakeReadOnly();
                credential=new SqlCredential(loginName,sqlSecret);
            }
            password.Clear();
            connectionFields=null;connectButton=null;
            sqlProfile=new SqlProfile(serverName,credential,mandatory,trust,databaseName);
            StartSqlScan();
        }
        password.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Connect();}};
        Actions.Children.Add(connectButton=Btn("Connect and scan",Connect,true));
    }
    void SqlPage()
    {
        CleanButton.IsEnabled=false;
        TitleLine.Text=sqlProfile==null?"Connect to SQL Server":"SQL Server  ·  transaction logs";
        Subtitle.Text=sqlProfile==null?"Connection properties   /   Default scans all accessible user databases.":"Busy databases are skipped. Brief locks are possible. SQL maintenance is manual only.";
        var list=ContentList.Children;
        if(sqlProfile==null)
        {
            ConnectionForm(list);
            list.Add(Label(@"Local instances include .\SQLEXPRESS and (localdb)\MSSQLLocalDB. Passwords stay in memory. Optional encryption permits unencrypted traffic after login.","#AEC2DD",12));
        }
        else
        {
            string identity=sqlProfile.Login?.UserId??"Windows";
            list.Add(Label($"{sqlProfile.Server}   ·   {identity}   ·   Encryption {(sqlProfile.Mandatory?"mandatory":"optional")}","#67E6C3"));
            Actions.Children.Add(Btn("Rescan logs",StartSqlScan,true));
            Actions.Children.Add(Btn("Sign out",()=>{ClearSql();Render();}));
        }
        list.Add(new Border{Child=Label(sqlFeedback,"#C9DEF7"),Background=BrushOf("#20314A"),Padding=new(12),Margin=new(0,4,0,10),CornerRadius=new(8)});
        foreach(var row in sqlResults)
        {
            var details=new StackPanel();
            details.Children.Add(Label($"{row.Database}   ·   {row.SizeMB:N0} MiB","#EEF4FF",16));
            details.Children.Add(Label(row.Limited!=null?$"{row.Recovery} · Reuse wait: {row.Reuse}":$"{row.Name}   ·   {row.Recovery}   ·   {row.UsedMB:N0} MiB used   ·   {row.TailMB:N0} MiB inactive at end","#B3C8E6",12));
            if(row.Legacy&&row.Limited==null)details.Children.Add(Label("Legacy mode · idle database only · low-priority locking unavailable","#FFCA76",12));
            if(row.Blocked is string reason)details.Children.Add(Label(reason,"#FFCA76"));
            else
            {
                var controls=new WrapPanel{Margin=new(0,8,0,0)};
                var input=new TextBox{Width=82,Text=row.Suggested.ToString(),MaxLength=10,Margin=new(8,0,8,0),ToolTip="Requested log file size, in MB"};
                controls.Children.Add(Label("Target MB"));
                controls.Children.Add(input);
                controls.Children.Add(Btn("Suggested",()=>input.Text=row.Suggested.ToString()));
                controls.Children.Add(Btn("Maximum shrink",()=>input.Text="1"));
                var review=Btn("Review shrink…",()=>{if(long.TryParse(input.Text,out var n)&&row.ValidTarget(n))ReviewLog(row,n);},true);
                controls.Children.Add(review);details.Children.Add(controls);
                var note=Label("","#FFCA76",12);details.Children.Add(note);
                void Validate()
                {
                    review.IsEnabled=long.TryParse(input.Text,out var n)&&row.ValidTarget(n);
                    note.Text=!review.IsEnabled?$"Enter a target between 1 and {row.SizeMB-1:N0} MB.":
                        n<row.Suggested?"Aggressive target. SQL Server may stop early. Future growth can stall writes.":"SQL Server determines the final size at a virtual log boundary.";
                }
                input.TextChanged+=(_,_)=>Validate();Validate();
            }
            list.Add(new Border{Child=details,Background=BrushOf("#1C2B41"),Padding=new(12),CornerRadius=new(8),Margin=new(0,0,5,7)});
        }
        Actions.Children.Add(Btn("Back to Smart Agent",()=>ShowPage("Smart Agent")));
    }
    void StartSqlScan()=>Run(async ct=>{
        sqlResults.Clear();sqlFeedback="Scan interrupted. Rescan to refresh.";Report("Connecting to SQL Server","Checking access and database activity");
        try
        {
            var result=await Task.Run(()=>SqlLogs.Scan(sqlProfile,ct,Report),ct);
            sqlResults=result.Logs;
            sqlFeedback=$"{sqlResults.Count} accessible user databases inspected · {result.Skipped} unavailable. Check your backups and normal log usage before shrinking.";
            FinishText("SQL inspection complete.");
        }
        catch(Exception ex) when(ex is SqlException or InvalidOperationException)
        {
            ClearSql();sqlFeedback=ExplainSql(ex);FinishText("SQL inspection unavailable.");
        }
    },"SQL logs");
    static string ExplainSql(Exception ex)=>ex switch
    {
        SqlException {Number:4060 or 4064}=>"Cannot open that database. Check the database name and login access.",
        SqlException {Number:18456}=>"SQL Server declined the login. Use an authorized SQL login or Windows account with access to the local instance.",
        SqlException {Number:1222 or -2 or 49516 or 1205}=>"SQL Server was busy or the operation timed out. Rescan before trying again.",
        SqlException {Number:51000 or 51001 or 51002}=>ex.Message,
        SqlException e=>$"SQL Server error {e.Number}. Check local connectivity, permissions and log reuse. Rescan before retrying.",
        _=>"The database or log may have changed. Rescan before retrying."
    };

    void ReviewLog(LogInfo log,long target)
    {
        if(!CanStart(true)||log.Blocked!=null||!sqlResults.Contains(log))return;
        timer.Stop();
        try
        {
            string text=$"{sqlProfile?.Server} • {log.Database}\nTransaction log • {log.Name}\nCurrent {log.SizeMB:N0} MiB   →   Target {target:N0} MB\n\nOnly inactive log space at the end can be returned. A very small target may cause repeated regrowth or delays. Actual savings may be smaller. The recovery model stays unchanged.\n\nProceed only after checking backups and confirming this was unusual growth. {(log.Legacy?"Low priority is unavailable. Use a maintenance window with no other connections.":"Low priority reduces blocking.")} Brief locks and future regrowth are possible. Other connections will never be forcibly closed.\n\nAttempt this one-time shrink?";
            if(MessageBox.Show(this,text,"Confirm SQL log shrink",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Run(async ct=>{
                sqlResults.Clear();
                Report("Rechecking SQL activity","Verifying the log and checking for competing sessions");
                store.Log($"Requested {(log.Legacy?"idle-only":"low-priority")} shrink · {log.Database} · {log.Name} · {log.SizeMB} to {target} MB");
                sqlFeedback="Interrupted. Rescan to verify the current log size.";
                try
                {
                    var after=await Task.Run(()=>SqlLogs.Shrink(log,sqlProfile,ct,target),ct);
                    sqlFeedback=$"{log.Database} · Requested {target:N0} MB · Actual {log.SizeMB:N0} → {after.SizeMB:N0} MiB. "+(after.SizeMB<log.SizeMB?$"Log reduced by {log.SizeMB-after.SizeMB:N0} MiB.":"No reduction. SQL Server retained the space.");
                }
                catch(Exception ex) when(ex is SqlException or InvalidOperationException){sqlFeedback=ExplainSql(ex);}
                finally{store.Log("SQL maintenance · "+sqlFeedback);FinishText(sqlFeedback);}
            },"SQL logs",true);
        }
        finally{timer.Start();}
    }
}
