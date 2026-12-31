using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CatNest
{
    public partial class MainWindow : Window
    {
        private Config cfg;
        private Canvas rootCanvas;
        private Canvas contentHost;
        private Dictionary<string, Canvas> pages = new Dictionary<string, Canvas>();
        private Dictionary<string, UIElement> pageHosts = new Dictionary<string, UIElement>();
        private Dictionary<string, Border> tabHighlights = new Dictionary<string, Border>();
        private Dictionary<string, TextBlock> tabTexts = new Dictionary<string, TextBlock>();
        private List<Border> cards = new List<Border>();
        private List<Button> primaryButtons = new List<Button>();
        private List<Button> ghostButtons = new List<Button>();
        private Image baseImage;
        private Image heroImage;
        private Rectangle veil;
        private TextBlock statusText;
        private TextBlock countText;
        private Button startButton;
        private Button stopButton;
        private string currentTab = "连点";
        private readonly string[] tabNames = { "连点", "宏录制", "工具箱", "图片", "外观" };
        private Color accent = (Color)ColorConverter.ConvertFromString("#d1447a");
        private const string RepoUrl = "https://github.com/is-elaina/maowo";

        private TextBox tbInterval, tbRandMin, tbRandMax, tbHold, tbTimes, tbRx, tbRy, tbFx, tbFy;
        private CheckBox ckRandomInterval, ckLimitTimes, ckRandomPos, ckFixedPos, ckHideOnPlay, ckBeep;
        private CheckBox ckMoveGuard, ckWinGuard, ckMouseHotkey;
        private ComboBox cbButton, cbMode, cbMouseButton;
        private TextBlock targetText;
        private Button hotkeyButton;
        private Button stopHotkeyButton;
        private TextBox tbSpeed, tbLoops;
        private ListBox macroList;
        private TextBlock macroCurrent;
        private Button recordButton;
        private Button playButton;
        private TextBlock geekPathText, sevenPathText;
        private TextBlock wallpaperText, accentText;
        private Rectangle accentSwatch;
        private Slider slTrans, slBright, slBlur, slGlass;
        private TextBlock valTrans, valBright, valBlur, valGlass;
        private Image galleryImage, galleryBackdropImage;
        private TextBlock galleryCounterText, galleryLoadingText;
        private Button galleryChangeButton;
        private ComboBox cbGallerySource;
        private int galleryRequestId, gallerySuccessCount;
        private bool galleryLoading;
        private bool refreshingGallerySources;
        private string galleryCurrentSourceName;
        private byte[] galleryImageBytes;
        private string galleryImageExtension = ".png";

        private GlobalHook hook;
        private HwndSource hwndSource;
        private const int HotkeyId = 0x5A01;
        private const int StopHotkeyId = 0x5A02;
        private bool capturingHotkey;
        private bool capturingStopHotkey;
        private bool picking;
        private bool recording;
        private bool playing;
        private bool playStop;
        private bool clickStop;
        private bool emergencyStopped;
        private bool quitting;
        private int clickCount;
        private Thread clickThread;
        private Thread playThread;
        private Stopwatch recordWatch;
        private int recordLast;
        private int lastMoveRecorded;
        private List<MacroEvent> macroEvents = new List<MacroEvent>();
        private Forms.NotifyIcon tray;
        private BitmapSource wallpaperSource;
        private string wallpaperCacheKey;
        private DispatcherTimer lookTimer;
        private DecryptWindow decryptWindow;

        public MainWindow()
        {
            cfg = Common.Load();
            Common.EnsureData();
            Title = "猫窝 · 工具箱";
            Width = 900;
            Height = 800;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f6dfe8"));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            string currentIcon = Common.CurrentIcon(cfg);
            if (File.Exists(currentIcon))
            {
                try { Icon = BitmapFrame.Create(new Uri(currentIcon, UriKind.Absolute)); } catch { }
            }

            BuildWindow();
            lookTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            lookTimer.Tick += delegate
            {
                lookTimer.Stop();
                RefreshBackground();
            };
            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosingWindow;
            Application.Current.SessionEnding += delegate
            {
                quitting = true;
                clickStop = true;
                playStop = true;
            };
            Deactivated += delegate
            {
                if (capturingHotkey || capturingStopHotkey) CancelHotkeyCapture();
            };
            PreviewKeyDown += OnPreviewKeyDown;
        }

        private void BuildWindow()
        {
            rootCanvas = new Canvas { Width = 900, Height = 800 };
            Content = rootCanvas;

            baseImage = new Image { Width = 900, Height = 800, Stretch = Stretch.UniformToFill };
            baseImage.Effect = new BlurEffect { Radius = 24 };
            Put(rootCanvas, baseImage, 0, 0);

            Border hero = new Border { Width = 900, Height = 190, ClipToBounds = true };
            heroImage = new Image { Stretch = Stretch.UniformToFill };
            hero.Child = heroImage;
            Put(rootCanvas, hero, 0, 0);

            veil = new Rectangle { Width = 900, Height = 800, Fill = Brushes.White, Opacity = cfg.Trans / 100.0 };
            Put(rootCanvas, veil, 0, 0);

            TextBlock shadow = Text("猫窝", 44, Brushes.White, true);
            shadow.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#a04c6c"));
            shadow.Opacity = 0.55;
            Put(rootCanvas, shadow, 45, 56);
            TextBlock title = Text("猫窝", 44, Brushes.White, true);
            Put(rootCanvas, title, 44, 54);

            contentHost = new Canvas { Width = 900, Height = 430, ClipToBounds = true };
            Put(rootCanvas, contentHost, 0, 196);
            BuildClickPage();
            BuildMacroPage();
            BuildToolsPage();
            BuildGalleryPage();
            BuildLookPage();
            BuildTabBar();
            BuildStatusBar();
            SwitchTab("连点");
        }

        private static void Put(Canvas canvas, UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            canvas.Children.Add(element);
        }

        private TextBlock Text(string text, double size, Brush color, bool bold)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = color,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
            };
        }

        private TextBlock Label(Canvas parent, double x, double y, string text, double size, bool bold)
        {
            TextBlock t = Text(text, size, bold ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")) :
                new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")), bold);
            Put(parent, t, x, y);
            return t;
        }

        private TextBlock Link(Canvas parent, double x, double y, string text, string url, double size)
        {
            TextBlock t = Text(text, size, new SolidColorBrush(accent), false);
            t.TextDecorations = TextDecorations.Underline;
            t.Cursor = Cursors.Hand;
            t.ToolTip = url;
            t.MouseLeftButtonUp += delegate
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "打开链接失败"); }
            };
            Put(parent, t, x, y);
            return t;
        }

        private TextBox Entry(Canvas parent, double x, double y, double width, string value)
        {
            TextBox t = new TextBox
            {
                Width = width,
                Height = 28,
                Text = value,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                FontSize = 11
            };
            Put(parent, t, x, y);
            return t;
        }

        private CheckBox Check(Canvas parent, double x, double y, string text, bool value)
        {
            CheckBox c = new CheckBox
            {
                Content = text,
                IsChecked = value,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            Put(parent, c, x, y);
            return c;
        }

        private ComboBox Combo(Canvas parent, double x, double y, double width, string[] items, string selected)
        {
            ComboBox c = new ComboBox { Width = width, Height = 28, FontSize = 11 };
            foreach (string item in items) c.Items.Add(item);
            c.SelectedItem = selected;
            if (c.SelectedIndex < 0 && c.Items.Count > 0) c.SelectedIndex = 0;
            Put(parent, c, x, y);
            return c;
        }

        private Style MakeButtonStyle()
        {
            Style style = new Style(typeof(Button));
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
            });
            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;
            style.Setters.Add(new Setter(Button.TemplateProperty, template));
            style.Setters.Add(new Setter(Button.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Button.BorderThicknessProperty, new Thickness(0)));
            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Button.OpacityProperty, 0.82));
            style.Triggers.Add(hover);
            Trigger press = new Trigger { Property = Button.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Button.OpacityProperty, 0.68));
            style.Triggers.Add(press);
            return style;
        }

        private Button Btn(Canvas parent, double x, double y, double width, double height, string text,
                           RoutedEventHandler click, bool primary, double fontSize)
        {
            Button b = new Button
            {
                Content = text,
                Width = width,
                Height = height,
                FontSize = fontSize,
                FontWeight = primary ? FontWeights.Bold : FontWeights.Normal,
                Style = MakeButtonStyle()
            };
            if (primary)
            {
                b.Background = new SolidColorBrush(accent);
                b.Foreground = Brushes.White;
                primaryButtons.Add(b);
            }
            else
            {
                b.Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255));
                b.Foreground = new SolidColorBrush(accent);
                ghostButtons.Add(b);
            }
            if (click != null) b.Click += click;
            Put(parent, b, x, y);
            return b;
        }

        private Canvas Card(Canvas page, double x, double y, double width, double height, string title)
        {
            Border card = new Border
            {
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromRgb(255, 250, 253)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect
                {
                    Color = (Color)ColorConverter.ConvertFromString("#c26e8e"),
                    BlurRadius = 18,
                    ShadowDepth = 2,
                    Opacity = 0.18
                }
            };
            Canvas inner = new Canvas();
            card.Child = inner;
            Put(page, card, x, y);
            Label(inner, 16, 12, title, 13, true);
            cards.Add(card);
            return inner;
        }

        private Canvas NewPage(string name)
        {
            Canvas page = new Canvas { Width = 900, Height = 430, Background = Brushes.Transparent };
            pages[name] = page;
            pageHosts[name] = page;
            contentHost.Children.Add(page);
            return page;
        }

        private Canvas NewScrollPage(string name, double height)
        {
            Canvas page = new Canvas { Width = 890, Height = height, Background = Brushes.Transparent };
            ScrollViewer host = new ScrollViewer
            {
                Width = 900,
                Height = 430,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = page
            };
            pages[name] = page;
            pageHosts[name] = host;
            contentHost.Children.Add(host);
            return page;
        }


        private void BuildClickPage()
        {
            Canvas page = NewPage("连点");
            Canvas c = Card(page, 32, 0, 410, 268, "点击参数");
            Label(c, 16, 48, "点击间隔", 11, false);
            tbInterval = Entry(c, 112, 42, 84, cfg.Interval.ToString());
            Label(c, 204, 48, "毫秒，最小 1", 10, false);
            ckRandomInterval = Check(c, 16, 78, "随机间隔", cfg.RandomInterval);
            tbRandMin = Entry(c, 116, 74, 60, cfg.RandMin.ToString());
            Label(c, 180, 80, "~", 11, false);
            tbRandMax = Entry(c, 202, 74, 60, cfg.RandMax.ToString());
            Label(c, 270, 80, "毫秒", 10, false);
            Label(c, 16, 116, "点击按键", 11, false);
            cbButton = Combo(c, 112, 110, 150, new[] { "左键", "右键", "中键", "侧键 X1", "侧键 X2" }, cfg.Button);
            Label(c, 16, 152, "按下-抬起", 11, false);
            tbHold = Entry(c, 112, 146, 84, cfg.Hold.ToString());
            Label(c, 204, 152, "毫秒，0 为瞬时", 10, false);
            ckLimitTimes = Check(c, 16, 186, "限制点击次数", cfg.LimitTimes);
            tbTimes = Entry(c, 146, 182, 64, cfg.Times.ToString());
            Label(c, 218, 188, "次（0 为无限）", 10, false);
            Label(c, 16, 226, "间隔越短越吃 CPU；后台模式不会移动鼠标。", 9, false);

            c = Card(page, 32, 276, 410, 144, "点击位置");
            ckRandomPos = Check(c, 16, 40, "随机偏移", cfg.RandomPos);
            Label(c, 116, 44, "X ±", 10, false);
            tbRx = Entry(c, 148, 38, 54, cfg.Rx.ToString());
            Label(c, 212, 44, "Y ±", 10, false);
            tbRy = Entry(c, 244, 38, 54, cfg.Ry.ToString());
            ckFixedPos = Check(c, 16, 76, "固定坐标", cfg.FixedPos);
            Label(c, 116, 80, "X", 10, false);
            tbFx = Entry(c, 138, 74, 64, cfg.Fx.ToString());
            Label(c, 212, 80, "Y", 10, false);
            tbFy = Entry(c, 234, 74, 64, cfg.Fy.ToString());
            Label(c, 16, 112, "安全阀开启＝起点固定；关闭＝前台跟随光标。", 9, false);

            c = Card(page, 458, 0, 410, 180, "运行方式");
            Label(c, 16, 44, "点击模式", 11, false);
            cbMode = Combo(c, 112, 38, 200, new[] { "前台 · SendInput", "后台 · PostMessage", "全部启用" },
                cfg.Mode == "back" ? "后台 · PostMessage" : cfg.Mode == "all" ? "全部启用" : "前台 · SendInput");
            cbMode.ToolTip = "全部启用：目标窗口在前台时走 SendInput，不在前台时自动走 PostMessage，每次只点击一次。";
            Btn(c, 16, 76, 100, 32, "拾取窗口", delegate { BeginPickWindow(); }, false, 11);
            Btn(c, 124, 76, 76, 32, "清除", delegate
            {
                cfg.Hwnd = 0;
                cfg.HwndTitle = "";
                targetText.Text = TargetText();
                Common.Save(cfg);
            }, false, 11);
            targetText = Label(c, 16, 116, TargetText(), 10, false);
            Label(c, 16, 139, "全部启用：前台用 SendInput，后台用 PostMessage，不会重复点击。", 9, false);
            cbMode.SelectionChanged += delegate { if (targetText != null) targetText.Text = TargetText(); };
            ckHideOnPlay = Check(c, 16, 154, "运行时隐藏主界面", cfg.HideOnPlay);
            ckBeep = Check(c, 190, 154, "状态提示音", cfg.Beep);
            ckBeep.ToolTip = "总开关；开始音和停止音可分别设置。";
            Button beepSettingsButton = Btn(c, 296, 151, 76, 26, "自定义", delegate { ShowBeepSettings(); }, false, 9);
            beepSettingsButton.ToolTip = "设置开始 / 停止提示音";

            c = Card(page, 458, 186, 410, 112, "安全阀");
            ckMoveGuard = Check(c, 16, 40, "鼠标一移动就暂停", cfg.MoveGuard);
            ckWinGuard = Check(c, 16, 66, "仅目标窗口在前台时点击", cfg.WinGuard);
            Label(c, 16, 88, "勾选＝固定点击点，移开 8px 即暂停；不勾＝跟随光标。", 9, false);

            c = Card(page, 458, 302, 410, 128, "热键");
            Label(c, 16, 40, "开始/停止", 10, false);
            hotkeyButton = Btn(c, 100, 32, 100, 28, cfg.Hotkey, delegate
            {
                BeginHotkeyCapture(false);
            }, false, 9);
            ckMouseHotkey = Check(c, 204, 36, "鼠标侧键", cfg.MouseHotkey);
            cbMouseButton = Combo(c, 304, 32, 70, new[] { "X1", "X2" }, cfg.MouseButton.ToUpperInvariant());
            Label(c, 16, 74, "急停键", 10, false);
            stopHotkeyButton = Btn(c, 100, 66, 100, 28, cfg.StopHotkey, delegate
            {
                BeginHotkeyCapture(true);
            }, false, 9);
            Label(c, 210, 72, "全局 · 立即停止所有任务", 9, false);
            Label(c, 16, 96, "急停只停止、不会开始；支持 Ctrl/Alt/Shift 组合键。", 9, false);
        }

        private void BuildMacroPage()
        {
            Canvas page = NewPage("宏录制");
            Canvas c = Card(page, 32, 0, 410, 244, "录制与回放");
            recordButton = Btn(c, 16, 44, 110, 34, "开始录制", delegate { StartRecord(); }, false, 11);
            Btn(c, 134, 44, 90, 34, "停止", delegate { StopRecord(); }, false, 11);
            playButton = Btn(c, 232, 44, 110, 34, "▶ 回放", delegate { StartPlay(); }, true, 11);
            Btn(c, 16, 88, 110, 32, "停止回放", delegate { StopPlay(); }, false, 11);
            macroCurrent = Label(c, 16, 132, "当前宏：未录制（0 个事件）", 10, false);
            Label(c, 16, 170, "录制鼠标移动、点击、滚轮和键盘。", 10, false);
            Label(c, 16, 192, "回放支持倍速和循环，保存后可反复读取。", 10, false);

            c = Card(page, 32, 252, 410, 164, "回放参数");
            Label(c, 16, 46, "倍速", 11, false);
            tbSpeed = Entry(c, 76, 40, 72, cfg.MacroSpeed.ToString());
            Label(c, 170, 46, "循环", 11, false);
            tbLoops = Entry(c, 230, 40, 64, cfg.MacroLoops.ToString());
            Label(c, 302, 46, "次", 10, false);
            Label(c, 16, 86, "倍速 1 为原速，2 为两倍速；循环 0 表示 1 次。", 9, false);
            Label(c, 16, 110, "回放时请切换到目标窗口，录制内容包含原始坐标。", 9, false);

            c = Card(page, 458, 0, 410, 416, "宏文件");
            macroList = new ListBox { Width = 378, Height = 258, FontSize = 11 };
            Put(c, macroList, 16, 42);
            macroList.SelectionChanged += delegate { LoadSelectedMacro(); };
            Btn(c, 16, 312, 120, 34, "保存当前宏", delegate { SaveMacro(); }, false, 11);
            Btn(c, 144, 312, 110, 34, "读取选中", delegate { LoadSelectedMacro(); }, false, 11);
            Btn(c, 262, 312, 90, 34, "删除", delegate { DeleteMacro(); }, false, 11);
            Label(c, 16, 360, "宏保存为 data/macros 下的 JSON 文件。", 9, false);
        }

        private void BuildToolsPage()
        {
            Canvas page = NewPage("工具箱");
            Canvas c = Card(page, 32, 0, 410, 300, "外部工具");
            Label(c, 16, 38, "点一下直接启动，路径会记住；找不到时可手动选择。", 9, false);
            Label(c, 16, 68, "Geek 卸载器", 11, true);
            geekPathText = Label(c, 16, 92, "", 9, false);
            Btn(c, 16, 118, 110, 34, "打开 Geek", delegate { OpenTool(true); }, false, 11);
            Btn(c, 134, 118, 110, 34, "选择路径", delegate { PickTool(true); }, false, 11);
            Label(c, 16, 164, "7-Zip", 11, true);
            sevenPathText = Label(c, 16, 188, "", 9, false);
            Btn(c, 16, 214, 110, 34, "打开 7-Zip", delegate { OpenTool(false); }, false, 11);
            Btn(c, 134, 214, 110, 34, "选择路径", delegate { PickTool(false); }, false, 11);

            c = Card(page, 32, 308, 410, 112, "截图");
            Btn(c, 16, 42, 110, 34, "区域截图", delegate { RegionScreenshot(); }, false, 11);
            Btn(c, 134, 42, 110, 34, "全屏截图", delegate { FullScreenshot(); }, false, 11);
            Label(c, 16, 84, "保存到 图片\\猫窝截图，框选时按 Esc 取消。", 9, false);

            c = Card(page, 458, 0, 410, 190, "快捷入口");
            Btn(c, 16, 44, 176, 34, "安装目录", delegate { OpenDir(Common.BaseDir); }, false, 10);
            Btn(c, 190, 44, 176, 34, "数据目录", delegate { OpenDir(Common.DataDir); }, false, 10);
            Btn(c, 16, 86, 176, 34, "宏目录", delegate { OpenDir(Common.MacroDir); }, false, 10);
            Btn(c, 190, 86, 176, 34, "随机图片", delegate { SwitchTab("图片"); }, false, 10);
            Btn(c, 16, 128, 350, 34, "音频解密", delegate { OpenDecryptGui(); }, true, 11);

            c = Card(page, 458, 198, 410, 212, "关于");
            Label(c, 16, 40, "猫窝 · 工具箱", 14, true);
            Label(c, 16, 70, "连点 / 宏录制 / 图片 / 外部工具 / 壁纸", 10, false);
            Label(c, 16, 92, "C# / WPF 重写，免 Python，纯用户态操作。", 10, false);
            Label(c, 16, 122, "卸载：Windows 设置 → 应用 → 猫窝，", 9, false);
            Label(c, 16, 142, "或开始菜单「猫窝」里的「卸载猫窝」。", 9, false);
            Label(c, 16, 170, "纯个人发癫创作 · 禁止商用、倒卖", 9, false);
            Link(c, 16, 188, "仓库：github.com/is-elaina/maowo", RepoUrl, 9);
            Btn(c, 250, 156, 124, 34, "卸载猫窝", delegate { ShowInAppUninstall(); }, false, 11);
        }

        private void BuildGalleryPage()
        {
            Canvas page = NewPage("图片");
            Canvas c = Card(page, 32, 0, 836, 420, "随机二次元美图");

            Label(c, 430, 18, "图源", 9, false);
            GallerySourceDefinition initialSource = GallerySourceCatalog.Find(cfg, cfg.GallerySource);
            string selectedSource = initialSource == null ? GallerySourceCatalog.DefaultName : initialSource.Name;
            cfg.GallerySource = selectedSource;
            cbGallerySource = Combo(c, 462, 5, 212, GallerySourceCatalog.Names(cfg), selectedSource);
            cbGallerySource.SelectionChanged += delegate
            {
                if (refreshingGallerySources || cbGallerySource.SelectedItem == null) return;
                string sourceName = cbGallerySource.SelectedItem.ToString();
                if (sourceName == cfg.GallerySource) return;
                cfg.GallerySource = sourceName;
                Common.Save(cfg);
                gallerySuccessCount = 0;
                ShowRandomGalleryImage(true);
            };
            Btn(c, 686, 4, 134, 30, "添加图源", delegate { ManageGallerySources(); }, false, 10);

            Border frame = new Border
            {
                Width = 804,
                Height = 328,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2b2127")),
                ClipToBounds = true,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(2)
            };
            Grid stage = new Grid();
            galleryBackdropImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                Opacity = 0.32,
                IsHitTestVisible = false
            };
            galleryBackdropImage.Effect = new BlurEffect { Radius = 26 };
            stage.Children.Add(galleryBackdropImage);
            galleryImage = new Image { Stretch = Stretch.Uniform, Opacity = 0 };
            galleryImage.Cursor = Cursors.Hand;
            galleryImage.MouseLeftButtonUp += delegate { ShowFullscreenGallery(); };
            stage.Children.Add(galleryImage);
            galleryLoadingText = Text("正在获取二次元美图…", 12, Brushes.White, true);
            galleryLoadingText.HorizontalAlignment = HorizontalAlignment.Center;
            galleryLoadingText.VerticalAlignment = VerticalAlignment.Center;
            galleryLoadingText.TextAlignment = TextAlignment.Center;
            galleryLoadingText.Width = 300;
            galleryLoadingText.TextWrapping = TextWrapping.Wrap;
            galleryLoadingText.IsHitTestVisible = false;
            stage.Children.Add(galleryLoadingText);
            frame.Child = stage;
            Put(c, frame, 16, 42);

            galleryCounterText = Label(c, 16, 388, "每次随机一张 · 单击图片可全屏", 9, false);
            Button saveGalleryButton = Btn(c, 476, 376, 104, 34, "保存图片", delegate { SaveCurrentGalleryImage(); }, false, 10);
            saveGalleryButton.ToolTip = "保存到 图片\\猫窝图片";
            Btn(c, 594, 376, 100, 34, "全屏看图", delegate { ShowFullscreenGallery(); }, false, 10);
            galleryChangeButton = Btn(c, 700, 374, 120, 38, "换一张", delegate { ShowRandomGalleryImage(); }, true, 12);

            ShowRandomGalleryImage();
        }

        private void BuildLookPage()
        {
            Canvas page = NewPage("外观");
            Canvas c = Card(page, 32, 0, 410, 200, "界面壁纸");
            wallpaperText = Label(c, 16, 40, WallpaperText(), 10, false);
            Btn(c, 16, 84, 100, 34, "选择图片", delegate { ChooseWallpaper(); }, false, 11);
            Btn(c, 124, 84, 96, 34, "恢复默认", delegate { ResetWallpaper(); }, false, 11);
            Btn(c, 228, 84, 130, 34, "设为桌面壁纸", delegate { SetDesktop(); }, false, 11);
            Label(c, 16, 130, "图片会复制进 data 目录；换图不丢原图。", 9, false);

            c = Card(page, 32, 212, 410, 112, "快捷方式 / 图标");
            Btn(c, 16, 42, 150, 34, "创建桌面快捷方式", delegate { MakeShortcut(true); }, false, 10);
            Btn(c, 174, 42, 160, 34, "创建开始菜单项", delegate { MakeShortcut(false); }, false, 10);
            Btn(c, 16, 80, 210, 30, "一键自定义所有图标", delegate { ChooseIcon(); }, false, 9);
            Btn(c, 232, 80, 140, 30, "恢复默认图标", delegate { ResetIcon(); }, false, 9);

            c = Card(page, 32, 328, 410, 96, "配色");
            accentSwatch = new Rectangle { Width = 120, Height = 28, Fill = new SolidColorBrush(accent), RadiusX = 6, RadiusY = 6 };
            Put(c, accentSwatch, 16, 36);
            accentText = Label(c, 146, 40, "#" + accent.ToString().Substring(3), 10, false);
            Label(c, 16, 72, "换壁纸后主色跟着变，按钮、标签栏一起换。", 9, false);

            c = Card(page, 458, 0, 410, 106, "桌面壁纸");
            Label(c, 16, 36, "把选中的图片设为 Windows 桌面背景。", 9, false);
            Btn(c, 16, 64, 140, 34, "设为桌面壁纸", delegate { SetDesktop(); }, true, 11);

            c = Card(page, 458, 118, 410, 302, "画面调节");
            slTrans = MakeSlider(c, 40, "背景透明", 0, 80, cfg.Trans, out valTrans);
            slBright = MakeSlider(c, 72, "亮度", 20, 100, cfg.Bright, out valBright);
            slBlur = MakeSlider(c, 104, "模糊", 0, 12, cfg.Blur, out valBlur);
            slGlass = MakeSlider(c, 136, "玻璃强度", 0, 100, cfg.Glass, out valGlass);
            slTrans.ValueChanged += delegate { LookChanged(false); };
            slBright.ValueChanged += delegate
            {
                LookChanged(false);
                lookTimer.Stop();
                lookTimer.Start();
            };
            slBlur.ValueChanged += delegate { LookChanged(false); };
            slGlass.ValueChanged += delegate { LookChanged(false); };
            Label(c, 16, 174, "透明越低越看得见壁纸；亮度作用在背景图。", 9, false);
            Label(c, 16, 194, "玻璃强度决定卡片奶白程度。", 9, false);
            Btn(c, 16, 228, 150, 34, "恢复默认观感", delegate { ResetLook(); }, false, 11);
            Label(c, 16, 274, "改完自动保存，下次启动沿用。", 9, false);
        }

        private Slider MakeSlider(Canvas parent, double y, string name, double min, double max, double value, out TextBlock valueText)
        {
            Label(parent, 16, y + 4, name, 10, false);
            Slider s = new Slider
            {
                Width = 200,
                Minimum = min,
                Maximum = max,
                Value = value,
                VerticalAlignment = VerticalAlignment.Center,
                IsSnapToTickEnabled = true,
                TickFrequency = 1
            };
            Put(parent, s, 108, y);
            valueText = Label(parent, 320, y + 4, ((int)value).ToString(), 10, false);
            TextBlock output = valueText;
            s.ValueChanged += delegate { output.Text = ((int)s.Value).ToString(); };
            return s;
        }

        private void BuildTabBar()
        {
            Border bar = new Border
            {
                Width = 836,
                Height = 56,
                CornerRadius = new CornerRadius(28),
                Background = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };
            Canvas inner = new Canvas();
            bar.Child = inner;
            Put(rootCanvas, bar, 24, 626);
            for (int i = 0; i < tabNames.Length; i++)
            {
                string name = tabNames[i];
                double stride = 820.0 / tabNames.Length;
                Border slot = new Border
                {
                    Width = stride,
                    Height = 56,
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                Grid grid = new Grid();
                Border highlight = new Border
                {
                    Width = 104,
                    Height = 36,
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(235, 248, 224, 235))
                };
                TextBlock text = Text(name, 13, new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")), true);
                text.HorizontalAlignment = HorizontalAlignment.Center;
                text.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(highlight);
                grid.Children.Add(text);
                slot.Child = grid;
                string captured = name;
                slot.MouseLeftButtonUp += delegate { SwitchTab(captured); };
                Put(inner, slot, 8 + i * stride, 0);
                tabHighlights[name] = highlight;
                tabTexts[name] = text;
            }
        }

        private void BuildStatusBar()
        {
            Border bar = new Border
            {
                Width = 836,
                Height = 72,
                CornerRadius = new CornerRadius(24),
                Background = new SolidColorBrush(Color.FromArgb(220, 255, 250, 253)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };
            Canvas inner = new Canvas();
            bar.Child = inner;
            Put(rootCanvas, bar, 24, 704);
            statusText = Label(inner, 24, 26, "空闲", 11, false);
            countText = Label(inner, 260, 26, "", 10, false);
            stopButton = Btn(inner, 580, 17, 92, 38, "停止", delegate { StopClick(true); }, false, 11);
            startButton = Btn(inner, 682, 17, 132, 38, "开始连点", delegate { ToggleClick(); }, true, 12);
        }

        private void SwitchTab(string name)
        {
            currentTab = name;
            foreach (KeyValuePair<string, UIElement> p in pageHosts)
                p.Value.Visibility = p.Key == name ? Visibility.Visible : Visibility.Collapsed;
            RefreshTabs();
        }

        private void RefreshTabs()
        {
            Color tint = Blend(accent, Colors.White, 0.76);
            foreach (string name in tabNames)
            {
                bool active = name == currentTab;
                tabHighlights[name].Visibility = active ? Visibility.Visible : Visibility.Hidden;
                tabHighlights[name].Background = new SolidColorBrush(tint);
                tabTexts[name].Foreground = new SolidColorBrush(active ? accent :
                    (Color)ColorConverter.ConvertFromString("#9c7585"));
            }
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            return Color.FromRgb(
                (byte)(a.R * (1 - amount) + b.R * amount),
                (byte)(a.G * (1 - amount) + b.G * amount),
                (byte)(a.B * (1 - amount) + b.B * amount));
        }
    }
}
