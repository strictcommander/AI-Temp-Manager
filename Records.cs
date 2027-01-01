using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexTemp
{
    internal static class Json
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false,true);
        internal static JavaScriptSerializer New() { return new JavaScriptSerializer { MaxJsonLength=67108864, RecursionLimit=64 }; }
        internal static string Encode(object data) { return New().Serialize(data); }
        internal static T Read<T>(string path)
        {
            Places.RequirePlain(path);
            if (new FileInfo(path).Length > 67108864) throw new InvalidDataException("记录过大，无法载入。");
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var input=new StreamReader(stream,Utf8,true))return New().Deserialize<T>(input.ReadToEnd());
        }
        internal static void WriteNew(string path, object data)
        {
            Places.MakeStore(Path.GetDirectoryName(path));
            CreateNew(path,data);
        }
        // 调用方持有相应互斥锁。先完整写入同一目录，再原子替换，读者只会读到完整的旧版或新版。
        internal static void Replace(string path,object data)
        {
            Places.CheckFolders(Path.GetDirectoryName(path));
            Storage.WritingRoot(path);
            Places.RequirePlain(path);
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                FileGuard.RequireSinglePlainFile(f.SafeFileHandle,path);
            File.Replace(Draft(path,data),path,null);
        }
        internal static void CreateNew(string path, object data)
        {
            if (File.Exists(path)) throw new IOException("已有记录，禁止覆盖。");
            File.Move(Draft(path,data),path);
        }
        static string Draft(string path,object data)
        {
            // 临时名称不拼接原始文件名，避免多层目录发布时超过 Windows 路径上限。
            string part=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".part");
            byte[] body = Utf8.GetBytes(Encode(data));
            if (body.Length > 67108864) throw new InvalidDataException("记录过大，请分开管理文件。");
            using (var s=new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { s.Write(body,0,body.Length); s.Flush(true); }
            return part;
        }
        internal static StreamReader OpenShared(string path)
        {
            Places.RequirePlain(path);
            return new StreamReader(new FileStream(path,FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,65536,FileOptions.SequentialScan),Utf8,true,65536);
        }
        internal static bool GuidText(string s)
        {
            Guid g; return Guid.TryParseExact(s,"D",out g) && g!=Guid.Empty;
        }
    }
    public sealed class RecordedFile
    {
        public string Path {get;set;}
        public string Purpose {get;set;}
        public Stamp Identity {get;set;}
        public bool Intermediate {get;set;}
        public string SourceThread {get;set;}
        public string SourceTurn {get;set;}
        public string Job {get;set;}
    }
    public sealed class Record
    {
        public int Schema { get;set; }
        public string Harness { get;set; }
        public string Project { get;set; }
        public string Workspace { get;set; }
        public string ThreadId { get;set; }
        public string Title { get;set; }
        public string TurnId { get;set; }
        public int Number { get;set; }
        public string Started { get;set; }
        public string Completed { get;set; }
        public string Recorded { get;set; }
        public List<RecordedFile> Files {get;set;}
        internal void Validate(string path,bool pending=false)
        {
            DateTimeOffset d;
            bool native=Schema==2 && (Harness==null || Harness==Platforms.Codex);
            if ((!native && (Schema!=3 || Harness==Platforms.Codex || String.IsNullOrEmpty(Harness))) ||
                (native && (!Json.GuidText(ThreadId) || !Json.GuidText(TurnId))) ||
                (!pending && (Number<1 || !DateTimeOffset.TryParse(Completed,out d))) ||
                String.IsNullOrWhiteSpace(Title) || String.IsNullOrWhiteSpace(Project) || Files==null ||
                !DateTimeOffset.TryParse(Started,out d) || !DateTimeOffset.TryParse(Recorded,out d) ||
                !Places.Compare.Equals(path,native?Alpha.Name(ThreadId,TurnId,pending):Bridge.Name(Harness,ThreadId,TurnId,pending)))
                throw new InvalidDataException("记录格式或轮次标识不正确。");
            Places.Clean(Workspace);
            ValidateFiles(Files);
        }
        internal static void ValidateFiles(List<RecordedFile> files)
        {
            if(files==null)throw new InvalidDataException("缺少文件清单。");
            foreach (var f in files)
            {
                if (f == null || f.Identity == null || String.IsNullOrWhiteSpace(f.Purpose) ||
                    String.IsNullOrWhiteSpace(f.Identity.Id) || f.Identity.Bytes<0 || f.Identity.Allocated<0 ||
                    f.Identity.Created<=0 || f.Identity.Modified<=0 || f.Identity.Changed<=0)
                    throw new InvalidDataException("文件信息不完整。");
                Places.Clean(f.Path);
                if ((f.SourceThread!=null || f.SourceTurn!=null) &&
                    (!Json.GuidText(f.SourceThread) || !Json.GuidText(f.SourceTurn)) ||
                    f.Job!=null && !Json.GuidText(f.Job))
                    throw new InvalidDataException("任务来源标识不完整。");
            }
        }
    }
    public sealed class ProjectMap { public string path {get;set;} public string label {get;set;} }
    public sealed class IndexLine { public string id{get;set;} public string thread_name{get;set;} }
    public sealed class EarlierThread
    {
        public string id {get;set;}
        public string folder {get;set;}
        public string title {get;set;}
        public string project {get;set;}
    }
    public sealed class Header
    {
        public string type {get;set;}
        public Meta payload {get;set;}
    }
    public sealed class Meta
    {
        public string id {get;set;}
        public string cwd {get;set;}
        public string thread_source {get;set;}
    }
    internal sealed class Session
    {
        internal string Id, Directory, Source, ThreadSource;
        internal long ObservedLength;
        internal Timeline Turns()
        {
            using (var reader=Json.OpenShared(Source))
            {
                ObservedLength=reader.BaseStream.Length;
                return Timeline.Read(reader,ThreadSource,CancellationToken.None);
            }
        }
        internal static Session Read(string path)
        {
            using (var r=Json.OpenShared(path))
            {
                string line=r.ReadLine();
                if (String.IsNullOrWhiteSpace(line)) throw new InvalidDataException("对话元数据尚未写入。");
                Header header=Json.New().Deserialize<Header>(line);
                if (header==null || header.type!="session_meta" || header.payload==null ||
                    !Json.GuidText(header.payload.id) || String.IsNullOrWhiteSpace(header.payload.cwd))
                    throw new InvalidDataException("无法识别本机对话信息。");
                Meta m=header.payload;
                string cwd=m.cwd;
                if (cwd.StartsWith(@"\\?\",StringComparison.Ordinal)) cwd=cwd.Substring(4);
                return new Session {Id=m.id, Directory=Places.Clean(cwd.TrimEnd('\\')),Source=path,ThreadSource=m.thread_source};
            }
        }
        internal static IEnumerable<string> Paths(string pattern)
        {
            foreach(string kind in new[]{"sessions","archived_sessions"})
            {
                string root=Path.Combine(Places.Codex,kind);
                if (!System.IO.Directory.Exists(root)) continue;
                Places.CheckFolders(root);
                var dirs=new Stack<string>(); dirs.Push(root);
                while(dirs.Count>0)
                {
                    string dir=dirs.Pop();
                    foreach(string p in System.IO.Directory.EnumerateFiles(dir,pattern,SearchOption.TopDirectoryOnly))
                        if ((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0) yield return p;
                    foreach(string sub in System.IO.Directory.EnumerateDirectories(dir))
                        if ((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0) dirs.Push(sub);
                }
            }
        }
        internal static Session Current()
        {
            string id=Environment.GetEnvironmentVariable("CODEX_THREAD_ID");
            return ById(id);
        }
        internal static Session ById(string id)
        {
            if(!Json.GuidText(id)) throw new InvalidDataException("需要在当前 Codex 对话中登记。");
            string[] found=Paths("rollout-*-"+id+".jsonl").ToArray();
            if (found.Length!=1) throw new InvalidDataException("当前对话记录不存在或不唯一，已停止登记。");
            var session=Read(found[0]);
            if (!Places.Compare.Equals(session.Id,id)) throw new InvalidDataException("对话编号不一致。");
            return session;
        }
    }

    internal sealed class Names
    {
        internal readonly List<ProjectMap> Projects;
        internal readonly Dictionary<string,string> Titles=new Dictionary<string,string>(Places.Compare);
        internal readonly Dictionary<string,EarlierThread> Earlier=new Dictionary<string,EarlierThread>(Places.Compare);
        internal Names(List<string> warnings)
        {
            Projects=new List<ProjectMap>();
            string map=Places.Store==null?null:Path.Combine(Places.Store,"项目.json");
            if (File.Exists(map))
            {
                Places.CheckFolders(Places.Store);
                var rows=Json.Read<List<ProjectMap>>(map);
                if (rows==null) throw new InvalidDataException("项目映射无效。");
                foreach(var p in rows)
                {
                    if (p==null || String.IsNullOrWhiteSpace(p.label)) throw new InvalidDataException("项目名缺失。");
                    p.path=Places.Clean(p.path.TrimEnd('\\')); Projects.Add(p);
                }
            }
            string earlier=Places.Store==null?null:Path.Combine(Places.Store,"旧对话目录.json");
            if(File.Exists(earlier))
            {
                var all=Json.Read<List<EarlierThread>>(earlier);
                if(all==null)throw new InvalidDataException("旧对话目录索引无效。");
                foreach(var thread in all)
                {
                    if(thread==null || !Json.GuidText(thread.id) || !Places.Under(Places.Clean(thread.folder),Places.Home))
                        throw new InvalidDataException("旧会话目录记录无效。");
                    if(!String.IsNullOrWhiteSpace(thread.title))Titles[thread.id]=thread.title;
                    Earlier.Add(thread.id,thread);
                }
            }
            string index=Path.Combine(Places.Codex,"session_index.jsonl");
            if (!File.Exists(index)) {warnings.Add("没有找到对话名称索引，显示已登记的名称。");return;}
            Places.CheckFolders(Places.Codex);
            var parser=Json.New(); int number=0;
            using(var r=Json.OpenShared(index))
            {
                string line;
                while ((line=r.ReadLine())!=null)
                {
                    number++;
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var row=parser.Deserialize<IndexLine>(line);
                        if (row!=null && Json.GuidText(row.id) && !String.IsNullOrWhiteSpace(row.thread_name))
                            Titles[row.id]=row.thread_name;
                        else warnings.Add("对话名称索引第 "+number+" 行缺少标题。");
                    }
                    catch(ArgumentException) {warnings.Add("对话名称索引第 "+number+" 行格式无效。");}
                }
            }
        }
        internal string Project(string directory)
        {
            if (Places.Under(directory,Places.Home))
            {
                string[] seg=directory.Substring(Places.Home.Length).TrimStart('\\').Split('\\');
                DateTime day;
                if (seg.Length>=2 && DateTime.TryParseExact(seg[0],"yyyy-MM-dd",
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out day)) return "无项目对话";
            }
            var matches=Projects.Where(p=>Places.Under(directory,p.path)).OrderByDescending(p=>p.path.Length).ToList();
            if (matches.Count>0)
            {
                var labels=matches.Where(p=>p.path.Length==matches[0].path.Length).Select(p=>p.label).Distinct().ToArray();
                if (labels.Length==1) return labels[0];
                throw new InvalidDataException("当前目录对应多个项目，请用 --project 写明侧栏项目名。");
            }
            return Path.GetFileName(directory);
        }
        internal string Title(string id,string original)
        {
            string name; return Titles.TryGetValue(id,out name) ? name : original;
        }
    }
    internal static class Recorder
    {
        internal static IEnumerable<string> SnapshotTree(string folder,string harness,bool intermediate)
        {
            folder=Places.Clean(folder.TrimEnd('\\'));
            var names=Platforms.TemporaryFolders(harness).Concat(new[]{"work"}).ToArray();
            if(intermediate) Places.RequireIntermediateFolder(folder);
            else if(!folder.Substring(3).Split('\\').Any(n=>names.Contains(n,Places.Compare)))
                throw new InvalidDataException("批量登记只接受 "+String.Join("、",names)+" 下本轮的独立临时目录。其他位置请使用 --file。");
            Places.CheckFolders(folder);
            var todo=new Stack<string>(); todo.Push(folder);
            while(todo.Count!=0)
            {
                string dir=todo.Pop();
                string error=Places.Policy(dir,true);
                if (error!=null || Directory.Exists(Path.Combine(dir,".git")) || File.Exists(Path.Combine(dir,".git")))
                    throw new InvalidDataException("不能批量登记受保护的目录或仓库。");
                foreach (string f in Directory.EnumerateFileSystemEntries(dir))
                {
                    FileAttributes a=File.GetAttributes(f);
                    if ((a & FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("临时目录内含链接。");
                    if ((a & FileAttributes.Directory)!=0) todo.Push(f);
                    else yield return f;
                }
            }
        }
        internal static string Run(string[] args)
        {
            string purpose=null, project=null, title=null, turn=null, thread=null, harness=Platforms.Codex;
            bool empty=false, indicated=false, intermediate=false;
            string watch=null, watchPurpose=null, ownerThread=null, ownerTurn=null;
            var producers=new List<int>();
            var checks=new FolderChecks();
            var files=new List<RecordedFile>();
            var seen=new HashSet<string>(Places.Compare);
            if (args.Length<2 || args[0]!="record") throw new ArgumentException("只支持 record --empty 或 record --purpose 用途 --file 绝对路径。");
            for (int i=1;i<args.Length;i++)
            {
                string op=args[i];
                if(op=="--empty") {empty=true;continue;}
                if(op=="--intermediate"){intermediate=true;continue;}
                if (++i==args.Length || String.IsNullOrWhiteSpace(args[i])) throw new ArgumentException("缺少参数 "+op);
                string value=args[i].Trim();
                switch (op)
                {
                    case "--harness":
                        if(indicated || files.Count!=0)throw new InvalidDataException("请在列出文件前指定一次所属平台。");
                        harness=Platforms.Get(value).Id;indicated=true;break;
                    case "--turn": turn=value;break;
                    case "--thread":thread=value;break;
                    case "--owner-thread":ownerThread=value;break;
                    case "--owner-turn":ownerTurn=value;break;
                    case "--watch":
                        if(watch!=null || purpose==null)throw new ArgumentException("请先用 --purpose 说明用途，每次跟踪一个新建的专用临时目录。");
                        watch=Places.Clean(value.TrimEnd('\\'));watchPurpose=purpose;break;
                    case "--pid":
                        int pid;
                        if(!Int32.TryParse(value,out pid) || pid<=0 || producers.Contains(pid))
                            throw new ArgumentException("请指定不同的有效写入进程号。");
                        producers.Add(pid);break;
                    case "--title":title=value;break;
                    case "--project":project=value;break;
                    case "--purpose":purpose=value;break;
                    case "--file":
                    case "--tree":
                        if (String.IsNullOrWhiteSpace(purpose)) throw new ArgumentException("先用 --purpose 写明用途。");
                        string folder=op=="--tree"?Places.Clean(value.TrimEnd('\\')):Path.GetDirectoryName(Places.Clean(value));
                        bool checkpoint=harness==Platforms.Codex && folder.Split('\\').Contains("partial",Places.Compare);
                        bool special=intermediate || checkpoint;
                        IEnumerable<string> paths=op=="--file" ? new[]{Places.Clean(value)} : SnapshotTree(value,harness,special);
                        foreach(string path in paths)
                        {
                            if(!seen.Add(path)) continue;
                            bool mark=special || (harness==Platforms.Codex && Path.GetDirectoryName(path).Split('\\').Contains("partial",Places.Compare));
                            files.Add(new RecordedFile {Path=path,Purpose=purpose,Intermediate=mark,Identity=FileGuard.Inspect(path,mark,checks)});
                        }
                        break;
                    default: throw new ArgumentException("未知参数 "+op);
                }
            }
            if((watch==null)!=(producers.Count==0) || (watch!=null && (empty || files.Count!=0 || thread!=null || turn!=null)))
                throw new InvalidDataException("跟踪时单独使用 --purpose 用途 --watch 目录 --pid 进程号，须在启动任务的当前轮执行。");
            if(watch==null && empty==(files.Count!=0))throw new InvalidDataException("无临时文件时用 --empty，不能与文件同时使用。");
            if((ownerThread==null)!=(ownerTurn==null) || (harness!=Platforms.Codex && (watch!=null || ownerThread!=null)))
                throw new InvalidDataException("后台跟踪和原请求核对仅适用于 Codex，指定归属需同时提供对话和轮次。");
            Storage.Require(harness);
            if(harness!=Platforms.Codex)
            {
                if(intermediate || files.Any(f=>f.Intermediate))
                    throw new InvalidDataException("中间文件专用登记仅适用于 Codex。");
                return Bridge.Register(harness,thread,turn,project,title,files);
            }
            if(thread!=null && turn==null)throw new InvalidDataException("补登其他对话必须同时指定已完成的轮次。");
            Session session=thread==null?Session.Current():Session.ById(thread);
            Timeline timeline=session.Turns();
            Turn slot=turn==null ? timeline.Current() : timeline.Find(turn);
            if(slot==null || slot.Rejected || (!slot.IsUser && !slot.Delegated))
                throw new InvalidDataException("不能确认来源轮次。取消、中断和失败的任务不计入。");
            if((thread!=null || turn!=null) && !slot.Finished)
                throw new InvalidDataException("只能补登已经正常完成的指定轮次。");
            if(watch!=null && slot.Finished)throw new InvalidDataException("请在启动后台任务的这一轮完成前登记。");
            Owner owner;
            if(ownerThread!=null)
            {
                if(!slot.Delegated)throw new InvalidDataException("只有转交任务可以指定原请求。");
                var parent=Session.ById(ownerThread);
                owner=Ownership.Verify(session,slot,parent,parent.Turns().Find(ownerTurn));
            }
            else owner=Ownership.Resolve(session,slot);
            if(empty && Jobs.TrackingSource(session.Id,slot.Id))
                return "本轮已有后台或转交任务在跟踪。等待核实后合并，未写入空清单。";
            // 一个子任务无文件不能代替原用户轮次确认全部为空。
            if(empty && owner.Delegated)return "本次转交未产生临时文件，不单独计轮。原请求由主对话核实。";
            var tracking=files.Count==0?new string[0]:Jobs.WatchingFolders().ToArray();
            foreach(var f in files)
            {
                DateTime created=DateTime.FromFileTimeUtc(f.Identity.Created);
                if(created<DateTimeOffset.Parse(slot.Started).UtcDateTime ||
                    (slot.Finished && created>DateTimeOffset.Parse(slot.Completed).UtcDateTime))
                    throw new InvalidDataException("文件创建时间不属于本轮，不能登记："+f.Path);
                if(owner.Delegated){f.SourceThread=session.Id;f.SourceTurn=slot.Id;}
                if(tracking.Any(x=>Places.Under(f.Path,x)))throw new InvalidDataException("文件在后台跟踪范围内，将在写入结束后自动登记："+f.Path);
            }
            var warnings=new List<string>();var names=new Names(warnings);
            EarlierThread earlier;
            var root=owner.Session;var request=owner.Turn;
            if(owner.Delegated && ownerThread==null){project=null;title=null;}
            if(project==null && names.Earlier.TryGetValue(root.Id,out earlier) && !String.IsNullOrWhiteSpace(earlier.project))
                project=earlier.project;
            var record=new Record {Schema=2,ThreadId=root.Id,Title=title??names.Title(root.Id,null),
                Project=project??names.Project(root.Directory),Workspace=root.Directory,
                TurnId=request.Id,Number=request.Number,Started=request.Started,Completed=request.Completed,
                Recorded=DateTimeOffset.Now.ToString("o"),Files=files};
            if(owner.Delegated)
            {
                Alpha.Locked(root.Id,delegate
                {
                    string final=Alpha.Name(root.Id,request.Id,false);
                    string name=File.Exists(final)?final:Alpha.Name(root.Id,request.Id,true);
                    if(File.Exists(name))
                    {
                        Record old=Json.Read<Record>(name);old.Validate(name,name!=final);
                        record.Title=old.Title;record.Project=old.Project;
                    }
                    return true;
                });
            }
            if(String.IsNullOrWhiteSpace(record.Title)) throw new InvalidDataException(owner.Delegated?
                "未取得原请求标题。请核对 --owner-thread、--owner-turn 并用 --title 指定原对话的实际标题。":
                "索引里还没有当前对话名称，请用 --title 指定实际标题。");
            Storage.RequireCurrent(harness);
            if(watch!=null || (owner.Delegated && !owner.Ready))
                return Jobs.Start(session,slot,record,watch,watchPurpose,producers);
            return Alpha.Register(root,record);
        }
    }
}
