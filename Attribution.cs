using System;
using System.Collections.Generic;
using System.IO;

namespace CodexTemp
{
    internal sealed class Owner
    {
        internal Session Session,Waiting;
        internal Turn Turn;
        internal bool Delegated,Ready;
    }

    // 自动查找和指定归属使用同一份验证逻辑。转交发生在不同的对话中，
    // 父轮可以比子任务先结束，不能按时间接近、标题或项目名称猜测。
    internal static class Ownership
    {
        public sealed class SpawnMeta
        {
            public string parent_thread_id {get;set;}
            public object source {get;set;}
            internal object Field(params string[] keys)
            {
                object value=source;
                foreach(var key in keys)
                {
                    var obj=value as IDictionary<string,object>;
                    if(obj==null || !obj.TryGetValue(key,out value))return null;
                }
                return value;
            }
        }
        public sealed class SpawnHeader { public SpawnMeta payload {get;set;} }
        internal static bool Subagent(string source)
        {
            return Places.Compare.Equals(source,"subagent") || Places.Compare.Equals(source,"sub_agent") ||
                Places.Compare.Equals(source,"sub-agent");
        }
        internal static bool HasAgentSource(string line)
        {
            var m=Json.New().Deserialize<SpawnHeader>(line).payload;
            return m!=null && (Subagent(m.source as string) || m.Field("subagent")!=null);
        }

        internal static Owner Resolve(Session source,Turn turn)
        {
            return Trace(source,turn,null,null);
        }
        internal static Owner Verify(Session source,Turn turn,Session root,Turn owner)
        {
            if(root==null || owner==null || !owner.IsUser || owner.Rejected)
                throw new InvalidDataException("指定的原用户轮次无法核实。");
            return Trace(source,turn,root,owner);
        }

        static string ParentThread(Session source,Turn slot)
        {
            if(slot.ParentThreadId!=null || (!Subagent(source.ThreadSource) && source.ThreadSource!=null))return slot.ParentThreadId;
            using(var reader=Json.OpenShared(source.Source))
            {
                var header=Json.New().Deserialize<SpawnHeader>(reader.ReadLine());
                var m=header.payload;
                string nested=m.Field("subagent","thread_spawn","parent_thread_id") as string;
                if(m.parent_thread_id!=null && nested!=null && !Places.Compare.Equals(m.parent_thread_id,nested))
                    throw new InvalidDataException("子任务记录中的父对话编号冲突。");
                return m.parent_thread_id??nested;
            }
        }

        static IEnumerable<Session> Candidates(HashSet<string> senders)
        {
            if(senders!=null)
            {
                foreach(string sender in senders)yield return Session.ById(sender);
                yield break;
            }
            foreach(string path in Session.Paths("rollout-*.jsonl"))
            {
                var session=Session.Read(path);
                if(!Subagent(session.ThreadSource))yield return session;
            }
        }

        static Session Locate(string id,string thread,HashSet<string> senders,Session expected,Turn owner,out Turn slot)
        {
            if(!Json.GuidText(id))throw new InvalidDataException("转交记录缺少上级轮次编号。");
            if(owner!=null && Places.Compare.Equals(owner.Id,id))
            {
                if((thread!=null && !Places.Compare.Equals(expected.Id,thread)) ||
                    (thread==null && senders!=null && !senders.Contains(expected.Id)))
                    throw new InvalidDataException("转交记录与指定的原对话不符。");
                slot=owner;
                return expected;
            }
            if(thread!=null)
            {
                var session=Session.ById(thread);
                slot=session.Turns().Find(id);
                return session;
            }

            // 老日志只有轮次编号。仅匹配实际开始事件，子代理继承的历史不能作为父轮证据。
            Session found=null;slot=null;
            foreach(var candidate in Candidates(senders))
            {
                var t=candidate.Turns().Find(id);
                if(t==null || (!t.IsUser && !t.Delegated))continue;
                if(found!=null)throw new InvalidDataException("上级轮次出现在多个对话中，请核实原对话编号。");
                found=candidate;
                slot=t;
            }
            if(found==null)throw new InvalidDataException("未找到转交指向的原始轮次。");
            return found;
        }

        static Owner Trace(Session source,Turn turn,Session expected,Turn owner)
        {
            if(source==null || turn==null || turn.Rejected || (!turn.IsUser && !turn.Delegated))
                throw new InvalidDataException("无法核实本轮或转交来源，已停止登记。");
            bool ready=true,delegated=turn.Delegated;
            Session waiting=null;
            var visited=new HashSet<string>(Places.Compare);
            string rootId=turn.RootId,rootThread=turn.RootThreadId;
            while(!turn.IsUser)
            {
                if(!turn.Delegated || turn.Rejected || !visited.Add(turn.Id))
                    throw new InvalidDataException("转交链出现循环或无效任务。");
                if(rootId!=null && turn.RootId!=null && !Places.Compare.Equals(turn.RootId,rootId) ||
                    rootThread!=null && turn.RootThreadId!=null && !Places.Compare.Equals(turn.RootThreadId,rootThread))
                    throw new InvalidDataException("转交链中的原用户轮次不一致。");
                rootId=rootId??turn.RootId;
                rootThread=rootThread??turn.RootThreadId;
                ready &= turn.Finished;
                if(!turn.Finished && waiting==null)waiting=source;
                string parent=turn.ParentId??rootId;
                string thread=ParentThread(source,turn);
                if(Places.Compare.Equals(parent,rootId))thread=thread??rootThread;
                Turn next;
                var session=Locate(parent,thread,turn.Senders,expected,owner,out next);
                if(next==null || next.Rejected || DateTimeOffset.Parse(next.Started)>DateTimeOffset.Parse(turn.Started))
                    throw new InvalidDataException("无法核实转交的上级任务，或上级任务已失败、中断。");
                source=session;
                turn=next;
            }
            if(Subagent(source.ThreadSource) || (rootId!=null && !Places.Compare.Equals(turn.Id,rootId)) ||
                (rootThread!=null && !Places.Compare.Equals(source.Id,rootThread)) ||
                (owner!=null && (!Places.Compare.Equals(expected.Id,source.Id) || !Places.Compare.Equals(owner.Id,turn.Id))) ||
                (delegated && (turn.Trigger??"").StartsWith("automation_",StringComparison.Ordinal)))
                throw new InvalidDataException("转交记录与原用户轮次不符。");
            return new Owner {Session=source,Turn=turn,Delegated=delegated,Ready=ready && turn.Success,
                Waiting=waiting??(turn.Success?null:source)};
        }
    }
}
