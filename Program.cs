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
[assembly:AssemblyVersion("2.3.0.0")]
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
            // 预填指定平台的默认或自定义目录，不在命令行替用户确认保存。
            bool namedSetup=args.Length>=3 && args[0]=="setup" && args[1]=="--harness" && !String.IsNullOrWhiteSpace(args[2]);
            int offset=namedSetup?3:1;
            bool withFolder=args.Length==offset+2 && args[0]=="setup" && args[offset]=="--folder" && !String.IsNullOrWhiteSpace(args[offset+1]);
            bool setupRequested=withFolder || (namedSetup && args.Length==3);
            if(args.Length!=0 && !setupRequested)
            {
                bool readRule=args[0]=="rule", hook=args[0]=="hook";
                try
                {
                    if(args.Length==2 && args[0]=="settle-job")
                    {
                        if(!Storage.Open(true))return 2;
                        return Jobs.Follow(args[1]);
                    }
                    if(args.Length==3 && (args[0]=="settle" || args[0]=="settle-dsh"))
                    {
                        if(!Storage.Open(true,args[0]=="settle-dsh"?"dsh":Platforms.Codex))return 2;
                        return args[0]=="settle"?Alpha.Follow(args[1],args[2]):Dsh.Follow(args[1],args[2]);
                    }
                    // Windows 图形程序没有默认控制台，向 PowerShell 的管道明确写入 UTF-8。
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
                    Console.SetError(new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)){AutoFlush=true});
                    if(args.Length==2 && args[0]=="installed" && args[1]=="--json")
                    {
                        Output(System.Linq.Enumerable.Select(Platforms.Detect(),x=>new {x.Id,x.Name,Path=x.PathName,
                            DefaultFolder=Platforms.DefaultFolder(x.Id,x.PathName)}));return 0;
                    }
                    if(!Storage.Open())throw new InvalidOperationException("请先打开管理器，为对应平台确认并保存记录目录。");
                    if(args.Length==1 && args[0]=="reconcile")
                    {
                        Storage.Require(Platforms.Codex);
                        var catalog=new Catalog();
                        Jobs.Refresh(catalog,CancellationToken.None);
                        foreach(string warning in catalog.Warnings) Console.WriteLine(warning);
                        Console.WriteLine("待核实的任务："+catalog.Unfinished);
                        return catalog.Unfinished==0 ? 0 : 2;
                    }
                    if(hook && args.Length==3 && args[1]=="--harness")
                    {
                        Storage.Require(args[2]);
                        using(var reader=new StreamReader(Console.OpenStandardInput(),Json.Utf8,true))
                            Console.WriteLine(Hooks.Handle(args[2],reader.ReadToEnd()));
                        return 0;
                    }
                    if(args.Length==3 && args[0]=="connect" && args[1]=="--harness" && args[2]=="dsh")
                    {
                        Platforms.Require("dsh");Storage.Require("dsh");
                        Output(new {Harness="dsh",Since=Dsh.Enable(),Folder=Storage.Root("dsh")});return 0;
                    }
                    if(readRule && (args.Length==2 || (args.Length==4 && args[2]=="--harness")) && args[1]=="--json")
                    {
                        string id=args.Length==2?Platforms.Codex:args[3];
                        Storage.Require(id);
                        Output(Integration.Describe(id,Platforms.Require(id)));return 0;
                    }
                    if(args[0]!="record")throw new ArgumentException("支持 installed --json、rule --json、record 和 setup --harness 平台 [--folder 路径]。删除须在界面中手动确认。");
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
                if(!Storage.Enabled || setupRequested)
                {
                    if(namedSetup)Platforms.Require(args[2]);
                    var setup=new Setup(null,problem,withFolder?args[offset+1]:null,namedSetup?args[2]:null);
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
