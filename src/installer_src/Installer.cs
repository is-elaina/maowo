using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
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
        public static void Main()
        {
            Application app = new Application();
            app.Run(new InstallerWindow());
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
                Text = @"D:\maowo",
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
                Text = "内置 Geek 和 7-Zip，并自动创建猫窝 7-Zip 右键菜单。",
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
            string target = pathBox.Text.Trim().TrimEnd('\\');
            string temp = Path.Combine(Path.GetTempPath(), "CatNestSetup_" + Guid.NewGuid().ToString("N"));
            try
            {
                if (string.IsNullOrEmpty(target)) throw new Exception("请选择安装位置。");
                statusText.Text = "正在解压主程序和素材…";
                Directory.CreateDirectory(temp);
                ExtractPayload(temp);
                string payloadRoot = Path.Combine(temp, "files");
                string main = Path.Combine(payloadRoot, "猫窝.exe");
                if (!File.Exists(main)) throw new Exception("安装载荷解压失败。");
                Directory.CreateDirectory(target);
                CopyDirectory(payloadRoot, target);
                string installedMain = Path.Combine(target, "猫窝.exe");
                string uninstall = Path.Combine(target, "uninstall.exe");
                File.Copy(installedMain, uninstall, true);

                statusText.Text = "正在写入卸载入口和快捷方式…";
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\猫窝"))
                {
                    key.SetValue("DisplayName", "猫窝");
                    key.SetValue("DisplayVersion", "1.0");
                    key.SetValue("Publisher", "自用");
                    key.SetValue("InstallLocation", target);
                    key.SetValue("DisplayIcon", installedMain);
                    key.SetValue("UninstallString", "\"" + uninstall + "\" --uninstall");
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    key.SetValue("EstimatedSize", (int)(DirectorySize(target) / 1024), RegistryValueKind.DWord);
                }
                string icon = installedMain;
                if (desktopCheck.IsChecked == true)
                {
                    string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "猫窝.lnk");
                    CreateShortcut(lnk, installedMain, "", target, icon, "猫窝 工具箱");
                }
                if (startCheck.IsChecked == true)
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "猫窝");
                    Directory.CreateDirectory(dir);
                    CreateShortcut(Path.Combine(dir, "猫窝.lnk"), installedMain, "", target, icon, "猫窝 工具箱");
                    CreateShortcut(Path.Combine(dir, "卸载猫窝.lnk"), uninstall, "--uninstall", target, icon, "卸载猫窝");
                }
                CatNest.ShellMenu.Register(Path.Combine(target, @"tools\7z\7zFM.exe"));
                statusText.Text = "安装完成。";
                if (MessageBox.Show("猫窝已安装完成，是否现在启动？", "安装完成", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Process.Start(installedMain);
                Close();
            }
            catch (Exception ex)
            {
                statusText.Text = "安装失败：" + ex.Message;
                MessageBox.Show(ex.ToString(), "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
                installButton.IsEnabled = true;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        private static long DirectorySize(string directory)
        {
            long total = 0;
            foreach (string file in Directory.GetFiles(directory)) total += new FileInfo(file).Length;
            foreach (string child in Directory.GetDirectories(directory)) total += DirectorySize(child);
            return total;
        }

        private static void ExtractPayload(string destination)
        {
            string zip = Path.Combine(destination, "payload.zip");
            using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("CatNest.Payload"))
            {
                if (input == null) throw new Exception("安装包内没有载荷资源。");
                using (FileStream output = File.Create(zip)) input.CopyTo(output);
            }
            string unpack = Path.Combine(destination, "files");
            Directory.CreateDirectory(unpack);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic zipNs = shell.NameSpace(zip);
            dynamic destNs = shell.NameSpace(unpack);
            if (zipNs == null || destNs == null) throw new Exception("系统无法读取安装载荷。");
            destNs.CopyHere(zipNs.Items(), 16);
            int lastCount = -1;
            int stableRounds = 0;
            for (int i = 0; i < 900; i++)
            {
                bool keyReady = File.Exists(Path.Combine(unpack, "猫窝.exe")) &&
                    File.Exists(Path.Combine(unpack, "assets", "icon.ico")) &&
                    File.Exists(Path.Combine(unpack, "assets", "default_wallpaper.png")) &&
                    File.Exists(Path.Combine(unpack, "tools", "geek", "geek.exe")) &&
                    File.Exists(Path.Combine(unpack, "tools", "7z", "7zFM.exe")) &&
                    File.Exists(Path.Combine(unpack, "tools", "7z", "7z.dll"));
                if (keyReady)
                {
                    int count = Directory.GetFiles(unpack, "*", SearchOption.AllDirectories).Length;
                    if (count == lastCount)
                    {
                        stableRounds++;
                        if (stableRounds >= 10)
                        {
                            Thread.Sleep(400);
                            return;
                        }
                    }
                    else
                    {
                        stableRounds = 0;
                        lastCount = count;
                    }
                }
                Thread.Sleep(200);
            }
            throw new Exception("安装载荷复制超时。");
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                string name = Path.GetFileName(file);
                if (name == "payload.zip") continue;
                File.Copy(file, Path.Combine(destination, name), true);
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                if (Path.GetFileName(dir) == "files") continue;
                CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
            }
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
}
