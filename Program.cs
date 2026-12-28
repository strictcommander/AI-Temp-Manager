using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Windows;
using System.Windows.Markup;

[assembly:AssemblyTitle("规范Alpha · AI 临时文件管理器")]
[assembly:AssemblyProduct("规范Alpha · AI 临时文件管理器")]
[assembly:AssemblyDescription("按项目、对话与完整轮次管理已登记的临时文件")]
[assembly:AssemblyVersion("2.0.0.0")]
[assembly:ComVisible(false)]
namespace CodexTemp
{
    internal static class Program
    {
        static void Output(object obj)
        {
            string json=Json.Encode(obj);
            Console.WriteLine(System.Text.RegularExpressions.Regex.Replace(json,@"[^\x00-\x7f]",
                m=>"\\u"+((int)m.Value[0]).ToString("x4")));
        }
        [STAThread]
        static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
            // 下载助手只能预填用户指定的目录，必须由使用者点击保存。
            bool setupRequested=args.Length==3 && args[0]=="setup" && args[1]=="--folder" && !String.IsNullOrWhiteSpace(args[2]);
            if(args.Length!=0 && !setupRequested)
            {
                bool readRule=args[0]=="rule", hook=args[0]=="hook";
                try
                {
                    if(args.Length==3 && (args[0]=="settle" || args[0]=="settle-dsh"))
                    {
                        if(!Storage.Open(true))return 2;
                        return args[0]=="settle"?Alpha.Follow(args[1],args[2]):Dsh.Follow(args[1],args[2]);
                    }
                    // Windows 图形程序没有默认控制台，向 PowerShell 的管道明确写入 UTF-8。
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
                    Console.SetError(new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)){AutoFlush=true});
                    if(args.Length==2 && args[0]=="installed" && args[1]=="--json")
                    {
                        Output(System.Linq.Enumerable.Select(Platforms.Detect(),x=>new {x.Id,x.Name,Path=x.PathName}));return 0;
                    }
                    if(!Storage.Open())throw new InvalidOperationException("请先双击打开管理器，自行选择并保存记录目录。");
                    if(hook && args.Length==3 && args[1]=="--harness")
                    {
                        using(var reader=new StreamReader(Console.OpenStandardInput(),Json.Utf8,true))
                            Console.WriteLine(Hooks.Handle(args[2],reader.ReadToEnd()));
                        return 0;
                    }
                    if(args.Length==3 && args[0]=="connect" && args[1]=="--harness" && args[2]=="dsh")
                    {
                        Platforms.Require("dsh");
                        Output(new {Harness="dsh",Since=Dsh.Enable(),Folder=Places.Store});return 0;
                    }
                    if(readRule && (args.Length==2 || (args.Length==4 && args[2]=="--harness")) && args[1]=="--json")
                    {
                        string id=args.Length==2?Platforms.Codex:args[3];
                        Platforms.Require(id);
                        Output(Integration.Describe(id));return 0;
                    }
                    if(args[0]!="record")throw new ArgumentException("支持 installed --json、rule --json、record 和 setup --folder。删除须在界面中手动确认。");
                    Console.WriteLine(Recorder.Run(args));return 0;
                }
                catch(Exception ex)
                {
                    if(hook)
                    {
                        Console.Error.WriteLine("规范Alpha未记录该事件。请检查平台接口和记录目录。");return 1;
                    }
                    Console.Error.WriteLine((readRule?"无法读取规范：":"未完成登记：")+ex.Message);return 2;
                }
            }
            try
            {
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                app.Resources=Ui.Load<ResourceDictionary>("Theme.xaml");
                string problem=null;
                try{Storage.Open();}
                catch(Exception ex)
                {
                    if(!Catalog.ReadProblem(ex))throw;
                    problem="无法打开原目录。"+ex.GetBaseException().Message;
                }
                if(Places.Store==null || setupRequested)
                {
                    var setup=new Setup(null,problem,setupRequested?args[2]:null);
                    if(setup.Window.ShowDialog()!=true){app.Shutdown();return 0;}
                }
                var desktop=new Desktop();
                app.MainWindow=desktop.Window;
                app.ShutdownMode=ShutdownMode.OnMainWindowClose;
                app.Run(desktop.Window);
                GC.KeepAlive(desktop);
                return 0;
            }
            catch(Exception ex)
            {
                MessageBox.Show("程序无法继续运行。\n"+ex.GetBaseException().Message,"规范Alpha · AI 临时文件管理器",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }
    internal static class Ui
    {
        internal static T Load<T>(string name)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if(stream==null)throw new InvalidDataException("缺少界面资源 "+name);
                return (T)XamlReader.Load(stream);
            }
        }
        internal static void Fit(Window w)
        {
            var a=SystemParameters.WorkArea;
            w.MinHeight=Math.Min(w.MinHeight,a.Height);
            w.MinWidth=Math.Min(w.MinWidth,a.Width);
            w.Width=Math.Min(w.Width,a.Width);
            w.Height=Math.Min(w.Height,a.Height);
        }
    }
}
