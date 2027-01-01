using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodexTemp
{
    public sealed class Activation
    {
        public string Start {get;set;}
        public Dictionary<string,long> Lengths {get;set;}
    }

    internal static class Alpha
    {
        internal static string Name(string thread,string turn,bool pending)
        {
            if(!Json.GuidText(thread) || !Json.GuidText(turn)) throw new InvalidDataException("对话或轮次编号错误。");
            return Path.Combine(pending?Places.Staging:Places.Records,thread,turn+(pending?".pending":".json"));
        }
        internal static T Locked<T>(string thread,Func<T> work)
        {
            using(var mutex=new Mutex(false,@"Local\CodexTempAlpha-"+thread.ToLowerInvariant()))
            {
                bool locked=false;
                try
                {
                    try {locked=mutex.WaitOne(TimeSpan.FromSeconds(12));}
                    catch(AbandonedMutexException) {locked=true;}
                    if(!locked) throw new IOException("另一个进程仍在处理这个对话，请稍后刷新。");
                    return work();
                }
                finally {if(locked)mutex.ReleaseMutex();}
            }
        }
        internal static string Register(Session session,Record record)
        {
            string pending=Name(session.Id,record.TurnId,true),final=Name(session.Id,record.TurnId,false);
            bool follow=false;
            string result=Locked(session.Id,delegate
            {
                bool staged=File.Exists(pending),done=File.Exists(final);
                if(staged && done)throw new InvalidDataException("同一轮有冲突的清单，已停止。");
                bool waiting=!done && record.Number==0;
                string name=waiting?pending:final;
                if(staged || done)
                {
                    string path=staged?pending:final;
                    Places.CheckFolders(Path.GetDirectoryName(path));
                    Record prior=Json.Read<Record>(path);
                    prior.Validate(path,staged);
                    if(prior.Schema!=2 || !Places.Compare.Equals(prior.Workspace,session.Directory) ||
                       DateTimeOffset.Parse(prior.Started)!=DateTimeOffset.Parse(record.Started) ||
                       (done && record.Number!=0 && (prior.Number!=record.Number ||
                        DateTimeOffset.Parse(prior.Completed)!=DateTimeOffset.Parse(record.Completed))))
                        throw new InvalidDataException("清单和原轮次不一致，未合并。");
                    int oldCount=prior.Files.Count;
                    var known=prior.Files.ToDictionary(f=>f.Path,Places.Compare);
                    foreach(var f in record.Files)
                    {
                        RecordedFile old;
                        if(known.TryGetValue(f.Path,out old))
                        {
                            if(!old.Identity.Matches(f.Identity))
                                throw new InvalidDataException("同一位置的文件已变动，不覆盖原记录："+f.Path);
                            continue;
                        }
                        known.Add(f.Path,f);prior.Files.Add(f);
                    }
                    if(staged && !waiting)
                    {
                        prior.Number=record.Number;prior.Completed=record.Completed;
                        prior.Validate(final);Publish(pending,final,prior);
                    }
                    else if(oldCount!=prior.Files.Count)
                    {
                        prior.Validate(name,waiting);Json.Replace(name,prior);
                    }
                    record=prior;
                }
                else
                {
                    record.Validate(name,waiting);
                    Json.WriteNew(name,record);
                    follow=waiting;
                }
                Record check=Json.Read<Record>(name);
                check.Validate(name,waiting);
                if(check.Files.Count!=record.Files.Count)throw new InvalidDataException("清单回读失败。");
                return (waiting?"原请求已暂存，正常完成后归档":"第 "+record.Number+" 轮已归档")+
                    "，合计 "+record.Files.Count+" 个文件。"+name;
            });
            if(follow)StartFollow(session.Id,record.TurnId);
            return result;
        }

        // 禁止继承 PowerShell 管道。否则登记进程退出后，调用者还会等待归档进程关闭输出，
        // 而归档进程正等待这一轮正常结束，两者会互相等待。
        [StructLayout(LayoutKind.Sequential)]
        struct Startup
        {
            public int Size;
            public IntPtr Reserved,Desktop,Title;
            public uint X,Y,Width,Height,Columns,Rows,Fill,Flags;
            public ushort Show,Unused;
            public IntPtr Bytes,Input,Output,Error;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Child
        {
            public IntPtr Process,Thread;
            public uint ProcessId,ThreadId;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool CreateProcess(string exe,StringBuilder args,IntPtr processSecurity,IntPtr threadSecurity,
            bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out Child process);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
        static void StartFollow(string thread,string turn)
        {
            if(!Json.GuidText(thread)||!Json.GuidText(turn))throw new InvalidDataException("轮次标识无效。");
            Launch("settle "+thread+" "+turn);
        }
        internal static void Launch(string command,string id=Platforms.Codex)
        {
            string app=Assembly.GetExecutingAssembly().Location;
            var args=new StringBuilder("\""+app+"\" "+command);
            var start=new Startup { Size=Marshal.SizeOf(typeof(Startup)),Flags=1,Show=0 };
            Child child;
            if(!CreateProcess(app,args,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,Storage.Root(id),ref start,out child))
                throw new Win32Exception(Marshal.GetLastWin32Error(),"已暂存，但完成检查未启动。可在管理器中刷新。");
            CloseHandle(child.Thread);CloseHandle(child.Process);
        }

        // 只把本程序的暂存清单移到正式目录，不移动清单所指向的文件。
        internal static bool Promote(Session session,Turn turn)
        {
            if(turn==null || !turn.Success || turn.Number<1)return false;
            return Locked(session.Id,delegate
            {
                string pending=Name(session.Id,turn.Id,true),final=Name(session.Id,turn.Id,false);
                if(!File.Exists(pending))return File.Exists(final);
                if(File.Exists(final))throw new InvalidDataException("同一轮同时存在正式和暂存清单，已停止。");
                Places.CheckFolders(Path.GetDirectoryName(pending));
                Record r=Json.Read<Record>(pending);r.Validate(pending,true);
                if(!Places.Compare.Equals(r.ThreadId,session.Id) || !Places.Compare.Equals(r.TurnId,turn.Id) ||
                    DateTimeOffset.Parse(r.Started)!=DateTimeOffset.Parse(turn.Started))
                    throw new InvalidDataException("暂存记录与实际开头不一致。");
                r.Number=turn.Number;r.Completed=turn.Completed;
                r.Validate(final);
                Publish(pending,final,r);
                return true;
            });
        }
        internal static void Publish(string pending,string final,Record r)
        {
            Places.MakeStore(Path.GetDirectoryName(final));
            Json.Replace(pending,r);
            var check=Json.Read<Record>(pending);check.Validate(final);
            if(check.Number!=r.Number || check.Files.Count!=r.Files.Count) throw new InvalidDataException("归档回读失败。");
            File.Move(pending,final);
        }
        internal static void WriteDraft(string pending,Record r)
        {
            byte[] body=Json.Utf8.GetBytes(Json.Encode(r));
            if(body.Length>67108864) throw new InvalidDataException("完成记录过大。");
            using(var f=new FileStream(pending,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                FileGuard.RequireSinglePlainFile(f.SafeFileHandle,pending);
                f.Write(body,0,body.Length);f.SetLength(body.Length);f.Flush(true);
            }
        }

        // 启动后只等这一轮，不建立自启动服务。程序退出或重启后由刷新继续核实。
        internal static int Follow(string thread,string turn)
        {
            string pending=Name(thread,turn,true);
            if(!File.Exists(pending))return 0;
            string path=Session.Paths("rollout-*-"+thread+".jsonl").Single();
            var session=Session.Read(path);
            if(!Places.Compare.Equals(session.Id,thread))throw new InvalidDataException("会话不匹配。");
            DateTime deadline=DateTime.UtcNow.AddMinutes(15);
            long previous=-1;
            using(var signal=new AutoResetEvent(false))
            using(var watcher=new FileSystemWatcher(Path.GetDirectoryName(path),Path.GetFileName(path)))
            {
                watcher.NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName;
                watcher.Changed+=delegate{signal.Set();};
                watcher.Renamed+=delegate{signal.Set();};
                watcher.Error+=delegate{signal.Set();};
                watcher.EnableRaisingEvents=true;
                while(File.Exists(pending) && File.Exists(path) && DateTime.UtcNow<deadline)
                {
                    long length=new FileInfo(path).Length;
                    if(length!=previous)
                    {
                        previous=length;
                        var turns=session.Turns();Turn t=turns.Find(turn);
                        if(t==null || t.Rejected || !t.IsUser)return 0;
                        if(t.Success){Promote(session,t);return 0;}
                        if(turns.Last!=t && turns.Last!=null && turns.Last.IsUser)return 0;
                    }
                    // 日志仍被持有时，Windows 可以推迟修改时间及通知；独立核对实际追加长度。
                    if(signal.WaitOne(TimeSpan.FromSeconds(2)))Thread.Sleep(250);
                }
            }
            return 0;
        }
        // 不缓存清单。仅复用同一进程中身份、长度和时间均未变化的完整会话解析结果。
        sealed class CachedTurns
        {
            internal string Version;internal Timeline Turns;
        }
        static readonly Dictionary<string,CachedTurns> timelines=new Dictionary<string,CachedTurns>(Places.Compare);
        static Timeline InspectLog(Session session,bool awaiting,CancellationToken cancel)
        {
            using(var s=Json.OpenShared(session.Source))
            {
                var handle=((FileStream)s.BaseStream).SafeFileHandle;
                var version=FileGuard.LogVersion(handle);
                CachedTurns cached;
                lock(timelines)
                {
                    if(!awaiting && timelines.TryGetValue(session.Source,out cached) && cached.Version==version)
                        return cached.Turns;
                }
                var turns=Timeline.Read(s,session.ThreadSource,cancel);
                if(turns.Last!=null && (turns.Last.Success || turns.Last.Rejected) && version==FileGuard.LogVersion(handle))
                    lock(timelines)timelines[session.Source]=new CachedTurns{Version=version,Turns=turns};
                return turns;
            }
        }
        internal sealed class Observed
        {
            internal Session Session;
            internal Timeline Timeline;
        }
        internal static List<Observed> Inspect(Catalog data,Page page,CancellationToken cancel,Action<string> progress)
        {
            var result=new List<Observed>();
            string activation=Path.Combine(Places.Store,"启用.json");
            if(!File.Exists(activation))throw new InvalidDataException("缺少规范启用时间，请检查记录目录。");
            var active=Json.Read<Activation>(activation);
            DateTimeOffset since=DateTimeOffset.Parse(active.Start,CultureInfo.InvariantCulture);
            string initial=Path.Combine(Places.Store,"启用时会话长度.json");
            var baseline=active.Lengths ?? (File.Exists(initial) ? Json.Read<Dictionary<string,long>>(initial) : new Dictionary<string,long>());
            var staging=new HashSet<string>(Places.Compare);
            if(Directory.Exists(Places.Staging))
            {
                Places.CheckFolders(Places.Staging);
                foreach(var dir in Directory.EnumerateDirectories(Places.Staging))
                {
                    if(!Json.GuidText(Path.GetFileName(dir)) || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                    {data.Warnings.Add("异常暂存目录："+dir);continue;}
                    if(Directory.EnumerateFiles(dir,"*.pending").Any())staging.Add(Path.GetFileName(dir));
                }
            }
            foreach(var log in Session.Paths("rollout-*.jsonl"))
            {
                cancel.ThrowIfCancellationRequested();
                string stem=Path.GetFileNameWithoutExtension(log);
                if(stem.Length<36)continue;
                string id=stem.Substring(stem.Length-36);
                if(!Json.GuidText(id)) continue;
                bool awaiting=staging.Contains(id);
                long oldLength;
                if(!awaiting && (page!=Page.Current ||
                    (baseline.TryGetValue(id,out oldLength) && oldLength==new FileInfo(log).Length &&
                    File.GetLastWriteTimeUtc(log)<since.UtcDateTime && !Directory.Exists(Path.Combine(Places.Records,id))))) continue;
                try
                {
                    var session=Session.Read(log);
                    if(!Places.Compare.Equals(id,session.Id)) throw new InvalidDataException("对话编号不符。");
                    if(session.ThreadSource=="subagent")continue;
                    progress("正在核对用户轮次的完成状态");
                    if(!awaiting)
                    {
                        if(page==Page.Current)result.Add(new Observed{Session=session});
                        continue;
                    }
                    var turns=InspectLog(session,true,cancel);
                    if(awaiting)
                    {
                        staging.Remove(id);
                        string dir=Path.Combine(Places.Staging,id);
                        foreach(var p in Directory.GetFiles(dir,"*.pending"))
                        {
                            cancel.ThrowIfCancellationRequested();
                            var turn=turns.Find(Path.GetFileNameWithoutExtension(p));
                            if(turn!=null && turn.Success)Promote(session,turn);
                            else
                            {
                                data.Unfinished++;
                                var record=Json.Read<Record>(p);record.Validate(p,true);
                                if(page==Page.Legacy)
                                {
                                    bool ended=turn!=null && turn.Rejected;
                                    var group=new Group {Project=record.Project,ThreadKey=record.ThreadId,
                                        Title=record.Title,TurnKey=record.TurnId,Label=ended?"已取消或失败 · 不计轮次":"尚未完成 · 不计轮次",
                                        Detail=record.Workspace,Time=DateTimeOffset.Parse(record.Started)};
                                    foreach(var f in record.Files)
                                    {
                                        if(!data.Known.Add(f.Path))continue;
                                        var row=Entry.Check(f,true);
                                        if(row.Status=="已不存在")continue;
                                        if(!ended){row.CanSelect=false;row.Status="尚未完成";}
                                        group.Add(row);
                                    }
                                    if(group.Files.Count>0)data.Groups.Add(group);
                                }
                            }
                        }
                    }
                    if(page==Page.Current)result.Add(new Observed {Session=session,Timeline=turns});
                }
                catch(Exception e)
                {
                    if(!Catalog.ReadProblem(e))throw;
                    data.Warnings.Add("轮次核对失败 "+id+"   "+e.Message);
                }
            }
            // 先顺序归档有在途清单的对话。其余日志互相独立，可并行读取。
            var parallel=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=4};
            Parallel.ForEach(result.Where(o=>o.Timeline==null).ToArray(),parallel,o=>
            {
                try{o.Timeline=InspectLog(o.Session,false,cancel);}
                catch(Exception e)
                {
                    if(!Catalog.ReadProblem(e))throw;
                    lock(data.Warnings)data.Warnings.Add("轮次核对失败 "+o.Session.Id+"   "+e.Message);
                }
            });
            result.RemoveAll(o=>o.Timeline==null);
            foreach(string id in staging)data.Warnings.Add("未找到暂存清单对应的对话，未归档。"+id);
            return result;
        }
        internal static void Missing(Catalog data,Names names,List<Observed> seen)
        {
            DateTimeOffset since=DateTimeOffset.Parse(Json.Read<Activation>(Path.Combine(Places.Store,"启用.json")).Start,CultureInfo.InvariantCulture);
            var existing=new HashSet<string>(data.Groups.Where(g=>g.Harness==Platforms.Codex).Select(g=>g.ThreadKey+"|"+g.TurnKey),Places.Compare);
            foreach(var observation in seen)
            {
                Session s=observation.Session;
                var covered=data.Groups.Where(g=>g.Harness==Platforms.Codex && Places.Compare.Equals(g.ThreadKey,s.Id)).ToArray();
                foreach(Turn t in observation.Timeline.Complete)
                {
                    if(existing.Contains(s.Id+"|"+t.Id) || data.WaitingTurns.Contains(s.Id+"|"+t.Id))continue;
                    if(covered.Length==0 && DateTimeOffset.Parse(t.Completed)<since)continue;
                    string project;
                    try {project=covered.Length>0 ? covered[0].Project : names.Project(s.Directory);}
                    catch(InvalidDataException) {project=Path.GetFileName(s.Directory)+"（待核实项目）";}
                    var time=DateTimeOffset.Parse(t.Started).ToLocalTime();
                    data.Groups.Add(new Group {Project=project,ThreadKey=s.Id,Title=names.Title(s.Id,"标题待核实 · "+s.Id),
                        TurnKey=t.Id,Number=t.Number,Time=time,Label="第 "+t.Number+" 轮    "+time.ToString("yyyy-MM-dd  HH:mm"),
                        Detail="这一轮正常完成，但没有可核实的临时文件清单。未计入可清理空间。",Unknown=true});
                    data.MissingCount++;
                }
            }
        }
    }
}
