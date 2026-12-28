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
            return New().Deserialize<T>(File.ReadAllText(path,Utf8));
        }
        internal static void WriteNew(string path, object data)
        {
            Places.MakeStore(Path.GetDirectoryName(path));
            CreateNew(path,data);
        }
        internal static void CreateNew(string path, object data)
        {
            if (File.Exists(path)) throw new IOException("已有记录，禁止覆盖。");
            string part = path + "." + Guid.NewGuid().ToString("N") + ".part";
            byte[] body = Utf8.GetBytes(Encode(data));
            if (body.Length > 67108864) throw new InvalidDataException("记录过大，请分开管理文件。");
            using (var s=new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { s.Write(body,0,body.Length); s.Flush(true); }
            File.Move(part,path);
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
        internal Timeline Turns()
        {
            using (var reader=Json.OpenShared(Source)) return Timeline.Read(reader,ThreadSource,CancellationToken.None);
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
        static IEnumerable<string> SnapshotTree(string folder,string harness)
        {
            folder=Places.Clean(folder.TrimEnd('\\'));
            var names=Platforms.TemporaryFolders(harness).Concat(new[]{"work"}).ToArray();
            if(!folder.Substring(3).Split('\\').Any(n=>names.Contains(n,Places.Compare)))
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
            bool empty=false, indicated=false;
            var files=new List<RecordedFile>();
            var seen=new HashSet<string>(Places.Compare);
            if (args.Length<2 || args[0]!="record") throw new ArgumentException("只支持 record --empty 或 record --purpose 用途 --file 绝对路径。");
            for (int i=1;i<args.Length;i++)
            {
                string op=args[i];
                if(op=="--empty") {empty=true;continue;}
                if (++i==args.Length || String.IsNullOrWhiteSpace(args[i])) throw new ArgumentException("缺少参数 "+op);
                string value=args[i].Trim();
                switch (op)
                {
                    case "--harness":
                        if(indicated || files.Count!=0)throw new InvalidDataException("请在列出文件前指定一次所属平台。");
                        harness=Platforms.Get(value).Id;indicated=true;break;
                    case "--turn": turn=value;break;
                    case "--thread":thread=value;break;
                    case "--title":title=value;break;
                    case "--project":project=value;break;
                    case "--purpose":purpose=value;break;
                    case "--file":
                    case "--tree":
                        if (String.IsNullOrWhiteSpace(purpose)) throw new ArgumentException("先用 --purpose 写明用途。");
                        IEnumerable<string> paths=op=="--file" ? new[]{Places.Clean(value)} : SnapshotTree(value,harness);
                        foreach(string path in paths)
                        {
                            if(!seen.Add(path)) continue;
                            files.Add(new RecordedFile {Path=path,Purpose=purpose,Identity=FileGuard.Inspect(path)});
                        }
                        break;
                    default: throw new ArgumentException("未知参数 "+op);
                }
            }
            if (empty == (files.Count!=0)) throw new InvalidDataException("无临时文件时用 --empty，不能与文件同时使用。");
            Storage.Require(harness);
            if(harness!=Platforms.Codex)
            {
                return Bridge.Register(harness,thread,turn,project,title,files);
            }
            if(thread!=null && turn==null)throw new InvalidDataException("补登其他对话必须同时指定已完成的轮次。");
            Session session=thread==null?Session.Current():Session.ById(thread);
            Timeline timeline=session.Turns();
            Turn slot=turn==null ? timeline.Last : timeline.Find(turn);
            if(slot==null || !slot.IsUser || slot.Rejected)
                throw new InvalidDataException("不是可登记的用户轮次。取消、中断、失败、工具消息和子任务均不单独计数。");
            if((thread!=null || turn!=null) && !slot.Success)
                throw new InvalidDataException("只能补登已经正常完成的指定轮次。");
            foreach(var f in files)
            {
                DateTime created=DateTime.FromFileTimeUtc(f.Identity.Created);
                if(created<DateTimeOffset.Parse(slot.Started).UtcDateTime ||
                    (slot.Success && created>DateTimeOffset.Parse(slot.Completed).UtcDateTime))
                    throw new InvalidDataException("文件创建时间不属于本轮，不能登记："+f.Path);
            }
            var warnings=new List<string>();var names=new Names(warnings);
            EarlierThread earlier;
            if(project==null && names.Earlier.TryGetValue(session.Id,out earlier) && !String.IsNullOrWhiteSpace(earlier.project))
                project=earlier.project;
            var record=new Record {Schema=2,ThreadId=session.Id,Title=title??names.Title(session.Id,null),
                Project=project??names.Project(session.Directory),Workspace=session.Directory,
                TurnId=slot.Id,Number=slot.Number,Started=slot.Started,Completed=slot.Completed,
                Recorded=DateTimeOffset.Now.ToString("o"),Files=files};
            if(String.IsNullOrWhiteSpace(record.Title)) throw new InvalidDataException("索引里还没有当前对话名称，请用 --title 指定实际标题。");
            Storage.RequireCurrent(harness);
            return Alpha.Register(session,record);
        }
    }
}
