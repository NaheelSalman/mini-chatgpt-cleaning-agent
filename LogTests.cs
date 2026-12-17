#if FIXTURES
using Microsoft.Data.SqlClient;
namespace MiniCleaner;
static class LogTests
{
    internal static void Run()
    {
        string instance=SqlLogs.Instance.Split('\\').Last();
        void Local(params string[] args)
        {
            var start=new ProcessStartInfo("SqlLocalDB.exe"){UseShellExecute=false,CreateNoWindow=true};
            foreach(string arg in args)start.ArgumentList.Add(arg);
            using var proc=Process.Start(start)!;
            proc.WaitForExit();
            if(proc.ExitCode!=0)throw new Exception("LocalDB fixture failed");
        }
        void Exec(SqlConnection db,string sql)
        {
            using var cmd=new SqlCommand(sql,db);
            cmd.ExecuteNonQuery();
        }
        Local("create",instance);
        try
        {
            Local("start",instance);
            using var master=SqlLogs.Open("master",null,default);
            var path=Safety.Fixture.Replace("'","''");
            Exec(master,$"CREATE DATABASE MiniFixture ON (NAME=N'MiniData',FILENAME=N'{path}\\test.mdf') LOG ON (NAME=N'MiniLog',FILENAME=N'{path}\\test.ldf',SIZE=16MB,FILEGROWTH=16MB)");
            try
            {
                Exec(master,"ALTER DATABASE MiniFixture SET RECOVERY SIMPLE; ALTER DATABASE MiniFixture MODIFY FILE (NAME=MiniLog,SIZE=160MB)");
                using var client=SqlLogs.Open("MiniFixture",null,default);
                Exec(client,"CREATE TABLE dbo.sample(id int); INSERT INTO dbo.sample VALUES(1); CHECKPOINT;");
                var local=new SqlProfile(Environment.MachineName,null,false,false,"MiniFixture");
                var row=SqlLogs.Scan(local,default).Logs.Single();
                if(SqlLogs.Basic(client,default).Blocked==null)throw new Exception("Basic mode allowed shrink");
                using(var observer=SqlLogs.Open("MiniFixture",null,default))
                {
                    if(!SqlLogs.Inspect(observer,default,true).Busy)throw new Exception("Legacy idle session guard failed");
                }
                Console.WriteLine("PASS basic mode and legacy idle connection guard");
                if(row.Database!="MiniFixture")throw new Exception("Database filter failed");
                Console.WriteLine("PASS database name and optional encryption");
                Console.WriteLine(row);
                if(row.Blocked!=null)throw new Exception(row.Blocked);
                Exec(client,"BEGIN TRAN; INSERT INTO dbo.sample VALUES(2)");
                try
                {
                    if(!SqlLogs.Scan(null,default).Logs.Single().Busy)throw new Exception("Missed concurrent transaction");
                    try{SqlLogs.Shrink(row,null,default);throw new Exception("Busy shrink allowed");}
                    catch(InvalidOperationException ex) when(ex.Message.Contains("transaction")){Console.WriteLine("PASS concurrent transaction skips shrink");}
                }
                finally{Exec(client,"ROLLBACK; CHECKPOINT;");}
                var ready=SqlLogs.Scan(null,default).Logs.Single();
                var after=SqlLogs.Shrink(ready,null,default,100);
                Console.WriteLine(after);
                if(after.SizeMB>=ready.SizeMB||after.Recovery!=ready.Recovery)throw new Exception("Shrink failed");
                Exec(client,"IF (SELECT COUNT(*) FROM dbo.sample)<>1 THROW 51003,'Missing data',1;");
                Console.WriteLine("PASS online shrink with existing connection, recovery and rows preserved");
                var legacy=SqlLogs.Inspect(client,default,true);
                client.Close();
                var smaller=SqlLogs.Shrink(legacy,null,default,1);
                if(smaller.SizeMB>=legacy.SizeMB)throw new Exception("Legacy shrink failed");
                Console.WriteLine($"PASS legacy SQL maximum shrink requested 1 MB, reached {smaller.SizeMB} MB");
            }
            finally{Exec(master,"DROP DATABASE MiniFixture");}
        }
        finally{Local("stop",instance);Local("delete",instance);}
    }
}
#endif
