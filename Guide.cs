using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CodexTemp
{
    internal sealed class Guide
    {
        internal readonly Window Window;
        internal sealed class Example
        {
            public string Label {get;set;}
            public string Prompt {get;set;}
        }
        internal static readonly Example[] Examples={
            new Example{Label="第一次试用",Prompt="依照规范Alpha执行。请只回复“收到”，不要生成临时文件。"},
            new Example{Label="提醒登记本轮",Prompt="依照规范Alpha执行，登记本轮可清理的临时文件，不要删除。"},
            new Example{Label="补查以前的轮次",Prompt="按规范Alpha整理本对话漏记的轮次。只补登能核实的内容，无法核实的列出来，不要删除。"}
        };
        T Get<T>(string id) where T:FrameworkElement{return (T)Window.FindName(id);}
        internal Guide(Window owner,string id=null)
        {
            Window=Ui.Load<Window>("Guide.xaml");
            Window.Owner=owner;Ui.Fit(Window);
            var examples=Get<ItemsControl>("Examples");
            examples.ItemsSource=Examples;
            examples.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(Copy));
            Get<RadioButton>("UsageTab").Checked+=delegate{Switch(true);};
            Get<RadioButton>("CleanupTab").Checked+=delegate{Switch(false);};
            var path=Get<TextBlock>("StorePath");
            var configured=Platforms.Detect().Where(x=>id==null || id==Platforms.All || x.Id==id)
                .Select(x=>x.Name+"   "+(Storage.Current(x.Id)??"尚未设置")).ToArray();
            path.Text=configured.Length==0?"尚未检测到平台。":String.Join("\n",configured);
            path.ToolTip=path.Text;
        }
        void Switch(bool usage)
        {
            Get<StackPanel>("Usage").Visibility=usage?Visibility.Visible:Visibility.Collapsed;
            Get<StackPanel>("Cleanup").Visibility=usage?Visibility.Collapsed:Visibility.Visible;
            var notice=Get<TextBlock>("Notice");notice.Text="";notice.ToolTip=null;
            Get<ScrollViewer>("ContentScroll").ScrollToTop();
        }
        void Copy(object sender,RoutedEventArgs e)
        {
            var button=e.OriginalSource as Button;
            var item=button==null?null:button.DataContext as Example;
            if(item==null)return;
            var notice=Get<TextBlock>("Notice");
            try{Clipboard.SetText(item.Prompt);notice.Text="已复制“"+item.Label+"”，可粘贴到已接入平台的对话中。";}
            catch(Exception ex){notice.Text="未能复制。"+ex.GetBaseException().Message;}
            notice.ToolTip=notice.Text;
            e.Handled=true;
        }
    }
}
