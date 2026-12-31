using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CatNest
{
    public class Config
    {
        public int Interval;
        public bool RandomInterval;
        public int RandMin;
        public int RandMax;
        public string Button;
        public int Hold;
        public bool LimitTimes;
        public int Times;
        public bool RandomPos;
        public int Rx;
        public int Ry;
        public bool FixedPos;
        public int Fx;
        public int Fy;
        public string Mode;
        public long Hwnd;
        public string HwndTitle;
        public string Hotkey;
        public string StopHotkey;
        public bool MouseHotkey;
        public string MouseButton;
        public bool HideOnPlay;
        public bool Beep;
        public bool BeepStartEnabled;
        public bool BeepStopEnabled;
        public string BeepStartFile;
        public string BeepStopFile;
        public bool MoveGuard;
        public bool WinGuard;
        public string Wallpaper;
        public int Bright;
        public int Trans;
        public int Blur;
        public int Glass;
        public bool CustomIcon;
        public double MacroSpeed;
        public int MacroLoops;
        public string GeekPath;
        public string SevenZipPath;
        public bool UseExternalGeek;
        public bool UseExternalSeven;
        public string GallerySource;
        public List<GalleryCustomSource> GalleryCustomSources;
        public string DecryptDir;
        public string DecryptOut;
        public bool DecryptRecursive;
        public bool DecryptOverwrite;

        public Config()
        {
            Interval = 100;
            RandMin = 60;
            RandMax = 160;
            Button = "左键";
            Rx = 5;
            Ry = 5;
            Mode = "fore";
            HwndTitle = "";
            Hotkey = "F9";
            StopHotkey = "F10";
            MouseButton = "x2";
            Beep = true;
            BeepStartEnabled = true;
            BeepStopEnabled = true;
            BeepStartFile = "";
            BeepStopFile = "";
            MoveGuard = true;
            Wallpaper = "";
            Bright = 78;
            Trans = 30;
            Glass = 55;
            MacroSpeed = 1.0;
            MacroLoops = 1;
            GeekPath = "";
            SevenZipPath = "";
            GallerySource = "赫萝 · 横屏";
            GalleryCustomSources = new List<GalleryCustomSource>();
            DecryptDir = "";
            DecryptOut = "";
            DecryptRecursive = true;
            DecryptOverwrite = false;
        }
    }

    public static class Common
    {
        public const string AppName = "猫窝";
        public const string Version = "1.1.1";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\猫窝";
        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string DataDir = Path.Combine(BaseDir, "data");
        public static readonly string MacroDir = Path.Combine(DataDir, "macros");
        public static readonly string AssetsDir = Path.Combine(BaseDir, "assets");
        public static readonly string DefaultIcon = Path.Combine(AssetsDir, "icon.ico");
        public static readonly string CustomIcon = Path.Combine(DataDir, "custom_icon.ico");

        public static void EnsureData()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(MacroDir);
        }

        public static Config Load()
        {
            try
            {
                string file = Path.Combine(DataDir, "settings.json");
                if (File.Exists(file))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    string json = File.ReadAllText(file, Encoding.UTF8);
                    Config c = js.Deserialize<Config>(json);
                    if (c != null)
                    {
                        if (c.GalleryCustomSources == null) c.GalleryCustomSources = new List<GalleryCustomSource>();
                        if (!json.Contains("\"BeepStartEnabled\"")) c.BeepStartEnabled = true;
                        if (!json.Contains("\"BeepStopEnabled\"")) c.BeepStopEnabled = true;
                        if (string.IsNullOrEmpty(c.Hotkey)) c.Hotkey = "F9";
                        if (string.IsNullOrEmpty(c.StopHotkey)) c.StopHotkey = "F10";
                        if (string.Equals(c.Hotkey, c.StopHotkey, StringComparison.OrdinalIgnoreCase))
                            c.StopHotkey = string.Equals(c.Hotkey, "F10", StringComparison.OrdinalIgnoreCase) ? "F11" : "F10";
                        return c;
                    }
                }
            }
            catch { }
            return new Config();
        }

        public static void Save(Config c)
        {
            try
            {
                EnsureData();
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(Path.Combine(DataDir, "settings.json"), js.Serialize(c), Encoding.UTF8);
            }
            catch { }
        }

        public static string DesktopDir()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        public static string ProgramsDir()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        }

        public static bool CreateShortcut(string lnk, string target, string args, string workdir, string icon, string desc)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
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
            catch { return false; }
        }

        public static string ExePath()
        {
            return Process.GetCurrentProcess().MainModule.FileName;
        }

        public static string CurrentIcon(Config c)
        {
            if (c.CustomIcon && File.Exists(CustomIcon)) return CustomIcon;
            return File.Exists(DefaultIcon) ? DefaultIcon : ExePath();
        }

        public static string FindTool(Config c, bool geek)
        {
            string saved = geek ? c.GeekPath : c.SevenZipPath;
            bool external = geek ? c.UseExternalGeek : c.UseExternalSeven;
            string bundled = Path.Combine(BaseDir, "tools", geek ? @"geek\geek.exe" : @"7z\7zFM.exe");
            if (!external && File.Exists(bundled)) return bundled;
            if (!string.IsNullOrEmpty(saved) && File.Exists(saved)) return saved;
            if (File.Exists(bundled)) return bundled;
            List<string> candidates = new List<string>();
            if (geek)
            {
                candidates.Add(@"D:\jieasuo\geek.exe");
                candidates.Add(@"D:\jieyasuo\geek.exe");
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Geek Uninstaller", "geek.exe"));
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Geek Uninstaller", "geek.exe"));
            }
            else
            {
                candidates.Add(@"D:\jieasuo\7 z\7-Zip-Zstandard\7zFM.exe");
                candidates.Add(@"D:\jieyasuo\7 z\7-Zip-Zstandard\7zFM.exe");
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7zFM.exe"));
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7zFM.exe"));
                candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "7-Zip", "7zFM.exe"));
            }
            foreach (string p in candidates)
                if (File.Exists(p)) return p;
            string name = geek ? "geek.exe" : "7zFM.exe";
            string[] roots = { @"D:\jieasuo", @"D:\jieyasuo", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") };
            foreach (string root in roots)
            {
                string found = ShallowFind(root, name, 0, 3);
                if (found != null) return found;
            }
            return null;
        }

        private static string ShallowFind(string root, string name, int depth, int maxDepth)
        {
            if (depth > maxDepth || !Directory.Exists(root)) return null;
            try
            {
                foreach (string f in Directory.GetFiles(root, name))
                    return f;
                foreach (string d in Directory.GetDirectories(root))
                {
                    string found = ShallowFind(d, name, depth + 1, maxDepth);
                    if (found != null) return found;
                }
            }
            catch { }
            return null;
        }

        public static void Beep(int frequency)
        {
            if (!Common.BeepSupported) return;
            try { Console.Beep(frequency, 70); } catch { }
        }

        public static void PlayCue(string file, int fallbackFrequency)
        {
            if (!string.IsNullOrEmpty(file) && File.Exists(file))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension == ".mp3")
                {
                    System.Windows.Application app = System.Windows.Application.Current;
                    if (app != null)
                    {
                        try
                        {
                            app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                if (!Native.PlayMci(file)) Beep(fallbackFrequency);
                            }));
                            return;
                        }
                        catch { }
                    }
                    Beep(fallbackFrequency);
                    return;
                }
                else if (Native.PlayWav(file)) return;
            }
            Beep(fallbackFrequency);
        }
        public static bool BeepSupported = true;

        public static bool SetDesktopWallpaper(string imagePath)
        {
            try
            {
                string bmp = Path.Combine(DataDir, "desktop_wallpaper.bmp");
                using (Image im = ImagingUtil.LoadDrawingBitmap(imagePath))
                {
                    using (Bitmap b = new Bitmap(im))
                        b.Save(bmp, ImageFormat.Bmp);
                }
                return Native.SystemParametersInfo(0x0014, 0, bmp, 3);
            }
            catch { return false; }
        }

        public static void MakeIcon(string source, string dest)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            List<byte[]> images = new List<byte[]>();
            using (Image src = ImagingUtil.LoadDrawingBitmap(source))
            {
                int side = Math.Min(src.Width, src.Height);
                using (Bitmap square = new Bitmap(side, side))
                {
                    using (Graphics g = Graphics.FromImage(square))
                    {
                        g.DrawImage(src, new Rectangle(0, 0, side, side),
                            new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side), GraphicsUnit.Pixel);
                    }
                    foreach (int size in sizes)
                    {
                        using (Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics g = Graphics.FromImage(b))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.HighQuality;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.DrawImage(square, 0, 0, size, size);
                            }
                            using (MemoryStream ms = new MemoryStream())
                            {
                                b.Save(ms, ImageFormat.Png);
                                images.Add(ms.ToArray());
                            }
                        }
                    }
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);
                w.Write((ushort)1);
                w.Write((ushort)images.Count);
                int offset = 6 + 16 * images.Count;
                for (int i = 0; i < images.Count; i++)
                {
                    int size = sizes[i];
                    w.Write((byte)(size >= 256 ? 0 : size));
                    w.Write((byte)(size >= 256 ? 0 : size));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((ushort)1);
                    w.Write((ushort)32);
                    w.Write(images[i].Length);
                    w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] data in images) w.Write(data);
            }
        }

        public static void UninstallCleanup(string targetDir)
        {
            UninstallCleanup(targetDir, true);
        }

        public static void UninstallCleanup(string targetDir, bool removeUserEntries)
        {
            if (removeUserEntries)
            {
                try { Registry.CurrentUser.DeleteSubKey(UninstallKey, false); } catch { }
                try { ShellMenu.Unregister(); } catch { }
                string[] links = {
                    Path.Combine(DesktopDir(), "猫窝.lnk"),
                    Path.Combine(ProgramsDir(), "猫窝", "猫窝.lnk"),
                    Path.Combine(ProgramsDir(), "猫窝", "卸载猫窝.lnk")
                };
                foreach (string p in links)
                {
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }
                try { Directory.Delete(Path.Combine(ProgramsDir(), "猫窝"), true); } catch { }
            }
            CloseTargetProcesses(targetDir);
            ScheduleDirectoryDelete(targetDir);
        }

        private static void CloseTargetProcesses(string targetDir)
        {
            if (string.IsNullOrEmpty(targetDir)) return;
            string prefix = targetDir.TrimEnd('\\') + "\\";
            List<Process> targets = new List<Process>();
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self) continue;
                    string file = p.MainModule.FileName;
                    if (file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) targets.Add(p);
                }
                catch { }
            }
            foreach (Process p in targets)
            {
                try { p.CloseMainWindow(); } catch { }
            }
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 900)
            {
                bool any = false;
                foreach (Process p in targets)
                {
                    try { if (!p.HasExited) any = true; } catch { }
                }
                if (!any) break;
                System.Threading.Thread.Sleep(80);
            }
            foreach (Process p in targets)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
        }

        private static void ScheduleDirectoryDelete(string targetDir)
        {
            if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir)) return;
            string normalized = Path.GetFullPath(targetDir).TrimEnd('\\');
            if (normalized.Length < 5 || normalized.Equals(Path.GetPathRoot(normalized).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            string id = Guid.NewGuid().ToString("N");
            string bat = Path.Combine(Path.GetTempPath(), "catnest_uninstall_" + id + ".bat");
            string log = Path.Combine(Path.GetTempPath(), "catnest_uninstall_" + id + ".log");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("set \"TARGET=" + normalized + "\"");
            sb.AppendLine("set /a COUNT=0");
            sb.AppendLine("timeout /t 2 /nobreak >nul");
            sb.AppendLine(":retry");
            sb.AppendLine("rmdir /s /q \"%TARGET%\" >nul 2>&1");
            sb.AppendLine("if not exist \"%TARGET%\" goto done");
            sb.AppendLine("set /a COUNT+=1");
            sb.AppendLine("if %COUNT% geq 12 goto failed");
            sb.AppendLine("timeout /t 1 /nobreak >nul");
            sb.AppendLine("goto retry");
            sb.AppendLine(":failed");
            sb.AppendLine("echo 猫窝目录仍被占用，请稍后手动删除：%TARGET%>\"" + log + "\"");
            sb.AppendLine(":done");
            sb.AppendLine("del \"%~f0\"");
            File.WriteAllText(bat, sb.ToString(), Encoding.Default);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + bat + "\"",
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
    }
}
