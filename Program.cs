using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Windows;
using System.Windows.Markup;

[assembly:AssemblyTitle("Codex 临时文件管理器")]
[assembly:AssemblyProduct("Codex 临时文件管理器")]
[assembly:AssemblyDescription("按项目、对话与完整轮次管理已登记的临时文件")]
[assembly:AssemblyVersion("1.1.0.0")]
[assembly:ComVisible(false)]
namespace CodexTemp
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
            if(args.Length!=0)
            {
                try
                {
                    if(args.Length==3 && args[0]=="settle")return Alpha.Follow(args[1],args[2]);
                    // Windows 图形程序没有默认控制台，向 PowerShell 的管道明确写入 UTF-8。
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
                    Console.SetError(new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)){AutoFlush=true});
                    if(args[0]!="record")throw new ArgumentException("命令行仅支持登记，删除需要打开界面并手动确认。");
                    Console.WriteLine(Recorder.Run(args));return 0;
                }
                catch(Exception ex)
                {
                    Console.Error.WriteLine("未完成登记："+ex.Message);return 2;
                }
            }
            try
            {
                var app=new Application();
                app.Resources=Ui.Load<ResourceDictionary>("Theme.xaml");
                var desktop=new Desktop();
                app.Run(desktop.Window);
                GC.KeepAlive(desktop);
                return 0;
            }
            catch(Exception ex)
            {
                MessageBox.Show("程序无法继续运行。\n"+ex.GetBaseException().Message,"Codex 临时文件管理器",MessageBoxButton.OK,MessageBoxImage.Error);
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
