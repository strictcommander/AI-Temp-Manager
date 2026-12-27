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
            if (File.Exists(path)) throw new IOException("这轮已登记，禁止覆盖原记录。");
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
        public string Project { get;set; }
        public string Workspace { get;set; }
        public string ThreadId { get;set; }
        public string Title { get;set; }
        public string TurnId { get;set; }
        public int Number { get;set; }
        public string Started { get;set; }
        public string Recorded { get;set; }
        public List<RecordedFile> Files {get;set;}
        internal void Validate(string path)
        {
            DateTimeOffset d;
            if (Schema!=1 || !Json.GuidText(ThreadId) || !Json.GuidText(TurnId) || Number < 1 ||
                String.IsNullOrWhiteSpace(Title) || String.IsNullOrWhiteSpace(Project) || Files==null ||
                !DateTimeOffset.TryParse(Started,out d) || !DateTimeOffset.TryParse(Recorded,out d) ||
                !Places.Compare.Equals(path,Path.Combine(Places.Records,ThreadId,TurnId+".json")))
                throw new InvalidDataException("记录格式或轮次标识不正确。");
            Places.Clean(Workspace);
            foreach (var f in Files)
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
    public sealed class TurnEvent
    {
        public string type {get;set;}
        public string timestamp {get;set;}
        public TurnData payload {get;set;}
    }
    public sealed class TurnData
    {
        public string type {get;set;}
        public string turn_id {get;set;}
    }
    internal sealed class Session
    {
        internal string Id, Directory, Source;
        internal List<TurnEvent> Turns()
        {
            var result=new List<TurnEvent>();
            var ids=new HashSet<string>(Places.Compare);
            var parser=Json.New();
            // 逐段读取，只解析轮次开始事件。跳过长工具输出，不把聊天内容复制进记录。
            using (var r=Json.OpenShared(Source))
            {
                char[] buffer=new char[65536]; var line=new StringBuilder(1024);
                int total;
                while ((total=r.Read(buffer,0,buffer.Length))>0)
                {
                    int pos=0;
                    while (pos<total)
                    {
                        int end=Array.IndexOf(buffer,'\n',pos,total-pos);
                        int take=(end<0 ? total : end)-pos;
                        if (line.Length<16384) line.Append(buffer,pos,Math.Min(take,16384-line.Length));
                        if (end<0) break;
                        string s=line.ToString(); line.Clear(); pos=end+1;
                        if (s.IndexOf("\"task_started\"",StringComparison.Ordinal)<0 ||
                            s.IndexOf("\"event_msg\"",StringComparison.Ordinal)<0) continue;
                        if (s.Length>=16384) throw new InvalidDataException("轮次事件长度异常。");
                        var evt=parser.Deserialize<TurnEvent>(s);
                        if (evt==null || evt.type!="event_msg" || evt.payload==null || evt.payload.type!="task_started") continue;
                        if (!Json.GuidText(evt.payload.turn_id) || !ids.Add(evt.payload.turn_id))
                            throw new InvalidDataException("轮次编号无效或重复。");
                        result.Add(evt);
                    }
                }
            }
            return result;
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
                return new Session {Id=m.id, Directory=Places.Clean(cwd.TrimEnd('\\')),Source=path};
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
        internal Names(List<string> warnings)
        {
            Projects=new List<ProjectMap>();
            string map=Path.Combine(Places.Store,"项目.json");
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
        static IEnumerable<string> SnapshotTree(string folder)
        {
            folder=Places.Clean(folder.TrimEnd('\\'));
            if (!folder.Substring(3).Split('\\').Any(n=>Places.Compare.Equals(n,"work") ||
                Places.Compare.Equals(n,"CodexTemp") || Places.Compare.Equals(n,"Codex临时文件")))
                throw new InvalidDataException("批量登记只接受 work、CodexTemp、Codex临时文件下本轮独立的临时目录。其他位置请逐个使用 --file。");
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
            string purpose=null, project=null, title=null, turn=null; bool empty=false;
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
                    case "--turn": turn=value;break;
                    case "--title":title=value;break;
                    case "--project":project=value;break;
                    case "--purpose":purpose=value;break;
                    case "--file":
                    case "--tree":
                        if (String.IsNullOrWhiteSpace(purpose)) throw new ArgumentException("先用 --purpose 写明用途。");
                        IEnumerable<string> paths=op=="--file" ? new[]{Places.Clean(value)} : SnapshotTree(value);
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
            Session session=Session.Current();
            List<TurnEvent> turns=session.Turns();
            int index=turn==null ? turns.Count-1 : turns.FindIndex(e=>Places.Compare.Equals(e.payload.turn_id,turn));
            if (index<0) throw new InvalidDataException("对话中没有对应轮次。");
            TurnEvent started=turns[index];
            var warnings=new List<string>(); var names=new Names(warnings);
            var record=new Record {Schema=1,ThreadId=session.Id,Title=title??names.Title(session.Id,null),
                Project=project??names.Project(session.Directory),Workspace=session.Directory,
                TurnId=started.payload.turn_id,Number=index+1,Started=started.timestamp,
                Recorded=DateTimeOffset.Now.ToString("o"),Files=files};
            if(String.IsNullOrWhiteSpace(record.Title)) throw new InvalidDataException("索引里还没有当前对话名称，请用 --title 指定实际标题。");
            string pathName=Path.Combine(Places.Records,record.ThreadId,record.TurnId+".json");
            record.Validate(pathName); Json.WriteNew(pathName,record);
            Record check=Json.Read<Record>(pathName);check.Validate(pathName);
            if (check.Files.Count!=files.Count) throw new InvalidDataException("记录回读失败。");
            return "已登记第 "+record.Number+" 轮，共 "+files.Count+" 个文件。"+pathName;
        }
    }
}
