using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexTemp
{
    // 本机配置每次只追加用户选定的路径。旧记录目录仍受保护，不搬移文件。
    internal static class Storage
    {
        static readonly string config=Path.Combine(Places.Settings,"folders.txt");
        static readonly string[] parts={"记录","暂存","删除历史"};
        internal static string Suggested {get;private set;}

        static string[] History()
        {
            if(!Directory.Exists(Places.Settings))return new string[0];
            Places.CheckFolders(Places.Settings);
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
        static void ValidateTarget(string path,IEnumerable<string> folders)
        {
            if(Places.PathPolicy(path,true)!=null ||
                Places.SystemRoots.Any(r=>Places.Under(path,r) || Places.Under(r,path)) ||
                Places.Under(Places.User,path) || Places.Under(Places.Home,path) ||
                Places.Under(path,Path.GetTempPath().TrimEnd('\\')) ||
                folders.Concat(new[]{Places.LegacyStore}).Any(old=>!Places.Compare.Equals(old,path) &&
                    (Places.Under(path,old) || Places.Under(old,path))))
                throw new InvalidDataException("请单独选择一个长期保留的记录文件夹，避开系统、临时目录和其他记录目录。");
            Places.FixedDisk(path);
        }
        static void CheckStore(string path)
        {
            Places.CheckFolders(path);
            string file=Path.Combine(path,"启用.json");
            if(!File.Exists(file))
                throw new InvalidDataException("该目录没有规范Alpha的启用记录。请选择空文件夹或已有记录目录。");
            var activation=Json.Read<Activation>(file);
            DateTimeOffset start;
            if(activation==null || !DateTimeOffset.TryParse(activation.Start,CultureInfo.InvariantCulture,
                DateTimeStyles.None,out start))throw new InvalidDataException("记录目录的启用时间无效。");
            foreach(string part in parts)Places.CheckFolders(Path.Combine(path,part));
        }
        // 归档进程沿用登记时指定的工作目录，切换目录不会把在途清单写到另一处。
        internal static bool Open(bool follow=false)
        {
            string[] history=History();
            if(history.Length==0)
            {
                if(File.Exists(Path.Combine(Places.LegacyStore,"启用.json")))Suggested=Places.LegacyStore;
                return false;
            }
            string path=follow ? Places.Clean(Environment.CurrentDirectory) : history.Last();
            if(!history.Contains(path,Places.Compare))throw new InvalidDataException("归档目录未经配置。");
            Suggested=path;
            ValidateTarget(path,history);
            CheckStore(path);
            Places.SelectStore(path,history);
            return true;
        }
        internal static void RequireCurrent()
        {
            if(Places.Store==null || !Places.Compare.Equals(History().LastOrDefault(),Places.Store))
                throw new InvalidOperationException("记录目录尚未设置或已在其他窗口更改，请重新打开管理器。");
            CheckStore(Places.Store);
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
        internal static void Save(string input)
        {
            string path=Places.Clean(input.Trim().TrimEnd('\\'));
            using(var mutex=new Mutex(false,@"Local\CodexTempManager-Setup"))
            {
                bool held=false;
                try
                {
                    try{held=mutex.WaitOne(TimeSpan.FromSeconds(8));}
                    catch(AbandonedMutexException){held=true;}
                    if(!held)throw new IOException("另一个窗口正在设置目录，请稍后再试。");
                    string[] history=History();
                    ValidateTarget(path,history);
                    bool known=history.Contains(path,Places.Compare);
                    if(!known)
                    {
                        Places.CreateChecked(path);
                        if(!Directory.EnumerateFileSystemEntries(path).Any())
                        {
                            var activation=NewActivation();
                            Json.CreateNew(Path.Combine(path,"启用.json"),activation);
                            foreach(string dir in parts)Places.CreateChecked(Path.Combine(path,dir));
                        }
                    }
                    CheckStore(path);
                    if(!Places.Compare.Equals(history.LastOrDefault(),path))
                    {
                        Places.CreateChecked(Places.Settings);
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
                    if(!Open() || !Places.Compare.Equals(Places.Store,path))
                        throw new IOException("记录目录保存后核对失败。");
                }
                finally{if(held)mutex.ReleaseMutex();}
            }
        }
    }
}
