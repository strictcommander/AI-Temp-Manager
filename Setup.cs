using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace CodexTemp
{
    internal sealed class Setup
    {
        internal readonly Window Window;
        readonly TextBox location;
        readonly TextBlock pathHint,ruleHint;
        readonly Button finish,save,copy,copyHook,useDefault;
        readonly ComboBox clients;
        Integration config;
        T Get<T>(string id) where T:FrameworkElement{return (T)Window.FindName(id);}
        static void Message(TextBlock target,string message,bool error)
        {
            target.Text=message;
            target.Foreground=error ? Brushes.Firebrick : new SolidColorBrush(Color.FromRgb(0,114,98));
        }
        internal Setup(Window parent,string error,string proposed=null,string selected=null)
        {
            Window=Ui.Load<Window>("Setup.xaml");
            if(parent!=null)
            {
                Window.Owner=parent;
                Window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
                Window.ShowInTaskbar=false;
            }
            Ui.Fit(Window);
            location=Get<TextBox>("Location");
            pathHint=Get<TextBlock>("PathHint");
            ruleHint=Get<TextBlock>("RuleHint");
            finish=Get<Button>("Finish");
            save=Get<Button>("Save");
            copy=Get<Button>("CopyRule");
            if(parent!=null)finish.Content="完成";
            Get<TextBlock>("Version").Text="v"+Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            Get<Button>("HowTo").Click+=delegate{new Guide(Window,config==null?null:config.Harness).Window.ShowDialog();};
            copyHook=Get<Button>("CopyHook");
            clients=Get<ComboBox>("PlatformsList");
            var detected=Platforms.Detect();
            foreach(var entry in detected)clients.Items.Add(new ComboBoxItem{Content=entry.Name,Tag=entry.Id,ToolTip=entry.PathName});
            useDefault=Get<Button>("UseDefault");
            useDefault.Click+=delegate{if(config!=null)location.Text=config.DefaultFolder;};
            location.TextChanged+=delegate{Update();};
            clients.SelectionChanged+=delegate{RefreshRule();};
            int choice=detected.FindIndex(x=>x.Id==selected);
            if(choice<0 && proposed==null)choice=detected.FindIndex(x=>Storage.Current(x.Id)!=null);
            if(detected.Count==0)RefreshRule();
            else clients.SelectedIndex=Math.Max(0,choice);
            if(proposed!=null && config!=null)location.Text=proposed;
            copyHook.Click+=delegate
            {
                try
                {
                    Storage.RequireCurrent(config.Harness);
                    Clipboard.SetText(config.Hook);
                    Message(ruleHint,"已复制。请按说明保存，保留文件中原有的内容。",false);
                }
                catch(Exception ex){Message(ruleHint,"无法复制。"+ex.GetBaseException().Message,true);}
            };
            Get<Button>("Browse").Click+=delegate{Browse();};
            save.Click+=delegate
            {
                try
                {
                    Storage.Save(location.Text,config.Harness);
                    RefreshRule();
                }
                catch(Exception ex){Message(pathHint,"未保存。"+ex.GetBaseException().Message,true);}
            };
            copy.Click+=delegate
            {
                try
                {
                    Storage.RequireCurrent(config.Harness);
                    Clipboard.SetText(config.Text);
                    Message(ruleHint,"已复制。请粘贴到上方指定的位置，已有规范Alpha时只更新该段。",false);
                }
                catch(Exception ex){Message(ruleHint,"无法复制。"+ex.GetBaseException().Message,true);}
            };
            finish.Click+=delegate{Window.DialogResult=true;};
            Update();
            if(proposed!=null && save.IsEnabled)
                pathHint.Text="已预填你提供的路径。请核对后点“保存目录”，关闭窗口将放弃这次更改。";
            if(error!=null)Message(pathHint,error,true);
        }
        void RefreshRule()
        {
            var item=clients.SelectedItem as ComboBoxItem;
            config=item==null?null:Integration.Describe((string)item.Tag,(string)item.ToolTip);
            location.Text=config==null?"":Storage.Suggested(config.Harness,(string)item.ToolTip);
            useDefault.ToolTip=config==null?null:config.DefaultFolder;
            Get<TextBlock>("RuleIntro").Text=config==null?"安装或打开平台后重新打开设置。":
                "将规范复制到 "+Platforms.Get(config.Harness).Name+" 的下列位置，保留原有内容。只排查旧文件可跳过此步。";
            var rules=Get<TextBox>("RulePath");
            rules.Text=config==null?"未检测到支持的平台":config.Path;rules.ToolTip=rules.Text;
            bool needsHook=config!=null && !String.IsNullOrEmpty(config.Hook);
            var path=Get<TextBox>("HookPath");
            path.Text=needsHook?config.HookPath:"";path.ToolTip=path.Text;
            Get<DockPanel>("HookPanel").Visibility=needsHook?Visibility.Visible:Visibility.Collapsed;
            copyHook.Content=config!=null && config.Harness=="opencode"?"复制插件":"复制回调配置";
            Get<TextBlock>("Instructions").Text=config==null?"安装或打开平台后，请重新打开设置。":config.Instructions;
            Message(ruleHint,"移动或重命名程序后，请更新规范及回调中的程序路径。",false);
            ruleHint.Foreground=(Brush)Window.FindResource("Muted");
            Update();
        }
        void Update()
        {
            bool empty=String.IsNullOrWhiteSpace(location.Text);
            string path=location.Text.Trim().TrimEnd('\\');
            bool saved=config!=null && config.Folder!=null && Places.Compare.Equals(config.Folder,path);
            bool standard=config!=null && Places.Compare.Equals(config.DefaultFolder,path);
            Get<TextBlock>("Placeholder").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            location.IsEnabled=Get<Button>("Browse").IsEnabled=config!=null;
            useDefault.IsEnabled=config!=null && !standard;
            save.IsEnabled=config!=null && !empty && !saved;
            finish.IsEnabled=Storage.Enabled && (saved || config==null || config.Folder==null);
            copy.IsEnabled=copyHook.IsEnabled=saved;
            location.ToolTip=location.Text;
            pathHint.Foreground=(Brush)Window.FindResource("Muted");
            if(config==null)pathHint.Text="未检测到支持的平台。";
            else if(saved)Message(pathHint,standard?"已启用此平台的默认目录。":"正在使用已保存的目录。切换目录不会移动旧清单。",false);
            else if(config.Folder!=null)pathHint.Text="保存后只切换当前平台。原目录中的记录会保留，切回原目录即可查看。";
            else if(standard)pathHint.Text="点“保存目录”启用默认路径，也可浏览选择其他专用文件夹。";
            else if(!empty && Places.Compare.Equals(path,Places.LegacyStore) && File.Exists(Path.Combine(Places.LegacyStore,"启用.json")))
                pathHint.Text="检测到旧版记录。确认路径后点“保存目录”即可沿用。";
            else pathHint.Text="请选择固定磁盘上的新目录、专用空文件夹或本平台的旧记录目录。";
        }
        void Browse()
        {
            using(var dialog=new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description="请选择专用空文件夹或已有的规范Alpha记录目录";
                dialog.ShowNewFolderButton=true;
                if(Directory.Exists(location.Text))dialog.SelectedPath=location.Text;
                else if(config!=null && Directory.Exists(Path.GetDirectoryName(config.DefaultFolder)))
                    dialog.SelectedPath=Path.GetDirectoryName(config.DefaultFolder);
                var owner=new System.Windows.Forms.NativeWindow();
                owner.AssignHandle(new WindowInteropHelper(Window).Handle);
                try
                {
                    if(dialog.ShowDialog(owner)==System.Windows.Forms.DialogResult.OK)location.Text=dialog.SelectedPath;
                }
                finally{owner.ReleaseHandle();}
            }
        }
        internal static string RulePath
        {
            get
            {
                string specific=Path.Combine(Places.Codex,"AGENTS.override.md");
                return File.Exists(specific) && new FileInfo(specific).Length>0 ? specific : Path.Combine(Places.Codex,"AGENTS.md");
            }
        }
        internal static string CurrentRule(){return Rule(Assembly.GetExecutingAssembly().Location);}
        // 只复制文字，不直接修改使用者的规则。PowerShell 单引号需成对转义。
        internal static string Rule(string exe,string id=Platforms.Codex)
        {
            string quoted=Places.Clean(exe).Replace("'","''");
            string folders=String.Join("、",Platforms.TemporaryFolders(id));
            if(id==Platforms.Codex)folders+="、partial";
            string option=id==Platforms.Codex?"":" --harness "+Platforms.Get(id).Id;
            string more=id==Platforms.Codex?
                "- 转交或子任务在自己的对话里照常登记，工具按真实来源并入原用户轮次。各任务可分次提交，同一文件只记一次。来源不明就报错，不另造轮次。\r\n"+
                "- 本轮新建的独立 partial 目录可用 --tree 登记临时断点。work 等独立临时目录内的 H5/HDF5 中间文件，在 --file 或 --tree 前加 --intermediate。不得登记正式数据、模型或仍需续跑的断点。\r\n"+
                "- 启动跨轮后台写入时先创建本轮专用临时目录，立即执行 `& $登记器 record --purpose '用途' --watch '目录绝对路径' --pid $写入进程.Id | Out-String`。多个写入进程重复 --pid，不能只填提前退出的启动器。不得混入正式产物。检查退出码。已跟踪的文件不重复提交，其他文件照常登记。后台结束后自动核对，意外中断后用 F5 或 `& $登记器 reconcile | Out-String` 复查。":id=="dsh"?
                "- 在 DSH 主对话的本机终端运行。沿用 DSH_SESSION_ID，禁止猜测、替换或跨对话使用。用户取消、工具自发启动和子任务不单独登记。终端为 Bash 时可用 pwsh.exe -NoProfile -Command 调用上述 PowerShell 命令。":
                "- 在主对话的本机终端直接执行并保留完整标准输出，供平台回传 AlphaReceipt。只允许平台报告完成，禁止自行调用 hook 或伪造完成事件。用 --title 和 --project 指明对话与项目名。";
            return String.Join("\r\n",new[]{
                "### 规范Alpha（临时文件记录与整理）",
                "- 适用于 "+Platforms.Get(id).Name+" 的所有项目和对话，每轮都执行。按“项目 → 对话 → 轮次 → 文件”归档。",
                "- 用户说“依照规范Alpha执行”时核实并登记本轮。说“按规范Alpha整理”时按指定范围排查漏记，只补登可核实的轮次，说明未核实项。两者均不授权删除。删除由用户在管理器中勾选并确认。",
                "- 各对话独立从 1 连续编号。只有同一轮次 ID 的用户请求从开始到正常完成才计数。取消、中断、失败、未完成、进度消息和工具调用均不另计。",
                "- 每轮最终回复前核实本轮新建且已可清理的临时文件。只登记能确认用途的绝对路径。保护原件、源码、交付物、存档、依赖和仍在使用的文件。",
                "- 每轮结束前调用登记器，纯问答也登记。使用管理器为此平台保存的目录，新接入时默认选用平台主目录下的“临时文件记录”。先在 PowerShell 设置登记器路径。",
                "",
                "```powershell",
                "$登记器 = '"+quoted+"'",
                "```",
                "",
                "- 确认没有可清理文件时执行 `& $登记器 record"+option+" --empty | Out-String`。未核实或漏记不得当成零。",
                "- 有文件时执行 `& $登记器 record"+option+" --purpose '用途' --file '文件绝对路径' | Out-String`。同一命令可重复 --purpose 和 --file。仅对本轮新建并逐项核实的独立临时子目录使用 --tree，限于 work、"+folders+" 目录下。",
                "- 标题或项目名不明确时，核对后用 --title 和 --project 指明。检查输出及 $LASTEXITCODE，失败要查明并告知，不能用空清单代替。",
                more,
                "- 完成前只暂存，由登记器核对正常完成事件后归档。每轮只保留一份清单。历史补登必须核实真实对话和已完成轮次，再用 --thread 和 --turn 指定对应 ID。",
                ""
            });
        }
    }
}
