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
        readonly Button finish,save,copy;
        T Get<T>(string id) where T:FrameworkElement{return (T)Window.FindName(id);}
        static void Message(TextBlock target,string message,bool error)
        {
            target.Text=message;
            target.Foreground=error ? Brushes.Firebrick : new SolidColorBrush(Color.FromRgb(0,114,98));
        }
        internal Setup(Window parent,string error,string proposed=null)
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
            Get<Button>("HowTo").Click+=delegate{new Guide(Window).Window.ShowDialog();};
            var rules=Get<TextBox>("RulePath");
            rules.Text=RulePath;
            rules.ToolTip=rules.Text;
            location.Text=proposed ?? Places.Store ?? Storage.Suggested ?? "";
            location.TextChanged+=delegate{Update();};
            Get<Button>("Browse").Click+=delegate{Browse();};
            save.Click+=delegate
            {
                try
                {
                    Storage.Save(location.Text);
                    location.Text=Places.Store;Update();
                }
                catch(Exception ex){Message(pathHint,"未保存。"+ex.GetBaseException().Message,true);}
            };
            copy.Click+=delegate
            {
                try
                {
                    Storage.RequireCurrent();
                    rules.Text=RulePath;rules.ToolTip=rules.Text;
                    Clipboard.SetText(CurrentRule());
                    Message(ruleHint,"已复制。请粘贴到上面的文件中。已有规范Alpha时只更新该段。",false);
                }
                catch(Exception ex){Message(ruleHint,"无法复制。"+ex.GetBaseException().Message,true);}
            };
            finish.Click+=delegate{Window.DialogResult=true;};
            Update();
            if(proposed!=null && save.IsEnabled)
                pathHint.Text="已预填你提供的路径。请核对后点“保存目录”，关闭窗口将放弃这次更改。";
            if(error!=null)Message(pathHint,error,true);
        }
        void Update()
        {
            bool empty=String.IsNullOrWhiteSpace(location.Text);
            bool saved=Places.Store!=null && Places.Compare.Equals(Places.Store,location.Text.Trim().TrimEnd('\\'));
            Get<TextBlock>("Placeholder").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            save.IsEnabled=!empty && !saved;
            copy.IsEnabled=finish.IsEnabled=saved;
            location.ToolTip=location.Text;
            if(saved)Message(pathHint,"此目录已启用。切换目录时会保留原来的记录。",false);
            else
            {
                pathHint.Foreground=(Brush)Window.FindResource("Muted");
                pathHint.Text=Places.Store!=null ? "保存后切换目录，旧清单不会迁移或删除。" :
                    !empty && Places.Compare.Equals(location.Text,Places.LegacyStore) && File.Exists(Path.Combine(Places.LegacyStore,"启用.json")) ? "检测到旧版记录。确认路径后点“保存目录”即可沿用。" :
                    "新路径会在保存时创建。请选择本地 NTFS 或 ReFS 固定磁盘。";
            }
        }
        void Browse()
        {
            using(var dialog=new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description="请选择专用空文件夹或已有的规范Alpha记录目录";
                dialog.ShowNewFolderButton=true;
                if(Places.Store!=null)dialog.SelectedPath=Places.Store;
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
        internal static string Rule(string exe)
        {
            string quoted=Places.Clean(exe).Replace("'","''");
            return String.Join("\r\n",new[]{
                "### 规范Alpha（临时文件记录与整理）",
                "- 适用于所有项目和对话，每轮都执行，用户无需重复提醒。按“项目 → 对话 → 轮次 → 文件”归档。",
                "- 用户说“依照规范Alpha执行”时核实并登记本轮。说“按规范Alpha整理”时按指定范围排查漏记，只补登可核实的轮次，说明未核实项。两者均不授权删除。删除由用户在管理器中勾选并确认。",
                "- 各对话独立从 1 连续编号。只有同一轮次 ID 的用户请求从开始到正常完成才计数。取消、中断、失败、未完成、进度消息和工具调用均不另计。",
                "- 每轮最终回复前核实本轮新建且已可清理的临时文件。只登记能确认用途的绝对路径。保护原件、源码、交付物、存档、依赖和仍在使用的文件。",
                "- 每轮调用一次登记器，纯问答也登记。使用本机管理器中选定的记录目录，先在 PowerShell 设置登记器路径。",
                "",
                "```powershell",
                "$登记器 = '"+quoted+"'",
                "```",
                "",
                "- 确认没有可清理文件时执行 `& $登记器 record --empty | Out-String`。未核实或漏记不得当成零。",
                "- 有文件时执行 `& $登记器 record --purpose '用途' --file '文件绝对路径' | Out-String`。同一命令可重复 --purpose 和 --file。仅对本轮新建并逐项核实的独立临时子目录使用 --tree，限于 work、CodexTemp 或 Codex临时文件目录下。",
                "- 标题或项目名不明确时，核对后用 --title 和 --project 指明。检查输出及 $LASTEXITCODE，失败要查明并告知，不能用空清单代替。",
                "- 完成前只暂存，由登记器核对正常完成事件后归档。每轮只保留一份清单。历史补登必须核实真实对话和已完成轮次，再用 --thread 和 --turn 指定对应 ID。",
                ""
            });
        }
    }
}
