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
        public string parent_turn_id {get;set;}
        public string parent_thread_id {get;set;}
        public string root_thread_id {get;set;}
        public DelegationItem item {get;set;}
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
        public string parent_thread_id {get;set;}
        public string root_thread_id {get;set;}
        public string turn_trigger {get;set;}
    }
    public sealed class DelegationItem
    {
        public string kind {get;set;}
        public string @namespace {get;set;}
        public string type {get;set;}
        public string output {get;set;}
    }
    internal sealed class Turn
    {
        internal string Id,Started,Completed,RootId,ParentId,ParentThreadId,RootThreadId,Trigger;
        internal HashSet<string> Senders;
        internal bool IsUser,Rejected;
        internal int Number;
        internal bool Delegated {get {return !IsUser && (RootId!=null || ParentId!=null) && !Places.Compare.Equals(Id,RootId);}}
        internal bool Finished {get {return !Rejected && Completed!=null;}}
        internal bool Success {get {return IsUser && Finished;}}

        // 上下游声明不一致时，不能从两个编号中任选一个。
        internal void Check(ref string field,string value)
        {
            if(String.IsNullOrEmpty(value))return;
            if(!Json.GuidText(value) || (field!=null && !Places.Compare.Equals(field,value)))Rejected=true;
            else field=value;
        }
        internal void Link(TurnData p)
        {
            Check(ref RootId,p.root_turn_id);
            Check(ref ParentId,p.parent_turn_id);
            Check(ref ParentThreadId,p.parent_thread_id);
            Check(ref RootThreadId,p.root_thread_id);
            var a=p.turn_attribution;
            if(a==null)return;
            Check(ref Id,a.turn_id);
            Check(ref RootId,a.root_turn_id);
            Check(ref ParentId,a.parent_turn_id);
            Check(ref ParentThreadId,a.parent_thread_id);
            Check(ref RootThreadId,a.root_thread_id);
        }
    }

    // 每个对话独立重建状态。计数只由同一用户轮次的开始和成功结束事件决定。
    internal sealed class Timeline
    {
        readonly List<Turn> ordered=new List<Turn>();
        readonly Dictionary<string,Turn> index=new Dictionary<string,Turn>(Places.Compare);
        internal Turn Last {get {return ordered.LastOrDefault();}}
        internal Turn Current()
        {
            string id=Environment.GetEnvironmentVariable("CODEX_TURN_ID");
            return String.IsNullOrEmpty(id)?Last:Find(id);
        }
        internal IEnumerable<Turn> Complete {get{return ordered.Where(t=>t.Success);}}
        internal Turn Find(string id){Turn t;return id!=null && index.TryGetValue(id,out t)?t:null;}
        static readonly HashSet<string> Kinds=new HashSet<string>(new[]{"task_started","task_complete","turn_aborted",
            "task_aborted","task_failed","turn_failed","turn_cancelled","task_cancelled","task_interrupted",
            "turn_interrupted","error"},StringComparer.Ordinal);
        // 只预筛事件，不依赖 timestamp、ordinal、type、payload 的先后顺序。
        // 即使嵌套对象同名，反序列化后也会核对真正的顶层类型及 payload.type。
        static readonly Regex EventPattern=new Regex(
            @"""type""\s*:\s*""(?:"+String.Join("|",Kinds.ToArray())+@")""",
            RegexOptions.CultureInvariant|RegexOptions.Compiled);
        static readonly Regex SourceThread=new Regex(
            @"^\s*<codex_delegation>\s*<source_thread_id>([a-fA-F0-9-]{36})</source_thread_id>",
            RegexOptions.CultureInvariant);
        static bool Root(TurnData p)
        {
            var a=p.turn_attribution;
            return String.IsNullOrEmpty(p.parent_turn_id) &&
                (String.IsNullOrEmpty(p.root_turn_id) || Places.Compare.Equals(p.root_turn_id,p.turn_id)) &&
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
            if(p.type=="item_completed")
            {
                // 只认平台带有本轮编号的转交事件，不从聊天正文提取来源。
                Turn recipient=Find(id);
                var item=p.item;
                if(recipient==null || !recipient.Delegated || item==null || item.kind!="delegation" ||
                    item.@namespace!="codex_app" || item.type!="FunctionCallOutput")return;
                var match=SourceThread.Match(item.output??"");
                // 同一轮可能陆续收到多个对话的消息。发送方仅作候选，须再核实上级轮次编号。
                if(match.Success && Json.GuidText(match.Groups[1].Value))
                {
                    if(recipient.Senders==null)recipient.Senders=new HashSet<string>(Places.Compare);
                    recipient.Senders.Add(match.Groups[1].Value);
                }
                return;
            }
            if(!Kinds.Contains(p.type))return;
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
                turn=new Turn {Id=id,Started=e.timestamp,IsUser=!Ownership.Subagent(source) && Root(p),
                    Trigger=p.turn_attribution==null?null:p.turn_attribution.turn_trigger};
                turn.Link(p);
                if(turn.IsUser)turn.Check(ref turn.RootId,id);
                if(Places.Compare.Equals(turn.Id,turn.ParentId))turn.Rejected=true;
                ordered.Add(turn); index.Add(id,turn);return;
            }
            if(turn==null) return;
            if(p.type!="task_complete") {turn.Rejected=true;return;}
            bool delegated=turn.Delegated;
            turn.Link(p);
            if((!turn.IsUser && !delegated) || (turn.IsUser && !Root(p)) || p.error!=null || p.success==false || (p.status!=null &&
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
            bool skip=false,recognized=false,header=false;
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
                            string prefix=line.ToString();
                            header=String.IsNullOrEmpty(source) && result.Last==null &&
                                prefix.IndexOf("\"session_meta\"",StringComparison.Ordinal)>=0;
                            recognized=header || ((prefix.IndexOf("\"event_msg\"",StringComparison.Ordinal)>=0 ||
                                prefix.TrimStart().StartsWith("{\"payload\"",StringComparison.Ordinal)) &&
                                (EventPattern.IsMatch(prefix) ||
                                (prefix.IndexOf("\"item_completed\"",StringComparison.Ordinal)>=0 &&
                                prefix.IndexOf("\"delegation\"",StringComparison.Ordinal)>=0)));
                            skip=!recognized;
                        }
                    }
                    if(recognized && pos<stop)
                    {
                        if(line.Length+stop-pos>67108864)throw new InvalidDataException("单条轮次事件过长。");
                        line.Append(buffer,pos,stop-pos);
                    }
                    if(end<0)break;
                    if(header && Ownership.HasAgentSource(line.ToString()))source="subagent";
                    else if(recognized && !header)result.Accept(parser.Deserialize<TurnEvent>(line.ToString()),source);
                    skip=recognized=header=false;line.Clear();pos=end+1;
                }
            }
            // 活跃日志最后一行可能仍在追加，只消费以换行结束的完整事件。
            int n=0;foreach(var turn in result.Complete)turn.Number=++n;
            return result;
        }
    }
}
