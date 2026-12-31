using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace CatNestInstaller
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string silentTarget = null;
            bool noReg = false;
            bool noShortcut = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--silent=", StringComparison.OrdinalIgnoreCase))
                {
                    silentTarget = a.Substring("--silent=".Length).Trim('"', ' ');
                }
                else if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                {
                    silentTarget = (i + 1 < args.Length && !args[i + 1].StartsWith("--")) ? args[++i] : Engine.DefaultTarget();
                }
                else if (string.Equals(a, "--noreg", StringComparison.OrdinalIgnoreCase)) noReg = true;
                else if (string.Equals(a, "--noshortcut", StringComparison.OrdinalIgnoreCase)) noShortcut = true;
                else if (!a.StartsWith("--") && silentTarget == null) silentTarget = a;
            }

            if (silentTarget != null)
            {
                if (silentTarget.Length == 0) silentTarget = Engine.DefaultTarget();
                int code = Engine.Run(silentTarget, !noShortcut, !noShortcut, noReg, null, true);
                Environment.Exit(code);
            }

            Application app = new Application();
            app.Run(new InstallerWindow());
        }
    }

    /// <summary>
    /// 安装引擎，GUI 与 --silent 共用：
    /// 纯托管解压（不再调用 Shell.Application.CopyHere，不会弹出资源管理器对话框、不会异步半途而废）、
    /// 自动退出占用进程、逐文件复制带重试，失败时明确指出是哪个文件、什么原因。
    /// </summary>
    /// <summary>
    /// 安装前环境体检（Windows 7 兼容）：
    /// · 低于 Windows 7 直接拒绝；
    /// · Windows 7 必须是 SP1（内核版本 7601）且已装 KB2533623（提供 AddDllDirectory / SetDefaultDllDirectories，
    ///   内置的 Python 3.8 运行时靠它加载扩展模块）——缺补丁会直接拒绝，免得装完解密时才发现起不来；
    /// · UCRT（ucrtbase.dll + api-ms-win-crt-*.dll）已随包放在运行时目录里做应用本地部署，不要求系统先装 KB2999226；
    /// · 版本号用 ntdll!RtlGetVersion 读取，不受 exe 兼容性清单和“兼容模式”影响。
    /// </summary>
    public static class SystemCheck
    {
        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OSVERSIONINFOEX versionInfo);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OSVERSIONINFOEX
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        public static string OsName(int major, int minor, int build)
        {
            if (major == 6 && minor == 0) return "Windows Vista";
            if (major == 6 && minor == 1) return "Windows 7";
            if (major == 6 && minor == 2) return "Windows 8";
            if (major == 6 && minor == 3) return "Windows 8.1";
            if (major == 10) return build >= 22000 ? "Windows 11" : "Windows 10";
            if (major == 5) return "Windows XP";
            return "Windows " + major + "." + minor;
        }

        /// <summary>kernel32 是否导出 KB2533623 提供的两个 API。</summary>
        public static bool HasKb2533623()
        {
            IntPtr k32 = GetModuleHandle("kernel32.dll");
            if (k32 == IntPtr.Zero) return false;
            return GetProcAddress(k32, "AddDllDirectory") != IntPtr.Zero
                && GetProcAddress(k32, "SetDefaultDllDirectories") != IntPtr.Zero;
        }

        /// <summary>返回 null 表示通过；否则返回给用户看的中文原因。osSummary 始终带回实际系统版本描述。</summary>
        public static string Check(out string osSummary)
        {
            OSVERSIONINFOEX v = new OSVERSIONINFOEX();
            v.dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEX));
            int nt = RtlGetVersion(ref v);
            int major = v.dwMajorVersion, minor = v.dwMinorVersion, build = v.dwBuildNumber;
            string name = OsName(major, minor, build);
            string arch = Environment.Is64BitOperatingSystem ? "64 位" : "32 位";
            osSummary = string.Format("{0} {1}.{2}.{3}（{4}）", name, major, minor, build, arch);
            if (nt != 0) return null; // 极端情况拿不到版本号时不做拦截，交给后续流程

            bool atLeastWin7 = major > 6 || (major == 6 && minor >= 1);
            if (!atLeastWin7)
                return "猫窝需要 Windows 7 SP1 及以上系统，当前系统是 " + osSummary + "。";

            if (major == 6 && minor == 1)
            {
                if (build < 7601)
                    return "Windows 7 需要先安装 Service Pack 1（SP1，版本号应为 6.1.7601）再安装猫窝，\r\n当前检测到的是 " + osSummary + "。";
                if (!HasKb2533623())
                    return "Windows 7 缺少必需的系统补丁 KB2533623（内置 Python 3.8 运行时依赖）。\r\n" +
                           "请先安装微软官方补丁 Windows6.1-KB2533623（装完无需重启），再重新运行本安装器。";
            }
            return null;
        }
    }

    public static class Engine
    {
        public static string DefaultTarget()
        {
            if (Directory.Exists(@"D:\")) return @"D:\maowo";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "maowo");
        }

        public static int Run(string target, bool desktop, bool start, bool noReg, Action<string> status, bool silent)
        {
            StringBuilder log = new StringBuilder();
            log.AppendLine("时间：" + DateTime.Now.ToString("s"));
            log.AppendLine("目标：" + target);
            log.AppendLine("静默：" + silent + "，写注册表：" + (noReg ? "否" : "是"));
            string osSummary;
            string blocker = SystemCheck.Check(out osSummary);
            log.AppendLine("系统：" + osSummary);
            if (blocker != null)
            {
                log.AppendLine("环境检查：" + blocker.Replace("\r", "").Replace("\n", " "));
                log.AppendLine("结果：未安装（系统不满足要求）");
                WriteLog(log);
                if (status != null) status("系统不满足要求：" + blocker.Split('\n')[0].Trim());
                if (!silent) MessageBox.Show(blocker, "系统不满足安装要求", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 2;
            }
            try
            {
                Install(target, desktop, start, noReg, status, log);
                log.AppendLine("结果：成功");
                WriteLog(log);
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("结果：失败");
                log.AppendLine(ex.ToString());
                WriteLog(log);
                if (status != null) status("安装失败：" + ex.Message);
                if (!silent) MessageBox.Show(ex.Message, "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private static void WriteLog(StringBuilder log)
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "catnest_install.log"), log.ToString(), Encoding.UTF8); }
            catch { }
        }

        private static void Report(Action<string> status, StringBuilder log, string text)
        {
            log.AppendLine(text);
            if (status != null) status(text);
        }

        private static void Install(string target, bool desktop, bool start, bool noReg, Action<string> status, StringBuilder log)
        {
            target = NormalizeTarget(target);
            Report(status, log, "安装位置：" + target);

            string root = Path.GetPathRoot(target);
            if (string.IsNullOrEmpty(root)) throw new Exception("安装路径不合法：" + target);
            if (!Directory.Exists(root)) throw new Exception("目标磁盘 " + root + " 不存在，请换一个安装位置。");
            if (target.Length <= root.TrimEnd('\\').Length)
                throw new Exception("不能直接装到磁盘根目录，请指定一个子文件夹，例如 D:\\maowo。");
            if (target.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                throw new Exception("安装路径包含非法字符：" + target);

            string temp = Path.Combine(Path.GetTempPath(), "CatNestSetup_" + Guid.NewGuid().ToString("N"));
            string payloadRoot = Path.Combine(temp, "files");
            try
            {
                bool upgrading = File.Exists(Path.Combine(target, "猫窝.exe"));
                int killed = CloseRunningFrom(target, status, log);
                if (upgrading)
                    Report(status, log, killed > 0
                        ? "检测到旧版本，已退出正在运行的程序，开始覆盖升级（保留 data 设置）。"
                        : "检测到旧版本，将覆盖程序文件并保留 data 设置。");

                Report(status, log, "正在解压主程序和素材…");
                ExtractPayload(payloadRoot, status, log);
                if (!File.Exists(Path.Combine(payloadRoot, "猫窝.exe")))
                    throw new Exception("安装包里的载荷已损坏（找不到 猫窝.exe），请重新获取安装包。");

                long need = DirectorySize(payloadRoot);
                DriveInfo drive = null;
                try { drive = new DriveInfo(root); }
                catch (ArgumentException) { }
                if (drive != null && drive.AvailableFreeSpace < need * 2)
                    throw new Exception("目标磁盘剩余空间不足：当前 " + (drive.AvailableFreeSpace / 1048576)
                        + " MB，至少需要 " + (need * 2 / 1048576) + " MB。");

                Directory.CreateDirectory(target);
                EnsureWritable(target);

                Report(status, log, "正在写入程序文件…");
                CopyPayload(payloadRoot, target, status, log);

                string installedMain = Path.Combine(target, "猫窝.exe");
                string uninstall = Path.Combine(target, "uninstall.exe");
                CopyFileRetry(installedMain, uninstall, 4);

                if (!noReg)
                {
                    Report(status, log, "正在写入卸载入口和快捷方式…");
                    try
                    {
                        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\猫窝"))
                        {
                            key.SetValue("DisplayName", "猫窝");
                            key.SetValue("DisplayVersion", "1.1.1");
                            key.SetValue("Publisher", "自用");
                            key.SetValue("InstallLocation", target);
                            key.SetValue("DisplayIcon", installedMain);
                            key.SetValue("UninstallString", "\"" + uninstall + "\" --uninstall");
                            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                            key.SetValue("EstimatedSize", (int)(DirectorySize(target) / 1024), RegistryValueKind.DWord);
                        }
                    }
                    catch (Exception ex) { Report(status, log, "写入注册表失败（不影响使用）：" + ex.Message); }

                    string icon = installedMain;
                    if (desktop)
                    {
                        try
                        {
                            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "猫窝.lnk"),
                                installedMain, "", target, icon, "猫窝 工具箱");
                        }
                        catch (Exception ex) { Report(status, log, "创建桌面快捷方式失败：" + ex.Message); }
                    }
                    if (start)
                    {
                        try
                        {
                            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "猫窝");
                            Directory.CreateDirectory(dir);
                            CreateShortcut(Path.Combine(dir, "猫窝.lnk"), installedMain, "", target, icon, "猫窝 工具箱");
                            CreateShortcut(Path.Combine(dir, "卸载猫窝.lnk"), uninstall, "--uninstall", target, icon, "卸载猫窝");
                        }
                        catch (Exception ex) { Report(status, log, "创建开始菜单项失败：" + ex.Message); }
                    }
                    try { CatNest.ShellMenu.Register(Path.Combine(target, @"tools\7z\7zFM.exe")); }
                    catch (Exception ex) { Report(status, log, "注册 7-Zip 右键菜单失败：" + ex.Message); }
                }

                Report(status, log, "校验安装结果…");
                Verify(target, payloadRoot, log);
                Report(status, log, "安装完成。");
            }
            finally
            {
                for (int i = 0; i < 3; i++)
                {
                    try { Directory.Delete(temp, true); break; }
                    catch { Thread.Sleep(200); }
                }
            }
        }

        public static string NormalizeTarget(string target)
        {
            if (target == null) return "";
            return target.Trim().Trim('"', ' ').TrimEnd('\\');
        }

        /// <summary>只结束「装在这个目录里」的猫窝/7-Zip/Geek 进程，避免误杀别处的程序。</summary>
        private static int CloseRunningFrom(string target, Action<string> status, StringBuilder log)
        {
            string prefix = target.TrimEnd('\\') + "\\";
            int killed = 0;
            foreach (Process process in Process.GetProcesses())
            {
                try
                {
                    string path;
                    try { path = process.MainModule.FileName; }
                    catch { continue; }
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    if (name != "猫窝" && name != "uninstall" && name != "geek" && !name.StartsWith("7z")) continue;
                    process.Kill();
                    try { process.WaitForExit(3000); }
                    catch { }
                    killed++;
                    log.AppendLine("已结束占用进程：" + path);
                }
                catch (Exception ex)
                {
                    log.AppendLine("结束进程失败：" + ex.Message);
                }
            }
            if (killed > 0)
            {
                Report(status, log, "已退出 " + killed + " 个正在运行的程序，等待文件句柄释放…");
                Thread.Sleep(600);
            }
            return killed;
        }

        private static void ExtractPayload(string destination, Action<string> status, StringBuilder log)
        {
            string zipPath = Path.Combine(Path.GetTempPath(), "CatNestPayload_" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("CatNest.Payload"))
                {
                    if (input == null) throw new Exception("安装包内没有载荷资源，文件可能不完整或被安全软件删改。");
                    using (FileStream output = File.Create(zipPath)) input.CopyTo(output);
                }
                Directory.CreateDirectory(destination);
                int total = 0, done = 0;
                using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8))
                {
                    total = archive.Entries.Count;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        done++;
                        string relative = entry.FullName.Replace('/', '\\');
                        if (relative.EndsWith("\\") || string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(Path.Combine(destination, relative));
                            continue;
                        }
                        string filePath = Path.Combine(destination, relative);
                        string dir = Path.GetDirectoryName(filePath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        try
                        {
                            entry.ExtractToFile(filePath, true);
                        }
                        catch (Exception ex)
                        {
                            throw new Exception("解压 " + relative + " 失败：" + Friendly(ex));
                        }
                        if (done % 50 == 0) Report(status, log, "正在解压载荷… " + done + "/" + total);
                    }
                }
                log.AppendLine("载荷解压完成，共 " + total + " 个条目");
            }
            finally
            {
                try { File.Delete(zipPath); } catch { }
            }
        }

        private static void EnsureWritable(string target)
        {
            string probe = Path.Combine(target, ".catnest_write_" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream fs = File.Create(probe)) fs.WriteByte(0);
            }
            catch (UnauthorizedAccessException)
            {
                throw new Exception("没有写入权限：" + target
                    + "\n请换一个当前用户可写的目录（例如 D:\\maowo），不要装进 Program Files 或系统保护目录。");
            }
            catch (IOException ex)
            {
                throw new Exception("无法写入 " + target + "：" + Friendly(ex));
            }
            finally
            {
                try { File.Delete(probe); } catch { }
            }
        }

        private static void CopyPayload(string source, string destination, Action<string> status, StringBuilder log)
        {
            string[] files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
            List<string> errors = new List<string>();
            for (int i = 0; i < files.Length; i++)
            {
                string relative = files[i].Substring(source.Length).TrimStart('\\');
                string target = Path.Combine(destination, relative);
                try
                {
                    string dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    CopyFileRetry(files[i], target, 4);
                }
                catch (Exception ex)
                {
                    errors.Add(relative + " —— " + Friendly(ex));
                    log.AppendLine("复制失败：" + relative + " : " + ex.Message);
                }
                if ((i + 1) % 20 == 0 || i + 1 == files.Length)
                    Report(status, log, "正在写入程序文件… " + (i + 1) + "/" + files.Length);
            }
            log.AppendLine("复制文件 " + files.Length + " 个，失败 " + errors.Count + " 个");
            if (errors.Count > 0)
            {
                StringBuilder message = new StringBuilder();
                message.AppendLine("有 " + errors.Count + " 个文件没能写入（安装不完整）：");
                for (int k = 0; k < errors.Count && k < 6; k++) message.AppendLine("  · " + errors[k]);
                if (errors.Count > 6) message.AppendLine("  · 其余 " + (errors.Count - 6) + " 个见日志");
                message.AppendLine();
                message.AppendLine("「文件被占用」→ 先完全退出猫窝、7-Zip、Geek，以及打开着该目录的压缩/预览窗口，再重新安装。");
                message.AppendLine("「没有权限」→ 换到 D:\\maowo 这类普通目录，不要装在 Program Files 或系统保护位置。");
                message.AppendLine("详细日志：%TEMP%\\catnest_install.log");
                throw new Exception(message.ToString());
            }
        }

        private static void CopyFileRetry(string source, string target, int attempts)
        {
            Exception last = null;
            for (int i = 1; i <= attempts; i++)
            {
                try
                {
                    if (File.Exists(target))
                    {
                        FileAttributes attributes = File.GetAttributes(target);
                        if ((attributes & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(target, attributes & ~FileAttributes.ReadOnly);
                    }
                    File.Copy(source, target, true);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (i < attempts) Thread.Sleep(300 * i);
                }
            }
            throw last;
        }

        private static void Verify(string target, string payloadRoot, StringBuilder log)
        {
            string[] keys = new string[] { "猫窝.exe", @"assets\icon.ico", @"tools\7z\7z.dll", @"tools\7z\7zFM.exe" };
            List<string> missing = new List<string>();
            foreach (string key in keys)
                if (!File.Exists(Path.Combine(target, key))) missing.Add(key);

            string[] expected = Directory.GetFiles(payloadRoot, "*", SearchOption.AllDirectories);
            int present = 0;
            foreach (string file in expected)
                if (File.Exists(Path.Combine(target, file.Substring(payloadRoot.Length).TrimStart('\\')))) present++;

            log.AppendLine("校验：应有 " + expected.Length + " 个文件，实际 " + present + " 个，缺失关键文件 " + missing.Count + " 个");
            if (missing.Count > 0)
            {
                List<string> quoted = new List<string>();
                foreach (string one in missing) quoted.Add(one);
                throw new Exception("安装后缺少关键文件：" + string.Join("、", quoted.ToArray()));
            }
            if (present < expected.Length)
                log.AppendLine("警告：有 " + (expected.Length - present) + " 个文件未落盘。");
        }

        private static string Friendly(Exception ex)
        {
            string m = ex.Message == null ? "" : ex.Message;
            if (m.IndexOf("正由另一进程使用", StringComparison.Ordinal) >= 0 ||
                m.IndexOf("另一个程序正在使用", StringComparison.Ordinal) >= 0 ||
                m.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0)
                return "文件被占用（猫窝 / 7-Zip / 资源管理器预览 正在使用它），请退出这些程序后重试。";
            if (ex is UnauthorizedAccessException ||
                m.IndexOf("拒绝访问", StringComparison.Ordinal) >= 0 ||
                m.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0)
                return "没有权限或被安全软件拦截，请换到普通目录或先允许该程序。";
            if (m.IndexOf("空间不足", StringComparison.Ordinal) >= 0 ||
                m.IndexOf("not enough space", StringComparison.OrdinalIgnoreCase) >= 0)
                return "磁盘空间不足。";
            return m;
        }

        private static long DirectorySize(string directory)
        {
            long total = 0;
            foreach (string file in Directory.GetFiles(directory)) total += new FileInfo(file).Length;
            foreach (string child in Directory.GetDirectories(directory)) total += DirectorySize(child);
            return total;
        }

        private static bool CreateShortcut(string lnk, string target, string args, string workdir, string icon, string desc)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut = shell.CreateShortcut(lnk);
            shortcut.TargetPath = target;
            shortcut.Arguments = args;
            shortcut.WorkingDirectory = workdir;
            shortcut.IconLocation = icon;
            shortcut.Description = desc;
            shortcut.Save();
            return File.Exists(lnk);
        }
    }

    public class InstallerWindow : Window
    {
        private TextBox pathBox;
        private CheckBox desktopCheck;
        private CheckBox startCheck;
        private Button installButton;
        private TextBlock statusText;

        public InstallerWindow()
        {
            Title = "安装猫窝 · 工具箱";
            Width = 540;
            Height = 360;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f6dfe8"));
            FontFamily = new FontFamily("Microsoft YaHei UI");

            Canvas root = new Canvas();
            Content = root;
            TextBlock title = new TextBlock
            {
                Text = "安装猫窝",
                FontSize = 30,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#b13c6b"))
            };
            Put(root, title, 28, 24);
            TextBlock desc = new TextBlock
            {
                Text = "免 Python · 免管理员 · 仅写入当前用户",
                FontSize = 12,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585"))
            };
            Put(root, desc, 30, 72);
            TextBlock pathLabel = new TextBlock { Text = "安装位置", FontSize = 12, Foreground = desc.Foreground };
            Put(root, pathLabel, 30, 112);
            pathBox = new TextBox
            {
                Width = 370,
                Height = 30,
                FontSize = 12,
                Text = Engine.DefaultTarget(),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Put(root, pathBox, 30, 138);
            Button browse = new Button { Content = "浏览…", Width = 78, Height = 30, FontSize = 12 };
            Put(root, browse, 410, 138);
            browse.Click += delegate
            {
                Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog();
                dialog.SelectedPath = pathBox.Text;
                if (dialog.ShowDialog() == Forms.DialogResult.OK)
                    pathBox.Text = Path.Combine(dialog.SelectedPath, "maowo");
            };
            desktopCheck = new CheckBox { Content = "创建桌面快捷方式", IsChecked = true, FontSize = 12, Foreground = desc.Foreground };
            Put(root, desktopCheck, 30, 184);
            startCheck = new CheckBox { Content = "创建开始菜单项（含卸载猫窝）", IsChecked = true, FontSize = 12, Foreground = desc.Foreground };
            Put(root, startCheck, 240, 184);
            installButton = new Button
            {
                Content = "立即安装",
                Width = 458,
                Height = 44,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#c84476")),
                Foreground = Brushes.White,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            Put(root, installButton, 30, 224);
            installButton.Click += Install;
            statusText = new TextBlock
            {
                Text = "支持 Win7 SP1 及以上 · 内置 Geek、7-Zip 与 64/32 位音频解密运行时",
                FontSize = 11,
                Foreground = desc.Foreground,
                Width = 460,
                TextWrapping = TextWrapping.Wrap
            };
            Put(root, statusText, 30, 282);
        }

        private static void Put(Canvas canvas, UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            canvas.Children.Add(element);
        }

        private void Install(object sender, RoutedEventArgs e)
        {
            installButton.IsEnabled = false;
            bool desktop = desktopCheck.IsChecked == true;
            bool start = startCheck.IsChecked == true;
            string target = pathBox.Text;
            int code = Engine.Run(target, desktop, start, false, delegate(string text)
            {
                statusText.Text = text;
            }, false);
            if (code == 0)
            {
                if (MessageBox.Show("猫窝已安装完成，是否现在启动？", "安装完成", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    try { Process.Start(Path.Combine(Engine.NormalizeTarget(target), "猫窝.exe")); }
                    catch { }
                }
                Close();
            }
            else
            {
                installButton.IsEnabled = true;
            }
        }
    }
}
