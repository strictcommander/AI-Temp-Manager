using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexTemp
{
    // 只存文件的身份与元数据，不读正文，不计算内容摘要。
    public sealed class Stamp
    {
        public string Id { get; set; }
        public long Created { get; set; }
        public long Modified { get; set; }
        public long Changed { get; set; }
        public long Bytes { get; set; }
        public long Allocated { get; set; }

        public bool Matches(Stamp other)
        {
            return other != null && Id == other.Id && Created == other.Created &&
                Modified == other.Modified && Changed == other.Changed &&
                Bytes == other.Bytes && Allocated == other.Allocated;
        }
    }

    internal static class Places
    {
        internal static readonly string User = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        internal static readonly StringComparer Compare = StringComparer.OrdinalIgnoreCase;
        internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Codex");
        internal static readonly string LegacyStore = Path.Combine(User, "Documents", "Codex", "临时文件记录");
        internal static readonly string Codex = Clean((Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(User, ".codex")).TrimEnd('\\'));
        internal static readonly string Settings = Path.Combine(Clean((Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "").TrimEnd('\\')), "CodexTempManager");
        internal static string Store {get{return Storage.Current(Platforms.Codex);}}
        internal static string Records {get{return Path.Combine(Store,"记录");}}
        internal static string Staging {get{return Path.Combine(Store,"暂存");}}
        internal static readonly string[] FixedSystemRoots = {
            Settings, Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        };
        internal static string[] ProtectedRoots = FixedSystemRoots.Concat(new[]{Codex,LegacyStore}).ToArray();
        internal static void Protect(IEnumerable<string> folders)
        {
            ProtectedRoots=FixedSystemRoots.Concat(new[]{Codex,LegacyStore}).Concat(folders)
                .Concat(Platforms.Supported.Select(c=>Platforms.Home(c.Id))).Distinct(Compare).ToArray();
        }
        static readonly HashSet<string> PrivateFolders = new HashSet<string>(new[] {
            ".claude",".cursor",".workbuddy",".codebuddy",".dsh",".dsh-beta",".opencode",".trae",".trae-cn",".gemini",
            ".antigravity",".antigravity-ide",".agents",".git",".svn",".hg",".codex",".ssh",".gnupg",".aws",".azure",".kube","$Recycle.Bin",
            "System Volume Information","Windows","Program Files","Program Files (x86)","ProgramData",
            "WindowsApps","Windows.old","Recovery","PerfLogs","node_modules","site-packages",".venv",
            "venv",".vscode",".idea","outputs","deliverables","input","inputs","raw","originals",
            "source","src","backup","backups","saves","checkpoints","models","weights","用户数据",
            "存档","备份","原始数据","原图","源码","源代码","成品","交付物","成果","正式结果","模型权重"
        }, Compare);
        static readonly HashSet<string> PrivateExtensions = new HashSet<string>(new[] {
            ".key",".pem",".pfx",".p12",".kdbx",".cer",".ovpn",".db",".db3",".sqlite",".sqlite3",
            ".mdf",".ldf",".vhd",".vhdx",".vdi",".vmdk",".bak",".sav",".ckpt",".safetensors",
            ".pt",".pth",".onnx",".h5",".hdf5",".gguf",".sys",".lnk",".url",".rdp",".reg",".dat-wal",
            ".crdownload",".part",".partial",".torrent"
        }, Compare);
        static readonly HashSet<string> IntermediateFolders = new HashSet<string>(
            Platforms.Supported.SelectMany(p=>Platforms.TemporaryFolders(p.Id)).Concat(new[]{"work","partial"}),Compare);
        internal static bool IsIntermediateFolder(string folder)
        {
            string[] parts=Clean(folder).Substring(3).Split('\\');
            return parts.Any(IntermediateFolders.Contains) && !parts.Contains("generated",Compare);
        }
        // 只承认专用目录段。项目本身可以在版本库中，但临时目录内不能另有仓库。
        internal static void RequireIntermediateFolder(string folder)
        {
            folder=Clean(folder);
            string error=Policy(folder,true,true);
            if(error!=null)throw new InvalidDataException(error);
            CheckFolders(folder);
            for(string dir=folder;;dir=Path.GetDirectoryName(dir))
            {
                string git=Path.Combine(dir,".git");
                if(Directory.Exists(git) || File.Exists(git))
                    throw new InvalidDataException("中间文件目录中包含源码仓库。");
                if(IntermediateFolders.Contains(Path.GetFileName(dir)))break;
            }
        }
        internal static bool Under(string path, string root)
        {
            if (String.IsNullOrEmpty(root) || String.IsNullOrEmpty(path)) return false;
            string r = root.TrimEnd('\\');
            return Compare.Equals(path,r) || path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }
        internal static string Clean(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                !((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) ||
                path.IndexOfAny(new[] { '/', '*', '?', '"', '|', '<', '>' }) >= 0 || path.IndexOf(':', 2) >= 0 ||
                path.Any(c => Char.IsControl(c) || (c >= 0x202a && c <= 0x202e) || (c >= 0x2066 && c <= 0x2069)))
                throw new InvalidDataException("必须是本地盘上的完整路径，不接受通配符、网络路径或数据流。");
            foreach (string part in path.Substring(3).Split('\\'))
            {
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" "))
                    throw new InvalidDataException("路径含空目录名、相对路径或无效结尾。");
                string name = part.Split('.')[0].TrimEnd().ToUpperInvariant();
                if (name == "CON" || name == "PRN" || name == "NUL" || name == "AUX" ||
                    (name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && Char.IsDigit(name[3])))
                    throw new InvalidDataException("系统设备名不能作为文件路径。");
            }
            string full = Path.GetFullPath(path);
            if (!Compare.Equals(full, path)) throw new InvalidDataException("路径不是规范的完整路径。");
            return Char.ToUpperInvariant(full[0]) + full.Substring(1);
        }
        internal static string Policy(string path, bool folder, bool intermediate=false)
        {
            if (ProtectedRoots.Any(root => Under(path, root)) || Compare.Equals(path, User) || Compare.Equals(path, Home) ||
                Compare.Equals(path, System.Reflection.Assembly.GetExecutingAssembly().Location))
                return "受保护的位置";
            return PathPolicy(path,folder,intermediate);
        }
        internal static string PathPolicy(string path,bool folder,bool intermediate=false)
        {
            string[] pieces = path.Substring(3).Split('\\');
            if (pieces.Take(folder ? pieces.Length : pieces.Length - 1).Any(PrivateFolders.Contains))
                return "受保护的目录";
            if(intermediate && !IsIntermediateFolder(folder ? path : Path.GetDirectoryName(path)))
                return "中间文件必须位于独立的 partial、work 或平台临时目录，不能来自 generated。";
            if (folder) return null;
            string name = pieces[pieces.Length-1];
            string ext=Path.GetExtension(name);
            bool allowedData=intermediate && (Compare.Equals(ext,".h5") || Compare.Equals(ext,".hdf5"));
            if (pieces.Length < 2 || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                Compare.Equals(name,"CLAUDE.md") || Compare.Equals(name,"GEMINI.md") ||
                Compare.Equals(name,"prompt-inject.md") || Compare.Equals(name,"hooks.json") ||
                Compare.Equals(name,"AGENTS.md") || Compare.Equals(name,"desktop.ini") ||
                Compare.Equals(name,".git") || Compare.Equals(name,".gitignore") || Compare.Equals(name,".gitattributes") ||
                Compare.Equals(name,".npmrc") || Compare.Equals(name,".netrc") || Compare.Equals(name,"id_rsa") ||
                Compare.Equals(name,"id_ed25519") || Compare.Equals(name,"credentials") ||
                (!allowedData && PrivateExtensions.Contains(ext)) || name.EndsWith("-wal", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)) return "受保护的文件";
            return null;
        }
        internal static string[] FixedRoots()
        {
            return DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed && d.IsReady)
                .Select(d=>d.Name).ToArray();
        }
        internal static void FixedDisk(string path)
        {
            var disk = new DriveInfo(path.Substring(0,3));
            if (disk.DriveType != DriveType.Fixed || !disk.IsReady ||
                !(Compare.Equals(disk.DriveFormat,"NTFS") || Compare.Equals(disk.DriveFormat,"ReFS")))
                throw new InvalidDataException("仅处理可用的本地 NTFS 或 ReFS 固定磁盘。");
        }
        internal static void CheckFolders(string folder)
        {
            FixedDisk(folder);
            string current = folder.Substring(0,3);
            foreach (string piece in folder.Substring(3).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, piece);
                FileAttributes a = File.GetAttributes(current);
                if ((a & FileAttributes.ReparsePoint) != 0 || (a & FileAttributes.Directory) == 0)
                    throw new InvalidDataException("路径经过链接或非目录，已阻止。");
            }
        }
        internal static void MakeStore(string folder)
        {
            folder = Clean(folder);
            CheckFolders(Storage.WritingRoot(folder));
            CreateChecked(folder);
        }
        internal static void CreateChecked(string folder)
        {
            folder=Clean(folder);
            FixedDisk(folder);
            string current = folder.Substring(0,3);
            foreach (string part in folder.Substring(3).Split('\\'))
            {
                current = Path.Combine(current,part);
                if(!Directory.Exists(current)) Directory.CreateDirectory(current);
                if ((File.GetAttributes(current) & (FileAttributes.ReparsePoint|FileAttributes.Directory)) != FileAttributes.Directory)
                    throw new InvalidDataException("记录目录经过链接。");
            }
            CheckFolders(folder);
        }
        internal static void RequirePlain(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("无法读取链接或目录。");
        }
    }

    // 每次枚举或刷新独立建立，仅复用已通过检查的父目录。每个文件仍须独占打开并核对真实路径。
    internal sealed class FolderChecks
    {
        readonly HashSet<string> normal=new HashSet<string>(Places.Compare);
        readonly HashSet<string> intermediate=new HashSet<string>(Places.Compare);
        internal void Check(string folder,bool special)
        {
            var verified=special?intermediate:normal;
            lock(verified)if(verified.Contains(folder))return;
            if(special)Places.RequireIntermediateFolder(folder);
            else Places.CheckFolders(folder);
            lock(verified)verified.Add(folder);
        }
    }

    internal sealed class FileGuard : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public uint Attr, BirthLow, BirthHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Basic { public long Birth, Access, Write, Change; public uint Attr; }
        [StructLayout(LayoutKind.Sequential)]
        struct Standard { public long Allocation, Size; public uint Links; public byte Pending, Directory; }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,
            uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info data);
        [DllImport("kernel32.dll",SetLastError=true,EntryPoint="GetFileInformationByHandleEx")]
        static extern bool GetBasic(SafeFileHandle h,int kind,out Basic data,int len);
        [DllImport("kernel32.dll",SetLastError=true,EntryPoint="GetFileInformationByHandleEx")]
        static extern bool GetStandard(SafeFileHandle h,int kind,out Standard data,int len);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle h,StringBuilder name,uint n,uint flags);

        internal readonly SafeFileHandle Handle;
        internal readonly Stamp Data;
        internal readonly string PathName;
        internal enum Mode { Probe, Permanent, Recycle }
        internal FileGuard(string input, Mode mode, Stamp expected) : this(input, mode, expected, false) { }
        internal FileGuard(string input, Mode mode, Stamp expected,bool intermediate)
            : this(input,mode,expected,intermediate,null) { }
        FileGuard(string input, Mode mode, Stamp expected,bool intermediate, FileAttributes? listed,FolderChecks checks=null)
        {
            PathName = Places.Clean(input);
            string protectedReason = Places.Policy(PathName,false,intermediate);
            if (protectedReason != null) throw new InvalidDataException(protectedReason);
            // 枚举阶段父级已逐层检查。实际操作时重新从盘根检查，不复用枚举结果。
            if(checks!=null && mode==Mode.Probe && expected==null)checks.Check(Path.GetDirectoryName(PathName),intermediate);
            else if(intermediate)Places.RequireIntermediateFolder(Path.GetDirectoryName(PathName));
            else if(!listed.HasValue)Places.CheckFolders(Path.GetDirectoryName(PathName));
            CheckAttributes(listed ?? File.GetAttributes(PathName));
            // 独占读取可识别正在使用的文件，回收阶段允许系统外壳重命名。
            uint access = 0x80000000u | (mode == Mode.Permanent ? 0x10000u : 0u);
            uint share = mode == Mode.Recycle ? 5u : 0u;
            Handle = CreateFile(@"\\?\" + PathName,access,share,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
            if (Handle.IsInvalid) { int e=Marshal.GetLastWin32Error(); Handle.Dispose(); throw new Win32Exception(e); }
            try
            {
                Data = Read();
                if (expected != null && !expected.Matches(Data)) throw new InvalidDataException("文件已变动或被替换");
            }
            catch { Handle.Dispose(); throw; }
        }
        static void CheckAttributes(FileAttributes attrs)
        {
            if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline |
                FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Encrypted |
                (FileAttributes)0x00440000)) != 0)
                throw new InvalidDataException("目录、链接、系统、只读、加密或云端文件受保护");
        }
        internal Stamp Read()
        {
            Info info; Basic b; Standard s;
            if (!GetFileInformationByHandle(Handle,out info) ||
                !GetBasic(Handle,0,out b,Marshal.SizeOf(typeof(Basic))) ||
                !GetStandard(Handle,1,out s,Marshal.SizeOf(typeof(Standard))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CheckAttributes((FileAttributes)b.Attr);
            if (s.Directory != 0 || s.Pending != 0 || s.Links != 1 || info.Links != 1)
                throw new InvalidDataException("硬链接、目录或待删除文件受保护");
            return new Stamp { Id = CheckedId(Handle,PathName,info), Created=b.Birth, Modified=b.Write, Changed=b.Change,
                Bytes=s.Size, Allocated=s.Allocation };
        }
        static string CheckedId(SafeFileHandle handle,string path,Info info)
        {
            StringBuilder sb=new StringBuilder(Math.Max(512,path.Length+16));
            uint n=GetFinalPathNameByHandle(handle,sb,(uint)sb.Capacity,0);
            if(n==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            if(n>=sb.Capacity || !Places.Compare.Equals(sb.ToString(),@"\\?\"+path))
                throw new InvalidDataException("真实位置与记录不一致");
            if(info.IndexLow==0 && info.IndexHigh==0)throw new InvalidDataException("无法识别文件身份");
            return info.Volume.ToString("X8")+"-"+info.IndexHigh.ToString("X8")+info.IndexLow.ToString("X8");
        }
        // 后台任务只绑定原目录。新增文件会改变目录的修改时间，不改变卷、文件号和创建时间。
        internal static string FolderId(string folder)
        {
            folder=Places.Clean(folder);
            Places.RequireIntermediateFolder(folder);
            using(var h=CreateFile(@"\\?\"+folder,0x80,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero))
            {
                Info info;
                if(h.IsInvalid || !GetFileInformationByHandle(h,out info))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var attr=(FileAttributes)info.Attr;
                if((attr & (FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory ||
                    (info.BirthHigh==0 && info.BirthLow==0))
                    throw new InvalidDataException("无法确认后台任务的原始目录。");
                return CheckedId(h,folder,info)+"-"+info.BirthHigh.ToString("X8")+info.BirthLow.ToString("X8");
            }
        }
        internal static Stamp Inspect(string path)
        {
            return Inspect(path,false);
        }
        internal static Stamp Inspect(string path,bool intermediate)
        {
            using (FileGuard guard = new FileGuard(path,Mode.Probe,null,intermediate)) return guard.Data;
        }
        internal static Stamp Inspect(string path,bool intermediate,FolderChecks checks)
        {
            using(var guard=new FileGuard(path,Mode.Probe,null,intermediate,null,checks))return guard.Data;
        }
        internal static Stamp InspectListed(string path,FileAttributes attributes)
        {
            using (FileGuard guard = new FileGuard(path,Mode.Probe,null,false,attributes)) return guard.Data;
        }
        internal static string LogVersion(SafeFileHandle handle)
        {
            Info i;Basic basic;
            if(!GetFileInformationByHandle(handle,out i) ||
                !GetBasic(handle,0,out basic,Marshal.SizeOf(typeof(Basic))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return String.Join(":",i.Volume,i.IndexHigh,i.IndexLow,basic.Birth,basic.Change,basic.Write,i.SizeHigh,i.SizeLow);
        }
        internal static void RequireSinglePlainFile(SafeFileHandle handle,string path)
        {
            Info info;
            if(!GetFileInformationByHandle(handle,out info))throw new Win32Exception(Marshal.GetLastWin32Error());
            CheckAttributes((FileAttributes)info.Attr);
            var actual=new StringBuilder(Math.Max(512,path.Length+16));
            uint count=GetFinalPathNameByHandle(handle,actual,(uint)actual.Capacity,0);
            if(info.Links!=1 || count==0 || count>=actual.Capacity || !Places.Compare.Equals(actual.ToString(),@"\\?\"+path))
                throw new InvalidDataException("清单位置不一致或存在链接，已阻止写入。");
        }
        public void Dispose() { Handle.Dispose(); }
    }
}
