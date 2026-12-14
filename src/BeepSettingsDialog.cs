using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace CatNest
{
    public class BeepSettingsDialog : Window
    {
        public bool StartEnabled { get; private set; }
        public bool StopEnabled { get; private set; }
        public string StartFile { get; private set; }
        public string StopFile { get; private set; }

        private CheckBox startCheck;
        private CheckBox stopCheck;
        private TextBlock startPath;
        private TextBlock stopPath;

        public BeepSettingsDialog(Config cfg)
        {
            StartEnabled = cfg == null || cfg.BeepStartEnabled;
            StopEnabled = cfg == null || cfg.BeepStopEnabled;
            StartFile = cfg == null ? "" : cfg.BeepStartFile;
            StopFile = cfg == null ? "" : cfg.BeepStopFile;
            if (!File.Exists(StartFile)) StartFile = "";
            if (!File.Exists(StopFile)) StopFile = "";
            BuildWindow();
            RefreshLabels();
        }

        private void BuildWindow()
        {
            Title = "猫窝 · 提示音设置";
            Width = 560;
            Height = 438;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff0f6"));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            string icon = File.Exists(Common.CustomIcon) ? Common.CustomIcon : Common.DefaultIcon;
            if (File.Exists(icon))
            {
                try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(icon, UriKind.Absolute)); } catch { }
            }

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
            root.RowDefinitions.Add(new RowDefinition());
            Content = root;

            Border head = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd9e7")) };
            Grid.SetRow(head, 0);
            root.Children.Add(head);
            TextBlock title = new TextBlock
            {
                Text = "猫窝 · 提示音设置",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(22, 0, 0, 0)
            };
            head.Child = title;

            Border card = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fffbfd")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd2e2")),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(18, 14, 18, 16)
            };
            Grid.SetRow(card, 1);
            root.Children.Add(card);

            StackPanel stack = new StackPanel { Margin = new Thickness(16, 14, 16, 12) };
            card.Child = stack;

            TextBlock intro = new TextBlock
            {
                Text = "开始和停止提示音可分别启用；选择自定义 WAV / MP3 后会复制到 data\\sounds，删除源文件也不影响。\n留空或不设置时使用默认短音。",
                FontSize = 11,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            stack.Children.Add(intro);

            stack.Children.Add(BuildSoundSection("开始提示音", true, out startCheck, out startPath));
            stack.Children.Add(BuildSoundSection("停止提示音", false, out stopCheck, out stopPath));

            TextBlock note = new TextBlock
            {
                Text = "主界面的「状态提示音」是总开关；总开关关闭时，下面两项都不会播放。",
                FontSize = 10,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 8, 0, 0)
            };
            stack.Children.Add(note);

            StackPanel bottom = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            stack.Children.Add(bottom);
            Button cancel = MakeButton("取消", false);
            cancel.Width = 76;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += delegate { DialogResult = false; Close(); };
            bottom.Children.Add(cancel);
            Button save = MakeButton("保存", true);
            save.Width = 84;
            save.Click += delegate { SaveAndClose(); };
            bottom.Children.Add(save);
        }

        private Border BuildSoundSection(string titleText, bool isStart, out CheckBox check, out TextBlock pathText)
        {
            Border section = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff7fb")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            StackPanel stack = new StackPanel();
            section.Child = stack;

            DockPanel line = new DockPanel { LastChildFill = true, Height = 24 };
            stack.Children.Add(line);
            check = new CheckBox
            {
                Content = titleText,
                IsChecked = isStart ? StartEnabled : StopEnabled,
                Width = 110,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(check, Dock.Left);
            line.Children.Add(check);
            pathText = new TextBlock
            {
                FontSize = 10,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7c5366")),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            line.Children.Add(pathText);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };
            stack.Children.Add(buttons);
            Button choose = MakeButton("选择音频", false);
            choose.Width = 92;
            choose.Height = 27;
            choose.Margin = new Thickness(0, 0, 6, 0);
            choose.Click += delegate
            {
                string selected = PickSound(isStart ? StartFile : StopFile);
                if (selected == null) return;
                string imported = ImportSound(selected, isStart);
                if (imported == null) return;
                if (isStart) StartFile = imported; else StopFile = imported;
                RefreshLabels();
            };
            buttons.Children.Add(choose);
            Button preview = MakeButton("试听", false);
            preview.Width = 62;
            preview.Height = 27;
            preview.Margin = new Thickness(0, 0, 6, 0);
            preview.Click += delegate
            {
                string file = isStart ? StartFile : StopFile;
                int frequency = isStart ? 980 : 660;
                ThreadPool.QueueUserWorkItem(delegate { Common.PlayCue(file, frequency); });
            };
            buttons.Children.Add(preview);
            Button reset = MakeButton("默认音", false);
            reset.Width = 72;
            reset.Height = 27;
            reset.Click += delegate
            {
                if (isStart) StartFile = ""; else StopFile = "";
                RefreshLabels();
            };
            buttons.Children.Add(reset);

            return section;
        }

        private string PickSound(string current)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "选择提示音";
            dialog.Filter = "音频文件 (*.wav;*.mp3)|*.wav;*.mp3|WAV 音频 (*.wav)|*.wav|MP3 音频 (*.mp3)|*.mp3";
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;
            if (!string.IsNullOrEmpty(current) && File.Exists(current))
                dialog.InitialDirectory = Path.GetDirectoryName(current);
            if (dialog.ShowDialog(this) != true) return null;
            string extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (extension != ".wav" && extension != ".mp3")
            {
                MessageBox.Show("只支持 WAV 或 MP3 格式的提示音。", "提示音", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            return dialog.FileName;
        }

        private string ImportSound(string source, bool isStart)
        {
            try
            {
                string folder = Path.Combine(Common.DataDir, "sounds");
                Directory.CreateDirectory(folder);
                string extension = Path.GetExtension(source).ToLowerInvariant();
                string target = Path.Combine(folder, (isStart ? "start" : "stop") + extension);
                if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    File.Copy(source, target, true);
                return target;
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制提示音失败：\n" + ex.Message, "提示音", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        private void RefreshLabels()
        {
            if (startPath != null)
                startPath.Text = string.IsNullOrEmpty(StartFile) ? "默认短音（980Hz）" : StartFile;
            if (stopPath != null)
                stopPath.Text = string.IsNullOrEmpty(StopFile) ? "默认短音（660Hz）" : StopFile;
            if (startPath != null) startPath.ToolTip = startPath.Text;
            if (stopPath != null) stopPath.ToolTip = stopPath.Text;
        }

        private void SaveAndClose()
        {
            if (!string.IsNullOrEmpty(StartFile) && !File.Exists(StartFile)) StartFile = "";
            if (!string.IsNullOrEmpty(StopFile) && !File.Exists(StopFile)) StopFile = "";
            StartEnabled = startCheck.IsChecked == true;
            StopEnabled = stopCheck.IsChecked == true;
            DialogResult = true;
            Close();
        }

        private Button MakeButton(string text, bool primary)
        {
            Button button = new Button
            {
                Content = text,
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                BorderThickness = new Thickness(0),
                FontSize = 11,
                FontWeight = primary ? FontWeights.Bold : FontWeights.Normal,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(primary ? "#d1447a" : "#ffeaf3")),
                Foreground = primary ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            return button;
        }
    }
}
