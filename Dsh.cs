using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace CodexTemp
{
    public sealed class DshSummary
    {
        public string Id {get;set;}
        public string Cwd {get;set;}
        public string Title {get;set;}
        public bool Child {get;set;}
        public List<DshTurn> Turns {get;set;}
    }
    public sealed class DshTurn
    {
        public string Id {get;set;}
        public long Start {get;set;}
        public long End {get;set;}
        public bool User {get;set;}
        public string State {get;set;}
    }
    internal static class Dsh
    {
        internal static string Home {get{return Places.Clean((Environment.GetEnvironmentVariable("DSH_HOME")??Path.Combine(Places.User,".dsh")).TrimEnd('\\'));}}
        static string ActivationFile {get{return Bridge.Root("dsh","启用.json");}}
        internal static string Enable(string start=null)
        {
            string path=ActivationFile;
            return Alpha.Locked("bridge-dsh",delegate
            {
                if(!File.Exists(path))Json.WriteNew(path,new Activation{Start=start??DateTimeOffset.UtcNow.ToString("o")});
                Places.CheckFolders(Path.GetDirectoryName(path));
                return DateTimeOffset.Parse(Json.Read<Activation>(path).Start).ToString("o");
            });
        }
        static string Valid(string thread)
        {
            if(thread==null || !Json.GuidText(thread.StartsWith("session-",StringComparison.Ordinal)?thread.Substring(8):thread) ||
                thread.Any(Char.IsWhiteSpace))
                throw new InvalidDataException("缺少 DSH_SESSION_ID，请在 DSH 主对话的终端中运行。");
            return thread;
        }
        static IEnumerable<string> Logs(string only)
        {
            string sessions=Path.Combine(Home,"sessions");
            foreach(string dir in Bridge.Subdirs(sessions))
            foreach(string s in only==null?Bridge.Subdirs(dir):new[]{Path.Combine(dir,Valid(only))})
            {
                if(!Directory.Exists(s))continue;
                string p=Path.Combine(s,"session.v4.jsonl.zstd");
                if(!File.Exists(p))continue;
                Places.CheckFolders(s);
                Places.RequirePlain(p);
                yield return p;
            }
        }
        static string Log(string id)
        {
            var paths=Logs(Valid(id)).Take(2).ToArray();
            if(paths.Length!=1)throw new InvalidDataException("未找到唯一的 DSH v4 本机对话日志，请检查 DSH_HOME。");
            return paths[0];
        }
        static string Node()
        {
            string path=Environment.GetEnvironmentVariable("DSH_NODE_EXECUTABLE");
            // 桌面端通过 Electron 运行时导出的路径可能是应用本身，只调用它附带的 Node。
            if(String.IsNullOrEmpty(path) || Places.Compare.Equals(Path.GetFileName(path),"DeepSeek Harness.exe"))
            {
                var app=String.IsNullOrEmpty(path)?Platforms.Require("dsh"):Places.Clean(path);
                path=Path.Combine(Path.GetDirectoryName(app),@"resources\runtime\primary-runtime\dependencies\node\bin\node.exe");
            }
            path=Places.Clean(path);
            if(!Places.Compare.Equals(Path.GetFileName(path),"node.exe") || !File.Exists(path))
                throw new FileNotFoundException("需要提供 DSH 自带、支持 Zstandard 的 node.exe，可通过 DSH_NODE_EXECUTABLE 指定。");
            Places.CheckFolders(Path.GetDirectoryName(path));Places.RequirePlain(path);
            var info=FileVersionInfo.GetVersionInfo(path);
            if(!Places.Compare.Equals(info.OriginalFilename,"node.exe") || info.ProductName==null ||
                !info.ProductName.StartsWith("Node.js",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("DSH 的运行环境不是可识别的 Node.js。");
            return path;
        }
        internal static string Resource(string name)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using(var reader=new StreamReader(stream,Json.Utf8))return reader.ReadToEnd();
        }
        sealed class Incomplete : IOException
        {
            internal Incomplete():base("DSH 日志末尾尚未完整写入，暂不计入。"){}
        }
        // 日志内容和本机路径只通过标准输入传递，不拼入脚本或命令行。
        static T RunReader<T>(string node,bool headers,Action<Stream> send)
        {
            string code=Resource("DshRead.js").Replace("\"","\\\"");
            var start=new ProcessStartInfo(node,"-e \""+code+"\""+(headers?" headers":""))
            {
                WorkingDirectory=Path.GetDirectoryName(node),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Json.Utf8
            };
            start.EnvironmentVariables.Clear();
            start.EnvironmentVariables["SystemRoot"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using(var child=Process.Start(start))
            {
                var output=child.StandardOutput.ReadToEndAsync();
                var errors=child.StandardError.ReadToEndAsync();
                try
                {
                    using(var dest=child.StandardInput.BaseStream)send(dest);
                    if(!child.WaitForExit(45000))throw new IOException("读取 DSH 日志超时。");
                    if(child.ExitCode==3)throw new Incomplete();
                    if(child.ExitCode!=0 || errors.Result.Length>0 || output.Result.Length==0)
                        throw new InvalidDataException("DSH 日志格式错误、版本不支持或 Node.js 不支持 Zstandard。没有计入该轮。");
                    return Json.New().Deserialize<T>(output.Result);
                }
                finally{if(!child.HasExited)child.Kill();}
            }
        }
        static readonly Dictionary<string,Tuple<string,DshSummary>> summaries=new Dictionary<string,Tuple<string,DshSummary>>(Places.Compare);
        internal static DshSummary Decode(string path,string node)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                FileGuard.RequireSinglePlainFile(stream.SafeFileHandle,path);
                string stamp=FileGuard.LogVersion(stream.SafeFileHandle);
                Tuple<string,DshSummary> prior;
                lock(summaries)
                {
                    if(summaries.TryGetValue(path,out prior) && prior.Item1==stamp)return prior.Item2;
                }
                var result=RunReader<DshSummary>(node,false,dest=>
                {
                    byte[] buffer=new byte[65536];
                    long left=stream.Length;
                    while(left>0)
                    {
                        int count=stream.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                        if(count==0)throw new EndOfStreamException("DSH 日志长度已变动。");
                        dest.Write(buffer,0,count);left-=count;
                    }
                });
                if(result!=null && result.Turns!=null && !result.Turns.Any(t=>t.State=="open") &&
                    stamp==FileGuard.LogVersion(stream.SafeFileHandle))
                    lock(summaries)summaries[path]=Tuple.Create(stamp,result);
                return result;
            }
        }
        internal static List<string> Workspaces(Catalog data,CancellationToken stop)
        {
            var directories=new List<string>();
            var batch=new List<string>();string node=null;
            Action collect=delegate
            {
                stop.ThrowIfCancellationRequested();
                if(batch.Count==0)return;
                if(node==null)node=Node();
                byte[] list=Json.Utf8.GetBytes(Json.Encode(batch));
                var headers=RunReader<DshSummary[]>(node,true,input=>input.Write(list,0,list.Length));
                if(headers==null || headers.Length!=batch.Count)throw new InvalidDataException("DSH 会话头数量不一致。");
                for(int i=0;i<headers.Length;i++)
                {
                    stop.ThrowIfCancellationRequested();
                    var h=headers[i];
                    if(h==null || h.Id!=Path.GetFileName(Path.GetDirectoryName(batch[i])))
                    {data.Warnings.Add("无法识别 DSH 对话目录，已跳过。"+batch[i]);continue;}
                    if(h.Child)continue;
                    try
                    {
                        string path=h.Cwd;
                        if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path.Substring(4);
                        directories.Add(Places.Clean(path.TrimEnd('\\')));
                    }
                    catch(Exception ex){if(!Catalog.ReadProblem(ex))throw;data.Warnings.Add("DSH 工作区无效。"+h.Id);}
                }
                batch.Clear();
            };
            foreach(string path in Logs(null))
            {
                stop.ThrowIfCancellationRequested();
                batch.Add(path);if(batch.Count>=128)collect();
            }
            collect();return directories;
        }
        internal static Flow Parse(DshSummary raw,string id)
        {
            if(raw==null || raw.Id!=Valid(id) || raw.Child || raw.Turns==null)
                throw new InvalidDataException("DSH 对话身份不一致，或为派生任务。");
            string cwd=raw.Cwd;
            if(cwd!=null && cwd.StartsWith(@"\\?\",StringComparison.Ordinal))cwd=cwd.Substring(4);
            var result=new Flow{Thread=id,Title=raw.Title};
            foreach(var r in raw.Turns)
            {
                if(!r.User)continue;
                int n;
                if(!Int32.TryParse(r.Id,NumberStyles.None,CultureInfo.InvariantCulture,out n)||r.Start<=0)
                    throw new InvalidDataException("DSH 轮次标识或时间错误。");
                result.Add(new Boundary{Thread=id,Turn=r.Id,Action="start",Workspace=cwd,Time=DateTimeOffset.FromUnixTimeMilliseconds(r.Start).ToString("o")});
                if(r.State=="open")continue;
                if(r.State!="completed" && r.State!="rejected" && r.State!="aborted")throw new InvalidDataException("未知的 DSH 完成状态。");
                result.Add(new Boundary{Thread=id,Turn=r.Id,Action=r.State=="completed"?"done":"cancel",
                    Time=DateTimeOffset.FromUnixTimeMilliseconds(r.State=="aborted"?r.Start:r.End).ToString("o")});
            }
            return result;
        }
        internal static Flow Read(string id){return Parse(Decode(Log(id),Node()),id);}
        internal static void FollowLater(string id,string turn)
        {
            int n;
            if(!Int32.TryParse(turn,NumberStyles.None,CultureInfo.InvariantCulture,out n))throw new InvalidDataException("DSH 轮次错误。");
            Alpha.Launch("settle-dsh "+Valid(id)+" "+n.ToString(CultureInfo.InvariantCulture),"dsh");
        }
        internal static int Follow(string id,string turn)
        {
            string path=Log(id), node=Node(), pending=Bridge.Name("dsh",id,turn,true);
            long length=-1;
            DateTime until=DateTime.UtcNow.AddMinutes(15);
            while(File.Exists(pending) && DateTime.UtcNow<until)
            {
                long size=new FileInfo(path).Length;
                if(length!=size)
                {
                    Flow flow;
                    try{flow=Parse(Decode(path,node),id);}
                    catch(Incomplete){length=size;continue;}
                    length=size;
                    var t=flow.Find(turn);
                    if(t==null || t.Rejected)return 0;
                    if(t.Success)
                    {
                        Alpha.Locked("bridge-dsh",()=>Bridge.Promote("dsh",flow,t));
                        return 0;
                    }
                }
                Thread.Sleep(2000);
            }
            return 0;
        }
        internal static void Inspect(Catalog data,Page page,CancellationToken stop)
        {
            if(!File.Exists(ActivationFile))return;
            Places.CheckFolders(Path.GetDirectoryName(ActivationFile));
            var since=DateTimeOffset.Parse(Json.Read<Activation>(ActivationFile).Start);
            string node=null;
            var pending=new HashSet<string>(Bridge.Subdirs(Bridge.Root("dsh","暂存")).SelectMany(x=>Bridge.FilesIn(x,"*.pending")),Places.Compare);
            foreach(var path in Logs(null))
            {
                stop.ThrowIfCancellationRequested();
                string id=Path.GetFileName(Path.GetDirectoryName(path));
                string folder=Path.Combine(Bridge.Root("dsh","暂存"),Bridge.Key(id));
                bool waiting=pending.Any(p=>Places.Under(p,folder));
                if(!waiting && (page!=Page.Current || File.GetLastWriteTimeUtc(path)<since.UtcDateTime))continue;
                try
                {
                    if(node==null)node=Node();
                    var raw=Decode(path,node);
                    if(raw.Child)continue;
                    var flow=Parse(raw,id);
                    Alpha.Locked("bridge-dsh",delegate
                    {
                        foreach(var t in flow.Turns)
                        {
                            bool staged=pending.Remove(Bridge.Name("dsh",id,t.Id,true));
                            if(staged || DateTimeOffset.Parse(t.Started)>=since)
                                Bridge.InspectSlot("dsh",flow,t,data,page);
                        }
                        return true;
                    });
                }
                catch(Exception ex){if(!Catalog.ReadProblem(ex))throw;data.Warnings.Add("DSH "+id+"  "+ex.Message);}
            }
            foreach(string p in pending)data.Warnings.Add("无法核实 DSH 暂存清单，未归档。\n"+p);
        }
    }
}
