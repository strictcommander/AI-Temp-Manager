using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodexTemp
{
    public sealed class LogLine
    {
        public string Harness {get;set;}
        public string Event { get;set; }
        public string When { get;set; }
        public string Mode { get;set; }
        public int Total { get;set; }
        public string FileName { get;set; }
        public string FileId { get;set; }
        public string Origin { get;set; }
        public string Reason { get;set; }
        public string Status { get;set; }
        public long Bytes { get;set; }
        public long Allocated { get;set; }
        public Dictionary<string,long> FreeChanges { get;set; }
    }
    internal sealed class Audit : IJournal, IDisposable
    {
        // 一次勾选可能跨平台。先为涉及的每个目录打开日志，再允许执行第一项。
        readonly Dictionary<string,FileStream> streams=new Dictionary<string,FileStream>(Places.Compare);
        readonly Dictionary<string,int> totals=new Dictionary<string,int>(Places.Compare);
        readonly Dictionary<string,long> occupied=new Dictionary<string,long>(Places.Compare);
        internal Audit(Request request)
        {
            string name=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")+".jsonl";
            try
            {
                foreach(var batch in request.Items.GroupBy(item=>Storage.Logs(item.Harness),Places.Compare))
                {
                    Places.MakeStore(batch.Key);
                    var stream=new FileStream(Path.Combine(batch.Key,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                    streams.Add(batch.Key,stream);totals.Add(batch.Key,0);occupied.Add(batch.Key,0);
                    Write(stream,new LogLine {Event="begin",Mode=request.How==Disposition.Recycle?"移入回收站":"永久删除",Total=batch.Count()});
                }
            }
            catch{Dispose();throw;}
        }
        static void Write(FileStream stream,LogLine line)
        {
            line.When=DateTimeOffset.Now.ToString("o");
            byte[] b=Json.Utf8.GetBytes(Json.Encode(line)+"\n");stream.Write(b,0,b.Length);stream.Flush(true);
        }
        public void Result(Choice entry,string error)
        {
            string folder=Storage.Logs(entry.Harness);
            Write(streams[folder],new LogLine {Event="file",Harness=entry.Harness,FileName=entry.FilePath,FileId=entry.Stamp.Id,Origin=entry.Origin,
                Reason=error??entry.Purpose,Status=error==null?"成功":"失败",
                Bytes=entry.Stamp.Bytes,Allocated=entry.Stamp.Allocated});
            totals[folder]++;
            if(error==null)occupied[folder]+=entry.Stamp.Allocated;
        }
        internal void Finish(Summary summary)
        {
            foreach(var file in streams)
                Write(file.Value,new LogLine {Event="end",Status=summary.Stopped?"已停止":"已完成",
                    Total=totals[file.Key],Allocated=occupied[file.Key],FreeChanges=streams.Count==1?summary.FreeChanges:null});
        }
        public void Dispose(){foreach(var stream in streams.Values)stream.Dispose();}
        internal static string Changes(Dictionary<string,long> changes)
        {
            if(changes==null) return "";
            return String.Join("   ",changes.Select(x=>x.Key.TrimEnd('\\')+" "+(x.Value>=0?"+":"−")+SizeText.Format(Math.Abs(x.Value))));
        }
        // 同一路径可以再次产生新文件。只有本次登记之后的成功操作才算处理完成。
        internal static bool Handled(RecordedFile file,DateTimeOffset recorded,LogLine item)
        {
            DateTimeOffset when;
            return item!=null && item.Status=="成功" && Places.Compare.Equals(file.Path,item.FileName) &&
                DateTimeOffset.TryParse(item.When,CultureInfo.InvariantCulture,DateTimeStyles.None,out when) &&
                when>=recorded && file.Identity.Bytes==item.Bytes && file.Identity.Allocated==item.Allocated &&
                (String.IsNullOrEmpty(item.FileId) || Places.Compare.Equals(file.Identity.Id,item.FileId));
        }
        internal static void Read(Catalog catalog,CancellationToken stop,Dictionary<string,LogLine> completed=null)
        {
            var files=catalog.Clients.Where(id=>Storage.Current(id)!=null).Select(Storage.Logs).Distinct(Places.Compare)
                .SelectMany(dir=>Bridge.FilesIn(dir,"*.jsonl")).OrderByDescending(p=>Path.GetFileName(p));
            foreach(string file in files)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    using(var r=Json.OpenShared(file))
                    {
                        var parser=Json.New();
                        var header=parser.Deserialize<LogLine>(r.ReadLine()??"");
                        if(header==null || header.Event!="begin" ||
                           (header.Mode!="移入回收站" && header.Mode!="永久删除")) throw new InvalidDataException("日志开头无效");
                        var time=DateTimeOffset.Parse(header.When,CultureInfo.InvariantCulture).ToLocalTime();
                        var groups=new Dictionary<string,Group>();
                        var involved=new HashSet<string>();
                        string line; LogLine end=null;
                        while((line=r.ReadLine())!=null)
                        {
                            stop.ThrowIfCancellationRequested();
                            var item=parser.Deserialize<LogLine>(line);
                            if(item==null) throw new InvalidDataException("日志条目无效");
                            if(item.Event=="end"){end=item;break;}
                            if(item.Event!="file" || item.Bytes<0 || item.Allocated<0) throw new InvalidDataException("日志条目无效");
                            string path=Places.Clean(item.FileName);
                            string id=item.Harness??Platforms.Codex;
                            involved.Add(id);
                            if(!catalog.Includes(id) || Storage.Current(id)==null ||
                               !Places.Compare.Equals(Storage.Logs(id),Path.GetDirectoryName(file)))continue;
                            if(completed!=null)
                            {
                                if(item.Status=="成功")
                                {
                                    LogLine prior;
                                    var when=DateTimeOffset.Parse(item.When,CultureInfo.InvariantCulture);
                                    if(!completed.TryGetValue(path,out prior) || when>DateTimeOffset.Parse(prior.When,CultureInfo.InvariantCulture))
                                        completed[path]=item;
                                }
                                continue;
                            }
                            Group group;
                            if(!groups.TryGetValue(id,out group))
                                groups[id]=group=new Group{Harness=id,Project=time.ToString("yyyy 年 MM 月"),ThreadKey=file,
                                    Title=time.ToString("MM-dd  HH:mm:ss")+"    "+header.Mode,TurnKey=file,Time=time,Detail=file};
                            group.Add(new Entry {PathName=path,Bytes=item.Bytes,Allocated=item.Allocated,
                                Purpose=item.Reason,Status=item.Status,Note=item.Origin+"   "+item.Reason});
                        }
                        if(completed!=null)continue;
                        foreach(Group group in groups.Values)
                        {
                            int ok=group.Files.Count(e=>e.Status=="成功");
                            group.Label=(end==null?"执行中或未完整结束":end.Status)+"   成功 "+ok+" / "+group.Files.Count;
                            group.Detail=header.Mode+"   "+(header.Mode=="移入回收站"?"移入回收站未释放空间":
                                "成功文件原占用 "+SizeText.Format(group.Files.Where(e=>e.Status=="成功").Sum(e=>e.Allocated)))+
                                (end==null || involved.Count>1 || end.FreeChanges==null ? "" : "   操作期间磁盘可用空间变化（含其他程序）  "+Changes(end.FreeChanges));
                            catalog.Groups.Add(group);
                        }
                    }
                }
                catch(Exception ex){if(!Catalog.ReadProblem(ex))throw;catalog.Warnings.Add(file+"  "+ex.Message);}
            }
        }
    }
    internal static class SizeText
    {
        internal static string Format(long value)
        {
            string[] units={"B","KiB","MiB","GiB","TiB","PiB"};
            double size=value; int unit=0;
            while(size>=1024 && unit<units.Length-1){size/=1024;unit++;}
            return size.ToString(unit==0?"0":"0.##",CultureInfo.InvariantCulture)+" "+units[unit];
        }
    }
}
