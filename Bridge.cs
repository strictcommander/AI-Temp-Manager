using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CodexTemp
{
    // 只保留对话标识、轮次边界与清单回执。不把用户提问、回答或工具输出写入记录目录。
    public sealed class Boundary
    {
        public string Action {get;set;}
        public string Thread {get;set;}
        public string Turn {get;set;}
        public string Workspace {get;set;}
        public string Time {get;set;}
        public string Receipt {get;set;}
    }
    internal sealed class Slot
    {
        internal string Id, Started, Completed, Workspace, Receipt;
        internal bool Rejected;
        internal int Number;
        internal bool Open {get{return !Rejected && Completed==null;}}
        internal bool Success {get{return !Rejected && Completed!=null && Number>0;}}
    }
    internal sealed class Flow
    {
        internal string Thread,Title;
        internal readonly List<Slot> Turns=new List<Slot>();
        readonly Dictionary<string,Slot> ids=new Dictionary<string,Slot>(StringComparer.Ordinal);
        internal Slot Find(string id){Slot s;return id!=null && ids.TryGetValue(id,out s)?s:null;}
        internal Slot Active {get{return Turns.LastOrDefault(t=>t.Open);}}
        int number;
        internal void Add(Boundary b)
        {
            DateTimeOffset when;
            if(b==null || b.Thread!=Thread || !DateTimeOffset.TryParse(b.Time,CultureInfo.InvariantCulture,DateTimeStyles.None,out when))
                throw new InvalidDataException("对话事件信息不完整。");
            Bridge.Key(b.Turn);
            Slot t=Find(b.Turn);
            if(b.Action=="start")
            {
                if(t!=null)throw new InvalidDataException("轮次标识重复。");
                // 一个对话只接受一条有序的用户消息流，不会用另一个对话的结束信号。
                if(Active!=null)Active.Rejected=true;
                t=new Slot{Id=b.Turn,Started=b.Time,Workspace=Places.Clean(b.Workspace)};
                Turns.Add(t);ids.Add(t.Id,t);return;
            }
            if(t==null || !t.Open || when<DateTimeOffset.Parse(t.Started))
                throw new InvalidDataException("没有对应的进行中轮次。");
            if(b.Action=="bind")
            {
                if(t.Receipt!=null || !Json.GuidText(b.Receipt) || Turns.Any(v=>v.Receipt==b.Receipt))
                    throw new InvalidDataException("回执无效或已经使用。");
                t.Receipt=b.Receipt;
            }
            else if(b.Action=="cancel")t.Rejected=true;
            else if(b.Action=="done"){t.Completed=b.Time;t.Number=++number;}
            else throw new InvalidDataException("不支持的轮次事件。");
        }
    }
    internal static class Bridge
    {
        // 文件名编码区分大小写，同时避开 Windows 设备名、分隔符和路径穿越。
        internal static string Key(string value)
        {
            if(String.IsNullOrWhiteSpace(value)||value.Length>160 || value.Any(Char.IsControl))
                throw new InvalidDataException("缺少有效的对话或轮次标识。");
            var s=new StringBuilder("id-");
            foreach(byte b in Json.Utf8.GetBytes(value))
                if((b>='a' && b<='z') || (b>='0' && b<='9') || b=='-' || b=='_')s.Append((char)b);
                else s.Append('~').Append(b.ToString("x2"));
            if(s.Length>200)throw new InvalidDataException("对话或轮次标识过长。");
            return s.ToString();
        }
        internal static string Root(string id,string part)
        {
            if(id==Platforms.Codex)throw new InvalidDataException("Codex 使用原有的记录目录。");
            return Path.Combine(Places.Store,"平台",Platforms.Get(id).Id,part);
        }
        internal static string Name(string id,string thread,string turn,bool pending=false)
        {
            return Path.Combine(Root(id,pending?"暂存":"记录"),Key(thread),Key(turn)+(pending?".pending":".json"));
        }
        static string Ticket(string id,string receipt)
        {
            if(!Json.GuidText(receipt))throw new InvalidDataException("回执编号无效。");
            return Path.Combine(Root(id,"暂存"),receipt+".pending");
        }
        static string Journal(string id,string thread){return Path.Combine(Root(id,"轮次"),Key(thread)+".jsonl");}
        static Flow ReadFlow(string id,string path)
        {
            if(!File.Exists(path))return null;
            Places.CheckFolders(Path.GetDirectoryName(path));
            Flow flow=null;
            using(var file=Json.OpenShared(path))
            {
                string line;
                while((line=file.ReadLine())!=null)
                {
                    var e=Json.New().Deserialize<Boundary>(line);
                    if(e==null || !Places.Compare.Equals(Journal(id,e.Thread),path))throw new InvalidDataException("轮次日志归属不一致。");
                    if(flow==null)flow=new Flow{Thread=e.Thread};
                    flow.Add(e);
                }
            }
            if(flow==null)throw new InvalidDataException("轮次日志为空。");
            return flow;
        }
        static void CheckTime(Record record,Slot slot)
        {
            var start=DateTimeOffset.Parse(slot.Started);
            var end=slot.Success?DateTimeOffset.Parse(slot.Completed):DateTimeOffset.MaxValue;
            DateTimeOffset saved=DateTimeOffset.Parse(record.Recorded);
            if(saved<start || end<start)throw new InvalidDataException("登记时间早于本轮开始。");
            foreach(var f in record.Files)
            {
                DateTime created=DateTime.FromFileTimeUtc(f.Identity.Created);
                if(created<start.UtcDateTime || created>end.UtcDateTime || created>saved.UtcDateTime)
                    throw new InvalidDataException("文件的创建时间不在本轮内："+f.Path);
            }
        }
        static Record Bound(string id,Flow flow,Slot slot,Record draft)
        {
            if(draft==null || draft.Schema!=3 || draft.Harness!=id ||
                (draft.ThreadId!=null && (draft.ThreadId!=flow.Thread || draft.TurnId!=slot.Id || draft.Started!=slot.Started)))
                throw new InvalidDataException("暂存清单与实际轮次不一致。");
            Record.ValidateFiles(draft.Files);
            CheckTime(draft,slot);
            draft.ThreadId=flow.Thread;draft.TurnId=slot.Id;
            draft.Workspace=slot.Workspace;draft.Started=slot.Started;
            draft.Project=draft.Project??Path.GetFileName(slot.Workspace);
            draft.Title=draft.Title??flow.Title??("对话 "+flow.Thread);
            draft.Number=slot.Number;draft.Completed=slot.Completed;
            draft.Validate(Name(id,flow.Thread,slot.Id,!slot.Success),!slot.Success);
            return draft;
        }
        static Record Receipt(string id,Flow flow,Slot slot,string path)
        {
            Places.CheckFolders(Path.GetDirectoryName(path));
            var record=Bound(id,flow,slot,Json.Read<Record>(path));
            DateTimeOffset saved=DateTimeOffset.Parse(record.Recorded);
            if(slot.Success && saved>DateTimeOffset.Parse(slot.Completed))throw new InvalidDataException("回执晚于轮次完成时间。");
            return record;
        }
        internal static bool Promote(string id,Flow flow,Slot slot)
        {
            if(!slot.Success)return false;
            string final=Name(id,flow.Thread,slot.Id);
            if(File.Exists(final))return true;
            string pending=id=="dsh"?Name(id,flow.Thread,slot.Id,true):slot.Receipt==null?null:Ticket(id,slot.Receipt);
            if(pending==null || !File.Exists(pending))return false;
            var record=Receipt(id,flow,slot,pending);
            Alpha.Publish(pending,final,record);
            return true;
        }
        // 生命周期事件由客户端回调传入，禁止让模型在最终答复前自行宣布完成。
        internal static void Accept(string id,string thread,string turn,string action,string cwd,string receipt=null)
        {
            if(id=="dsh" || id==Platforms.Codex)throw new InvalidDataException("该平台必须使用原始会话日志。");
            string path=Journal(id,thread);
            Alpha.Locked("bridge-"+id,delegate
            {
                var flow=ReadFlow(id,path)??new Flow{Thread=thread};
                if(action=="start")
                {
                    if(turn==null)turn=Guid.NewGuid().ToString("D");
                    if(flow.Find(turn)!=null)return false;
                }
                else
                {
                    var target=turn==null?flow.Active:flow.Find(turn);
                    if(target==null || !target.Open)return false;
                    turn=target.Id;
                    if(action=="bind")
                    {
                        if(target.Receipt==receipt)return false;
                        if(target.Receipt!=null)throw new InvalidDataException("该轮已登记过其他清单。");
                        string file=Ticket(id,receipt);
                        var draft=Receipt(id,flow,target,file);
                        // 把回执固定到实际调用工具的这一轮，另一个会话不能再认领它。
                        Alpha.WriteDraft(file,draft);
                    }
                }
                var b=new Boundary{Thread=thread,Turn=turn,Action=action,Time=DateTimeOffset.UtcNow.ToString("o"),Receipt=receipt,
                    Workspace=action=="start"?Places.Clean(cwd):null};
                flow.Add(b);
                Places.MakeStore(Path.GetDirectoryName(path));
                if(File.Exists(path))Places.RequirePlain(path);
                using(var s=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read))
                {
                    FileGuard.RequireSinglePlainFile(s.SafeFileHandle,path);
                    if(s.Length>0){s.Seek(-1,SeekOrigin.End);if(s.ReadByte()!=10)throw new InvalidDataException("上一条事件尚未写完。");}
                    byte[] bytes=Json.Utf8.GetBytes(Json.Encode(b)+"\n");
                    s.Write(bytes,0,bytes.Length);s.Flush(true);
                }
                if(action=="done")Promote(id,flow,flow.Find(turn));
                return true;
            });
        }
        internal static string Register(string id,string thread,string turn,string project,string title,List<RecordedFile> files)
        {
            bool historical=thread!=null || turn!=null;
            if(historical && (thread==null || turn==null))throw new InvalidDataException("补登需要写明对话和轮次 ID。");
            var record=new Record{Schema=3,Harness=id,Project=project,Title=title,Files=files,Recorded=DateTimeOffset.UtcNow.ToString("o")};
            if(!historical && id!="dsh")
            {
                string code=Guid.NewGuid().ToString("D");
                string path=Ticket(id,code);
                if(!Directory.Exists(Root(id,"轮次")))throw new InvalidDataException("尚未收到该平台的轮次事件，请先在设置中查看接入说明。");
                Json.WriteNew(path,record);
                Record.ValidateFiles(Json.Read<Record>(path).Files);
                return "AlphaReceipt="+code+"\r\n已暂存 "+files.Count+" 个文件。等待平台回传本次工具结果和正常完成事件，未核实前不计入。";
            }
            if(!historical)thread=Environment.GetEnvironmentVariable("DSH_SESSION_ID");
            Flow native=id=="dsh"?Dsh.Read(thread):null;
            if(native!=null && (historical || native.Active!=null))Dsh.Enable(historical?null:native.Active.Started);
            string output=Alpha.Locked("bridge-"+id,delegate
            {
                var flow=native??ReadFlow(id,Journal(id,thread));
                var t=flow==null?null:historical?flow.Find(turn):flow.Active;
                if(t==null || (historical?!t.Success:!t.Open))throw new InvalidDataException("未能核实有效的用户轮次。");
                string final=Name(id,thread,t.Id),pending=Name(id,thread,t.Id,true);
                if(File.Exists(final)||File.Exists(pending)||t.Receipt!=null)
                    throw new IOException("这轮已有清单或回执，未覆盖。");
                Bound(id,flow,t,record);
                string target=historical?final:pending;
                Json.WriteNew(target,record);
                Json.Read<Record>(target).Validate(target,!historical);
                return (historical?"已归档第 "+t.Number+" 轮":"已暂存，确认正常完成后归档")+"，共 "+files.Count+" 个文件。"+target;
            });
            if(!historical)Dsh.FollowLater(thread,native.Active.Id);
            return output;
        }
        internal static IEnumerable<string> FilesIn(string dir,string pattern)
        {
            if(!Directory.Exists(dir))return new string[0];
            Places.CheckFolders(dir);
            return Directory.GetFiles(dir,pattern,SearchOption.TopDirectoryOnly);
        }
        internal static IEnumerable<string> Subdirs(string dir)
        {
            if(!Directory.Exists(dir))return new string[0];
            Places.CheckFolders(dir);
            return Directory.GetDirectories(dir).Where(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0);
        }
        internal static void Inspect(string id,Catalog data,Page page,CancellationToken stop)
        {
            if(id=="dsh"){Dsh.Inspect(data,page,stop);return;}
            var linked=new HashSet<string>(Places.Compare);
            foreach(string path in FilesIn(Root(id,"轮次"),"*.jsonl"))
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    Alpha.Locked("bridge-"+id,delegate{
                        Flow flow=ReadFlow(id,path);
                        foreach(var t in flow.Turns)
                        {
                            stop.ThrowIfCancellationRequested();
                            if(t.Receipt!=null)linked.Add(t.Receipt);
                            if(page==Page.Legacy)data.Folders(id).Add(t.Workspace);
                            InspectSlot(id,flow,t,data,page);
                        }
                        return true;
                    });
                }
                catch(Exception e){if(!Catalog.ReadProblem(e))throw;data.Warnings.Add(Platforms.Get(id).Name+"  "+path+"   "+e.Message);}
            }
            foreach(string path in FilesIn(Root(id,"暂存"),"*.pending"))
                if(!linked.Contains(Path.GetFileNameWithoutExtension(path)))
                {
                    data.Unfinished++;
                    if(page==Page.Legacy && File.Exists(path))
                    {
                        var unbound=Json.Read<Record>(path);
                        if(unbound==null || unbound.Harness!=id)throw new InvalidDataException("暂存清单与平台不符。");
                        Record.ValidateFiles(unbound.Files);
                        foreach(var f in unbound.Files)data.Known.Add(f.Path);
                    }
                    data.Warnings.Add(Platforms.Get(id).Name+"  未收到工具回执，清单未归档。请检查接入配置。\n"+path);
                }
        }
        internal static void InspectSlot(string id,Flow flow,Slot t,Catalog data,Page page)
        {
            if(t.Success)
            {
                if(!Promote(id,flow,t) && page==Page.Current)
                {
                    data.MissingCount++;
                    data.Warnings.Add(Platforms.Get(id).Name+"  ·  "+(flow.Title??flow.Thread)+"  ·  第 "+t.Number+" 轮已完成，清单未核实。\n对话 "+flow.Thread+"  轮次 "+t.Id);
                }
                return;
            }
            string pending=id=="dsh"?Name(id,flow.Thread,t.Id,true):t.Receipt==null?null:Ticket(id,t.Receipt);
            if(pending==null || !File.Exists(pending))return;
            data.Unfinished++;
            var draft=Receipt(id,flow,t,pending);
            var g=new Group{Harness=id,Project=draft.Project,Title=draft.Title,ThreadKey=flow.Thread,TurnKey=t.Id,
                Label=t.Rejected?"未正常完成 · 不计轮次":"进行中 · 不计轮次",Detail=t.Workspace,Location=t.Workspace,Time=DateTimeOffset.Parse(t.Started)};
            foreach(var item in draft.Files)
            {
                if(!data.Known.Add(item.Path) || page!=Page.Legacy || !t.Rejected)continue;
                var entry=Entry.Check(item.Path,item.Purpose,item.Identity,true);
                if(entry.Status!="已不存在")g.Add(entry);
            }
            if(g.Files.Count>0)data.Groups.Add(g);
        }
    }
}
