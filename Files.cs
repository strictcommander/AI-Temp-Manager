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
        internal static string Store {get;private set;}
        internal static string Records {get{return Path.Combine(Store,"记录");}}
        internal static string Staging {get{return Path.Combine(Store,"暂存");}}
        internal static string Logs {get{return Path.Combine(Store,"删除历史");}}
        internal static readonly string[] SystemRoots = {
            Settings, Codex, Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        };
        internal static string[] ProtectedRoots = SystemRoots.Concat(new[]{LegacyStore}).ToArray();
        internal static void SelectStore(string path,IEnumerable<string> previous)
        {
            Store=path;
            ProtectedRoots=SystemRoots.Concat(new[]{LegacyStore,path}).Concat(previous).Distinct(Compare).ToArray();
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
            ".pt",".pth",".onnx",".h5",".gguf",".sys",".lnk",".url",".rdp",".reg",".dat-wal",
            ".crdownload",".part",".partial",".torrent"
        }, Compare);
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
        internal static string Policy(string path, bool folder)
        {
            if (ProtectedRoots.Any(root => Under(path, root)) || Compare.Equals(path, User) || Compare.Equals(path, Home) ||
                Compare.Equals(path, System.Reflection.Assembly.GetExecutingAssembly().Location))
                return "受保护的位置";
            return PathPolicy(path,folder);
        }
        internal static string PathPolicy(string path,bool folder)
        {
            string[] pieces = path.Substring(3).Split('\\');
            if (pieces.Take(folder ? pieces.Length : pieces.Length - 1).Any(PrivateFolders.Contains))
                return "受保护的目录";
            if (folder) return null;
            string name = pieces[pieces.Length-1];
            if (pieces.Length < 2 || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                Compare.Equals(name,"CLAUDE.md") || Compare.Equals(name,"GEMINI.md") ||
                Compare.Equals(name,"prompt-inject.md") || Compare.Equals(name,"hooks.json") ||
                Compare.Equals(name,"AGENTS.md") || Compare.Equals(name,"desktop.ini") ||
                Compare.Equals(name,".git") || Compare.Equals(name,".gitignore") || Compare.Equals(name,".gitattributes") ||
                Compare.Equals(name,".npmrc") || Compare.Equals(name,".netrc") || Compare.Equals(name,"id_rsa") ||
                Compare.Equals(name,"id_ed25519") || Compare.Equals(name,"credentials") ||
                PrivateExtensions.Contains(Path.GetExtension(name)) || name.EndsWith("-wal", StringComparison.OrdinalIgnoreCase) ||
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
            if (!Under(folder,Store)) throw new InvalidDataException("记录必须保存在固定目录。");
            CheckFolders(Store);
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
        internal FileGuard(string input, Mode mode, Stamp expected) : this(input, mode, expected, null) { }
        FileGuard(string input, Mode mode, Stamp expected, FileAttributes? listed)
        {
            PathName = Places.Clean(input);
            string protectedReason = Places.Policy(PathName,false);
            if (protectedReason != null) throw new InvalidDataException(protectedReason);
            // 枚举阶段父级已逐层检查。实际操作时重新从盘根检查，不复用枚举结果。
            if (!listed.HasValue) Places.CheckFolders(Path.GetDirectoryName(PathName));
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
            StringBuilder sb = new StringBuilder(Math.Max(512, PathName.Length+16));
            uint n=GetFinalPathNameByHandle(Handle,sb,(uint)sb.Capacity,0);
            if (n == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (n >= sb.Capacity || !Places.Compare.Equals(sb.ToString(),@"\\?\" + PathName))
                throw new InvalidDataException("真实位置与记录不一致");
            if (info.IndexLow == 0 && info.IndexHigh == 0) throw new InvalidDataException("无法识别文件身份");
            return new Stamp { Id = info.Volume.ToString("X8") + "-" + info.IndexHigh.ToString("X8") +
                info.IndexLow.ToString("X8"), Created=b.Birth, Modified=b.Write, Changed=b.Change,
                Bytes=s.Size, Allocated=s.Allocation };
        }
        internal static Stamp Inspect(string path)
        {
            using (FileGuard guard = new FileGuard(path,Mode.Probe,null)) return guard.Data;
        }
        internal static Stamp InspectListed(string path,FileAttributes attributes)
        {
            using (FileGuard guard = new FileGuard(path,Mode.Probe,null,attributes)) return guard.Data;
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
