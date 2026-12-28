using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexTemp
{
    internal sealed class Desktop
    {
        internal readonly Window Window;
        readonly ListBox rows;
        readonly TextBox search;
        readonly CheckBox selectAll;
        readonly DispatcherTimer debounce;
        readonly CurrentViews views=new CurrentViews();
        readonly List<string> extras=new List<string>();
        internal List<Installed> Installed {get;private set;}
        internal string SelectedClient {get;private set;}
        internal Catalog Data {get;private set;}
        internal Tree Model {get;private set;}
        internal Page Mode {get;private set;}
        internal bool Busy {get;private set;}
        bool deleting,sorted,closed;
        string lastQuery="",preferredDisk;
        CancellationTokenSource cancel;
        T Get<T>(string id) where T:FrameworkElement {return (T)Window.FindName(id);}
        Button Btn(string id){return Get<Button>(id);}
        TextBlock Txt(string id){return Get<TextBlock>(id);}
        void Show(string id,bool visible){Get<FrameworkElement>(id).Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
        void Set(string id,string text)
        {
            var label=Txt(id);label.Text=text;label.ToolTip=text;
        }
        internal Desktop(bool auto=true)
        {
            SelectedClient=Platforms.All;
            Window=Ui.Load<Window>("Main.xaml");Ui.Fit(Window);
            rows=Get<ListBox>("Rows");search=Get<TextBox>("Search");
            selectAll=Get<CheckBox>("SelectAll");
            selectAll.Click+=delegate{SelectCurrent(false);};
            debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(210)};
            debounce.Tick+=delegate {debounce.Stop();if(!Busy)Rebuild(false);};
            Window.SizeChanged+=delegate{Layout();};
            Window.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e)
            {
                if(deleting){e.Cancel=true;cancel.Cancel();Set("ProgressText","正在结束当前文件的处理，请稍候");return;}
                closed=true;debounce.Stop();if(cancel!=null)cancel.Cancel();
            };
            Btn("Refresh").Click+=async delegate{await Reload();};
            Btn("ChooseDisk").Click+=delegate
            {
                var menu=Btn("ChooseDisk").ContextMenu;
                if(menu!=null)menu.IsOpen=true;
            };
            Btn("Configure").Click+=async delegate{await Configure(SelectedClient);};
            Btn("Folder").Click+=async delegate{await OpenRecords();};
            Btn("AddFolder").Click+=delegate{AddScope();};
            Btn("Guide").Click+=delegate{new Guide(Window,SelectedClient).Window.ShowDialog();};
            Btn("Warnings").Click+=delegate{if(Data!=null)Note("需要核实的记录",String.Join("\n\n",Data.Warnings));};
            Btn("Copy").Click+=delegate
            {
                var r=rows.SelectedItem as Row;
                if(r!=null && !String.IsNullOrWhiteSpace(r.PathName))
                {
                    try{Clipboard.SetText(r.PathName);Set("SubDetail","路径已复制");}
                    catch(Exception ex){Error("无法复制路径",ex);}
                }
            };
            Btn("Locate").Click+=delegate{var r=rows.SelectedItem as Row;if(r!=null)OpenFolder(r.PathName);};
            Btn("Expand").Click+=delegate{if(Model!=null){Model.Expand(true);Display(null);}};
            Btn("Collapse").Click+=delegate{if(Model!=null){Model.Expand(false);Display(null);}};
            Btn("Sort").Click+=delegate{sorted=!sorted;Rebuild(true);};
            Btn("ClearSearch").Click+=delegate{search.Clear();search.Focus();};
            Btn("Clear").Click+=delegate{if(Model!=null){Model.Clear();Selection();}};
            Btn("Stop").Click+=delegate
            {
                if(cancel!=null){cancel.Cancel();Btn("Stop").IsEnabled=false;Set("ProgressText",deleting?"正在处理当前文件，随后停止":"正在停止排查");}
            };
            Btn("Remove").Click+=async delegate{await ReviewSelection();};
            search.TextChanged+=delegate
            {
                Show("SearchHint",search.Text.Length==0);Show("ClearSearch",search.Text.Length!=0);
                if(Busy)return;
                if(Model!=null)Model.Clear();
                rows.IsEnabled=false;
                Btn("Remove").IsEnabled=Btn("Clear").IsEnabled=false;
                Selection();debounce.Stop();debounce.Start();
            };
            Get<RadioButton>("CurrentTab").Checked+=async delegate{await Switch(Page.Current);};
            Get<RadioButton>("LegacyTab").Checked+=async delegate{await Switch(Page.Legacy);};
            Get<RadioButton>("HistoryTab").Checked+=async delegate{await Switch(Page.History);};
            rows.SelectionChanged+=delegate{Details();};
            rows.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(RowClicked));
            rows.PreviewKeyDown+=RowsKey;
            rows.MouseDoubleClick+=delegate(object sender,MouseButtonEventArgs e)
            {
                if(HasButton(e.OriginalSource as DependencyObject))return;
                var item=ItemsControl.ContainerFromElement(rows,e.OriginalSource as DependencyObject) as ListBoxItem;
                if(item!=null)Toggle(item.DataContext as Row);
            };
            Window.PreviewKeyDown+=async delegate(object sender,KeyEventArgs e)
            {
                if(Busy)return;
                if(e.Key==Key.F5){e.Handled=true;await Reload();}
                // 在搜索框内保留系统的文本全选功能。
                if(e.Key==Key.A && Keyboard.Modifiers==ModifierKeys.Control && !search.IsKeyboardFocusWithin && selectAll.IsEnabled)
                {e.Handled=true;SelectCurrent(true);}
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;search.Focus();search.SelectAll();}
                if(e.Key==Key.Escape && search.IsKeyboardFocusWithin){search.Clear();e.Handled=true;}
            };
            if(auto)Window.Loaded+=async delegate{await Reload();};
            Layout();
        }
        void Layout()
        {
            double w=Window.ActualWidth>0?Window.ActualWidth:Window.Width;
            double h=Window.ActualHeight>0?Window.ActualHeight:Window.Height;
            bool compact=h<690 || w<960;
            Get<Grid>("Surface").Margin=compact?new Thickness(13,10,13,10):new Thickness(24,18,24,17);
            Get<DockPanel>("Header").Margin=new Thickness(0,0,0,compact?9:17);
            Get<Grid>("Metrics").Margin=new Thickness(0,0,0,compact?9:16);
            Get<DockPanel>("ActionBar").Margin=new Thickness(0,compact?8:14,0,0);
            Get<Grid>("Tools").Margin=new Thickness(18,compact?6:11,15,compact?6:11);
            Show("Updated",w>=1050);Show("Metrics",h>=650);
            Show("PlatformInfo",w>=1010 && (Installed==null || Installed.Count<=6));
        }
        internal void DisplayClients(List<Installed> found)
        {
            Installed=found;
            if(!found.Any(x=>x.Id==SelectedClient))
            {
                if(SelectedClient!=Platforms.All)extras.Clear();
                SelectedClient=found.Count==1?found[0].Id:Platforms.All;
            }
            var bar=Get<WrapPanel>("Clients");bar.Children.Clear();
            if(found.Count>1)ClientButton(bar,Platforms.All,"全部","查看全部已安装平台");
            foreach(var x in found)ClientButton(bar,x.Id,x.Id=="dsh"?"DSH":x.Name,x.Name+"\n"+x.PathName);
            Btn("Folder").ContextMenu=null;
            Btn("Folder").ToolTip=SelectedClient==Platforms.All?"选择要打开的平台记录目录":
                Storage.Current(SelectedClient)??"为当前平台设置记录目录";
            Set("PlatformInfo",found.Count==0?"未检测到支持的平台":"已检测到 "+found.Count+" 个平台");
            Set("TreeCaption",(SelectedClient==Platforms.All && found.Count>1?"平台  /  ":"")+
                (Mode==Page.History?"月份  /  操作时间  /  结果  /  文件":"项目  /  对话  /  轮次  /  文件"));
            Show("AddFolder",Mode==Page.Legacy && SelectedClient!=Platforms.All);
            Set("LegacyNotice","设置规范alpha之前的对话不保证找到全部临时文件。"+
                (SelectedClient==Platforms.All?"选定一个平台后可指定其他临时目录。":"请逐项核实文件的来源和用途。"));
            Layout();
        }
        void ClientButton(WrapPanel bar,string id,string name,string description)
        {
            var item=new RadioButton{Style=(Style)Window.FindResource("ClientChoice"),GroupName="Platform",
                Content=name,Tag=id,IsChecked=id==SelectedClient,ToolTip=description};
            item.Checked+=async delegate
            {
                if(Busy || id==SelectedClient)return;
                SelectedClient=id;extras.Clear();sorted=false;
                Model=null;search.Clear();await Reload(false);
            };
            bar.Children.Add(item);
        }
        static bool HasButton(DependencyObject element)
        {
            while(element!=null)
            {
                if(element is ButtonBase)return true;
                if(!(element is Visual))return false;
                element=VisualTreeHelper.GetParent(element);
            }
            return false;
        }
        async Task Configure(string id)
        {
            if(Busy)return;
            int old=Storage.Revision;
            new Setup(Window,null,null,id).Window.ShowDialog();
            if(old==Storage.Revision)return;
            extras.Clear();search.Clear();Model=null;
            if(Mode!=Page.Current)Get<RadioButton>("CurrentTab").IsChecked=true;
            else await Reload();
        }
        void OpenPlatformFolder(string id)
        {
            try{Storage.Require(id);OpenFolder(Storage.Root(id));}
            catch(Exception ex){Error("无法打开记录目录",ex);}
        }
        async Task OpenRecords()
        {
            if(Busy || Installed==null || Installed.Count==0)return;
            if(SelectedClient!=Platforms.All)
            {
                string path=Storage.Current(SelectedClient);
                if(path==null)await Configure(SelectedClient);
                else OpenPlatformFolder(SelectedClient);
                return;
            }
            var menu=new ContextMenu{PlacementTarget=Btn("Folder"),Placement=PlacementMode.Bottom};
            foreach(var entry in Installed)
            {
                string id=entry.Id,path=Storage.Current(id);
                var item=new MenuItem{Header=entry.Name+(path==null?"    设置目录…":""),ToolTip=path??Platforms.DefaultFolder(id,entry.PathName)};
                item.Click+=async delegate{if(path==null)await Configure(id);else OpenPlatformFolder(id);};
                menu.Items.Add(item);
            }
            Btn("Folder").ContextMenu=menu;
            menu.IsOpen=true;
        }
        void OpenFolder(string path)
        {
            try
            {
                path=Places.Clean(path);
                var folder=Directory.Exists(path)?path:Path.GetDirectoryName(path);
                Places.CheckFolders(folder);
                bool select=File.Exists(path) && !Places.Compare.Equals(path,folder);
                if(select)Places.RequirePlain(path);
                var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                Process.Start(new ProcessStartInfo(exe,select?"/select,\""+path+"\"":"\""+folder+"\"") {UseShellExecute=false});
            }
            catch(Exception ex){Error("无法打开目录",ex);}
        }
        async void AddScope()
        {
            using(var pick=new System.Windows.Forms.FolderBrowserDialog())
            {
                pick.Description="选择具体的临时文件目录，只读排查。受保护目录和链接不会被纳入。";
                pick.ShowNewFolderButton=false;
                var owner=new System.Windows.Forms.NativeWindow();
                owner.AssignHandle(new WindowInteropHelper(Window).Handle);
                try
                {
                    if(pick.ShowDialog(owner)!=System.Windows.Forms.DialogResult.OK)return;
                }
                finally{owner.ReleaseHandle();}
                try
                {
                    string path=Places.Clean(pick.SelectedPath.TrimEnd('\\'));LegacyScan.CheckCustom(path);
                    if(!extras.Contains(path,Places.Compare))extras.Add(path);
                }
                catch(Exception ex){Error("未添加此目录",ex);return;}
            }
            await Reload();
        }
        void Note(string title,string text)
        {
            var dialog=new Window {Owner=Window,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=640,Height=488,MinHeight=330,MinWidth=490,ShowInTaskbar=false,Background=Brushes.White,
                FontFamily=Window.FontFamily,Foreground=Window.Foreground,FontSize=14};
            Ui.Fit(dialog);
            var panel=new DockPanel {Margin=new Thickness(22,18,22,18)};
            var button=new Button{Content="关闭",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,MinWidth=90,Margin=new Thickness(0,14,0,0)};
            DockPanel.SetDock(button,Dock.Bottom);panel.Children.Add(button);
            var head=new TextBlock {Text=title,FontSize=20,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,14)};
            DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
            var body=new TextBox {IsReadOnly=true,Text=text,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0,0,10,0)};
            TextBlock.SetLineHeight(body,23);panel.Children.Add(body);
            dialog.Content=panel;dialog.ShowDialog();
        }
        void Error(string title,Exception ex)
        {
            if(!closed)MessageBox.Show(Window,ex.GetBaseException().Message,title,MessageBoxButton.OK,MessageBoxImage.Warning);
        }

        async Task Switch(Page mode)
        {
            if(Busy || mode==Mode)return;
            Mode=mode;search.Clear();sorted=false;Model=null;
            await Reload();
        }
        void Working(bool active,string label)
        {
            Busy=active;Show("Loading",active);Show("Empty",false);
            Get<WrapPanel>("Clients").IsEnabled=Get<StackPanel>("Tabs").IsEnabled=Get<Grid>("Tools").IsEnabled=rows.IsEnabled=!active;
            Btn("Folder").IsEnabled=!active && Installed!=null && Installed.Count>0;
            Btn("Configure").IsEnabled=Btn("Refresh").IsEnabled=Btn("AddFolder").IsEnabled=Btn("Warnings").IsEnabled=!active;
            if(active)
            {
                cancel=new CancellationTokenSource();debounce.Stop();Set("ProgressText",label);
                Btn("Stop").Content=deleting?"停止后续操作":"停止排查";
                Show("Stop",deleting || Mode==Page.Legacy);Btn("Stop").IsEnabled=true;
                Btn("Clear").IsEnabled=Btn("Remove").IsEnabled=selectAll.IsEnabled=false;
                if(Model==null)selectAll.IsChecked=false;
            }
            else if(cancel!=null){cancel.Dispose();cancel=null;}
        }
        internal async Task Reload(bool detect=true)
        {
            if(Busy)return;
            var active=Mode;
            var prior=Model;
            if(prior!=null)prior.Clear();
            Model=null;Data=null;rows.ItemsSource=null;
            Show("AddFolder",active==Page.Legacy);Show("Actions",active!=Page.History);
            Show("SelectionHeader",active!=Page.History);
            Show("LegacyNotice",active==Page.Legacy);
            Show("Warnings",false);Show("SelectionDetails",false);Show("Copy",false);Show("Locate",false);
            Set("TreeCaption",active==Page.History?"月份  /  操作时间  /  结果  /  文件":"项目  /  对话  /  轮次  /  文件");
            Set("ActionLabel",active==Page.Legacy?"核对所选":"删除所选");
            Btn("Remove").Style=(Style)Window.FindResource(active==Page.Legacy?"MainButton":"Danger");
            Working(true,active==Page.Legacy?"正在只读排查旧目录":"正在读取记录");
            Set("Selection",active==Page.History?"仅显示已确认过的操作":"尚未选择文件");
            string empty=null,extra=null;
            var token=cancel.Token;
            ResetMetrics();
            try
            {
                var loading=cancel;
                if(detect){views.Clear();Storage.Open();}
                var found=detect || Installed==null?await Task.Run(()=>Platforms.Detect(),token):Installed;
                token.ThrowIfCancellationRequested();
                if(closed)return;
                DisplayClients(found);
                string[] clients=found.Where(x=>SelectedClient==Platforms.All || SelectedClient==x.Id).Select(x=>x.Id).ToArray();
                var scopes=extras.ToArray();
                Action<string> report=s=>Window.Dispatcher.BeginInvoke(new Action(()=>
                    {if(!closed && cancel==loading && !token.IsCancellationRequested)Set("ProgressText",s);}));
                Data=await Task.Run(()=>active==Page.Current?views.Get(clients,token,report):
                    Catalog.Load(active,scopes,token,report,clients),token);
                token.ThrowIfCancellationRequested();
                if(closed)return;
                Set("Updated","上次刷新  "+DateTime.Now.ToString("HH:mm:ss"));
                Show("Warnings",Data.Warnings.Count!=0);Btn("Warnings").Content="查看提示 ("+Data.Warnings.Count+")";
            }
            catch(OperationCanceledException){Data=null;empty="已停止排查";extra="单击刷新可重新排查。";}
            catch(Exception ex){Data=null;empty="读取失败";extra=ex.GetBaseException().Message;}
            finally { Working(false,""); }
            if(closed)return;
            if(Data==null)
            {
                Set("EmptyTitle",empty);Set("EmptyNote",extra);Show("Empty",true);
                Set("Detail",empty);Set("SubDetail",extra);Set("Updated","本次未完成");
                return;
            }
            Metrics();
            Model=prior;Rebuild(true);
        }
        void ResetMetrics()
        {
            bool legacy=Mode==Page.Legacy,log=Mode==Page.History;
            Set("SumTitle",legacy?"历史文件占用 · 待核实":log?"已处理文件原占用":"已登记可清理");
            Set("SumSize","—");Set("SumNote","正在读取");
            Btn("ChooseDisk").ContextMenu=null;Show("ChooseDisk",false);
            foreach(string d in new[]{"C","D"})
            {
                Set(d+"Tag",legacy?"待核实":log?"已处理原占用":"可清理");
                Set(d+"Size","—");Set(d+"Free","");
            }
        }
        void Metrics()
        {
            bool log=Mode==Page.History;
            var scope=Data.All.Where(f=>log?f.Status=="成功":f.CanSelect).ToArray();
            long total=scope.Sum(f=>f.Allocated);
            bool unknown=Mode==Page.Current && Data.RecordCount==0 && Data.MissingCount>0;
            Set("SumSize",unknown ? "未核实" : SizeText.Format(total));
            string text=unknown?"缺少清单":scope.Length.ToString("N0")+" 个文件";
            if(Mode==Page.Current)text+="   ·   待清理 "+Data.Groups.Count+" 轮";
            if(Mode==Page.Legacy)text+="   ·   "+Data.ScannedRoots+" 个排查目录";
            if(log)text+="   ·   "+Data.Groups.Select(g=>Path.GetFileName(g.ThreadKey)).Distinct(Places.Compare).Count()+" 次操作";
            Set("SumNote",text);
            var system=Path.GetPathRoot(Environment.SystemDirectory).Substring(0,2);
            var other=Places.FixedRoots().Select(r=>r.Substring(0,2)).Concat(scope.Select(f=>f.Drive))
                .Where(d=>!Places.Compare.Equals(d,system)).Distinct(Places.Compare).OrderBy(d=>d).ToArray();
            var columns=Get<Grid>("Metrics").ColumnDefinitions;
            Show("SecondaryDisk",other.Length!=0);
            columns[3].Width=new GridLength(other.Length==0 ? 0 : 14);
            columns[4].Width=new GridLength(other.Length==0 ? 0 : 1,GridUnitType.Star);
            var totals=scope.GroupBy(f=>f.Drive,Places.Compare).ToDictionary(g=>g.Key,g=>g.Sum(f=>f.Allocated),Places.Compare);
            Func<string,string> amount=d=>unknown?"—":SizeText.Format(totals.ContainsKey(d)?totals[d]:0);
            DiskCard("C",system,amount(system));
            if(other.Length==0)return;
            string current=other.Contains(preferredDisk,Places.Compare)?preferredDisk:
                other.FirstOrDefault(d=>totals.ContainsKey(d)) ?? other[0];
            DiskCard("D",current,amount(current));
            if(other.Length==1)return;
            var picker=Btn("ChooseDisk");
            var menu=new ContextMenu{PlacementTarget=picker,Placement=PlacementMode.Bottom};
            foreach(string d in other)
            {
                var item=new MenuItem{Header=d[0]+" 盘     "+amount(d)};
                item.Click+=delegate{preferredDisk=d;DiskCard("D",d,amount(d));};
                menu.Items.Add(item);
            }
            picker.ContextMenu=menu;Show("ChooseDisk",true);
        }
        void DiskCard(string slot,string name,string amount)
        {
            Set(slot+"Label",name[0]+" 盘");Set(slot+"Size",amount);
            try
            {
                var disk=new DriveInfo(name+"\\");
                Set(slot+"Free",disk.IsReady?"剩余 "+SizeText.Format(disk.AvailableFreeSpace)+"   /   "+SizeText.Format(disk.TotalSize):"磁盘不可用");
            }
            catch(Exception ex)
            {
                if(!Catalog.FileProblem(ex))throw;
                Set(slot+"Free","无法读取磁盘容量");
            }
        }
        void Rebuild(bool keep)
        {
            if(Busy || Data==null)return;
            string query=search.Text.Trim();
            if(query!=lastQuery)foreach(var f in Data.All)f.Selected=false;
            Tree old=keep && lastQuery==query ? Model:null;
            lastQuery=query;
            Model=new Tree(Data,Mode,query,sorted,old);
            rows.IsEnabled=true;
            Set("SortLabel",sorted?"恢复原顺序":"按占用排序");
            Display(null);Selection();
            bool empty=Model.Roots.Count==0;
            Show("Empty",empty);
            if(empty)
            {
                bool setupNeeded=Data.Clients.Length>0 && Data.Clients.All(id=>Storage.Current(id)==null) && Mode!=Page.Legacy && query=="";
                Set("EmptyTitle",setupNeeded?"尚未设置记录目录":Data.Clients.Length==0?"本机未检测到支持的平台":query!=""?"没有匹配项":Mode==Page.Current?"当前没有可清理的文件":Mode==Page.Legacy?"没有待核实的历史文件":"还没有删除历史");
                Set("EmptyNote",setupNeeded?"点“设置”即可使用平台主目录下的默认路径，或指定其他文件夹。":Data.Clients.Length==0?"安装或打开受支持的应用后，点刷新重新检测。":query!=""?"换个关键词，或清空搜索。":Mode==Page.Current?
                    (Data.Warnings.Count>0?"点击“查看提示”了解详情。登记新文件后，点刷新即可查看。":"在设置中查看所选平台的规范和接入方法。登记后，点刷新查看。" ):
                    Mode==Page.Legacy?"可以在右上方指定其他临时目录。":"确认处理文件后，这里会显示逐项结果。");
            }
        }
        void Display(Row focus)
        {
            var list=Model.Visible();
            rows.ItemsSource=list;
            if(focus!=null && list.Contains(focus)){rows.SelectedItem=focus;rows.ScrollIntoView(focus);}
            else if(list.Count>0){rows.ScrollIntoView(list[0]);}
            Details();
        }
        void Details()
        {
            var r=rows.SelectedItem as Row;
            bool file=r!=null && r.PathName!=null;
            Show("Locate",file);Show("Copy",file);
            Show("SelectionDetails",Data!=null && r!=null);
            if(Data==null || r==null)return;
            if(r.FileItem!=null)
            {
                Set("Detail",r.PathName);Set("SubDetail",r.Detail+(r.FileItem.Stamp==null?"":
                    "    ·    修改于 "+DateTime.FromFileTimeUtc(r.FileItem.Stamp.Modified).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")));
            }
            else
            {
                Set("Detail",r.Level==2 ? r.Detail : r.Label);
                if(r.Level==1 && r.PathName!=null)
                {
                    Set("SubDetail",r.PathName);
                    return;
                }
                Set("SubDetail",r.Unknown?"缺少完整记录，未核实项不计入可清理空间。":
                    Mode==Page.History?"原始占用 "+SizeText.Format(r.Occupied)+"   ·   "+r.Count+" 个文件":
                    (Mode==Page.Legacy?"待核实 ":"可选择 ")+r.Available.ToString("N0")+" 个文件，占用 "+SizeText.Format(r.EligibleBytes)+"。");
            }
        }
        void RowClicked(object sender,RoutedEventArgs e)
        {
            if(Busy || Model==null)return;
            var b=e.OriginalSource as ButtonBase;if(b==null)return;
            var row=b.DataContext as Row;if(row==null)return;
            if((string)b.Tag=="open")Toggle(row);
            else if((string)b.Tag=="pick" && row.Enabled)
            {row.SetCheck(row.Mark!=true);rows.SelectedItem=row;Selection();}
            e.Handled=true;
        }
        void Toggle(Row row)
        {
            if(row==null || row.Children.Count==0 || Busy)return;
            row.Open(!row.Expanded);Display(row);
        }
        void RowsKey(object sender, KeyEventArgs e)
        {
            if(Busy || Model==null || HasButton(e.OriginalSource as DependencyObject))return;
            var row=rows.SelectedItem as Row;if(row==null)return;
            if(e.Key==Key.Space && row.Enabled)
            {row.SetCheck(row.Mark!=true);Selection();e.Handled=true;}
            if(e.Key==Key.Right || e.Key==Key.Left || e.Key==Key.Enter)
            {
                if(e.Key==Key.Enter || (e.Key==Key.Left)==row.Expanded)Toggle(row);
                else
                {
                    Row dest=e.Key==Key.Left?row.Parent:row.Children.FirstOrDefault();
                    if(dest!=null){rows.SelectedItem=dest;rows.ScrollIntoView(dest);}
                }
                e.Handled=true;
            }
        }
        bool SelectionReady
        {
            get{return !Busy && Model!=null && Mode!=Page.History && rows.IsEnabled && lastQuery==search.Text.Trim();}
        }
        void SelectCurrent(bool forceAll)
        {
            // 部分勾选后点击表头会补齐选择。Ctrl+A 重复按也始终保持全选。
            if(SelectionReady)Model.SetAll(forceAll || Model.Mark!=true);
            Selection();
        }
        void Selection()
        {
            bool ready=SelectionReady;
            selectAll.Content=search.Text.Trim().Length==0?"全选":"全选结果";
            selectAll.IsEnabled=ready && Model.Available>0;
            selectAll.IsChecked=ready?Model.Mark:false;
            if(Model==null)return;
            if(Mode==Page.History){Set("Selection","删除历史仅供查询");return;}
            var picked=Model.Selected.ToList();
            bool enabled=ready && picked.Count>0;
            Btn("Clear").IsEnabled=Btn("Remove").IsEnabled=enabled;
            string summary="已选择 "+picked.Count.ToString("N0")+" 个文件     ·     占用 "+SizeText.Format(picked.Sum(f=>f.Allocated));
            if(picked.Count>0)summary+="     "+String.Join("   ",picked.GroupBy(f=>f.Drive).Select(g=>g.Key+" "+SizeText.Format(g.Sum(f=>f.Allocated))));
            else if(search.Text.Length>0)summary+="     ·     匹配 "+Model.Files.Count.ToString("N0")+" 个文件";
            Set("Selection",summary);
        }
        internal async Task ReviewSelection()
        {
            if(deleting || !SelectionReady)return;
            Choice[] items=Model.Selected.Select(f=>new Choice(f)).ToArray();
            if(items.Length==0)return;
            var unsaved=items.Select(i=>i.Harness).FirstOrDefault(id=>Storage.Current(id)==null);
            if(unsaved!=null)
            {
                Note("请先保存记录目录","所选文件中包含 "+Platforms.Get(unsaved).Name+" 的历史文件。为保存操作记录，请先为该平台设置目录，再核对清单。");
                await Configure(unsaved);return;
            }
            var review=new Review(Window,items);
            if(review.Window.ShowDialog()!=true || review.Approved==null)return;
            deleting=true;
            Working(true,"正在逐项复查文件");
            var token=cancel.Token;
            var tcs=new TaskCompletionSource<Summary>();
            try
            {
                var thread=new Thread(delegate()
                {
                    try
                    {
                        var result=Executor.Apply(review.Approved,token,(done,total)=>
                        {
                            if(done==total || done%10==0)Window.Dispatcher.BeginInvoke(new Action(()=>
                            {if(deleting && !token.IsCancellationRequested)Set("ProgressText","正在处理  "+done.ToString("N0")+" / "+total.ToString("N0"));}));
                        });
                        tcs.SetResult(result);
                    }
                    catch(Exception ex){tcs.SetException(ex);}
                });
                thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=false;thread.Start();
                Summary s=await tcs.Task;
                string msg="成功 "+s.Success+" 个，失败 "+s.Failed+" 个，未执行 "+(items.Length-s.Success-s.Failed)+" 个。\n\n"+
                    (review.Approved.How==Disposition.Recycle ? "移入回收站不会立即释放空间。":
                        "永久删除的文件原占用 "+SizeText.Format(s.Allocated)+"。")+
                    "\n操作期间磁盘可用空间变化（含其他程序）\n"+Audit.Changes(s.FreeChanges);
                if(s.Errors.Count>0)msg+="\n\n"+String.Join("\n\n",s.Errors);
                Note(s.Stopped?"已停止后续处理":"处理结果",msg);
            }
            catch(Exception ex){Error("操作已停止，请查看删除历史并核对文件",ex);}
            finally {deleting=false;Working(false,"");}
            await Reload();
        }
    }
}
