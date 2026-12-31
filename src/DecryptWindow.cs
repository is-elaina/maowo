using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace CatNest
{
    // 原生音频解密窗口：界面自己画，解密交给 tools\musicdec\music_unlock.py（不再依赖 tcl/tk 的 tkinter 界面）
    public class DecryptWindow : Window
    {
        private class Row
        {
            public string Path;
            public ListBoxItem Item;
        }

        private readonly string toolRoot;
        private readonly Config cfg;
        private readonly List<Row> rows = new List<Row>();

        private ListBox fileList;
        private TextBox outBox;
        private TextBox logBox;
        private TextBlock progressText;
        private TextBlock statusText;
        private CheckBox recursiveBox;
        private CheckBox overwriteBox;
        private Button startButton;
        private Button stopButton;
        private Button openOutButton;

        private Process running;
        private volatile bool stopRequested;
        private bool busy;

        private static readonly string[] DecryptExtensions = new string[]
        {
            ".ncm", ".uc", ".qmc0", ".qmc2", ".qmc3", ".qmc4", ".qmc6", ".qmc8", ".qmcflac", ".qmcogg", ".qmcra",
            ".mflac", ".mflac0", ".mflach", ".mgg", ".mgg0", ".mgg1", ".mggl", ".mmp4",
            ".tkm", ".tm0", ".tm2", ".tm3", ".tm6", ".bkcmp3", ".bkcflac", ".bkc0", ".bkc1",
            ".kgm", ".kgma", ".vpr", ".kwm", ".xm", ".mg3d", ".cache",
            ".m4a", ".mp4", ".mp3", ".flac", ".wav", ".aac", ".ogg", ".opus", ".wma", ".ape", ".aiff", ".aif", ".dsf", ".wv"
        };

        public DecryptWindow(string root, Config config)
        {
            toolRoot = root;
            cfg = config;
            BuildWindow();
            RestoreOptions();
        }

        // 按当前进程位数挑运行时目录：64 位进程用 runtime\python（x64），32 位进程用 runtime\python32（x86）；
        // 32 位系统（或 64 位系统上被强制以 32 位运行）的猫窝进程是 32 位，必须配 32 位 Python。
        private static string[] RuntimeDirNames()
        {
            return IntPtr.Size == 8 ? new string[] { "python", "python32" } : new string[] { "python32", "python" };
        }

        public static string FindPythonDir(string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            foreach (string name in RuntimeDirNames())
            {
                string dir = Path.Combine(root, "runtime", name);
                if (File.Exists(Path.Combine(dir, "python.exe")) || File.Exists(Path.Combine(dir, "pythonw.exe"))) return dir;
            }
            return null;
        }

        private string PythonPath()
        {
            string dir = FindPythonDir(toolRoot);
            if (dir == null) return Path.Combine(toolRoot, "runtime", "python", "python.exe");
            string console = Path.Combine(dir, "python.exe");
            if (File.Exists(console)) return console;
            return Path.Combine(dir, "pythonw.exe");
        }

        private static string DescribeCrash(uint code)
        {
            switch (code)
            {
                case 0xC0000135: return "缺少系统 DLL";
                case 0xC000007B: return "位数不匹配或 DLL 损坏";
                case 0xC0000142: return "DLL 初始化失败";
                case 0xC0000005: return "访问冲突";
                default: return "0x" + code.ToString("X8");
            }
        }

        private string ScriptPath()
        {
            return Path.Combine(toolRoot, "music_unlock.py");
        }

        private void BuildWindow()
        {
            Title = "猫窝 · 音频解密";
            Width = 760;
            Height = 660;
            MinWidth = 700;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = true;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff0f6"));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            string icon = File.Exists(Common.CustomIcon) ? Common.CustomIcon : Common.DefaultIcon;
            if (File.Exists(icon))
            {
                try { Icon = BitmapFrame.Create(new Uri(icon, UriKind.Absolute)); } catch { }
            }

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(212) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(104) });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            Content = root;

            Border head = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd9e7")) };
            Grid.SetRow(head, 0);
            root.Children.Add(head);
            StackPanel headStack = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            headStack.Children.Add(new TextBlock
            {
                Text = "音频解密",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a"))
            });
            headStack.Children.Add(new TextBlock
            {
                Text = "网易云 / QQ音乐 / 酷狗 / 酷我 / 虾米 / 咪咕 / 汽水",
                FontSize = 10.5,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585"))
            });
            head.Child = headStack;

            // 文件列表
            Border listCard = Card();
            Grid.SetRow(listCard, 1);
            root.Children.Add(listCard);
            Grid listGrid = new Grid { Margin = new Thickness(16, 12, 16, 12) };
            listGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            listGrid.RowDefinitions.Add(new RowDefinition());
            listCard.Child = listGrid;

            StackPanel listHead = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetRow(listHead, 0);
            listGrid.Children.Add(listHead);
            TextBlock listTitle = new TextBlock
            {
                Text = "待解密的文件",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                VerticalAlignment = VerticalAlignment.Center
            };
            listHead.Children.Add(listTitle);
            Button addFiles = MakeButton("添加文件", false);
            addFiles.Margin = new Thickness(14, 0, 0, 0);
            addFiles.Click += delegate { AddFiles(); };
            listHead.Children.Add(addFiles);
            Button addFolder = MakeButton("添加文件夹", false);
            addFolder.Margin = new Thickness(8, 0, 0, 0);
            addFolder.Click += delegate { AddFolder(); };
            listHead.Children.Add(addFolder);
            Button clear = MakeButton("清空列表", false);
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.Click += delegate { ClearList(); };
            listHead.Children.Add(clear);

            fileList = new ListBox
            {
                Margin = new Thickness(0, 6, 0, 0),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                FontSize = 11
            };
            ScrollViewer.SetVerticalScrollBarVisibility(fileList, ScrollBarVisibility.Auto);
            fileList.SelectionMode = SelectionMode.Extended;
            Grid.SetRow(fileList, 1);
            listGrid.Children.Add(fileList);

            // 选项
            Border optionCard = Card();
            Grid.SetRow(optionCard, 2);
            root.Children.Add(optionCard);
            Grid optionGrid = new Grid { Margin = new Thickness(16, 10, 16, 10) };
            optionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            optionGrid.ColumnDefinitions.Add(new ColumnDefinition());
            optionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            optionGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            optionGrid.RowDefinitions.Add(new RowDefinition());
            optionCard.Child = optionGrid;

            TextBlock outLabel = new TextBlock
            {
                Text = "输出目录",
                FontSize = 11.5,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(outLabel, 0);
            Grid.SetColumn(outLabel, 0);
            optionGrid.Children.Add(outLabel);

            outBox = new TextBox
            {
                Height = 27,
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 0, 6, 0),
                ToolTip = "留空＝输出到每个文件所在目录"
            };
            Grid.SetRow(outBox, 0);
            Grid.SetColumn(outBox, 1);
            optionGrid.Children.Add(outBox);

            Button browse = MakeButton("浏览…", false);
            browse.Margin = new Thickness(8, 0, 0, 0);
            browse.Click += delegate { BrowseOutput(); };
            Grid.SetRow(browse, 0);
            Grid.SetColumn(browse, 2);
            optionGrid.Children.Add(browse);

            StackPanel optionRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(optionRow, 1);
            Grid.SetColumn(optionRow, 0);
            Grid.SetColumnSpan(optionRow, 3);
            optionGrid.Children.Add(optionRow);

            recursiveBox = new CheckBox
            {
                Content = "添加文件夹时包含子文件夹",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c"))
            };
            optionRow.Children.Add(recursiveBox);

            overwriteBox = new CheckBox
            {
                Content = "覆盖已存在的输出文件",
                FontSize = 11,
                Margin = new Thickness(18, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c"))
            };
            optionRow.Children.Add(overwriteBox);

            TextBlock hint = new TextBlock
            {
                Text = "留空输出目录＝结果放回源文件旁边；转码（mp3/flac 等）需要额外放 ffmpeg.exe",
                FontSize = 10,
                Margin = new Thickness(18, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585"))
            };
            optionRow.Children.Add(hint);

            // 日志
            Border logCard = Card();
            Grid.SetRow(logCard, 3);
            root.Children.Add(logCard);
            Grid logGrid = new Grid { Margin = new Thickness(16, 10, 16, 12) };
            logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
            logGrid.RowDefinitions.Add(new RowDefinition());
            logCard.Child = logGrid;
            TextBlock logTitle = new TextBlock
            {
                Text = "日志",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c"))
            };
            Grid.SetRow(logTitle, 0);
            logGrid.Children.Add(logTitle);
            logBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 11,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                Background = Brushes.White,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4)
            };
            Grid.SetRow(logBox, 1);
            logGrid.Children.Add(logBox);

            // 底部操作栏
            Grid bottom = new Grid { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition());
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            Grid.SetRow(bottom, 4);
            root.Children.Add(bottom);

            startButton = MakeButton("开始解密", true);
            Grid.SetColumn(startButton, 0);
            bottom.Children.Add(startButton);
            startButton.Click += delegate { StartDecrypt(); };

            stopButton = MakeButton("停止", false);
            stopButton.Margin = new Thickness(8, 0, 0, 0);
            stopButton.IsEnabled = false;
            Grid.SetColumn(stopButton, 1);
            bottom.Children.Add(stopButton);
            stopButton.Click += delegate { StopDecrypt(); };

            progressText = new TextBlock
            {
                Text = "等待添加文件",
                FontSize = 11,
                Margin = new Thickness(14, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(progressText, 2);
            bottom.Children.Add(progressText);

            openOutButton = MakeButton("打开输出目录", false);
            Grid.SetColumn(openOutButton, 3);
            bottom.Children.Add(openOutButton);
            openOutButton.Click += delegate { OpenOutputFolder(); };

            statusText = new TextBlock
            {
                Margin = new Thickness(22, 0, 0, 6),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Bottom,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#c43b6e"))
            };
            Grid.SetRow(statusText, 5);
            root.Children.Add(statusText);
        }

        private Border Card()
        {
            Border card = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fffbfd")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd2e2")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(16, 6, 16, 6)
            };
            return card;
        }

        private Button MakeButton(string text, bool primary)
        {
            return new Button
            {
                Content = text,
                Height = 32,
                Padding = new Thickness(10, 0, 10, 0),
                BorderThickness = new Thickness(0),
                FontSize = 11.5,
                FontWeight = primary ? FontWeights.Bold : FontWeights.Normal,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(primary ? "#d1447a" : "#ffeaf3")),
                Foreground = primary ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                Cursor = System.Windows.Input.Cursors.Hand
            };
        }

        private void RestoreOptions()
        {
            if (cfg == null) return;
            outBox.Text = cfg.DecryptOut ?? "";
            recursiveBox.IsChecked = cfg.DecryptRecursive;
            overwriteBox.IsChecked = cfg.DecryptOverwrite;
        }

        private void SaveOptions()
        {
            if (cfg == null) return;
            cfg.DecryptOut = (outBox.Text ?? "").Trim();
            cfg.DecryptRecursive = recursiveBox.IsChecked == true;
            cfg.DecryptOverwrite = overwriteBox.IsChecked == true;
            Common.Save(cfg);
        }

        private void AddFiles()
        {
            if (busy) return;
            using (Forms.OpenFileDialog dialog = new Forms.OpenFileDialog())
            {
                dialog.Title = "选择要解密的音乐文件";
                dialog.Multiselect = true;
                dialog.Filter = BuildFilter();
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                int added = 0;
                foreach (string file in dialog.FileNames)
                {
                    if (AddRow(file)) added++;
                }
                statusText.Text = added > 0 ? "已添加 " + added + " 个文件" : "这些文件已经在列表里了";
            }
        }

        private static string BuildFilter()
        {
            string patterns = string.Join(";", Array.ConvertAll(DecryptExtensions, delegate(string ext) { return "*" + ext; }));
            return "音乐文件（加密 / 普通音频） (" + patterns + ")|" + patterns + "|所有文件 (*.*)|*.*";
        }

        private void AddFolder()
        {
            if (busy) return;
            using (Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择要解密的音乐文件夹";
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                bool deep = recursiveBox.IsChecked == true;
                int added = 0;
                try
                {
                    SearchOption option = deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                    List<string> found = new List<string>(Directory.GetFiles(dialog.SelectedPath, "*.*", option));
                    foreach (string file in found)
                    {
                        if (!IsDecryptCandidate(file)) continue;
                        if (AddRow(file)) added++;
                    }
                }
                catch (Exception ex)
                {
                    statusText.Text = "读取文件夹失败：" + ex.Message;
                    return;
                }
                statusText.Text = added > 0 ? "从文件夹添加了 " + added + " 个文件" : "这个文件夹里没有可解密的音频";
            }
        }

        private static bool IsDecryptCandidate(string file)
        {
            string ext = Path.GetExtension(file);
            if (string.IsNullOrEmpty(ext)) return false;
            ext = ext.ToLowerInvariant();
            foreach (string known in DecryptExtensions)
            {
                if (ext == known) return true;
            }
            return false;
        }

        private bool AddRow(string file)
        {
            foreach (Row row in rows)
            {
                if (string.Equals(row.Path, file, StringComparison.OrdinalIgnoreCase)) return false;
            }
            Row fresh = new Row { Path = file };
            fresh.Item = new ListBoxItem { Content = Path.GetFileName(file) + "　·　等待", ToolTip = file, FontSize = 11 };
            rows.Add(fresh);
            fileList.Items.Add(fresh.Item);
            progressText.Text = "共 " + rows.Count + " 个文件，等待开始";
            return true;
        }

        private void ClearList()
        {
            if (busy) return;
            rows.Clear();
            fileList.Items.Clear();
            progressText.Text = "等待添加文件";
            statusText.Text = "";
        }

        private void BrowseOutput()
        {
            using (Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择解密结果的输出目录";
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                outBox.Text = dialog.SelectedPath;
            }
        }

        private void OpenOutputFolder()
        {
            string dir = (outBox.Text ?? "").Trim();
            if (dir.Length == 0 && rows.Count > 0) dir = Path.GetDirectoryName(rows[0].Path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                statusText.Text = "还没有可以打开的输出目录";
                return;
            }
            try { Process.Start("explorer.exe", "\"" + dir + "\""); }
            catch (Exception ex) { statusText.Text = "打开目录失败：" + ex.Message; }
        }

        private void StartDecrypt()
        {
            if (busy) return;
            if (rows.Count == 0)
            {
                statusText.Text = "先添加要解密的文件";
                return;
            }
            string python = PythonPath();
            string script = ScriptPath();
            if (!File.Exists(python))
            {
                statusText.Text = "缺少 Python 运行时，请重新安装猫窝";
                return;
            }
            if (!File.Exists(script))
            {
                statusText.Text = "缺少 music_unlock.py，请重新安装猫窝";
                return;
            }

            SaveOptions();
            stopRequested = false;
            busy = true;
            startButton.IsEnabled = false;
            stopButton.IsEnabled = true;
            logBox.Clear();
            foreach (Row row in rows) SetRowStatus(row, "等待");

            string outDir = (outBox.Text ?? "").Trim();
            bool overwrite = overwriteBox.IsChecked == true;
            List<string> targets = new List<string>();
            foreach (Row row in rows) targets.Add(row.Path);

            AppendLog("开始解密，共 " + targets.Count + " 个文件");
            if (outDir.Length > 0) AppendLog("输出目录：" + outDir);
            AppendLog("");

            System.Threading.Thread worker = new System.Threading.Thread(delegate()
            {
                int done = 0, ok = 0, skipped = 0, failed = 0;
                DateTime started = DateTime.Now;
                for (int index = 0; index < targets.Count; index++)
                {
                    if (stopRequested) break;
                    string file = targets[index];
                    Row row = rows[index];
                    string name = Path.GetFileName(file);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        SetRowStatus(row, "解密中…");
                        progressText.Text = "正在处理 " + (index + 1) + " / " + targets.Count + "：" + name;
                    }));

                    string output;
                    bool skip;
                    string detail;
                    int code = RunOne(python, script, file, outDir, overwrite, out skip, out detail, out output);
                    done++;
                    if (code == 0 && skip) skipped++;
                    else if (code == 0) ok++;
                    else failed++;

                    int current = index;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        string label;
                        if (code != 0) label = "失败：" + Trim(detail, 40);
                        else if (skip) label = "跳过：已存在";
                        else if (!string.IsNullOrEmpty(output)) label = "成功 → " + Path.GetFileName(output);
                        else label = "成功";
                        SetRowStatus(row, label);
                        if (detail != null && detail.Length > 0) AppendLog(detail);
                        progressText.Text = "已完成 " + (current + 1) + " / " + targets.Count;
                    }));
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    busy = false;
                    startButton.IsEnabled = true;
                    stopButton.IsEnabled = false;
                    TimeSpan cost = DateTime.Now - started;
                    string summary = "完成：共 " + done + " 个，成功 " + ok + "，跳过 " + skipped + "，失败 " + failed +
                        "，用时 " + cost.TotalSeconds.ToString("0.0") + "s";
                    if (stopRequested) summary += "（已手动停止）";
                    progressText.Text = summary;
                    statusText.Text = summary;
                    AppendLog("");
                    AppendLog(summary);
                }));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        // 单个文件调用一次 music_unlock.py，便于逐个显示状态、也方便随时中断
        private int RunOne(string python, string script, string file, string outDir, bool overwrite,
            out bool skipped, out string detail, out string outputFile)
        {
            skipped = false;
            detail = null;
            outputFile = null;

            StringBuilder args = new StringBuilder();
            // -s：不加载用户目录的 site-packages（隔开本机其它 Python 装的同名包）；-u：不缓冲输出
            args.Append("-s -u \"").Append(script).Append("\" \"").Append(file).Append("\"");
            if (!string.IsNullOrWhiteSpace(outDir)) args.Append(" -o \"").Append(outDir).Append("\"");
            if (overwrite) args.Append(" --overwrite");
            args.Append(" -y");

            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = python,
                Arguments = args.ToString(),
                WorkingDirectory = toolRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            info.EnvironmentVariables["PYTHONUTF8"] = "1";
            string ffmpeg = Path.Combine(toolRoot, "ffmpeg.exe");
            if (File.Exists(ffmpeg)) info.EnvironmentVariables["FFMPEG_BINARY"] = ffmpeg;

            StringBuilder output = new StringBuilder();
            StringBuilder errors = new StringBuilder();
            try
            {
                using (Process process = new Process())
                {
                    process.StartInfo = info;
                    process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (output) { output.AppendLine(e.Data); }
                    };
                    process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (errors) { errors.AppendLine(e.Data); }
                    };
                    running = process;
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    while (!process.WaitForExit(120))
                    {
                        if (stopRequested)
                        {
                            try { process.Kill(); } catch { }
                            detail = "已停止";
                            return -1;
                        }
                    }
                    process.WaitForExit();

                    string text = output.ToString();
                    string errText = errors.ToString();
                    // 只看逐文件的结果行（以 "[" 开头）；脚本最后的汇总行「完成：…跳过 0…」不能用来判断状态
                    foreach (string line in text.Split('\n'))
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0) continue;
                        if (!trimmed.StartsWith("[")) continue;
                        detail = trimmed;
                        if (trimmed.Contains("跳过")) skipped = true;
                        int arrow = trimmed.LastIndexOf("->", StringComparison.Ordinal);
                        if (arrow >= 0)
                        {
                            string tail = trimmed.Substring(arrow + 2).Trim();
                            int space = tail.IndexOf(' ');
                            outputFile = space > 0 ? tail.Substring(0, space) : tail;
                        }
                    }
                    if (process.ExitCode != 0)
                    {
                        string reason = errText.Trim();
                        if (reason.Length == 0) reason = text.Trim();
                        int cut = reason.LastIndexOf('\n');
                        if (cut >= 0) reason = reason.Substring(cut + 1).Trim();
                        if (reason.Length == 0)
                        {
                            uint code = unchecked((uint)process.ExitCode);
                            if (code == 0xC0000135 || code == 0xC000007B || code == 0xC0000142 || code == 0xC0000005)
                                reason = "内置 Python 启动失败（" + DescribeCrash(code) + "）：Windows 7 需 SP1 + KB2533623，或运行时文件被杀毒软件误删";
                            else if (process.ExitCode == 9009)
                                reason = "内置 Python 启动失败：找不到运行时（runtime 文件夹不完整）";
                            else
                                reason = "退出码 " + process.ExitCode;
                        }
                        detail = reason;
                    }
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                if (ex is System.ComponentModel.Win32Exception)
                    msg = "无法启动内置 Python：" + msg + "（Windows 7 需 SP1 + KB2533623，或运行时文件不完整）";
                detail = msg;
                return -1;
            }
            finally
            {
                running = null;
            }
        }

        private static string Trim(string text, int limit)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= limit ? text : text.Substring(0, limit) + "…";
        }

        private void StopDecrypt()
        {
            if (!busy) return;
            stopRequested = true;
            statusText.Text = "正在停止…";
            Process process = running;
            if (process != null)
            {
                try { process.Kill(); } catch { }
            }
        }

        private void SetRowStatus(Row row, string status)
        {
            if (row == null || row.Item == null) return;
            row.Item.Content = Path.GetFileName(row.Path) + "　·　" + status;
        }

        private void AppendLog(string line)
        {
            if (logBox == null) return;
            logBox.AppendText(line + "\n");
            logBox.ScrollToEnd();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (busy)
            {
                MessageBoxResult result = MessageBox.Show(this, "还在解密中，确定要关闭吗？", "音频解密",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                stopRequested = true;
                Process process = running;
                if (process != null)
                {
                    try { process.Kill(); } catch { }
                }
            }
            SaveOptions();
            base.OnClosing(e);
        }
    }
}
