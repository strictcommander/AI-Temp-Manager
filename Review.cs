using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CodexTemp
{
    internal sealed class Review
    {
        public sealed class PreviewItem
        {
            public string Name {get;set;}
            public string Details {get;set;}
        }
        internal readonly Window Window;
        readonly CheckBox consent,reviewed;
        readonly RadioButton recycle,permanent;
        readonly TextBox typed;
        readonly Button confirm;
        readonly Choice[] files;
        readonly bool legacy;
        readonly string allocation;
        internal Request Approved {get;private set;}
        T Find<T>(string name) where T:FrameworkElement {return (T)Window.FindName(name);}
        internal Review(Window owner,Choice[] items)
        {
            files=items;legacy=files.Any(f=>f.NeedsReview);
            Window=Ui.Load<Window>("Review.xaml");Window.Owner=owner;Ui.Fit(Window);
            consent=Find<CheckBox>("Consent");reviewed=Find<CheckBox>("Reviewed");
            recycle=Find<RadioButton>("Recycle");permanent=Find<RadioButton>("Permanent");
            typed=Find<TextBox>("Typed");confirm=Find<Button>("Confirm");
            Find<TextBlock>("Heading").Text=legacy?"核实历史文件并选择处理方式":"核对要清理的文件";
            allocation=SizeText.Format(files.Sum(f=>f.Stamp.Allocated));
            var byDrive=String.Join("   ",files.GroupBy(f=>f.FilePath.Substring(0,2),Places.Compare)
                .Select(g=>g.Key+" "+SizeText.Format(g.Sum(f=>f.Stamp.Allocated))));
            Find<TextBlock>("Explanation").Text=String.Format("共 {0:N0} 个文件，占用 {1}。{2}\n{3}",
                files.Length,allocation,byDrive,legacy ? "旧文件没有可靠的可删除记录。先确认来源和用途，保留原件、源码和仍需使用的文件。" :
                "清理后将失去相应的中间文件，后续复用时可能需要重新生成。已变化或正在使用的文件会被跳过。");
            Find<ListBox>("Preview").ItemsSource=files.Select(f=>new PreviewItem {Name=f.FilePath,
                Details=SizeText.Format(f.Stamp.Allocated)+"  ·  "+(f.Intermediate?"中间文件 · ":"")+f.Purpose+"   "+f.Origin}).ToArray();
            reviewed.Visibility=legacy?Visibility.Visible:Visibility.Collapsed;
            reviewed.Checked+=delegate {Check();};reviewed.Unchecked+=delegate {Check();};
            recycle.Checked+=delegate {ModeChanged();};permanent.Checked+=delegate {ModeChanged();};
            consent.Checked+=delegate {Check();};consent.Unchecked+=delegate {Check();};
            typed.TextChanged+=delegate {Check();};
            confirm.Click+=delegate
            {
                Check();
                if(!confirm.IsEnabled)return;
                Approved=new Request(files,permanent.IsChecked==true ? Disposition.Permanent : Disposition.Recycle,
                    reviewed.IsChecked==true,consent.IsChecked==true,typed.Text=="永久删除");
                Window.DialogResult=true;
            };
            Window.ContentRendered+=delegate {Find<Button>("Cancel").Focus();};
            Check();
        }
        void ModeChanged()
        {
            consent.IsChecked=false;typed.Clear();
            bool hard=permanent.IsChecked==true;
            var panel=Find<Border>("ImpactPanel");
            panel.Background=new SolidColorBrush(hard?Color.FromRgb(255,237,239):Color.FromRgb(238,244,255));
            var info=Find<TextBlock>("Impact");
            info.Foreground=new SolidColorBrush(hard?Color.FromRgb(154,29,47):Color.FromRgb(42,72,132));
            info.Text=(hard?"永久删除后无法从回收站恢复，预计释放 "+allocation+"。":"移入回收站后仍占用磁盘空间。无法回收的文件会报错。")+
                "\n在法律允许的范围内，作者不承担误删、数据丢失或无法恢复等损失。";
            Find<StackPanel>("PermanentPanel").Visibility=hard?Visibility.Visible:Visibility.Collapsed;
            confirm.Content=hard?"确认永久删除":"确认移入回收站";
            confirm.Style=(Style)Window.FindResource(hard?"Danger":"MainButton");
            Check();
        }
        void Check()
        {
            bool mode=permanent.IsChecked==true || recycle.IsChecked==true;
            bool ok=!legacy || reviewed.IsChecked==true;
            consent.IsEnabled=mode && ok;
            if(!consent.IsEnabled)consent.IsChecked=false;
            confirm.IsEnabled=files.Length!=0 && ok && mode && consent.IsChecked==true &&
                (permanent.IsChecked!=true || typed.Text=="永久删除");
        }
    }
}
