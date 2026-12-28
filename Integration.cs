using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace CodexTemp
{
    internal sealed class Integration
    {
        public string Folder {get;set;}
        public string DefaultFolder {get;set;}
        public string Harness {get;set;}
        public string Path {get;set;}
        public string Text {get;set;}
        public string HookPath {get;set;}
        public string Hook {get;set;}
        public string Instructions {get;set;}
        static string UserFile(string part){return System.IO.Path.Combine(Places.User,part);}
        static string JsonConfig(string id,string command)
        {
            var handler=new {type="command",command=command,timeout=15};
            var common=new[]{new {hooks=new[]{handler}}};
            var events=new Dictionary<string,object>();
            if(id=="cursor")
            {
                foreach(var name in new[]{"beforeSubmitPrompt","afterShellExecution","stop"})
                    events[name]=new[]{new {command=command}};
                return Json.Encode(new {version=1,hooks=events});
            }
            if(id=="antigravity")
            {
                events["PreInvocation"]=new[]{handler};
                events["PostToolUse"]=new[]{new {matcher="run_command",hooks=new[]{handler}}};
                events["Stop"]=new[]{handler};
                return Json.Encode(new {AlphaTempManager=events});
            }
            events["UserPromptSubmit"]=common;
            events["PostToolUse"]=new[]{new {matcher="Bash|PowerShell|Shell|RunCommand",hooks=new[]{handler}}};
            events["Stop"]=common;
            if(id!="trae")events["StopFailure"]=common;
            if(id=="claude")events["Interrupt"]=common;
            if(id!="trae")events["SessionEnd"]=common;
            if(id=="trae")return Json.Encode(new {version=1,hooks=events});
            return Json.Encode(new {hooks=events});
        }
        internal static Integration Describe(string id,string program=null)
        {
            string exe=Assembly.GetExecutingAssembly().Location;
            string home=Platforms.Home(id,program);
            var cfg=new Integration{Folder=Storage.Current(id),DefaultFolder=Platforms.DefaultFolder(id,program),Harness=id,Text=Setup.Rule(exe,id)};
            switch(id)
            {
                case Platforms.Codex:
                    cfg.Path=Setup.RulePath;
                    cfg.Instructions="保存规则后新开对话。使用 Codex 自带的会话日志，无需添加回调。";
                    return cfg;
                case "dsh":
                    cfg.Path=System.IO.Path.Combine(home,"AGENTS.md");
                    cfg.Instructions="保存规则后在 DSH 新开对话。登记器读取当前主对话的 v4 日志，使用 DSH 自带的 Node.js，无需添加回调。";
                    return cfg;
                case "cursor":
                    cfg.Path="Cursor 设置 → Rules → User Rules";
                    cfg.HookPath=UserFile(@".cursor\hooks.json");
                    break;
                case "claude":
                    cfg.Path=System.IO.Path.Combine(home,"CLAUDE.md");
                    cfg.HookPath=System.IO.Path.Combine(home,"settings.json");
                    break;
                case "trae":
                    cfg.Path="TRAE 设置 → 规则 → 用户规则";
                    cfg.HookPath=System.IO.Path.Combine(home,"hooks.json");
                    break;
                case "workbuddy":
                    cfg.Path=UserFile(@".codebuddy\CODEBUDDY.md");
                    cfg.HookPath=UserFile(@".codebuddy\settings.json");
                    break;
                case "opencode":
                    cfg.Path=System.IO.Path.Combine(home,"AGENTS.md");
                    cfg.HookPath=System.IO.Path.Combine(home,@"plugins\alpha-temp.js");
                    cfg.Hook=Dsh.Resource("OpenCode.js").Replace("__ALPHA_EXE__",Json.Encode(exe));
                    cfg.Instructions="将下方插件保存到指定位置，保留其他插件。需要支持执行事件的 OpenCode 2 和 @opencode/plugin。";
                    return cfg;
                case "antigravity":
                    cfg.Path=UserFile(@".gemini\config\rules\alpha-temp.md");
                    cfg.HookPath=UserFile(@".gemini\config\hooks.json");
                    break;
                default:throw new ArgumentException("未识别的平台。");
            }
            cfg.Instructions="将回调配置合并到下方文件，保留原有设置。新开对话后生效。";
            if(id=="trae")cfg.Instructions+=" 请核对客户端显示的全局 Hooks 路径。";
            if(id=="workbuddy")cfg.Instructions+=" 需支持 CodeBuddy 兼容回调的版本。";
            cfg.Hook=JsonConfig(id,"\""+exe.Replace('\\','/')+"\" hook --harness "+id);
            return cfg;
        }
    }
}
