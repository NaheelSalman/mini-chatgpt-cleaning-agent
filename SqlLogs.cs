using System.Data;
using Microsoft.Data.SqlClient;

namespace MiniCleaner;

record LogInfo(string Database,Guid FileGuid,int Id,string Name,long SizeMB,long UsedMB,long TailMB,
               string Recovery,string Reuse,bool Busy,bool Supported,bool Legacy=false,string? Limited=null)
{
#if FIXTURES
    const long Floor=32;
#else
    const long Floor=1024;
#endif
    public long Target=>Math.Max(Floor,Math.Max(UsedMB*2,Math.Max((SizeMB+1)/2,SizeMB-TailMB)));
    public long Suggested=>Target<SizeMB?Target:Math.Max(1,SizeMB/2);
    public bool ValidTarget(long mb)=>mb>=1&&mb<SizeMB&&mb<=int.MaxValue;
    public string? Blocked=>Limited??(!Supported?"Requires a writable standalone user database with one online, growable log and sufficient permissions."
        :Busy?(Legacy?"Legacy SQL requires all other sessions in this database to disconnect first.":"Active request or transaction detected. Try again when idle.")
        :Reuse=="LOG_BACKUP"?"Log backup required. Use the normal database backup process, then rescan."
        :Reuse!="NOTHING"?"SQL Server reports "+Reuse+". Wait for log reuse before retrying."
        :SizeMB<=1||TailMB<=0?"No inactive log tail is currently available.":null);
}

sealed class SqlProfile(string server,SqlCredential? login,bool mandatory,bool trust,string database="")
{
    internal readonly string Server=server;
    internal readonly string Database=database;
    internal readonly SqlCredential? Login=login;
    internal readonly bool Mandatory=mandatory,Trust=trust;

    internal static bool Local(string server)
    {
        var parts=server.Split('\\');
        return parts.Length<=2&&(parts[0].Equals(Environment.MachineName,StringComparison.OrdinalIgnoreCase)
            ||parts[0].Equals("localhost",StringComparison.OrdinalIgnoreCase)||parts[0]=="."||parts[0].Equals("(local)",StringComparison.OrdinalIgnoreCase)||parts.Length==2&&parts[0].Equals("(localdb)",StringComparison.OrdinalIgnoreCase))
            &&(parts.Length==1||System.Text.RegularExpressions.Regex.IsMatch(parts[1],@"\A[a-zA-Z_][a-zA-Z0-9_$]{0,15}\z"));
    }
}
static class SqlLogs
{
#if FIXTURES
    internal static readonly string Instance=@"(localdb)\MiniCleaner_"+Guid.NewGuid().ToString("N");
#else
    internal static readonly string Instance=Environment.MachineName;
#endif
    internal static SqlConnection Open(string database,SqlProfile? profile,CancellationToken ct)
    {
        var credentials=profile?.Login;
#if FIXTURES
        var server=Instance;
#else
        var server=profile?.Server??Instance;
        if(!SqlProfile.Local(server))throw new InvalidOperationException("Only a local SQL instance is supported.");
#endif
        var settings=new SqlConnectionStringBuilder
        {
            DataSource=server,InitialCatalog=database,ApplicationName="Mini Cleaner",IntegratedSecurity=credentials==null,
            Encrypt=profile?.Mandatory==true?SqlConnectionEncryptOption.Mandatory:SqlConnectionEncryptOption.Optional,
            ConnectTimeout=5,ConnectRetryCount=0,TrustServerCertificate=profile?.Trust==true,Pooling=false,Enlist=false
        };
        var connection=credentials==null?new SqlConnection(settings.ConnectionString):new SqlConnection(settings.ConnectionString,credentials);
        try{connection.OpenAsync(ct).GetAwaiter().GetResult();return connection;}
        catch{connection.Dispose();throw;}
    }
    const string Setup="""
        SET NOCOUNT ON;
        SET DEADLOCK_PRIORITY LOW;
        SET LOCK_TIMEOUT 500;
        """;
    static string Guard(bool legacy)=>Setup+"\n"+(legacy?"""
        IF ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER STATE'),0)<>1
            THROW 51001,'Server activity visibility is required to check for other users.',1;
        """:"""
        IF CONVERT(int,SERVERPROPERTY('ProductMajorVersion')) < 16
            THROW 51000,'SQL Server 2022 or later is required for low priority shrink.',1;
        IF ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER STATE'),0)<>1 OR
           ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER PERFORMANCE STATE'),0)<>1
            THROW 51001,'Server activity visibility is required to check for other users.',1;
        """);
    const string Snapshot="""

        DECLARE @db int=DB_ID();
        DECLARE @busy bit=CASE WHEN EXISTS (
            SELECT 1 FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON s.session_id=r.session_id
            WHERE s.is_user_process=1 AND r.session_id<>@@SPID AND (r.database_id=@db OR s.database_id=@db))
          OR EXISTS (SELECT 1 FROM sys.dm_tran_database_transactions dt
              JOIN sys.dm_tran_session_transactions st ON dt.transaction_id=st.transaction_id
              WHERE dt.database_id=@db AND st.session_id<>@@SPID)
          OR EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE database_id=@db AND session_id<>@@SPID AND open_transaction_count>0)
          THEN 1 ELSE 0 END;
        DECLARE @id int,@guid uniqueidentifier,@logical sysname,@mb bigint,@used bigint,@tail bigint,
                @recovery nvarchar(60),@reuse nvarchar(60),@ok bit;
        SELECT TOP(1) @id=f.file_id,@guid=f.file_guid,@logical=f.name,
            @mb=CONVERT(bigint,f.size)/128,@recovery=d.recovery_model_desc,@reuse=d.log_reuse_wait_desc,
            @ok=CASE WHEN d.database_id>4 AND d.state=0 AND d.user_access=0 AND d.is_read_only=0
               AND d.source_database_id IS NULL AND d.replica_id IS NULL AND d.is_published=0 AND d.is_subscribed=0
               AND d.is_merge_published=0 AND d.is_cdc_enabled=0 AND d.is_auto_shrink_on=0
               AND f.file_guid IS NOT NULL AND f.state=0 AND f.growth>0 AND f.max_size<>0
               AND (SELECT COUNT(*) FROM sys.database_files WHERE type=1)=1
               AND (IS_MEMBER('db_owner')=1 OR IS_SRVROLEMEMBER('sysadmin')=1)
               AND NOT EXISTS(SELECT 1 FROM sys.database_mirroring WHERE database_id=@db AND mirroring_guid IS NOT NULL)
               THEN 1 ELSE 0 END
        FROM sys.database_files f CROSS JOIN sys.databases d WHERE f.type=1 AND d.database_id=@db ORDER BY f.size DESC;
        SELECT @used=CEILING(used_log_space_in_bytes/1048576.0) FROM sys.dm_db_log_space_usage;
        SELECT @tail=COALESCE(@mb-CEILING(MAX(vlf_begin_offset/1048576.0+vlf_size_mb)),0)
            FROM sys.dm_db_log_info(@db) WHERE file_id=@id AND vlf_active=1;
        """;
    static string Checks(bool legacy)=>Guard(legacy)+Snapshot+(legacy?"""

        IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE is_user_process=1 AND session_id<>@@SPID AND database_id=@db)
            SET @busy=1;
        """:"");
    static string Read(bool legacy)=>Checks(legacy)+"""

        SELECT @guid,@id,@logical,@mb,@used,@tail,@recovery,@reuse,@busy,@ok;
        """;
    static SqlCommand Command(SqlConnection db,string sql,int seconds=6)
        =>new(sql,db){CommandTimeout=seconds};
    static int Major(SqlConnection db)=>int.Parse(db.ServerVersion.Split('.')[0]);
    internal static LogInfo Basic(SqlConnection db,CancellationToken ct)
    {
        using var cmd=Command(db,Setup+"\n"+"""
            SELECT SUM(CONVERT(bigint,f.size))/128, d.recovery_model_desc,d.log_reuse_wait_desc
            FROM sys.database_files f CROSS JOIN sys.databases d
            WHERE f.type=1 AND d.database_id=DB_ID()
            GROUP BY d.recovery_model_desc,d.log_reuse_wait_desc;
            """);
        using var reader=cmd.ExecuteReaderAsync(ct).GetAwaiter().GetResult();
        if(!reader.Read())throw new InvalidOperationException("Log sizes unavailable.");
        return new(db.Database,Guid.Empty,0,"All log files",reader.GetInt64(0),0,0,reader.GetString(1),reader.GetString(2),
            false,false,Major(db)<16,"Size only. Detailed log metadata or server permissions are unavailable. Shrink disabled.");
    }
    internal static LogInfo Inspect(SqlConnection db,CancellationToken ct,bool forceLegacy=false)
    {
        if(Major(db)<13)return Basic(db,ct);
        bool legacy=forceLegacy||Major(db)<16;
        using var cmd=Command(db,Read(legacy));
        using var result=cmd.ExecuteReaderAsync(ct).GetAwaiter().GetResult();
        if(!result.Read()||Enumerable.Range(0,10).Any(result.IsDBNull))throw new InvalidOperationException("Incomplete log metadata.");
        return new(db.Database,result.GetGuid(0),result.GetInt32(1),result.GetString(2),result.GetInt64(3),result.GetInt64(4),
            Math.Max(0,result.GetInt64(5)),result.GetString(6),result.GetString(7),result.GetBoolean(8),result.GetBoolean(9),legacy);
    }
    public static (List<LogInfo> Logs,int Skipped) Scan(SqlProfile? profile,CancellationToken ct,Action<string,string,long,long>? report=null)
    {
        List<string> names=[];
        using(var db=Open(profile?.Database??"",profile,ct))
        using(var cmd=Command(db,Setup+"\nSELECT name FROM sys.databases WHERE database_id>4 AND state=0 AND source_database_id IS NULL AND HAS_DBACCESS(name)=1 AND user_access=0;"))
        using(var reader=cmd.ExecuteReaderAsync(ct).GetAwaiter().GetResult())
            while(reader.Read())
            {
                string name=reader.GetString(0);
                if(string.IsNullOrEmpty(profile?.Database)||name.Equals(db.Database,StringComparison.OrdinalIgnoreCase))names.Add(name);
            }
        List<LogInfo> rows=[];
        int step=0;
        foreach(var name in names)
        {
            report?.Invoke("Inspecting SQL logs",name,step++,names.Count);
            ct.ThrowIfCancellationRequested();
            try
            {
                using var db=Open(name,profile,ct);
                try{rows.Add(Inspect(db,ct));}
                catch(Exception e) when(e is SqlException or InvalidOperationException){ct.ThrowIfCancellationRequested();rows.Add(Basic(db,ct));}
            }
            catch(Exception ex) when(ex is SqlException or InvalidOperationException){ct.ThrowIfCancellationRequested();}
        }
        return (rows.OrderByDescending(x=>x.SizeMB).ToList(),names.Count-rows.Count);
    }

    public static LogInfo Shrink(LogInfo approved,SqlProfile? profile,CancellationToken ct,long? requestedMB=null)
    {
        if(approved.Blocked!=null)throw new InvalidOperationException(approved.Blocked);
        long target=requestedMB??approved.Suggested;
        if(!approved.ValidTarget(target))throw new ArgumentOutOfRangeException(nameof(requestedMB));
        using var db=Open(approved.Database,profile,ct);
        var current=Inspect(db,ct,approved.Legacy);
        if(current.Blocked!=null)throw new InvalidOperationException(current.Blocked);
        if(current.Legacy!=approved.Legacy||current.FileGuid!=approved.FileGuid||current.SizeMB!=approved.SizeMB||current.Id!=approved.Id||
           !current.ValidTarget(target)||current.Recovery!=approved.Recovery||current.Name!=approved.Name)
            throw new InvalidOperationException("Log changed. Scan again.");
        // DBCC accepts integer literals. Never interpolate database names or file names.
        string sql=Checks(current.Legacy)+"""

            IF @ok<>1 OR @busy<>0 OR @reuse<>N'NOTHING' OR @guid<>@expected OR @id<>@file
               OR @mb<>@original OR @target<1 OR @target>=@mb OR @tail<=0
               OR @ok IS NULL OR @busy IS NULL OR @reuse IS NULL OR @guid IS NULL OR @used IS NULL OR @tail IS NULL
                THROW 51002,'Log changed or database became busy. No shrink attempted.',1;
            """+FormattableString.Invariant($"\nDBCC SHRINKFILE ({current.Id}, {target}) WITH ")+(current.Legacy?"NO_INFOMSGS;":"WAIT_AT_LOW_PRIORITY (ABORT_AFTER_WAIT = SELF), NO_INFOMSGS;");
        using var cmd=Command(db,sql,10);
        cmd.Parameters.Add("@expected",SqlDbType.UniqueIdentifier).Value=approved.FileGuid;
        cmd.Parameters.Add("@file",SqlDbType.Int).Value=approved.Id;
        cmd.Parameters.Add("@original",SqlDbType.BigInt).Value=approved.SizeMB;
        cmd.Parameters.Add("@target",SqlDbType.BigInt).Value=target;
        cmd.ExecuteNonQueryAsync(ct).GetAwaiter().GetResult();
        return Inspect(db,ct,approved.Legacy);
    }
}
