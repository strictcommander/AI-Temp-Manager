using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodexTemp
{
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
        public string root_turn_id {get;set;}
        public string status {get;set;}
        public string reason {get;set;}
        public object error {get;set;}
        public bool? success {get;set;}
        public Attribution turn_attribution {get;set;}
    }
    public sealed class Attribution
    {
        public string turn_id {get;set;}
        public string root_turn_id {get;set;}
        public string parent_turn_id {get;set;}
        public string turn_trigger {get;set;}
    }
    internal sealed class Turn
    {
        internal string Id,Started,Completed;
        internal bool IsUser,Rejected;
        internal int Number;
        internal bool Success {get {return IsUser && !Rejected && Completed!=null;}}
    }

    // 每个对话独立重建状态。计数只由同一用户轮次的开始和成功结束事件决定。
    internal sealed class Timeline
    {
        readonly List<Turn> ordered=new List<Turn>();
        readonly Dictionary<string,Turn> index=new Dictionary<string,Turn>(Places.Compare);
        internal Turn Last {get {return ordered.LastOrDefault();}}
        internal IEnumerable<Turn> Complete {get{return ordered.Where(t=>t.Success);}}
        internal Turn Find(string id){Turn t;return id!=null && index.TryGetValue(id,out t)?t:null;}
        static readonly Regex EventPattern=new Regex(
            @"^\s*\{(?:\s*""(?:timestamp|ordinal)""\s*:\s*(?:""[^""]*""|\d+)\s*,)*\s*""type""\s*:\s*""event_msg""\s*,\s*""payload""\s*:\s*\{\s*""type""\s*:\s*""(task_started|task_complete|turn_aborted|task_aborted|task_failed|turn_failed|turn_cancelled|task_cancelled|task_interrupted|turn_interrupted|error)""",
            RegexOptions.CultureInvariant|RegexOptions.Compiled);
        static bool Root(TurnData p)
        {
            var a=p.turn_attribution;
            return (String.IsNullOrEmpty(p.root_turn_id) || Places.Compare.Equals(p.root_turn_id,p.turn_id)) &&
                (a==null || (String.IsNullOrEmpty(a.parent_turn_id) &&
                (String.IsNullOrEmpty(a.root_turn_id) || Places.Compare.Equals(a.root_turn_id,p.turn_id)) &&
                (String.IsNullOrEmpty(a.turn_id) || Places.Compare.Equals(a.turn_id,p.turn_id)) &&
                a.turn_trigger!="app_tool_send_message" && a.turn_trigger!="app_tool_create_thread" &&
                a.turn_trigger!="send_user_message_async_question"));
        }
        void Accept(TurnEvent e,string source)
        {
            if(e==null || e.type!="event_msg" || e.payload==null) return;
            TurnData p=e.payload; string id=p.turn_id;
            if(!Json.GuidText(id))
            {
                if(p.type!="task_complete" && p.type!="task_started" && Last!=null && Last.Completed==null)
                    Last.Rejected=true;
                return;
            }
            Turn turn=Find(id);
            DateTimeOffset timestamp;
            if(!DateTimeOffset.TryParse(e.timestamp,out timestamp))throw new InvalidDataException("轮次事件缺少有效时间。");
            if(p.type=="task_started")
            {
                if(turn!=null){turn.Rejected=true;return;}
                turn=new Turn {Id=id,Started=e.timestamp,IsUser=source!="subagent" && Root(p)};
                ordered.Add(turn); index.Add(id,turn);return;
            }
            if(turn==null) return;
            if(p.type!="task_complete") {turn.Rejected=true;return;}
            if(!Root(p) || p.error!=null || p.success==false || (p.status!=null &&
                p.status!="completed" && p.status!="success" && p.status!="succeeded") ||
                (!String.IsNullOrEmpty(p.reason) && p.reason!="completed" && p.reason!="success" && p.reason!="stop") ||
                timestamp < DateTimeOffset.Parse(turn.Started))
            {turn.Rejected=true;return;}
            if(turn.Completed==null && !turn.Rejected) turn.Completed=e.timestamp;
        }
        internal static Timeline Read(TextReader input,string source,CancellationToken cancel)
        {
            var result=new Timeline();
            var parser=Json.New();
            char[] buffer=new char[65536];var line=new StringBuilder(1024);
            bool skip=false,recognized=false;
            int total;
            while((total=input.Read(buffer,0,buffer.Length))>0)
            {
                cancel.ThrowIfCancellationRequested();
                int pos=0;
                while(pos<total)
                {
                    int end=Array.IndexOf(buffer,'\n',pos,total-pos);
                    int stop=end<0?total:end;
                    if(!skip && !recognized)
                    {
                        int take=Math.Min(stop-pos,1024-line.Length);
                        line.Append(buffer,pos,take);pos+=take;
                        if(line.Length>=1024 || end>=0)
                        {
                            recognized=EventPattern.IsMatch(line.ToString());
                            skip=!recognized;
                        }
                    }
                    if(recognized && pos<stop)
                    {
                        if(line.Length+stop-pos>67108864)throw new InvalidDataException("单条轮次事件过长。");
                        line.Append(buffer,pos,stop-pos);
                    }
                    if(end<0)break;
                    if(recognized)result.Accept(parser.Deserialize<TurnEvent>(line.ToString()),source);
                    skip=recognized=false;line.Clear();pos=end+1;
                }
            }
            // 活跃日志最后一行可能仍在追加，只消费以换行结束的完整事件。
            int n=0;foreach(var turn in result.Complete)turn.Number=++n;
            return result;
        }
    }
}
