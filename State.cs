using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Net.Http;
using System.Text;
namespace MiniCleaner;

class Options
{
    public double Left {get;set;}=-1;
    public double Top {get;set;}=-1;
    public bool Pin {get;set;}
    public int Days {get;set;}=30;
    public bool Weekly {get;set;}
    public string[] Excluded {get;set;}=[];
    public DateTime Next {get;set;}
    public string Project {get;set;}="";
    public int Port {get;set;}=37631;
}
sealed class Store : IDisposable
{
    readonly SqliteConnection db;
    public Store(string folder)
    {
        Directory.CreateDirectory(folder);
        db=new(new SqliteConnectionStringBuilder{DataSource=Path.Combine(folder,"cleaner.db"),Pooling=false}.ToString());
        db.Open();
        Run("CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY,v TEXT);CREATE TABLE IF NOT EXISTS history(id INTEGER PRIMARY KEY, line TEXT);");
    }
    SqliteCommand Command(string sql,string k="",string v="")
    {
        var cmd=db.CreateCommand();cmd.CommandText=sql;
        cmd.Parameters.AddWithValue("$k",k);cmd.Parameters.AddWithValue("$v",v);
        return cmd;
    }
    void Run(string sql,string k="",string v=""){lock(db){using var cmd=Command(sql,k,v);cmd.ExecuteNonQuery();}}
    public void Save<T>(string k,T value)=>Run("INSERT OR REPLACE INTO settings VALUES($k,$v)",k,JsonSerializer.Serialize(value));
    public T Read<T>(string k) where T:new()
    {
        lock(db)
        {
            using var cmd=Command("SELECT v FROM settings WHERE k=$k",k);
            return cmd.ExecuteScalar() is string s ? JsonSerializer.Deserialize<T>(s)! : new();
        }
    }
    public void Log(string line)=>Run("INSERT INTO history(line) VALUES($v)","",$"{DateTime.Now:g}    {line}");
    public string History()
    {
        lock(db)return ReadHistory();
    }
    string ReadHistory()
    {
        using var cmd=Command("SELECT line FROM history ORDER BY id DESC LIMIT 1000");
        using var reader=cmd.ExecuteReader();
        var result=new StringBuilder();
        while(reader.Read()) result.AppendLine(reader.GetString(0));
        return result.ToString();
    }
    public void Dispose()=>db.Dispose();
}
record Advice(string Status,bool Busy=false,string Detail="Local rules active")
{
    public static async Task<Advice> Probe(int port,string project,CancellationToken token,string? prompt=null)
    {
        if(port==0) return new("Disabled");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(prompt==null?3:100));
        var ct=timeout.Token;
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false});
        client.MaxResponseContentBufferSize=8*1024*1024;
        client.DefaultRequestHeaders.Add("Accept","application/json, text/event-stream");
        int id=0;
        async Task<JsonElement> Rpc(string method,object args,bool notify=false)
        {
            string json=notify?JsonSerializer.Serialize(new{jsonrpc="2.0",method,@params=args}):JsonSerializer.Serialize(new{jsonrpc="2.0",method,@params=args,id=++id});
            using var body=new StringContent(json,Encoding.UTF8,"application/json");
            using var res=await client.PostAsync($"http://127.0.0.1:{port}/mcp",body,ct);
            res.EnsureSuccessStatusCode();
            if(res.Headers.TryGetValues("Mcp-Session-Id",out var session)&&!client.DefaultRequestHeaders.Contains("Mcp-Session-Id"))
                client.DefaultRequestHeaders.Add("Mcp-Session-Id",session.First());
            if(notify)return default;
            string response=await res.Content.ReadAsStringAsync(ct);
            if(!response.TrimStart().StartsWith('{'))response=response.Split('\n').Last(l=>l.StartsWith("data:"))[5..];
            using var doc=JsonDocument.Parse(response);
            return doc.RootElement.GetProperty("result").Clone();
        }
        try
        {
            var init=await Rpc("initialize",new{protocolVersion="2025-06-18",capabilities=new{},clientInfo=new{name="MiniCleaner",version="1.2"}});
            if(init.GetProperty("serverInfo").GetProperty("name").GetString()!="Avyra.DevAgent.Mcp.Http")return new("Unrecognized");
            await Rpc("notifications/initialized",new{},true);
            string? cursor=null;
            Dictionary<string,JsonElement> tools=[];
            do
            {
                var page=await Rpc("tools/list",cursor==null?new{}:(object)new{cursor});
                foreach(var t in page.GetProperty("tools").EnumerateArray()) tools[t.GetProperty("name").GetString()!]=t;
                cursor=page.TryGetProperty("nextCursor",out var next)?next.GetString():null;
            }while(!string.IsNullOrEmpty(cursor)&&id<30);
            bool bridge=tools.ContainsKey("avyra_catalog_search")&&tools.ContainsKey("avyra_tool_execute");
            int total=tools.Count;
            if(bridge)
            {
                foreach(string q in new[]{"desktop_list_background_processes","cleanup_recommendations"})
                {
                    var found=await Rpc("tools/call",new{name="avyra_catalog_search",arguments=new{query=q,maxResults=3}});
                    using var catalog=JsonDocument.Parse(found.GetProperty("content")[0].GetProperty("text").GetString()!);
                    total=catalog.RootElement.GetProperty("totalRuntimeTools").GetInt32();
                    foreach(var tool in catalog.RootElement.GetProperty("tools").EnumerateArray())
                        if(tool.GetProperty("name").GetString()==q)tools[q]=tool.Clone();
                }
            }
            if(prompt!=null)
            {
                async Task<JsonElement> Execute(string name,object args)
                {
                    var result=bridge
                        ?await Rpc("tools/call",new{name="avyra_tool_execute",arguments=new{toolName=name,payload=args}})
                        :await Rpc("tools/call",new{name,arguments=args});
                    using var json=JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
                    return json.RootElement.Clone();
                }
                if(project.Length==0)
                {
                    var profiles=await Execute("list_projects",new{});
                    var profile=profiles.EnumerateArray().FirstOrDefault(p=>
                        p.GetProperty("Name").GetString()=="Pair Programmer" &&
                        p.GetProperty("EnabledCapabilities").EnumerateArray().Any(c=>c.GetString()=="PowerShellExecute"));
                    if(profile.ValueKind!=JsonValueKind.Object)return new("Setup needed",false,"Set an authorized Avyra project ID in Settings.");
                    project=profile.GetProperty("Id").GetString()!;
                }
                // Only local, fixed template text and nonnegative category totals enter this string.
                // Single-quote for PowerShell. Model output is never run as code.
                string command="'"+prompt.Replace("'","''")+"' | & (Join-Path (Get-AppxPackage OpenAI.Codex).InstallLocation \"app\\resources\\codex.exe\") exec --disable shell_tool --disable unified_exec -c model_reasoning_effort=low --ephemeral --skip-git-repo-check --ignore-user-config --sandbox read-only -C \"$env:LOCALAPPDATA\\MiniChatGPTCleaner\" -";
                var output=await Execute("power_shell_execute",new{projectId=project,command});
                if(!output.TryGetProperty("ExitCode",out var code)||code.GetInt32()!=0)
                    return new("Unavailable",false,"Avyra could not run the review. Check project approval, Codex sign-in and CLI availability. Local cleanup remains available.");
                var answer=output.GetProperty("StandardOutput").GetString()?.Trim()??"";
                if(answer.Length==0)return new("Unavailable",false,"No response from Codex.");
                return new("Codex via Avyra",false,answer[..Math.Min(answer.Length,700)]);
            }
            string info=$"{total} tools discovered. ";
            if(project.Length==0)return new("Connected",false,info+"Set an authorized project ID for process checks.");
            bool busy=false;
            foreach(var name in new[]{"desktop_list_background_processes","cleanup_recommendations"})
            {
                if(!tools.TryGetValue(name,out var t)||!t.TryGetProperty("annotations",out var ann)||!ann.TryGetProperty("readOnlyHint",out var hint)||hint.ValueKind!=JsonValueKind.True)continue;
                var result=bridge
                    ? await Rpc("tools/call",new{name="avyra_tool_execute",arguments=new{toolName=name,payload=new{projectId=project}}})
                    : await Rpc("tools/call",new{name,arguments=new{projectId=project}});
                if(result.TryGetProperty("isError",out var err)&&err.GetBoolean()){info+="Check unavailable. ";continue;}
                foreach(var block in result.GetProperty("content").EnumerateArray())
                {
                    if(!block.TryGetProperty("text",out var val))continue;
                    string s=val.GetString()??"";
                    if(s.Contains("\"error\"",StringComparison.OrdinalIgnoreCase)){info+="Authorization or capability unavailable. ";continue;}
                    if(name=="desktop_list_background_processes")
                    {
                        busy|=Safety.Owner(s);
                        info+=busy?"Owner detected. ":"Local checks still required. ";
                    }
                    else info+="Advisory only: "+s[..Math.Min(s.Length,300)];
                }
            }
            return new("Connected",busy,info);
        }
        catch(Exception) when(!token.IsCancellationRequested){return new("Offline",false,"Avyra unavailable or review timed out. Local rules active.");}
    }
}
