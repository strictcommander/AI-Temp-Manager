using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodexTemp
{
    internal enum Page { Current, Legacy, History }
    internal sealed class Entry
    {
        internal string Harness=Platforms.Codex;
        internal string PathName, Purpose, Status, Note;
        internal bool CanSelect, Selected, Legacy, Intermediate;
        internal Stamp Stamp;
        internal long Bytes, Allocated;
        internal string Drive { get { return Path.GetPathRoot(PathName).Substring(0,2).ToUpperInvariant(); } }
        internal string Context;
        internal static string Failure(Exception e)
        {
            if (e is FileNotFoundException || e is DirectoryNotFoundException) return "已不存在";
            if (e is UnauthorizedAccessException) return "访问受限";
            var we=e as Win32Exception;
            if (we!=null)
            {
                if (we.NativeErrorCode==32 || we.NativeErrorCode==33) return "正在使用";
                if (we.NativeErrorCode==2 || we.NativeErrorCode==3) return "已不存在";
                if (we.NativeErrorCode==5) return "访问受限";
            }
            if (e is InvalidDataException) return "已保护";
            if (e is PathTooLongException) return "路径过长";
            return "无法核实";
        }
        internal static Entry Check(RecordedFile file,bool legacy,FolderChecks checks=null)
        {
            return Check(file.Path,file.Purpose,file.Identity,legacy,null,file.Intermediate,checks);
        }
        internal static Entry Check(string path,string purpose,Stamp saved,bool legacy,FileAttributes? enumerated=null,bool intermediate=false,FolderChecks checks=null)
        {
            var row=new Entry {PathName=path,Purpose=purpose,Legacy=legacy,Note=purpose,Intermediate=intermediate};
            try
            {
                var stamp=enumerated.HasValue ? FileGuard.InspectListed(path,enumerated.Value) : FileGuard.Inspect(path,intermediate,checks);
                row.Stamp=stamp; row.Bytes=stamp.Bytes; row.Allocated=stamp.Allocated;
                if (saved!=null && !saved.Matches(stamp))
                {
                    row.Status="已变动";
                    row.Note="登记后文件已修改、替换或占用变化，禁止删除。原用途："+purpose;
                }
                else
                {
                    row.CanSelect=true;
                    row.Status=legacy ? "待核实" : intermediate ? "中间文件" : "可清理";
                }
            }
            catch(Exception e)
            {
                if (!Catalog.FileProblem(e)) throw;
                row.Status=Failure(e);
                row.Note=e.Message+"   "+purpose;
            }
            return row;
        }
    }
    internal sealed class Group
    {
        internal string Harness=Platforms.Codex;
        internal string Project, ThreadKey, Title, TurnKey, Label, Detail, Location;
        internal int Number;
        internal bool Unknown;
        internal DateTimeOffset Time;
        internal List<Entry> Files=new List<Entry>();
        internal Group CopyEmpty()
        {
            var result=(Group)MemberwiseClone();
            result.Files=new List<Entry>();return result;
        }
        internal void Add(Entry file)
        {
            file.Harness=Harness;
            file.Context=Platforms.Get(Harness).Name+"  ›  "+Project+"  ›  "+Title+"  ›  "+Label;
            Files.Add(file);
        }
    }
    internal sealed class Catalog
    {
        internal readonly List<Group> Groups=new List<Group>();
        internal readonly List<string> Warnings=new List<string>();
        internal readonly List<string> Watching=new List<string>();
        internal readonly HashSet<string> WaitingTurns=new HashSet<string>(Places.Compare);
        internal bool IsWatching(string path)
        {
            return Watching.Count!=0 && Watching.Any(folder=>Places.Under(path,folder));
        }
        // 暂存记录、历史排查和其他平台也可能指向正在写入的目录。
        internal void HideWatching()
        {
            if(Watching.Count==0)return;
            foreach(var group in Groups)
                group.Files.RemoveAll(f=>IsWatching(f.PathName));
            Groups.RemoveAll(g=>!g.Unknown && g.Files.Count==0);
        }
        internal readonly HashSet<string> Known=new HashSet<string>(Places.Compare);
        internal readonly Dictionary<string,HashSet<string>> Workspaces=new Dictionary<string,HashSet<string>>();
        internal HashSet<string> Folders(string id)
        {
            HashSet<string> dirs;
            if(!Workspaces.TryGetValue(id,out dirs))Workspaces.Add(id,dirs=new HashSet<string>(Places.Compare));
            return dirs;
        }
        internal readonly HashSet<string> Ids=new HashSet<string>(Places.Compare);
        internal string[] Clients={Platforms.Codex};
        internal bool Combined {get{return Clients.Length>1;}}
        internal bool Includes(string id){return Clients.Contains(id);}
        internal int SkippedDirectories;
        internal int ScannedRoots;
        internal int HiddenRegistered;
        internal int SkippedLinks;
        internal int DuplicateCount;
        internal int RecordCount;
        internal int MissingCount, Unfinished;
        internal IEnumerable<Entry> All { get { return Groups.SelectMany(g=>g.Files); } }
        internal static bool FileProblem(Exception e)
        {
            return e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                e is Win32Exception || e is ArgumentException || e is NotSupportedException ||
                e is System.Security.SecurityException;
        }
        internal static bool ReadProblem(Exception e)
        {
            return FileProblem(e) || e is InvalidOperationException || e is FormatException || e is OverflowException;
        }

        internal static Catalog Load(Page mode,string[] extras,CancellationToken stop,Action<string> progress,params string[] clients)
        {
            var data=new Catalog{Clients=clients.Distinct().ToArray()};
            Storage.RequireCurrent(clients);
            if(clients.Length==0)return data;
            if(mode==Page.History){Audit.Read(data,stop);return data;}
            if(Places.Store!=null)
            {
                if(data.Includes(Platforms.Codex))Jobs.Refresh(data,stop);
                else data.Watching.AddRange(Jobs.WatchingFolders());
            }
            var records=new List<Record>();
            Names names=null;
            List<Alpha.Observed> checkedTurns=null;
            if(data.Includes(Platforms.Codex))
            {
                if(Places.Store!=null)
                {
                    checkedTurns=Alpha.Inspect(data,mode,stop,progress);
                    data.ReadRecords(records,stop,checkedTurns);
                }
                if(Places.Store!=null || mode==Page.Legacy)names=new Names(data.Warnings);
            }
            foreach(string id in data.Clients.Where(s=>s!=Platforms.Codex))
            {
                stop.ThrowIfCancellationRequested();
                if(Storage.Current(id)==null)continue;
                progress("正在核对 "+Platforms.Get(id).Name+" 的记录");
                Bridge.Inspect(id,data,mode,stop);
                foreach(string dir in Bridge.Subdirs(Bridge.Root(id,"记录")))
                foreach(string file in Bridge.FilesIn(dir,"*.json"))
                {
                    stop.ThrowIfCancellationRequested();
                    try
                    {
                        var r=Json.Read<Record>(file);
                        if(r==null || r.Schema!=3 || r.Harness!=id)throw new InvalidDataException("平台标识不一致。");
                        r.Validate(file);records.Add(r);
                    }
                    catch(Exception ex){if(!ReadProblem(ex))throw;data.Warnings.Add(file+"  "+ex.Message);}
                }
            }
            data.Populate(names,records,mode,stop,progress);
            if(mode==Page.Current)
            {
                if(checkedTurns!=null)Alpha.Missing(data,names,checkedTurns);
                data.ShowPending();
            }
            if(mode==Page.Legacy)
            {
                var scanner=new LegacyScan(data,names,stop,progress);
                if(data.Includes(Platforms.Codex))scanner.Visit(new string[0]);
                foreach(string id in data.Clients.Where(c=>c!=Platforms.Codex))
                    scanner.VisitOther(id,data.Folders(id).Concat(records.Where(r=>r.Harness==id).Select(r=>r.Workspace)));
                if(extras.Length>0)
                {
                    if(clients.Length!=1)throw new InvalidDataException("请先选择手动排查目录所属的平台。");
                    scanner.VisitExtra(clients[0],extras);
                }
            }
            data.HideWatching();
            return data;
        }
        internal void ShowPending()
        {
            foreach(var group in Groups)
            {
                if(group.Unknown)
                    Warnings.Add("未核实   "+group.Project+"  ›  "+group.Title+"  ›  "+group.Label+"\n"+group.Detail);
                foreach(var f in group.Files)
                    if(!f.CanSelect && f.Status!="已不存在")
                        Warnings.Add(f.Status+"   "+f.Context+"\n"+f.PathName+"\n"+f.Note);
                group.Files.RemoveAll(f=>!f.CanSelect);
            }
            Groups.RemoveAll(g=>g.Files.Count==0);
        }
        void ReadRecords(List<Record> records,CancellationToken stop,List<Alpha.Observed> observed)
        {
            if (!Directory.Exists(Places.Records))
                throw new DirectoryNotFoundException("固定记录目录不存在："+Places.Records);
            Places.CheckFolders(Places.Records);
            var paths=new List<string>();
            foreach(string folder in Directory.EnumerateDirectories(Places.Records))
            {
                stop.ThrowIfCancellationRequested();
                if (!Json.GuidText(Path.GetFileName(folder)) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
                { Warnings.Add("跳过异常记录目录："+folder);continue; }
                foreach(string file in Directory.EnumerateFiles(folder))
                {
                    if(!file.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                    { Warnings.Add("记录尚未写完或格式不符："+file);continue; }
                    paths.Add(file);
                }
            }
            var list=new Record[paths.Count];
            var parallel=new ParallelOptions{CancellationToken=stop,MaxDegreeOfParallelism=4};
            Parallel.For(0,paths.Count,parallel,i=>
            {
                string file=paths[i];
                try
                {
                    Record r=Json.Read<Record>(file);
                    if(r==null)throw new InvalidDataException("空白记录");
                    r.Validate(file);
                    var source=observed.FirstOrDefault(o=>Places.Compare.Equals(o.Session.Id,r.ThreadId));
                    if(source!=null)
                    {
                        var turn=source.Timeline.Find(r.TurnId);
                        if(turn==null || !turn.Success || turn.Number!=r.Number ||
                            DateTimeOffset.Parse(r.Started)!=DateTimeOffset.Parse(turn.Started) ||
                            DateTimeOffset.Parse(r.Completed)!=DateTimeOffset.Parse(turn.Completed))
                            throw new InvalidDataException("登记内容与对话的实际完成状态不符。");
                    }
                    list[i]=r;
                }
                catch(Exception e)
                {
                    if(!ReadProblem(e))throw;
                    lock(Warnings)Warnings.Add(Path.GetFileName(file)+" 读取失败，已跳过。"+e.Message);
                }
            });
            records.AddRange(list.Where(r=>r!=null));
        }
        void Populate(Names names,List<Record> records,Page mode,CancellationToken stop,Action<string> progress)
        {
            RecordCount=records.Count;
            var completed=new Dictionary<string,LogLine>(Places.Compare);
            if(mode==Page.Current && records.Any(r=>r.Files.Count>0))Audit.Read(this,stop,completed);
            int count=0;
            var verify=new List<Tuple<Group,RecordedFile>>();
            foreach(Record r in records.OrderByDescending(a=>DateTimeOffset.Parse(a.Recorded,CultureInfo.InvariantCulture)))
            {
                var time=DateTimeOffset.Parse(r.Started,CultureInfo.InvariantCulture).ToLocalTime();
                var recorded=DateTimeOffset.Parse(r.Recorded,CultureInfo.InvariantCulture);
                string id=r.Harness??Platforms.Codex;
                var group=new Group {Harness=id,Project=r.Project,ThreadKey=r.ThreadId,Title=id==Platforms.Codex?names.Title(r.ThreadId,r.Title):r.Title,
                    TurnKey=r.TurnId,Number=r.Number,Time=time,Label="第 "+r.Number+" 轮    "+time.ToString("yyyy-MM-dd  HH:mm"), Detail=r.Workspace,Location=r.Workspace};
                foreach(var f in r.Files)
                {
                    stop.ThrowIfCancellationRequested();
                    if((++count%256)==0) progress("正在复查已登记的文件  ·  "+count.ToString("N0"));
                    if(!Known.Add(f.Path) || !Ids.Add(f.Identity.Id))
                    {
                        DuplicateCount++;
                        continue;
                    }
                    if(mode!=Page.Current)continue;
                    if(IsWatching(f.Path))continue;
                    LogLine done;
                    if(completed.TryGetValue(f.Path,out done) && Audit.Handled(f,recorded,done))continue;
                    verify.Add(Tuple.Create(group,f));
                }
                if(mode==Page.Current) Groups.Add(group);
            }
            // 先完成查重再并行核实，最后按原顺序填入界面。
            var checkedFiles=new Entry[verify.Count];
            var checks=new FolderChecks();
            var options=new ParallelOptions{CancellationToken=stop,MaxDegreeOfParallelism=4};
            Parallel.For(0,verify.Count,options,i=>
            {
                var f=verify[i].Item2;
                checkedFiles[i]=Entry.Check(f,false,checks);
            });
            for(int i=0;i<checkedFiles.Length;i++)verify[i].Item1.Add(checkedFiles[i]);
        }
    }

    // 仅在同一个窗口、同一轮读取中复用日常清单。刷新和处理结束均使它失效。
    internal sealed class CurrentViews
    {
        readonly Dictionary<string,Catalog> views=new Dictionary<string,Catalog>();
        internal void Clear(){views.Clear();}
        internal Catalog Get(string[] clients,CancellationToken stop,Action<string> progress)
        {
            var combined=new Catalog{Clients=clients};
            Storage.RequireCurrent(clients);
            foreach(string id in clients)
            {
                stop.ThrowIfCancellationRequested();
                Catalog view;
                if(!views.TryGetValue(id,out view))
                {
                    view=Catalog.Load(Page.Current,new string[0],stop,progress,id);
                    views.Add(id,view);
                }
                combined.RecordCount+=view.RecordCount;
                combined.MissingCount+=view.MissingCount;
                combined.Unfinished+=view.Unfinished;
                combined.DuplicateCount+=view.DuplicateCount;
                combined.Warnings.AddRange(view.Warnings.Select(w=>Platforms.Get(id).Name+"  ·  "+w));
                foreach(var source in view.Groups)
                {
                    var g=source.CopyEmpty();
                    foreach(var f in source.Files)
                    {
                        if(!combined.Known.Add(f.PathName) || !combined.Ids.Add(f.Stamp.Id))
                        {combined.DuplicateCount++;continue;}
                        // 重新创建文件行，切换平台时不把上一次勾选状态带进来。
                        g.Add(new Entry{PathName=f.PathName,Purpose=f.Purpose,Status=f.Status,Note=f.Note,
                            Stamp=f.Stamp,Bytes=f.Bytes,Allocated=f.Allocated,CanSelect=f.CanSelect,Intermediate=f.Intermediate});
                    }
                    if(g.Files.Count!=0)combined.Groups.Add(g);
                }
            }
            // 切换平台时复用文件行，但不能复用上次的后台任务清单。
            if(Places.Store!=null)combined.Watching.AddRange(Jobs.WatchingFolders());
            combined.HideWatching();
            return combined;
        }
    }

    internal sealed class LegacyScan
    {
        readonly Catalog output;
        readonly Names names;
        readonly CancellationToken stop;
        readonly Action<string> progress;
        readonly Dictionary<string,List<Session>> byFolder=new Dictionary<string,List<Session>>(Places.Compare);
        readonly HashSet<string> walked=new HashSet<string>(Places.Compare);
        readonly HashSet<string> idSeen=new HashSet<string>(Places.Compare);
        int files;
        string harness=Platforms.Codex;
        internal LegacyScan(Catalog data,Names map,CancellationToken cancellation,Action<string> report)
        {output=data; names=map; stop=cancellation;progress=report;}
        void Problem(string path,Exception ex)
        {
            output.Warnings.Add(path+"   "+ex.Message);
        }
        static bool HasRepository(string folder)
        {
            string target=Path.Combine(folder,".git");
            return Directory.Exists(target) || File.Exists(target);
        }
        internal static void CheckCustom(string folder)
        {
            folder=Places.Clean(folder.TrimEnd('\\'));
            Places.CheckFolders(folder);
            string problem=Places.Policy(folder,true);
            if (problem!=null || Places.ProtectedRoots.Any(root=>Places.Under(root,folder)) ||
                Places.Under(Places.User,folder) || Places.Under(Places.Home,folder) ||
                Places.Compare.Equals(folder,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) ||
                Places.Compare.Equals(folder,Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) ||
                Places.Compare.Equals(folder,Path.GetTempPath().TrimEnd('\\')) || HasRepository(folder))
                throw new InvalidDataException("请选择具体的临时子目录，不能扫描整盘、用户目录、系统目录或源码仓库。");
        }
        IEnumerable<string> ListDirs(string folder)
        {
            if(!Directory.Exists(folder)) return new string[0];
            try
            {
                Places.CheckFolders(folder);
                return Directory.GetDirectories(folder).Where(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0).ToArray();
            }
            catch(Exception e) { if(!Catalog.FileProblem(e)) throw; Problem(folder,e);return new string[0]; }
        }
        internal void Visit(string[] extras)
        {
            progress("正在匹配旧对话的项目和名称");
            // 只使用明确的工作路径和对话编号对应关系。多个对话共用工作区时不推断归属。
            foreach(var earlier in names.Earlier.Values)
            {
                List<Session> items;
                if(!byFolder.TryGetValue(earlier.folder,out items))byFolder[earlier.folder]=items=new List<Session>();
                items.Add(new Session{Id=earlier.id,Directory=earlier.folder});
            }
            foreach(string path in Session.Paths("rollout-*.jsonl"))
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    var session=Session.Read(path);
                    if(session.ThreadSource=="subagent") continue;
                    List<Session> sessions;
                    if(!byFolder.TryGetValue(session.Directory,out sessions))
                        byFolder[session.Directory]=sessions=new List<Session>();
                    if(!sessions.Any(s=>Places.Compare.Equals(s.Id,session.Id)))sessions.Add(session);
                }
                catch(Exception e) {if(!Catalog.ReadProblem(e)) throw; Problem(path,e);}
            }
            foreach (string day in ListDirs(Places.Home))
            {
                stop.ThrowIfCancellationRequested();
                DateTime d;
                if (!DateTime.TryParseExact(Path.GetFileName(day),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)) continue;
                foreach (string workspace in ListDirs(day))
                {
                    string root=Path.Combine(workspace,"work");
                    if (!Directory.Exists(root)) continue;
                    List<Session> sessions;
                    bool matched=byFolder.TryGetValue(workspace,out sessions) && sessions.Count==1;
                    string key=matched ? sessions[0].Id : workspace;
                    string title=matched ? names.Title(key,d.ToString("yyyy-MM-dd")+"  ·  "+Path.GetFileName(workspace)+"（缺少标题）") :
                        d.ToString("yyyy-MM-dd")+"  ·  "+Path.GetFileName(workspace)+
                        (sessions!=null && sessions.Count>1?"（多个对话共用）":"（未匹配对话）");
                    EarlierThread known;
                    string category=matched && names.Earlier.TryGetValue(key,out known) && !String.IsNullOrWhiteSpace(known.project)
                        ? known.project : "无项目对话";
                    Scan(root,category,key,title,d,"旧工作目录");
                }
            }
            progress("正在排查项目中的临时目录");
            var targets=names.Projects.Select(p=>p.path).Concat(byFolder.Keys).Distinct(Places.Compare);
            foreach (string root in targets)
            {
                stop.ThrowIfCancellationRequested();
                if(Places.Under(root,Places.Home) || !Directory.Exists(root)) continue;
                string project;
                try { project=names.Project(root); }
                catch(InvalidDataException) {project=Path.GetFileName(root)+"（多项目共用）";}
                foreach(string part in new[]{"work","CodexTemp","Codex临时文件","tmp","temp"})
                {
                    string dir=Path.Combine(root,part);
                    if(Directory.Exists(dir)) Scan(dir,project,dir,"未匹配对话 · "+part,DateTimeOffset.MinValue,"项目临时目录，来源待核实");
                }
            }
            var disks=Places.FixedRoots();
            foreach(string dedicated in disks.SelectMany(d=>new[]{Path.Combine(d,"CodexTemp"),Path.Combine(d,"Codex临时文件")}))
                if(Directory.Exists(dedicated))Scan(dedicated,"独立临时目录",dedicated,"未匹配对话 · "+dedicated,DateTimeOffset.MinValue,"独立临时目录，来源待核实");
            foreach(string temp in disks.Select(d=>Path.Combine(d,"Temp")).Concat(new[]{Path.GetTempPath().TrimEnd('\\')}).Distinct(Places.Compare))
            {
                foreach(string dir in ListDirs(temp))
                {
                    string leaf=Path.GetFileName(dir);
                    if(!leaf.StartsWith("codex-",StringComparison.OrdinalIgnoreCase) && !Places.Compare.Equals(leaf,"CodexTemp")) continue;
                    Scan(dir,"系统临时目录",dir,"未匹配对话 · "+leaf,DateTimeOffset.MinValue,"Codex 命名目录，来源待核实");
                }
            }
            VisitExtra(Platforms.Codex,extras);
        }
        internal void VisitOther(string id,IEnumerable<string> workspaces)
        {
            harness=id;
            var client=Platforms.Get(id);
            progress("正在排查 "+client.Name+" 的临时目录");
            var roots=Places.FixedRoots();
            var places=roots.Concat(roots.Select(d=>Path.Combine(d,"Temp"))).Concat(new[]{Path.GetTempPath().TrimEnd('\\')});
            var folders=Platforms.TemporaryFolders(id);
            foreach(string root in places.Distinct(Places.Compare))
            foreach(string part in folders)
            {
                var dir=Path.Combine(root,part);
                if(Directory.Exists(dir))Scan(dir,"独立临时目录",dir,dir,DateTimeOffset.MinValue,"平台专用临时目录，文件来源待核实");
            }
            if(id=="dsh")
            {
                try{workspaces=workspaces.Concat(Dsh.Workspaces(output,stop));}
                catch(Exception ex){if(!Catalog.ReadProblem(ex))throw;output.Warnings.Add("无法读取 DSH 旧工作区。"+ex.Message);}
            }
            foreach(string workspace in workspaces.Distinct(Places.Compare))
            foreach(string part in folders.Concat(new[]{"work","tmp","temp"}))
            {
                stop.ThrowIfCancellationRequested();
                var dir=Path.Combine(workspace,part);
                if(Directory.Exists(dir))Scan(dir,Path.GetFileName(workspace),dir,"未匹配对话 · "+part,DateTimeOffset.MinValue,
                    "工作区可能由多个平台共用，文件来源待核实");
            }
        }
        internal void VisitExtra(string id,string[] extras)
        {
            harness=id;
            foreach(string dir in extras)
            {
                try
                {
                    CheckCustom(dir);
                    Scan(dir,"手动指定的目录",dir,dir,DateTimeOffset.MinValue,"手动排查，来源待核实");
                }
                catch(Exception e){if(!Catalog.FileProblem(e)) throw;Problem(dir,e);}
            }
        }
        void Scan(string root,string project,string thread,string title,DateTimeOffset day,string origin)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                root=Places.Clean(root); Places.CheckFolders(root);
                if (walked.Contains(root)) return;
                output.ScannedRoots++;
                var q=new Stack<string>(); q.Push(root);
                while(q.Count!=0)
                {
                    stop.ThrowIfCancellationRequested();
                    string dir=q.Pop();
                    if(!walked.Add(dir)) continue;
                    if(output.IsWatching(dir) || Places.Policy(dir,true)!=null || HasRepository(dir))
                    {output.SkippedDirectories++; continue;}
                    try
                    {
                        Places.CheckFolders(dir);
                        var group=new Group {Harness=harness,Project=project,ThreadKey=thread,Title=title,TurnKey=dir,Time=day,
                            Label="轮次未记录  ·  "+(dir==root ? Path.GetFileName(root) : dir.Substring(root.Length+1)),Detail=dir,Location=root};
                        var listed=new List<FileInfo>();
                        foreach(var f in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                        {
                            stop.ThrowIfCancellationRequested();
                            if((f.Attributes & FileAttributes.ReparsePoint)!=0)
                            {output.SkippedLinks++;continue;}
                            if((f.Attributes & FileAttributes.Directory)!=0) { q.Push(f.FullName); continue;}
                            if(output.Known.Contains(f.FullName)){output.HiddenRegistered++;continue;}
                            listed.Add((FileInfo)f);
                        }
                        string reason=origin+"。请先核实文件用途，再决定是否清理。";
                        var checkedRows=new Entry[listed.Count];
                        var options=new ParallelOptions { MaxDegreeOfParallelism=6,CancellationToken=stop };
                        Parallel.For(0,listed.Count,options,i=>
                        {
                            var f=listed[i];
                            checkedRows[i]=Entry.Check(f.FullName,reason,null,true,f.Attributes);
                            int count=Interlocked.Increment(ref files);
                            if(count%256==0) progress("正在核对历史文件  ·  "+count.ToString("N0")+" 个");
                        });
                        for(int i=0;i<checkedRows.Length;i++)
                        {
                            var row=checkedRows[i];
                            if(row.Status=="已不存在")continue;
                            if(row.Stamp!=null && (output.Ids.Contains(row.Stamp.Id) || !idSeen.Add(row.Stamp.Id)))
                            {output.HiddenRegistered++; continue;}
                            if(row.Stamp==null) row.Bytes=listed[i].Length;
                            group.Add(row);
                        }
                        if(group.Files.Count!=0) output.Groups.Add(group);
                    }
                    catch(Exception e){if(!Catalog.FileProblem(e))throw;Problem(dir,e);}
                }
            }
            catch(Exception e){if(!Catalog.FileProblem(e))throw;Problem(root,e);}
        }
    }
}
