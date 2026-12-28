using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexTemp
{
    public sealed class FolderMarker
    {
        public string Harness {get;set;}
    }
    // 每个平台单独保存路径。旧版共用目录只读入已经启用的平台，绝不据此给新平台建目录。
    internal static class Storage
    {
        static readonly string[] parts={"记录","暂存","删除历史"};
        static string Config(string id)
        {
            return Path.Combine(Places.Settings,id==null?"folders.txt":"folders-"+Platforms.Get(id).Id+".txt");
        }
        sealed class State
        {
            internal readonly Dictionary<string,string> Active=new Dictionary<string,string>();
            internal readonly Dictionary<string,string[]> Paths=new Dictionary<string,string[]>();
            internal string[] Shared;
            internal string Old {get{return Shared.LastOrDefault();}}
            internal IEnumerable<string> All
            {
                get{return Shared.Concat(Paths.SelectMany(p=>p.Value.Where(path=>!Places.Compare.Equals(path,Original(p.Key)))));}
            }
            internal bool Inherited(string id)
            {
                return Active.ContainsKey(id) && Places.Compare.Equals(Active[id],Original(id));
            }
            internal string Original(string id)
            {
                if(Old==null || id==Platforms.Codex)return Old;
                return Path.Combine(Old,"平台",id);
            }
            internal bool HasOriginal(string id)
            {
                if(Old==null)return false;
                if(id==Platforms.Codex)return true;
                string folder=Original(id);
                return Directory.Exists(folder) && (File.Exists(Path.Combine(folder,"启用.json")) ||
                    new[]{"轮次","记录","暂存"}.Any(p=>Directory.Exists(Path.Combine(folder,p))));
            }
            internal State()
            {
                if(Directory.Exists(Places.Settings))Places.CheckFolders(Places.Settings);
                Shared=History(Config(null));
                foreach(var c in Platforms.Supported)
                {
                    string id=c.Id;
                    var options=Paths[id]=History(Config(id));
                    if(options.Length>0)Active.Add(id,options.Last());
                    else if(HasOriginal(id))Active.Add(id,Original(id));
                }
            }
            internal void Check(string id)
            {
                string path=Active[id];
                if(Inherited(id))
                {
                    ValidateTarget(Platforms.Codex,Old,Shared);
                    CheckStore(Platforms.Codex,Old);
                    if(id!=Platforms.Codex)Places.CheckFolders(path);
                }
                else
                {
                    ValidateTarget(id,path,All);
                    CheckStore(id,path);
                }
            }
        }
        static State state;
        internal static bool Enabled {get{return state!=null && state.Active.Count!=0;}}
        internal static int Revision {get;private set;}
        internal static string Current(string id)
        {
            string folder;
            return state!=null && id!=null && state.Active.TryGetValue(id,out folder)?folder:null;
        }
        internal static string Root(string id)
        {
            string path=Current(id);
            if(path==null)throw new InvalidOperationException("请在设置中为 "+Platforms.Get(id).Name+" 确认并保存记录目录。");
            return path;
        }
        internal static string Suggested(string id,string program=null)
        {
            var saved=Current(id);
            if(saved!=null)return saved;
            if(id==Platforms.Codex && File.Exists(Path.Combine(Places.LegacyStore,"启用.json")))return Places.LegacyStore;
            return Platforms.DefaultFolder(id,program);
        }
        internal static string Logs(string id)
        {
            string folder=Root(id);
            return Path.Combine(state.Inherited(id)?state.Old:folder,"删除历史");
        }
        internal static string WritingRoot(string folder)
        {
            if(state!=null)
            {
                foreach(var path in state.Active.Values)
                    if(Places.Under(folder,path))return path;
                if(state.Old!=null && Places.Compare.Equals(folder,Path.Combine(state.Old,"删除历史")) &&
                    state.Active.Keys.Any(state.Inherited))return state.Old;
            }
            throw new InvalidDataException("记录必须保存到已启用的目录。");
        }
        static string[] History(string config)
        {
            if(!File.Exists(config))return new string[0];
            Places.RequirePlain(config);
            using(var f=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                FileGuard.RequireSinglePlainFile(f.SafeFileHandle,config);
                if(f.Length>4194304)throw new InvalidDataException("记录目录配置过大，请检查 "+config);
                using(var r=new StreamReader(f,Json.Utf8,false))
                {
                    string text=r.ReadToEnd();
                    if(!text.EndsWith("\n",StringComparison.Ordinal))
                        throw new InvalidDataException("记录目录配置不完整，请检查 "+config);
                    return text.TrimEnd('\r','\n').Split('\n').Select(s=>Places.Clean(s.TrimEnd('\r'))).ToArray();
                }
            }
        }
        static void ValidateTarget(string id,string path,IEnumerable<string> folders)
        {
            // 只给该平台的“临时文件记录”这个确切位置开放写入。清理和排查保护规则不变。
            bool standard=Places.Compare.Equals(path,Platforms.DefaultFolder(id)) ||
                (id=="trae" && Places.Compare.Equals(path,Platforms.DefaultFolder(id,"Trae CN.exe")));
            string home=Path.GetDirectoryName(path);
            bool ownHome=standard && (Places.PathPolicy(home,true)==null ||
                Platforms.IsStandardHome(id,home));
            if((Places.PathPolicy(path,true)!=null && !ownHome) ||
                Places.FixedSystemRoots.Any(r=>Places.Under(path,r) || Places.Under(r,path)) ||
                (!(standard && id==Platforms.Codex) && (Places.Under(path,Places.Codex) || Places.Under(Places.Codex,path))) ||
                Places.Under(Places.User,path) || Places.Under(Places.Home,path) ||
                Places.Under(path,Path.GetTempPath().TrimEnd('\\')) ||
                folders.Concat(new[]{Places.LegacyStore}).Any(old=>!Places.Compare.Equals(old,path) &&
                    (Places.Under(path,old) || Places.Under(old,path))))
                throw new InvalidDataException("请选择该平台的默认目录或专用记录目录，避开系统、临时目录和其他记录目录。");
            Places.FixedDisk(path);
        }
        static void CheckStore(string id,string path)
        {
            Places.CheckFolders(path);
            if(id!=Platforms.Codex)
            {
                var marker=Json.Read<FolderMarker>(Path.Combine(path,"平台.json"));
                if(marker==null || marker.Harness!=id)throw new InvalidDataException("目录标记与所选平台不符。");
                foreach(string part in parts)Places.CheckFolders(Path.Combine(path,part));
                return;
            }
            string file=Path.Combine(path,"启用.json");
            if(File.Exists(Path.Combine(path,"平台.json")))throw new InvalidDataException("此目录属于其他平台。");
            if(!File.Exists(file))
                throw new InvalidDataException("该目录没有规范Alpha的启用记录。请选择空文件夹或已有记录目录。");
            var activation=Json.Read<Activation>(file);
            DateTimeOffset start;
            if(activation==null || !DateTimeOffset.TryParse(activation.Start,CultureInfo.InvariantCulture,
                DateTimeStyles.None,out start))throw new InvalidDataException("记录目录的启用时间无效。");
            foreach(string part in parts)Places.CheckFolders(Path.Combine(path,part));
        }
        // 归档进程沿用登记时传入的工作目录，切换设置也不会让暂存清单写到另一处。
        internal static bool Open(bool follow=false,string id=Platforms.Codex)
        {
            var next=new State();
            if(follow)
            {
                string path=Places.Clean(Environment.CurrentDirectory);
                if(next.Shared.Length>0 && id!=Platforms.Codex && Places.Compare.Equals(path,next.Old))
                    path=next.Original(id);
                if(!next.Paths[id].Contains(path,Places.Compare) &&
                    !(next.HasOriginal(id) && Places.Compare.Equals(path,next.Original(id))))
                    throw new InvalidDataException("归档目录未经配置。");
                next.Active[id]=path;
                next.Check(id);
            }
            // 各平台在实际读取或写入前核对自己的目录，其他磁盘离线不会阻断本平台。
            state=next;
            Places.Protect(next.All.Concat(next.Active.Values));
            Revision++;
            return Enabled;
        }
        internal static void Require(string id)
        {
            Root(id);
            RequireCurrent(id);
        }
        internal static void RequireCurrent(params string[] clients)
        {
            var next=new State();
            if(!Enabled || next.Active.Count!=state.Active.Count ||
                next.Active.Any(p=>!Places.Compare.Equals(Current(p.Key),p.Value)))
                throw new InvalidOperationException("记录目录尚未设置或已在其他窗口更改，请刷新管理器。");
            foreach(string id in state.Active.Keys)
            {
                if(clients.Length!=0 && !clients.Contains(id))continue;
                try{state.Check(id);}
                catch(Exception ex)
                {
                    if(!Catalog.ReadProblem(ex))throw;
                    throw new InvalidDataException(Platforms.Get(id).Name+" 的记录目录不可用。请检查 "+Current(id)+"。"+ex.Message);
                }
            }
        }
        static Activation NewActivation()
        {
            var activation=new Activation { Start=DateTimeOffset.UtcNow.ToString("o"),
                Lengths=new Dictionary<string,long>(Places.Compare) };
            // 初次配置只记日志长度，刷新时跳过从未追加的旧会话。
            foreach(string log in Session.Paths("rollout-*.jsonl"))
            {
                string stem=Path.GetFileNameWithoutExtension(log);
                if(stem.Length<36)continue;
                string id=stem.Substring(stem.Length-36);
                if(Json.GuidText(id))activation.Lengths.Add(id,new FileInfo(log).Length);
            }
            return activation;
        }
        static void Append(string id,string path)
        {
            Places.CreateChecked(Places.Settings);
            string config=Config(id);
            if(File.Exists(config))Places.RequirePlain(config);
            using(var f=new FileStream(config,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                FileGuard.RequireSinglePlainFile(f.SafeFileHandle,config);
                byte[] data=Json.Utf8.GetBytes(path+"\r\n");
                if(f.Length+data.Length>4194304)throw new InvalidDataException("记录目录配置已满。");
                f.Seek(0,SeekOrigin.End);
                f.Write(data,0,data.Length);f.Flush(true);
            }
        }
        internal static void Save(string input,string id=Platforms.Codex)
        {
            Platforms.Get(id);
            string path=Places.Clean(input.Trim().TrimEnd('\\'));
            using(var mutex=new Mutex(false,@"Local\CodexTempManager-Setup"))
            {
                bool held=false;
                try
                {
                    try{held=mutex.WaitOne(TimeSpan.FromSeconds(8));}
                    catch(AbandonedMutexException){held=true;}
                    if(!held)throw new IOException("另一个窗口正在设置目录，请稍后再试。");
                    var previous=new State();
                    string existing;
                    if(previous.Active.TryGetValue(id,out existing) && Places.Compare.Equals(existing,path))
                    {
                        previous.Check(id);Open();return;
                    }
                    // 切回 2.0 共用目录时只接受已验证的原平台子目录，不能把普通子目录当作旧记录。
                    if(previous.HasOriginal(id) && Places.Compare.Equals(path,previous.Original(id)))
                    {
                        previous.Active[id]=path;
                        previous.Check(id);
                        Append(id,path);Open();return;
                    }
                    ValidateTarget(id,path,previous.All);
                    if(previous.Paths.Any(p=>p.Key!=id && p.Value.Contains(path,Places.Compare)) ||
                        id!=Platforms.Codex && previous.Shared.Contains(path,Places.Compare))
                        throw new InvalidDataException("该目录已属于另一平台，请使用独立目录。");
                    if(!previous.Paths[id].Contains(path,Places.Compare))
                    {
                        Places.CreateChecked(path);
                        if(!Directory.EnumerateFileSystemEntries(path).Any())
                        {
                            foreach(string dir in parts)Places.CreateChecked(Path.Combine(path,dir));
                            if(id==Platforms.Codex)Json.CreateNew(Path.Combine(path,"启用.json"),NewActivation());
                            else Json.CreateNew(Path.Combine(path,"平台.json"),new FolderMarker{Harness=id});
                        }
                    }
                    CheckStore(id,path);
                    Append(id,path);
                    if(!Open() || !Places.Compare.Equals(Current(id),path))
                        throw new IOException("记录目录保存后核对失败。");
                }
                finally{if(held)mutex.ReleaseMutex();}
            }
        }
    }
}
