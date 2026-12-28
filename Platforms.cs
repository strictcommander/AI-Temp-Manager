using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexTemp
{
    // 注册表、进程和 PATH 只提供查找位置。必须命中实际程序，旧的用户数据目录不算安装。
    internal sealed class Client
    {
        internal readonly string Id, Name, TempName;
        internal readonly string[] Executables, Folders, Packages;
        internal Client(string id,string name,string temp,string executables,string folders,string npm="")
        {
            Id=id;Name=name;TempName=temp;
            Executables=executables.Split('|');Folders=folders.Split('|');
            Packages=npm.Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries);
        }
    }
    internal sealed class Installed
    {
        internal Client Client;
        internal string PathName;
        internal string Id {get{return Client.Id;}}
        internal string Name {get{return Client.Name;}}
    }
    internal static class Platforms
    {
        internal const string All="all", Codex="codex";
        internal static readonly Client[] Supported={
            new Client(Codex,"Codex","Codex","Codex.exe","Codex|OpenAI\\Codex",@"@openai\codex"),
            new Client("claude","Claude Code","Claude","claude.exe","Claude Code",@"@anthropic-ai\claude-code"),
            new Client("cursor","Cursor","Cursor","Cursor.exe|cursor-agent.exe","Cursor|Anysphere\\Cursor"),
            new Client("workbuddy","WorkBuddy","WorkBuddy","WorkBuddy.exe|workbuddy-cli.exe","WorkBuddy|Tencent\\WorkBuddy"),
            new Client("dsh","DeepSeek Harness (DSH)","DSH","DeepSeek Harness.exe|dsh.exe","DeepSeek Harness|DSH",@"@deepseek-ai\dsh"),
            new Client("opencode","OpenCode","OpenCode","OpenCode.exe|opencode-cli.exe|opencode-desktop.exe","OpenCode|opencode-desktop","opencode-ai"),
            new Client("trae","TRAE","Trae","Trae.exe|Trae CN.exe|TRAE SOLO.exe|TRAE SOLO CN.exe","Trae|Trae CN|TRAE SOLO|TRAE SOLO CN"),
            new Client("antigravity","Antigravity","Antigravity","Antigravity.exe|Antigravity IDE.exe|antigravity-cli.exe|agy.exe","Antigravity|Google\\Antigravity|Antigravity IDE")
        };
        internal static Client Get(string id)
        {
            Client value=Supported.FirstOrDefault(x=>x.Id==id);
            if(value==null)throw new ArgumentException("未知平台，请使用 installed --json 中列出的平台 ID。");
            return value;
        }
        // 预填用户级主目录，不能向受安装程序管理的可执行文件目录写入清单。
        internal static bool IsStandardHome(string id,string path)
        {
            if(id==Codex || id=="dsh" || id=="claude")
                return Places.Compare.Equals(path,Path.Combine(Places.User,"."+id));
            if(id=="opencode")return Places.Compare.Equals(path,Path.Combine(Places.User,@".config\opencode"));
            return Places.Compare.Equals(path,Home(id)) || id=="trae" && Places.Compare.Equals(path,Home(id,"Trae CN.exe"));
        }
        internal static string Home(string id,string program=null)
        {
            string relative,variable=null;
            switch(id)
            {
                case Codex:return Places.Codex;
                case "dsh":return Dsh.Home;
                case "claude":relative=".claude";variable="CLAUDE_CONFIG_DIR";break;
                case "cursor":relative=".cursor";break;
                case "workbuddy":relative=".workbuddy";break;
                case "opencode":
                    string home=Environment.GetEnvironmentVariable("OPENCODE_CONFIG_DIR");
                    string xdg=Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                    return Places.Clean((home??Path.Combine(xdg??Path.Combine(Places.User,".config"),"opencode")).TrimEnd('\\'));
                case "trae":
                    string app=Path.GetFileNameWithoutExtension(program??"");
                    relative=app.EndsWith(" CN",StringComparison.OrdinalIgnoreCase)?".trae-cn":".trae";break;
                case "antigravity":relative=@".gemini\antigravity";break;
                default:throw new ArgumentException("未识别的平台。");
            }
            string configured=variable==null?null:Environment.GetEnvironmentVariable(variable);
            return Places.Clean((configured??Path.Combine(Places.User,relative)).TrimEnd('\\'));
        }
        internal static string DefaultFolder(string id,string program=null)
        {
            return Path.Combine(Home(id,program),"临时文件记录");
        }
        internal static string[] TemporaryFolders(string id)
        {
            string prefix=Get(id).TempName;
            return new[]{prefix+"Temp",prefix+"临时文件"};
        }
        static string[] PathDirectories()
        {
            var paths=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
                .Select(d=>Environment.ExpandEnvironmentVariables(d.Trim().Trim('"'))).ToList();
            foreach(var folder in new[]{@".local\bin",@".opencode\bin",@".bun\bin",@"scoop\shims",@"AppData\Roaming\npm",
                @"AppData\Local\Microsoft\WindowsApps"})paths.Add(Path.Combine(Places.User,folder));
            return paths.Where(Absolute).Distinct(Places.Compare).ToArray();
        }
        static bool Absolute(string p)
        {
            return p!=null && p.Length>=3 && p[1]==':' && p[2]=='\\' && p.IndexOfAny(Path.GetInvalidPathChars())<0;
        }
        static void FromRegistry(RegistryKey hive,List<string> roots)
        {
            foreach(var key in new[]{@"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",@"Software\Microsoft\Windows\CurrentVersion\App Paths"})
            try
            {
                using(var list=hive.OpenSubKey(key))
                {
                    if(list==null)continue;
                    foreach(string name in list.GetSubKeyNames())
                    try
                    {
                        using(var sub=list.OpenSubKey(name))
                        {
                            if(sub==null)continue;
                            string title=sub.GetValue("DisplayName") as string??name;
                            if(!Supported.Any(c=>c.Executables.Any(f=>title.IndexOf(Path.GetFileNameWithoutExtension(f),StringComparison.OrdinalIgnoreCase)>=0)))continue;
                            string place=sub.GetValue("InstallLocation") as string;
                            if(place!=null)roots.Add(place.Trim('"',' '));
                            string icon=(sub.GetValue("DisplayIcon")??sub.GetValue("")) as string;
                            if(String.IsNullOrEmpty(icon))continue;
                            int end=icon.LastIndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                            if(end>0)roots.Add(Path.GetDirectoryName(icon.Substring(0,end+4).Trim('"',' ')));
                        }
                    }
                    catch(Exception e){if(!Catalog.ReadProblem(e))throw;}
                }
            }
            catch(Exception e){if(!Catalog.ReadProblem(e))throw;}
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint chars,IntPtr buffer);
        static bool CodexPackage()
        {
            uint n=0,c=0;
            return GetPackagesByPackageFamily("OpenAI.Codex_2p2nqsd0c76g0",ref n,IntPtr.Zero,ref c,IntPtr.Zero)==122 && n>0;
        }
        static bool RealExe(string path)
        {
            if(!File.Exists(path))return false;
            try
            {
                using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    return s.Length>64 && s.ReadByte()==77 && s.ReadByte()==90;
            }
            catch(Exception e){if(!Catalog.ReadProblem(e))throw;return false;}
        }
        static string Locate(Client c,string[] dirs,string[] installRoots)
        {
            foreach(var dir in dirs.Concat(installRoots.SelectMany(r=>c.Folders.Select(f=>Path.Combine(r,f)))))
            foreach(string name in c.Executables)
            {
                string p=Path.Combine(dir,name);
                if(RealExe(p))return p;
            }
            foreach(string dir in dirs)
            {
                // npm 的启动脚本、清单和真正的入口必须同时存在。
                if(!File.Exists(Path.Combine(dir,c.Id+".cmd")))continue;
                foreach(string pkg in c.Packages)
                {
                    string path=Path.Combine(dir,"node_modules",pkg);
                    if(!File.Exists(Path.Combine(path,"package.json")))continue;
                    foreach(string entry in new[]{@"bin\"+c.Id+".exe",@"bin\"+c.Id+".js",@"bin\"+c.Id,"cli.js","cli-wrapper.cjs"})
                    {
                        string target=Path.Combine(path,entry);
                        if(File.Exists(target) && new FileInfo(target).Length>0)return target;
                    }
                }
            }
            if(c.Id==Codex && CodexPackage())return "OpenAI.Codex";
            return null;
        }
        internal static List<Installed> Detect()
        {
            var dirs=PathDirectories().ToList();
            FromRegistry(Registry.CurrentUser,dirs);FromRegistry(Registry.LocalMachine,dirs);
            foreach(var proc in Process.GetProcesses())
            using(proc)
            {
                try
                {
                    if(Supported.Any(c=>c.Executables.Contains(proc.ProcessName+".exe",Places.Compare)))
                        dirs.Add(Path.GetDirectoryName(proc.MainModule.FileName));
                }
                catch(Exception e){if(!Catalog.ReadProblem(e))throw;}
            }
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots=new[]{local,Path.Combine(local,"Programs"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}.Concat(Places.FixedRoots()).Where(Absolute).ToArray();
            return LocateAll(dirs.Where(Absolute).Distinct(Places.Compare).ToArray(),roots);
        }
        internal static List<Installed> LocateAll(string[] dirs,string[] roots)
        {
            var result=new List<Installed>();
            foreach(Client c in Supported)
            {
                string path=Locate(c,dirs,roots);
                if(path!=null)result.Add(new Installed{Client=c,PathName=path});
            }
            return result;
        }
        internal static string Require(string id)
        {
            var found=Detect().FirstOrDefault(x=>x.Id==id);
            if(found==null)throw new InvalidOperationException("本机未检测到 "+Get(id).Name+" 的程序，请检查安装位置。");
            return found.PathName;
        }
    }
}
