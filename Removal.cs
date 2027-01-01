using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace CodexTemp
{
    internal enum Disposition { None, Recycle, Permanent }

    // 缺省没有删除方式。文件清单在核对窗口打开之前冻结。
    internal sealed class Choice
    {
        internal readonly string FilePath, Purpose, Origin, Harness;
        internal readonly Stamp Stamp;
        internal readonly bool NeedsReview, Intermediate;
        internal Choice(Entry f)
        {
            if (!f.CanSelect || !f.Selected || f.Stamp==null) throw new InvalidOperationException("清单含未勾选或受保护的文件。");
            FilePath=Places.Clean(f.PathName); Purpose=f.Purpose; Origin=f.Context; Harness=f.Harness; Stamp=f.Stamp; NeedsReview=f.Legacy;
            Intermediate=f.Intermediate;
        }
    }
    internal sealed class Request
    {
        internal readonly Choice[] Items;
        internal readonly Disposition How;
        internal Request(IEnumerable<Choice> files,Disposition how,bool verified,bool consent,bool irreversible)
        {
            Items=files.ToArray();
            if (Items.Length==0 || !consent || (how!=Disposition.Recycle && how!=Disposition.Permanent))
                throw new InvalidOperationException("没有明确确认删除。");
            if (how==Disposition.Permanent && !irreversible)
                throw new InvalidOperationException("永久删除必须再次确认。");
            if (!verified && Items.Any(f=>f.NeedsReview)) throw new InvalidOperationException("请先核实历史文件的用途。");
            if (Items.Select(f=>f.FilePath).Distinct(Places.Compare).Count()!=Items.Length ||
                Items.Select(f=>f.Stamp.Id).Distinct(Places.Compare).Count()!=Items.Length)
                throw new InvalidOperationException("清单含重复文件。");
            How=how;
        }
    }
    internal interface IFileAction
    {
        void Execute(Choice item,Disposition mode);
    }
    internal sealed class WindowsAction : IFileAction
    {
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle handle,int fileInfoClass,
            ref byte flag,uint length);
        public void Execute(Choice entry,Disposition mode)
        {
            if(mode==Disposition.Permanent)
            {
                // 独占打开同一文件，在原句柄上执行删除，消除按路径重新打开的时间差。
                using(var guard=new FileGuard(entry.FilePath,FileGuard.Mode.Permanent,entry.Stamp,entry.Intermediate))
                {
                    byte flag=1;
                    if(!SetFileInformationByHandle(guard.Handle,4,ref flag,1))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            else if (mode==Disposition.Recycle)
            {
                using(var shell=new RecycleSource(entry.FilePath))
                using(var guard=new FileGuard(entry.FilePath,FileGuard.Mode.Recycle,entry.Stamp,entry.Intermediate))
                {
                    shell.Recycle(guard);
                }
            }
            else throw new InvalidOperationException("未选择操作。");
            try {File.GetAttributes(entry.FilePath);}
            catch(FileNotFoundException) {return;}
            catch(DirectoryNotFoundException) {return;}
            throw new IOException("原路径仍有文件，无法确认结果，请刷新核对。");
        }
    }

    // Windows 外壳的专用回收接口，不请求永久移除，无法回收直接报错。
    internal sealed class RecycleSource : IDisposable
    {
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr ctx,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ITransferSource source);
            void GetParent(out IShellItem item);
            void GetDisplayName(uint type,[MarshalAs(UnmanagedType.LPWStr)]out string path);
            void GetAttributes(uint mask,out uint flags);
            void Compare(IShellItem item,uint hint,out int order);
        }
        [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITransferSource
        {
            void Advise(IntPtr sink,out uint cookie);
            void Unadvise(uint cookie);
            void SetProperties(IntPtr changes);
            void OpenItem(IShellItem item,uint flags,ref Guid iid,out IntPtr result);
            void MoveItem(IShellItem item,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name,uint flags,out IShellItem result);
            [PreserveSig] int RecycleItem(IShellItem item,IShellItem recycleBin,uint flags,out IShellItem recycled);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path,IntPtr ctx,ref Guid iid,out IShellItem item);
        [DllImport("shell32.dll",ExactSpelling=true,PreserveSig=false)]
        static extern void SHGetKnownFolderItem(ref Guid folder,uint flags,IntPtr token,ref Guid iid,out IShellItem item);
        IShellItem item,parent,bin,recycled;
        ITransferSource source;
        readonly string path;
        internal RecycleSource(string name)
        {
            if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA) throw new InvalidOperationException("回收站需要单线程单元。");
            path=Places.Clean(name);
            Guid iid=typeof(IShellItem).GUID, transfer=typeof(ITransferSource).GUID;
            Guid handler=new Guid("D5E346A1-F753-4932-B403-4574800E2498");
            Guid recycleFolder=new Guid("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
            try
            {
                SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
                SHCreateItemFromParsingName(Path.GetDirectoryName(path),IntPtr.Zero,ref iid,out parent);
                parent.BindToHandler(IntPtr.Zero,ref handler,ref transfer,out source);
                SHGetKnownFolderItem(ref recycleFolder,0,IntPtr.Zero,ref iid,out bin);
                if(source==null || bin==null || item==null) throw new IOException("系统未提供回收站服务。");
                string actual;item.GetDisplayName(0x80058000,out actual);
                if(!Places.Compare.Equals(actual,path)) throw new IOException("外壳返回的位置与文件不符。");
            }
            catch {Dispose();throw;}
        }
        internal void Recycle(FileGuard guard)
        {
            if(!Places.Compare.Equals(guard.PathName,path) || !guard.Data.Matches(guard.Read()))
                throw new IOException("回收前文件已变化。");
            int hr=source.RecycleItem(item,bin,0x80,out recycled);
            if(hr<0) Marshal.ThrowExceptionForHR(hr);
            if(recycled==null) throw new IOException("系统未返回回收站中的文件，无法确认结果，请手动核查。");
        }
        public void Dispose()
        {
            foreach(object o in new object[]{recycled,source,bin,parent,item})
                if(o!=null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
            recycled=bin=parent=item=null;source=null;
        }
    }

    internal interface IJournal
    {
        void Result(Choice entry,string error);
    }
    internal sealed class Summary
    {
        internal int Success, Failed;
        internal long Allocated;
        internal bool Stopped;
        internal readonly List<string> Errors=new List<string>();
        internal readonly Dictionary<string,long> FreeChanges=new Dictionary<string,long>();
    }
    internal static class Executor
    {
        internal static Summary Run(Request request,IFileAction action,IJournal log,CancellationToken stop,Action<int,int> report)
        {
            if(request==null || action==null || log==null) throw new ArgumentNullException("执行参数不全。");
            var summary=new Summary();
            foreach(Choice item in request.Items)
            {
                if(stop.IsCancellationRequested){summary.Stopped=true;break;}
                // 界面核对后可能又启动了后台任务。状态清单读不到时停止整批操作。
                bool active=Jobs.IsWatching(item.FilePath);
                string error=null;
                try
                {
                    if(active)throw new InvalidDataException("该目录正在跟踪后台任务，暂不能清理。");
                    using(var guard=new FileGuard(item.FilePath,FileGuard.Mode.Probe,item.Stamp,item.Intermediate)) { }
                    action.Execute(item,request.How);
                }
                catch(Exception ex)
                {
                    if(!Catalog.FileProblem(ex) && !(ex is COMException) && !(ex is InvalidOperationException)) throw;
                    error=ex.Message;
                }
                if(error==null){summary.Success++;summary.Allocated+=item.Stamp.Allocated;}
                else {summary.Failed++;summary.Errors.Add(item.FilePath+"  ·  "+error);}
                // 逐项落盘，日志写入失败立即停止后续操作。
                log.Result(item,error);
                report(summary.Success+summary.Failed,request.Items.Length);
            }
            return summary;
        }
        internal static Summary Apply(Request request,CancellationToken stop,Action<int,int> report)
        {
            Storage.RequireCurrent(request.Items.Select(item=>item.Harness).Distinct().ToArray());
            using(var log=new Audit(request))
            {
                var drives=request.Items.Select(e=>Path.GetPathRoot(e.FilePath)).Distinct(Places.Compare)
                    .ToDictionary(s=>s,s=>new DriveInfo(s).AvailableFreeSpace);
                var summary=Run(request,new WindowsAction(),log,stop,report);
                foreach(var d in drives)
                    summary.FreeChanges[d.Key]=new DriveInfo(d.Key).AvailableFreeSpace-d.Value;
                log.Finish(summary);
                return summary;
            }
        }
    }
}
