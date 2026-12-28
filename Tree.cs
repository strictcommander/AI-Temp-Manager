using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;

namespace CodexTemp
{
    internal sealed class Row : INotifyPropertyChanged
    {
        internal readonly List<Row> Children=new List<Row>();
        internal Row Parent;
        internal Entry FileItem;
        internal string Key;
        internal DateTimeOffset Time;
        internal int Count, Available, Chosen, Number;
        internal long Logical, Occupied, EligibleBytes;
        internal bool Expanded;
        internal bool Unknown;
        internal Page PageType;
        public int Level {get; internal set;}
        public string Label {get; internal set;}
        public string Extra {get{return Level==1 && PageType==Page.Current ? "   ·   "+Children.Count+" 轮待清理" : "";}}
        public string Detail {get; internal set;}
        public string PathName {get; internal set;}
        public string Hint {get; internal set;}
        public Thickness Indent {get {return new Thickness(8+(Level+(PageDepth?1:0))*22,0,0,0);}}
        internal bool PageDepth;
        public bool Enabled {get{return Available>0;}}
        public bool? Mark {get {return Chosen==0 ? (bool?)false : Chosen==Available ? (bool?)true : null;}}
        public Visibility ExpandVisibility {get{return Children.Count==0 ? Visibility.Hidden : Visibility.Visible;}}
        public Visibility BoxVisibility {get{return PageType==Page.History ? Visibility.Collapsed : Visibility.Visible;}}
        public int ArrowAngle {get{return Expanded?90:0;}}
        public string ArrowHint {get{return (Expanded?"折叠 ":"展开 ")+Label;}}
        public string CheckHint {get{return (Mark==true?"取消勾选 ":"勾选 ")+Label;}}
        public string Quantity {get{return Unknown && Count==0?"—":FileItem==null ? Count.ToString("N0") : "";}}
        public string Size {get{return Unknown && Count==0?"—":SizeText.Format(Logical);}}
        public string DiskSize {get{return Unknown && Count==0 || FileItem!=null && FileItem.Stamp==null && PageType!=Page.History ? "—" : SizeText.Format(Occupied);}}
        public string Status
        {
            get
            {
                if(FileItem!=null) return FileItem.Status;
                if(PageType==Page.History) return Level==2?"操作记录":"";
                if(Chosen>0) return "已选 "+Chosen.ToString("N0");
                if(Unknown)return Level==2 || Count==0?"未核实":"含未核实";
                if(Count==0) return "无临时文件";
                if(Available==0) return "不可选";
                if(PageType==Page.Legacy) return "待核实";
                return Available==Count ? "可清理" : Available.ToString("N0")+" 可选";
            }
        }
        public string StatusBrush
        {
            get
            {
                if (Chosen>0) return "#1D4ED8";
                if (Status=="失败" || Status=="已变动" || Status=="无法核实") return "#B42336";
                if(Status=="成功" || (Enabled && PageType==Page.Current)) return "#08715D";
                if(Enabled && PageType==Page.Legacy) return "#965205";
                return "#55657B";
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed()
        {
            var p=PropertyChanged;
            if(p!=null)p(this,new PropertyChangedEventArgs(null));
        }
        internal void Add(Row child)
        {
            child.Parent=this; Children.Add(child);
        }
        internal void Update(bool sort)
        {
            if(FileItem!=null)
            {
                Count=1; Available=FileItem.CanSelect?1:0; Chosen=FileItem.Selected?Available:0;
                Logical=FileItem.Bytes; Occupied=FileItem.Allocated;EligibleBytes=Available==0?0:Occupied;
                return;
            }
            foreach(Row c in Children)
            {
                c.Update(sort);
                Unknown|=c.Unknown;
                Count+=c.Count; Available+=c.Available; Chosen+=c.Chosen;
                Logical+=c.Logical; Occupied+=c.Occupied; EligibleBytes+=c.EligibleBytes;
                if(Time<c.Time)Time=c.Time;
            }
            Children.Sort((a,b)=>
            {
                if(sort)
                {
                    int disk=b.Occupied.CompareTo(a.Occupied);if(disk!=0)return disk;
                    int length=b.Logical.CompareTo(a.Logical);if(length!=0)return length;
                }
                if(a.Level==2 && a.Number>0 && b.Number>0) return a.Number.CompareTo(b.Number);
                int dt=b.Time.CompareTo(a.Time); if(dt!=0)return dt;
                int label=StringComparer.CurrentCultureIgnoreCase.Compare(a.Label,b.Label);
                return label!=0?label:Places.Compare.Compare(a.Key,b.Key);
            });
        }
        void SetSubtree(bool value)
        {
            if(Available==0 || Chosen==(value?Available:0))return;
            if(FileItem!=null) FileItem.Selected=value;
            foreach(var c in Children)c.SetSubtree(value);
            Chosen=value?Available:0;Changed();
        }
        internal void SetCheck(bool value)
        {
            int old=Chosen; SetSubtree(value); int delta=Chosen-old;
            for(var p=Parent;p!=null;p=p.Parent){p.Chosen+=delta;p.Changed();}
        }
        internal void Open(bool open)
        {
            if(Expanded==open)return;
            Expanded=open;Changed();
        }
        internal void Walk(List<Row> rows)
        {
            rows.Add(this);
            if(Expanded)foreach(var c in Children)c.Walk(rows);
        }
        internal IEnumerable<Row> Each()
        {
            yield return this;
            foreach(var node in Children)foreach(var descendant in node.Each())yield return descendant;
        }
    }

    internal sealed class Tree
    {
        internal readonly List<Row> Roots=new List<Row>();
        internal readonly Dictionary<string,Row> Branches=new Dictionary<string,Row>(Places.Compare);
        internal readonly List<Entry> Files=new List<Entry>();
        static bool Match(string text,string query)
        {return String.IsNullOrEmpty(query) || (text!=null && text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0);}
        internal Tree(Catalog catalog,Page page,string text,bool bySize,Tree previous)
        {
            string query=(text??"").Trim();
            bool filter=query.Length>0;
            foreach(Group g in catalog.Groups)
            {
                string client=Platforms.Get(g.Harness).Name;
                bool all=!filter || Match(client,query) || Match(g.Project,query) || Match(g.Title,query) ||
                    Match(g.Label,query) || Match(g.Detail,query);
                var entries=all ? g.Files : g.Files.Where(f=>Match(f.PathName,query) ||
                    Match(f.Purpose,query) || Match(f.Status,query)).ToList();
                if(!all && entries.Count==0) continue;
                string head="h|"+g.Harness;
                string projectKey=head+"|p|"+Json.Encode(g.Project);
                bool external=page==Page.Current && g.Harness!=Platforms.Codex;
                string threadKey=projectKey+"|c|"+(external?Bridge.Key(g.ThreadKey):g.ThreadKey);
                string turnKey=threadKey+"|t|"+(external?Bridge.Key(g.TurnKey):g.TurnKey);
                Row project,thread,turn;
                if(!Branches.TryGetValue(projectKey,out project))
                {
                    project=new Row {Key=projectKey,Label=g.Project,Detail=g.Project,Hint=g.Project,Level=0,PageType=page};
                    Branches.Add(projectKey,project);
                    if(catalog.Combined)
                    {
                        Row platform;
                        if(!Branches.TryGetValue(head,out platform))
                        {
                            platform=new Row{Key=head,Label=client,Detail=client,Hint=client,Level=-1,PageType=page};
                            Branches.Add(head,platform);Roots.Add(platform);
                        }
                        platform.Add(project);
                    }
                    else Roots.Add(project);
                }
                if(!Branches.TryGetValue(threadKey,out thread))
                {
                    string location=page==Page.History ? null : g.Location;
                    string description=g.Title+(String.IsNullOrWhiteSpace(location)?"":"\n"+location)+
                        (external || Json.GuidText(g.ThreadKey)?"\n对话 ID  "+g.ThreadKey:"");
                    thread=new Row{Key=threadKey,Label=g.Title,Hint=description,Detail=g.Title,PathName=location,Level=1,PageType=page};
                    Branches.Add(threadKey,thread);project.Add(thread);
                }
                if(!Branches.TryGetValue(turnKey,out turn))
                {
                    turn=new Row {Key=turnKey,Label=g.Label,Hint=g.Label+"\n"+g.Detail,Detail=g.Detail,
                        PathName=page!=Page.History && !g.Unknown ? g.Detail : null,Level=2,PageType=page,Time=g.Time,Number=g.Number,Unknown=g.Unknown};
                    Branches.Add(turnKey,turn);thread.Add(turn);
                }
                foreach(var entry in entries)
                {
                    Files.Add(entry);
                    turn.Add(new Row {Key=turnKey+"|f|"+entry.PathName,Label=Path.GetFileName(entry.PathName),
                        PathName=entry.PathName,Detail=entry.Note,Hint=entry.PathName+"\n"+entry.Note,
                        Level=3,PageDepth=catalog.Combined,PageType=page,FileItem=entry});
                }
            }
            foreach(var root in Roots)root.Update(bySize);
            Roots.Sort((a,b)=>
            {
                if(bySize && a.Occupied!=b.Occupied) return b.Occupied.CompareTo(a.Occupied);
                if(a.Time!=b.Time)return b.Time.CompareTo(a.Time);
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Label,b.Label);
            });
            foreach(Row n in Branches.Values)
            {
                n.PageDepth=catalog.Combined;
                Row old;
                if(previous!=null && previous.Branches.TryGetValue(n.Key,out old)) n.Expanded=old.Expanded;
                else if(filter || n.Level<0) n.Expanded=true;
                else if(page==Page.Current) n.Expanded= n.Level==0 || (n.Level==1 && Branches.Count<120) ||
                    (n.Level==2 && Files.Count<=8);
                else if(page==Page.History) n.Expanded=n.Level<2 && Branches.Count<=100;
                else n.Expanded=n.Level==0 && n==Roots[0];
            }
        }
        internal List<Row> Visible()
        {
            var rows=new List<Row>();foreach(var root in Roots) root.Walk(rows);return rows;
        }
        internal void Expand(bool value)
        {
            foreach(var r in Branches.Values)r.Open(value);
        }
        // Roots 只包含当前筛选结果。折叠只影响显示，不缩小勾选范围。
        internal int Available {get{return Roots.Sum(n=>n.Available);}}
        // 底部统计和确认窗口使用同一份选择，始终排除不可操作的文件。
        internal IEnumerable<Entry> Selected {get{return Files.Where(f=>f.CanSelect && f.Selected);}}
        internal bool? Mark
        {
            get
            {
                int chosen=Roots.Sum(n=>n.Chosen);
                return chosen==0?(bool?)false:chosen==Available?(bool?)true:null;
            }
        }
        internal void SetAll(bool value)
        {
            foreach(var root in Roots)root.SetCheck(value);
        }
        internal void Clear(){SetAll(false);}
    }
}
