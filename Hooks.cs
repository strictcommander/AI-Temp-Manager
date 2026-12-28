using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodexTemp
{
    internal static class Hooks
    {
        // 回执只从工具的结果字段读取。绝不在提示词、历史消息或输入命令中搜索。
        static readonly Regex Marker=new Regex(@"(?m)^[ \t]*AlphaReceipt=([0-9a-fA-F-]{36})[ \t]*\r?$",RegexOptions.CultureInvariant);
        static string Text(Dictionary<string,object> data,string key)
        {
            object o;
            return data.TryGetValue(key,out o) && o!=null ? Convert.ToString(o,CultureInfo.InvariantCulture) : null;
        }
        static string Value(Dictionary<string,object> data,string key)
        {
            string value=Text(data,key);
            return String.IsNullOrWhiteSpace(value)?null:value;
        }
        static string Folder(Dictionary<string,object> input)
        {
            string cwd=Value(input,"cwd");
            if(cwd==null)
            {
                object paths;
                if(input.TryGetValue("workspace_roots",out paths)||input.TryGetValue("workspacePaths",out paths))
                {
                    object[] roots=paths as object[];
                    if(roots!=null && roots.Length==1)cwd=roots[0] as string;
                }
            }
            if(cwd==null)throw new InvalidDataException("平台未提供唯一的工作目录。");
            if(cwd.StartsWith(@"\\?\",StringComparison.Ordinal))cwd=cwd.Substring(4);
            return Places.Clean(cwd.Replace('/','\\').TrimEnd('\\'));
        }
        static IEnumerable<string> Outputs(object result)
        {
            if(result is string){yield return (string)result;yield break;}
            var map=result as Dictionary<string,object>;
            if(map!=null)
            {
                foreach(string key in new[]{"stdout","output","text","content","result"})
                {
                    object field;
                    if(map.TryGetValue(key,out field))
                        foreach(string s in Outputs(field))yield return s;
                }
            }
            var list=result as object[];
            if(list!=null)foreach(var o in list)foreach(string s in Outputs(o))yield return s;
        }
        static string Receipt(Dictionary<string,object> d,string name)
        {
            object result;
            if(!d.TryGetValue(name,out result))return null;
            var codes=Outputs(result).SelectMany(s=>Marker.Matches(s).Cast<Match>())
                .Select(m=>m.Groups[1].Value).Where(Json.GuidText).Distinct().ToArray();
            if(codes.Length>1)throw new InvalidDataException("单次工具调用包含多份清单，无法确定归属。");
            return codes.SingleOrDefault();
        }
        internal static string Handle(string id,string json)
        {
            if(String.IsNullOrWhiteSpace(json) || json.Length>16777216)throw new InvalidDataException("无效的回调数据。");
            var d=Json.New().Deserialize<Dictionary<string,object>>(json);
            if(d==null)throw new InvalidDataException("回调为空。");
            string thread=Value(d,"session_id"), turn=Value(d,"turn_id")??Value(d,"prompt_id");
            string ev=Value(d,"hook_event_name"), action=null, field="tool_response";
            string ok="{}";
            if(Value(d,"agent_id")!=null || Value(d,"parent_session_id")!=null || Text(d,"is_subagent")=="True")return ok;
            bool failed=Value(d,"error")!=null || Text(d,"interrupted")=="True" || Text(d,"cancelled")=="True";
            string status=Value(d,"status");
            if(status!=null && status!="completed" && status!="success" && status!="stop")failed=true;
            switch(id)
            {
                case "cursor":
                    thread=Value(d,"conversation_id");turn=Value(d,"generation_id");field="output";
                    if(ev=="beforeSubmitPrompt"){action="start";ok="{\"continue\":true}";}
                    else if(ev=="afterShellExecution")action="bind";
                    else if(ev=="stop")action=!failed && status=="completed"?"done":"cancel";
                    if(turn==null)throw new InvalidDataException("Cursor 未提供生成编号。");
                    break;
                case "antigravity":
                    thread=Value(d,"conversationId");ev=Value(d,"hookEventName");field="result";
                    if(Value(d,"rootConversationId")!=null && thread!=Text(d,"rootConversationId"))return ok;
                    if(ev=="PreInvocation" && Text(d,"invocationNum")=="0")action="start";
                    if(ev=="PostToolUse")action="bind";
                    if(ev=="Stop")
                    {
                        ok="{\"decision\":\"stop\"}";
                        if(Text(d,"terminationReason")!="NO_TOOL_CALL" || failed)action="cancel";
                        else if(Text(d,"fullyIdle")=="True")action="done";
                    }
                    break;
                case "claude":
                case "workbuddy":
                case "trae":
                    if(ev=="UserPromptSubmit")
                    {
                        if(Text(d,"is_automatic")=="True" || Text(d,"is_meta")=="True" || Text(d,"is_synthetic")=="True")return ok;
                        action="start";
                    }
                    else if(ev=="PostToolUse")action="bind";
                    else if(ev=="Stop")action=failed?"cancel":"done";
                    else if(ev=="StopFailure" || ev=="Interrupt" || ev=="SessionEnd")action="cancel";
                    break;
                case "opencode":
                    if(turn==null)throw new InvalidDataException("OpenCode 未提供用户消息编号。");
                    if(ev=="chat.message")action="start";
                    if(ev=="tool.execute.after"){action="bind";field="output";}
                    if(ev=="session.idle")action=!failed && status=="stop"?"done":"cancel";
                    if(ev=="session.error")action="cancel";
                    break;
                default:throw new InvalidDataException("该平台不使用此回调。");
            }
            if(action==null)return ok;
            string code=null;
            if(action=="bind")
            {
                if(failed)return ok;
                code=Receipt(d,field);
                if(code==null)return ok;
            }
            if(thread==null)throw new InvalidDataException("回调没有提供对话编号。");
            Bridge.Accept(id,thread,turn,action,action=="start"?Folder(d):null,code);
            return ok;
        }
    }
}
