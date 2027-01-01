using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexTemp
{
    public sealed class Producer
    {
        public int Pid {get;set;}
        public long StartedUtc {get;set;}
    }
    // 与用户轮次清单分开保存。先写任务凭据，进程退出后才读取文件，
    // 关机、通知丢失或刷新中断不影响按原目录重新核对。
    public sealed class PendingJob
    {
        public string Id {get;set;}
        public string SourceThread {get;set;}
        public string SourceTurn {get;set;}
        public string SourceStarted {get;set;}
        public Record Root {get;set;}
        public string Folder {get;set;}
        public string FolderId {get;set;}
        public string Purpose {get;set;}
        public List<Producer> Writers {get;set;}
    }

    internal static class Jobs
    {
        static string Queue {get{return Path.Combine(Places.Store,"跟踪");}}
        static string Name(string id)
        {
            if(!Json.GuidText(id))throw new InvalidDataException("跟踪任务编号无效。");
            return Path.Combine(Queue,id+".job");
        }
        static IEnumerable<string> Ids()
        {
            if(Places.Store==null || !Directory.Exists(Queue))yield break;
            Places.CheckFolders(Queue);
            foreach(string path in Directory.EnumerateFiles(Queue,"*.job"))
                yield return Path.GetFileNameWithoutExtension(path);
        }
        static PendingJob Load(string id)
        {
            string path=Name(id);
            Places.CheckFolders(Queue);
            var j=Json.Read<PendingJob>(path);
            DateTimeOffset t;
            if(j==null || j.Id!=id || !Json.GuidText(j.SourceThread) || !Json.GuidText(j.SourceTurn) ||
                !DateTimeOffset.TryParse(j.SourceStarted,out t) || j.Root==null || j.Root.Schema!=2 ||
                j.Writers==null || j.Writers.Any(p=>p==null || p.Pid<=0 || p.StartedUtc<=0) ||
                ((j.Folder!=null)!=(j.Writers.Count!=0)) ||
                (j.Folder!=null && (String.IsNullOrWhiteSpace(j.Purpose) || String.IsNullOrWhiteSpace(j.FolderId) ||
                !Places.IsIntermediateFolder(j.Folder))))
                throw new InvalidDataException("跟踪任务的来源或路径不完整。");
            j.Root.Validate(Alpha.Name(j.Root.ThreadId,j.Root.TurnId,true),true);
            return j;
        }
        internal static IEnumerable<string> WatchingFolders()
        {
            foreach(string id in Ids())
            {
                PendingJob job;
                try{job=Load(id);}
                catch(FileNotFoundException){continue;} // 另一进程刚完成归档
                if(job.Folder!=null)yield return job.Folder;
                else foreach(var f in job.Root.Files)yield return f.Path;
            }
        }
        internal static bool IsWatching(string path)
        {
            return WatchingFolders().Any(folder=>Places.Under(path,folder));
        }
        internal static bool TrackingSource(string thread,string turn)
        {
            foreach(string id in Ids())
            {
                PendingJob job;
                try{job=Load(id);}
                catch(FileNotFoundException){continue;}
                if((Places.Compare.Equals(job.SourceThread,thread) && Places.Compare.Equals(job.SourceTurn,turn)) ||
                   (Places.Compare.Equals(job.Root.ThreadId,thread) && Places.Compare.Equals(job.Root.TurnId,turn)))return true;
            }
            return false;
        }
        static void CheckFolder(PendingJob j)
        {
            if(!String.Equals(j.FolderId,FileGuard.FolderId(j.Folder),StringComparison.Ordinal))
                throw new InvalidDataException("跟踪目录已被替换，不能接收新目录中的文件。");
            if(Directory.GetCreationTimeUtc(j.Folder)<DateTimeOffset.Parse(j.SourceStarted).UtcDateTime)
                throw new InvalidDataException("请使用本轮新建、仅供本任务使用的临时目录。");
        }
        internal static string Start(Session source,Turn slot,Record record,string folder,string purpose,List<int> pids)
        {
            var job=new PendingJob{Id=Guid.NewGuid().ToString("D"),SourceThread=source.Id,SourceTurn=slot.Id,
                SourceStarted=slot.Started,Root=record,Folder=folder,Purpose=purpose,Writers=new List<Producer>()};
            if(folder!=null)
            {
                job.FolderId=FileGuard.FolderId(folder);
                CheckFolder(job);
                foreach(int pid in pids)
                {
                    using(var p=Process.GetProcessById(pid))
                    {
                        var started=p.StartTime.ToUniversalTime();
                        if(p.HasExited || started<DateTimeOffset.Parse(slot.Started).UtcDateTime)
                            throw new InvalidDataException("写入进程必须由本轮启动并仍在运行。");
                        job.Writers.Add(new Producer {Pid=pid,StartedUtc=started.Ticks});
                    }
                }
            }
            record.Validate(Alpha.Name(record.ThreadId,record.TurnId,true),true);
            Alpha.Locked("jobs",delegate
            {
                if(folder!=null && WatchingFolders().Any(x=>Places.Under(x,folder)||Places.Under(folder,x)))
                    throw new InvalidDataException("此目录或其子目录已经在跟踪中。");
                Json.WriteNew(Name(job.Id),job);
                Load(job.Id);
                return true;
            });
            Alpha.Launch("settle-job "+job.Id);
            return (folder==null?"转交任务已暂存，等待原请求和转交任务正常完成。":
                "已跟踪 "+folder+"。写入进程结束后核对整个目录。")+
                "归属 "+record.ThreadId+" / "+record.TurnId+"，任务 "+job.Id;
        }

        // 只等登记的进程实例。进程号若已复用，新的实例与原任务无关。
        static bool Running(PendingJob job,bool wait)
        {
            foreach(var writer in job.Writers)
            {
                Process p;
                try{p=Process.GetProcessById(writer.Pid);}
                catch(ArgumentException){continue;}
                using(p)
                {
                    if(p.HasExited)continue;
                    if(p.StartTime.ToUniversalTime().Ticks!=writer.StartedUtc)continue;
                    if(!wait)return true;
                    p.WaitForExit();
                }
            }
            return false;
        }
        static List<RecordedFile> Collect(PendingJob j,CancellationToken cancel)
        {
            CheckFolder(j);
            var files=new List<RecordedFile>();
            var checks=new FolderChecks();
            var seen=new HashSet<string>(Places.Compare);
            foreach(string path in Recorder.SnapshotTree(j.Folder,Platforms.Codex,true))
            {
                cancel.ThrowIfCancellationRequested();
                if(!Places.Under(path,j.Folder) || !seen.Add(path))throw new InvalidDataException("目录条目冲突："+path);
                var stamp=FileGuard.Inspect(path,true,checks);
                if(DateTime.FromFileTimeUtc(stamp.Created)<DateTimeOffset.Parse(j.SourceStarted).UtcDateTime)
                    throw new InvalidDataException("跟踪目录中含旧文件，需核实："+path);
                files.Add(new RecordedFile {Path=path,Purpose=j.Purpose,Intermediate=true,Identity=stamp,
                    Job=j.Id,SourceThread=j.SourceThread,SourceTurn=j.SourceTurn});
            }
            CheckFolder(j);
            return files;
        }
        // 先核对委派链，再按原用户的真实完成时间及编号合并。中间任务不占新轮次。
        static bool Finish(PendingJob j,CancellationToken cancel,out Session waiting)
        {
            waiting=null;
            var source=Session.ById(j.SourceThread);
            var slot=source.Turns().Find(j.SourceTurn);
            var root=Places.Compare.Equals(j.Root.ThreadId,source.Id)?source:Session.ById(j.Root.ThreadId);
            var turn=Places.Compare.Equals(j.Root.TurnId,j.SourceTurn) && source==root?slot:root.Turns().Find(j.Root.TurnId);
            if(slot==null || turn==null || !Places.Compare.Equals(root.Directory,j.Root.Workspace) ||
               DateTimeOffset.Parse(slot.Started)!=DateTimeOffset.Parse(j.SourceStarted) ||
               DateTimeOffset.Parse(turn.Started)!=DateTimeOffset.Parse(j.Root.Started))
                throw new InvalidDataException("来源轮次或原请求与暂存凭据不符。");
            Owner owner=Ownership.Verify(source,slot,root,turn);
            if(!owner.Ready){waiting=owner.Waiting;return false;}
            if(j.Folder!=null)j.Root.Files=Collect(j,cancel);
            else foreach(var f in j.Root.Files)
            {
                DateTime created=DateTime.FromFileTimeUtc(f.Identity.Created);
                if(created<DateTimeOffset.Parse(slot.Started).UtcDateTime ||
                   created>DateTimeOffset.Parse(slot.Completed).UtcDateTime ||
                   f.SourceThread!=j.SourceThread || f.SourceTurn!=j.SourceTurn)
                    throw new InvalidDataException("文件不属于声明的转交任务："+f.Path);
            }
            j.Root.Number=turn.Number;j.Root.Completed=turn.Completed;
            j.Root.Recorded=DateTimeOffset.Now.ToString("o");
            cancel.ThrowIfCancellationRequested();
            return Alpha.Locked("job-"+j.Id,delegate
            {
                string path=Name(j.Id);
                if(!File.Exists(path))return true;
                Alpha.Register(root,j.Root);
                // 只撤销已入册的内部任务凭据，绝不在这里操作登记对象。
                File.Delete(path);
                return true;
            });
        }
        internal static int Follow(string id)
        {
            if(!File.Exists(Name(id)))return 0;
            PendingJob j=Load(id);
            Running(j,true);
            // 原请求和转交可能相隔数小时。只在尚未完成的那份日志追加后再解析，重启后也能刷新恢复。
            while(File.Exists(Name(id)))
            {
                Session waiting;
                if(Finish(j,CancellationToken.None,out waiting))return 0;
                while(File.Exists(Name(id)) && File.Exists(waiting.Source) &&
                      new FileInfo(waiting.Source).Length==waiting.ObservedLength)Thread.Sleep(2000);
                if(!File.Exists(waiting.Source))return 2;
            }
            return 0;
        }
        internal static void Refresh(Catalog data,CancellationToken cancel)
        {
            foreach(string id in Ids().ToArray())
            {
                cancel.ThrowIfCancellationRequested();
                string message=null,folder=null;
                PendingJob j=null;
                try
                {
                    if(!File.Exists(Name(id)))continue;
                    j=Load(id);
                    folder=j.Folder;
                    Session waiting;
                    if(Running(j,false))
                    {
                        // 仅刷新时统计当前占用，不打开写入中的数据，也不以这次统计代替最终清单。
                        CheckFolder(j);
                        long bytes=0,count=0;
                        foreach(string file in Recorder.SnapshotTree(folder,Platforms.Codex,true))
                        {
                            cancel.ThrowIfCancellationRequested();
                            bytes+=new FileInfo(file).Length;
                            count++;
                        }
                        CheckFolder(j);
                        message="后台写入中，当前 "+count+" 个文件，"+SizeText.Format(bytes)+"。写完再核实。";
                    }
                    else if(!Finish(j,cancel,out waiting))message="正在等待原请求和转交任务正常完成。";
                }
                catch(Exception ex)
                {
                    if(!Catalog.ReadProblem(ex))throw;
                    if(Json.GuidText(id) && !File.Exists(Name(id)))continue;
                    message="未能核实跟踪任务："+ex.Message;
                }
                if(message!=null)
                {
                    if(folder!=null)data.Watching.Add(folder);
                    else if(j!=null)data.Watching.AddRange(j.Root.Files.Select(f=>f.Path));
                    if(j!=null)data.WaitingTurns.Add(j.Root.ThreadId+"|"+j.Root.TurnId);
                    data.Unfinished++;
                    data.Warnings.Add(message+"   "+(j==null?id:j.Root.Title+"  "+j.Root.TurnId)+"  "+folder);
                }
            }
        }
    }
}
