using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CatNest
{
    public class MacroFile
    {
        public string Name { get; set; }
        public List<MacroEvent> Events { get; set; }
    }

    public class PixivThumbEnvelope
    {
        public int code;
        public PixivThumbData res;
    }

    public class PixivThumbData
    {
        public Dictionary<string, string> thumb;
    }

    public partial class MainWindow
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (hwndSource != null) hwndSource.AddHook(WindowProc);
            RegisterCurrentHotkey();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                hook = new GlobalHook();
                hook.Captured += OnGlobalEvent;
            }
            catch { }
            RefreshToolPaths();
            RefreshMacros();
            RefreshBackground();
            UpdateGlass();
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += delegate
            {
                if (clickThread != null)
                    countText.Text = "已点击 " + clickCount + " 次";
                else if (recording)
                    countText.Text = "已录制 " + macroEvents.Count + " 个事件";
                else
                    countText.Text = "";
            };
            timer.Start();
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == ShowWindowMessage)
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(ShowFromTray));
                return IntPtr.Zero;
            }
            if (msg == 0x0312)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyId)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(new Action(ToggleClick));
                }
                else if (id == StopHotkeyId)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(new Action(EmergencyStop));
                }
            }
            return IntPtr.Zero;
        }

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;
        private const int ShowWindowMessage = 0x8000 + 1;

        private static string HotkeyKeyPart(string name)
        {
            string[] parts = (name ?? "").Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "" : parts[parts.Length - 1].Trim();
        }

        private static uint HotkeyModifiers(string name)
        {
            uint modifiers = MOD_NOREPEAT;
            foreach (string part in (name ?? "").Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string token = part.Trim().ToUpperInvariant();
                if (token == "CTRL" || token == "CONTROL") modifiers |= MOD_CONTROL;
                else if (token == "ALT") modifiers |= MOD_ALT;
                else if (token == "SHIFT") modifiers |= MOD_SHIFT;
                else if (token == "WIN" || token == "WINDOWS") modifiers |= MOD_WIN;
            }
            return modifiers;
        }

        private int HotkeyVk(string name)
        {
            string s = HotkeyKeyPart(name).ToUpperInvariant();
            if (string.IsNullOrEmpty(s)) s = "F9";
            if (s.StartsWith("F") && s.Length > 1)
            {
                int n;
                if (int.TryParse(s.Substring(1), out n) && n >= 1 && n <= 24)
                    return 0x70 + n - 1;
            }
            if (s.Length == 1 && s[0] >= '0' && s[0] <= '9')
                return 0x30 + (s[0] - '0');
            if (s.StartsWith("NUM") && s.Length == 4 && s[3] >= '0' && s[3] <= '9')
                return 0x60 + (s[3] - '0');
            switch (s)
            {
                case "-": return 0xBD;
                case "=": return 0xBB;
                case ",": return 0xBC;
                case ".": return 0xBE;
                case "/": return 0xBF;
                case ";": return 0xBA;
                case "'": return 0xDE;
                case "[": return 0xDB;
                case "]": return 0xDD;
                case "\\": return 0xDC;
                case "`": return 0xC0;
            }
            try
            {
                Key key = (Key)Enum.Parse(typeof(Key), s, true);
                int vk = KeyInterop.VirtualKeyFromKey(key);
                if (vk > 0) return vk;
            }
            catch { }
            try
            {
                Forms.Keys key = (Forms.Keys)Enum.Parse(typeof(Forms.Keys), s, true);
                return (int)key & 0xFF;
            }
            catch { return 0x78; }
        }

        private static bool IsModifierKey(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl ||
                   key == Key.LeftAlt || key == Key.RightAlt ||
                   key == Key.LeftShift || key == Key.RightShift ||
                   key == Key.LWin || key == Key.RWin;
        }

        private static string KeyDisplayName(Key key)
        {
            if ((int)key >= (int)Key.D0 && (int)key <= (int)Key.D9)
                return ((int)key - (int)Key.D0).ToString();
            if ((int)key >= (int)Key.NumPad0 && (int)key <= (int)Key.NumPad9)
                return "Num" + ((int)key - (int)Key.NumPad0);
            if (key == Key.OemMinus) return "-";
            if (key == Key.OemPlus) return "=";
            if (key == Key.OemComma) return ",";
            if (key == Key.OemPeriod) return ".";
            if (key == Key.OemQuestion) return "/";
            if (key == Key.OemSemicolon) return ";";
            if (key == Key.OemQuotes) return "'";
            if (key == Key.OemOpenBrackets) return "[";
            if (key == Key.OemCloseBrackets) return "]";
            if (key == Key.OemPipe) return "\\";
            if (key == Key.OemTilde) return "`";
            return key.ToString();
        }

        private static string HotkeyModifierPrefix(ModifierKeys modifiers)
        {
            List<string> parts = new List<string>();
            if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
            return string.Join("+", parts.ToArray());
        }

        private static string BuildHotkeyName(Key key)
        {
            string keyName = KeyDisplayName(key);
            if (string.IsNullOrEmpty(keyName)) return null;
            string prefix = HotkeyModifierPrefix(Keyboard.Modifiers);
            return prefix.Length == 0 ? keyName : prefix + "+" + keyName;
        }

        private void UnregisterCurrentHotkeys()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            try { UnregisterHotKey(handle, HotkeyId); } catch { }
            try { UnregisterHotKey(handle, StopHotkeyId); } catch { }
        }

        private bool RegisterCurrentHotkey()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return false;
            UnregisterCurrentHotkeys();
            bool mainOk = RegisterHotKey(handle, HotkeyId, HotkeyModifiers(cfg.Hotkey), (uint)HotkeyVk(cfg.Hotkey));
            string stopKey = string.IsNullOrEmpty(cfg.StopHotkey) ? "F10" : cfg.StopHotkey.Trim();
            bool stopOk = false;
            if (!string.Equals(stopKey, cfg.Hotkey, StringComparison.OrdinalIgnoreCase))
                stopOk = RegisterHotKey(handle, StopHotkeyId, HotkeyModifiers(stopKey), (uint)HotkeyVk(stopKey));
            if (!mainOk)
            {
                statusText.Text = "开始/停止热键 " + cfg.Hotkey + " 注册失败，可能被其他程序占用";
                return false;
            }
            if (!stopOk)
            {
                statusText.Text = "急停键 " + stopKey + " 注册失败，可能被其他程序占用";
                return false;
            }
            return true;
        }

        private void BeginHotkeyCapture(bool emergency)
        {
            capturingHotkey = !emergency;
            capturingStopHotkey = emergency;
            UnregisterCurrentHotkeys();
            Button button = emergency ? stopHotkeyButton : hotkeyButton;
            if (button != null)
            {
                button.Content = "按新键…";
                button.Focus();
            }
            statusText.Text = emergency ? "按下新的急停键（可加 Ctrl / Alt / Shift）" : "按下新的开始/停止键";
        }

        private void CancelHotkeyCapture()
        {
            bool wasCapturing = capturingHotkey || capturingStopHotkey;
            capturingHotkey = false;
            capturingStopHotkey = false;
            if (hotkeyButton != null) hotkeyButton.Content = cfg.Hotkey;
            if (stopHotkeyButton != null) stopHotkeyButton.Content = cfg.StopHotkey;
            if (wasCapturing) RegisterCurrentHotkey();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!capturingHotkey && !capturingStopHotkey) return;
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                CancelHotkeyCapture();
                statusText.Text = "已取消改键";
                return;
            }
            if (IsModifierKey(key))
            {
                string prefix = HotkeyModifierPrefix(Keyboard.Modifiers);
                Button button = capturingStopHotkey ? stopHotkeyButton : hotkeyButton;
                if (button != null)
                    button.Content = prefix.Length == 0 ? "按新键…" : prefix + "+…";
                return;
            }
            string name = BuildHotkeyName(key);
            if (string.IsNullOrEmpty(name)) return;
            bool emergencyCapture = capturingStopHotkey;
            if (emergencyCapture)
            {
                if (name.Equals(cfg.Hotkey, StringComparison.OrdinalIgnoreCase))
                {
                    statusText.Text = "急停键不能和开始/停止键相同";
                    CancelHotkeyCapture();
                    return;
                }
                cfg.StopHotkey = name;
                capturingStopHotkey = false;
                if (stopHotkeyButton != null) stopHotkeyButton.Content = name;
            }
            else
            {
                if (name.Equals(cfg.StopHotkey, StringComparison.OrdinalIgnoreCase))
                {
                    statusText.Text = "开始/停止键不能和急停键相同";
                    CancelHotkeyCapture();
                    return;
                }
                cfg.Hotkey = name;
                capturingHotkey = false;
                if (hotkeyButton != null) hotkeyButton.Content = name;
            }
            Common.Save(cfg);
            bool registered = RegisterCurrentHotkey();
            if (registered)
                statusText.Text = (emergencyCapture ? "急停键已改为 " : "热键已改为 ") + name;
        }

        private string ModeRunningText(string mode)
        {
            if (mode == "back") return "后台 PostMessage";
            if (mode == "all") return "全部启用 · 自动切换";
            return "前台 SendInput";
        }

        private string SelectedModeCode()
        {
            string text = cbMode == null || cbMode.SelectedItem == null ? cfg.Mode : cbMode.SelectedItem.ToString();
            if (!string.IsNullOrEmpty(text) && text.StartsWith("后台")) return "back";
            if (!string.IsNullOrEmpty(text) && text.StartsWith("全部")) return "all";
            return "fore";
        }

        private string TargetText()
        {
            if (cfg.Hwnd != 0 && Native.IsWindow(new IntPtr(cfg.Hwnd)))
                return "目标：" + cfg.HwndTitle;
            if (SelectedModeCode() == "all")
                return "目标：未选择（全部启用时将只在前台点击）";
            return "目标：未选择（后台模式必选）";
        }

        private void ShowBeepSettings()
        {
            Commit();
            BeepSettingsDialog dialog = new BeepSettingsDialog(cfg);
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;
            cfg.BeepStartEnabled = dialog.StartEnabled;
            cfg.BeepStopEnabled = dialog.StopEnabled;
            cfg.BeepStartFile = dialog.StartFile;
            cfg.BeepStopFile = dialog.StopFile;
            Common.Save(cfg);
            statusText.Text = "提示音设置已保存";
        }

        private string WallpaperText()
        {
            if (string.IsNullOrEmpty(cfg.Wallpaper) || !File.Exists(cfg.Wallpaper))
                return "默认粉色壁纸（可更换）";
            return Path.GetFileName(cfg.Wallpaper);
        }

        private void BeginPickWindow()
        {
            picking = true;
            statusText.Text = "拾取窗口：请用左键点击目标窗口";
        }

        private void OnGlobalEvent(MacroEvent e)
        {
            if (picking && e.Type == "l_down")
            {
                POINT p = new POINT { X = e.X, Y = e.Y };
                IntPtr hwnd = Native.WindowFromPoint(p);
                hwnd = Native.GetAncestor(hwnd, 2);
                if (hwnd != IntPtr.Zero)
                {
                    cfg.Hwnd = hwnd.ToInt64();
                    cfg.HwndTitle = Native.WindowTitle(hwnd);
                    targetText.Text = TargetText();
                    Common.Save(cfg);
                    statusText.Text = "已选择：" + cfg.HwndTitle;
                }
                picking = false;
                return;
            }
            if (recording)
            {
                int now = recordWatch == null ? 0 : (int)recordWatch.ElapsedMilliseconds;
                if (e.Type == "move" && now - lastMoveRecorded < 15) return;
                if (e.Type == "move") lastMoveRecorded = now;
                e.Delay = recordLast == 0 ? 0 : now - recordLast;
                recordLast = now;
                macroEvents.Add(e);
                if (macroEvents.Count % 20 == 0)
                    macroCurrent.Text = "当前宏：录制中（" + macroEvents.Count + " 个事件）";
                return;
            }
            if (cfg.MouseHotkey && !playing && e.Type == cfg.MouseButton + "_up")
                Dispatcher.BeginInvoke(new Action(ToggleClick));
        }

        private static int IntValue(TextBox box, int fallback)
        {
            int value;
            return int.TryParse(box.Text.Trim(), out value) ? value : fallback;
        }

        private static double DoubleValue(TextBox box, double fallback)
        {
            double value;
            return double.TryParse(box.Text.Trim(), out value) ? value : fallback;
        }

        private void Commit()
        {
            cfg.Interval = Math.Max(1, IntValue(tbInterval, 100));
            cfg.RandomInterval = ckRandomInterval.IsChecked == true;
            cfg.RandMin = IntValue(tbRandMin, 60);
            cfg.RandMax = IntValue(tbRandMax, 160);
            cfg.Button = cbButton.SelectedItem as string ?? "左键";
            cfg.Hold = Math.Max(0, IntValue(tbHold, 0));
            cfg.LimitTimes = ckLimitTimes.IsChecked == true;
            cfg.Times = Math.Max(0, IntValue(tbTimes, 0));
            cfg.RandomPos = ckRandomPos.IsChecked == true;
            cfg.Rx = Math.Max(0, IntValue(tbRx, 5));
            cfg.Ry = Math.Max(0, IntValue(tbRy, 5));
            cfg.FixedPos = ckFixedPos.IsChecked == true;
            cfg.Fx = IntValue(tbFx, 0);
            cfg.Fy = IntValue(tbFy, 0);
            cfg.Mode = SelectedModeCode();
            string mainKey = hotkeyButton == null ? null : hotkeyButton.Content as string;
            string stopKey = stopHotkeyButton == null ? null : stopHotkeyButton.Content as string;
            if (!string.IsNullOrEmpty(mainKey) && !mainKey.Contains("…")) cfg.Hotkey = mainKey;
            if (!string.IsNullOrEmpty(stopKey) && !stopKey.Contains("…")) cfg.StopHotkey = stopKey;
            if (string.IsNullOrEmpty(cfg.Hotkey)) cfg.Hotkey = "F9";
            if (string.IsNullOrEmpty(cfg.StopHotkey)) cfg.StopHotkey = "F10";
            cfg.MouseHotkey = ckMouseHotkey.IsChecked == true;
            cfg.MouseButton = (cbMouseButton.SelectedItem as string ?? "X2").ToLowerInvariant();
            cfg.HideOnPlay = ckHideOnPlay.IsChecked == true;
            cfg.Beep = ckBeep.IsChecked == true;
            cfg.MoveGuard = ckMoveGuard.IsChecked == true;
            cfg.WinGuard = ckWinGuard.IsChecked == true;
            cfg.Trans = (int)slTrans.Value;
            cfg.Bright = (int)slBright.Value;
            cfg.Blur = (int)slBlur.Value;
            cfg.Glass = (int)slGlass.Value;
            cfg.MacroSpeed = Math.Max(0.1, DoubleValue(tbSpeed, 1.0));
            cfg.MacroLoops = Math.Max(1, IntValue(tbLoops, 1));
            Common.Save(cfg);
        }

        private string ButtonCode()
        {
            if (cfg.Button == "右键") return "right";
            if (cfg.Button == "中键") return "middle";
            if (cfg.Button == "侧键 X1") return "x1";
            if (cfg.Button == "侧键 X2") return "x2";
            return "left";
        }

        private void ToggleClick()
        {
            if (clickThread != null) StopClick(true);
            else StartClick();
        }

        private void StartClick()
        {
            if (capturingHotkey || capturingStopHotkey) CancelHotkeyCapture();
            Commit();
            if (cfg.Mode == "back" && !Native.IsWindow(new IntPtr(cfg.Hwnd)))
            {
                MessageBox.Show("请先拾取一个有效的目标窗口。", "后台连点", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            clickStop = false;
            emergencyStopped = false;
            clickCount = 0;
            startButton.IsEnabled = false;
            statusText.Text = "连点中 · " + ModeRunningText(cfg.Mode);
            if (cfg.HideOnPlay) Hide();
            clickThread = new Thread(ClickLoop);
            clickThread.IsBackground = true;
            clickThread.Start();
            if (cfg.Beep && cfg.BeepStartEnabled) ThreadPool.QueueUserWorkItem(delegate { Common.PlayCue(cfg.BeepStartFile, 980); });
        }

        private void StopClick(bool manual)
        {
            clickStop = true;
            if (clickThread == null)
            {
                statusText.Text = "空闲";
                startButton.IsEnabled = true;
            }
        }

        private POINT TargetCenter(IntPtr hwnd)
        {
            RECT rect;
            Native.GetClientRect(hwnd, out rect);
            POINT p = new POINT { X = (rect.Right - rect.Left) / 2, Y = (rect.Bottom - rect.Top) / 2 };
            Native.ClientToScreen(hwnd, ref p);
            return p;
        }

        private void ClickLoop()
        {
            string reason = "已停止";
            Random random = new Random();
            string mode = cfg.Mode;
            string button = ButtonCode();
            int hold = cfg.Hold;
            int limit = cfg.LimitTimes ? cfg.Times : 0;
            bool fixedPos = cfg.FixedPos;
            bool moveGuard = cfg.MoveGuard;
            IntPtr hwnd = new IntPtr(cfg.Hwnd);
            int baseX = 0, baseY = 0;
            POINT guardRef = new POINT();
            bool hasGuard = false;
            bool guardPrimed = true;
            bool allMode = mode == "all";
            bool targetOk = hwnd != IntPtr.Zero && Native.IsWindow(hwnd);
            try
            {
                if (fixedPos)
                {
                    baseX = cfg.Fx;
                    baseY = cfg.Fy;
                }
                else if (mode == "back" || (allMode && targetOk && Native.GetForegroundWindow() != hwnd))
                {
                    POINT p = TargetCenter(hwnd);
                    baseX = p.X;
                    baseY = p.Y;
                }
                else
                {
                    POINT p = Native.Cursor();
                    baseX = p.X;
                    baseY = p.Y;
                }
                if (moveGuard)
                {
                    guardRef = new POINT { X = baseX, Y = baseY };
                    if (mode == "back" || (allMode && targetOk && Native.GetForegroundWindow() != hwnd))
                        guardRef = Native.Cursor();
                    if ((mode == "fore" || allMode) && fixedPos) guardPrimed = false;
                    hasGuard = true;
                }

                while (!clickStop)
                {
                    bool useBack = mode == "back";
                    if (allMode)
                    {
                        targetOk = hwnd != IntPtr.Zero && Native.IsWindow(hwnd);
                        useBack = targetOk && Native.GetForegroundWindow() != hwnd;
                    }
                    if (mode == "back" && !Native.IsWindow(hwnd))
                    {
                        reason = "目标窗口已失效，已停止连点";
                        break;
                    }
                    if (cfg.WinGuard && !allMode)
                    {
                        bool allowed;
                        IntPtr foreground = Native.GetForegroundWindow();
                        if (hwnd != IntPtr.Zero && Native.IsWindow(hwnd))
                            allowed = foreground == hwnd;
                        else if (!string.IsNullOrEmpty(cfg.HwndTitle))
                            allowed = Native.WindowTitle(foreground).Contains(cfg.HwndTitle);
                        else
                            allowed = false;
                        if (!allowed)
                        {
                            reason = "安全阀：目标窗口不在前台，已暂停连点";
                            break;
                        }
                    }
                    if (hasGuard && guardPrimed)
                    {
                        POINT cur = Native.Cursor();
                        if (Math.Abs(cur.X - guardRef.X) > 8 || Math.Abs(cur.Y - guardRef.Y) > 8)
                        {
                            reason = "安全阀：检测到鼠标移动，已暂停连点";
                            break;
                        }
                    }
                    int x;
                    int y;
                    if (fixedPos)
                    {
                        x = cfg.Fx;
                        y = cfg.Fy;
                    }
                    else if (useBack)
                    {
                        POINT p = TargetCenter(hwnd);
                        x = p.X;
                        y = p.Y;
                    }
                    else
                    {
                        if (!moveGuard)
                        {
                            POINT cur = Native.Cursor();
                            baseX = cur.X;
                            baseY = cur.Y;
                        }
                        x = baseX;
                        y = baseY;
                    }
                    if (cfg.RandomPos)
                    {
                        x += random.Next(-cfg.Rx, cfg.Rx + 1);
                        y += random.Next(-cfg.Ry, cfg.Ry + 1);
                    }
                    if (useBack)
                    {
                        Native.PostClick(hwnd, x, y, button, hold);
                    }
                    else
                    {
                        Native.ClickAt(x, y, button, hold);
                        if (hasGuard)
                        {
                            guardRef = new POINT { X = x, Y = y };
                            guardPrimed = true;
                        }
                    }
                    clickCount++;
                    if (limit > 0 && clickCount >= limit)
                    {
                        reason = "已达到限定次数";
                        break;
                    }
                    int delay;
                    if (cfg.RandomInterval)
                    {
                        int lo = Math.Min(cfg.RandMin, cfg.RandMax);
                        int hi = Math.Max(cfg.RandMin, cfg.RandMax);
                        delay = random.Next(lo, hi + 1);
                    }
                    else delay = Math.Max(1, cfg.Interval);
                    int slept = 0;
                    while (slept < delay && !clickStop)
                    {
                        int step = Math.Min(10, delay - slept);
                        Thread.Sleep(step);
                        slept += step;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "连点出错：" + ex.Message;
            }
            Dispatcher.BeginInvoke(new Action(delegate { AfterClickStopped(reason); }));
        }

        private void AfterClickStopped(string reason)
        {
            clickThread = null;
            startButton.IsEnabled = true;
            bool emergency = emergencyStopped;
            emergencyStopped = false;
            statusText.Text = (emergency ? "急停" : reason) + " · 共 " + clickCount + " 次";
            if (cfg.HideOnPlay) Show();
            if (cfg.Beep && cfg.BeepStopEnabled && !emergency) ThreadPool.QueueUserWorkItem(delegate { Common.PlayCue(cfg.BeepStopFile, 660); });
        }

        private void EmergencyStop()
        {
            bool clickWasRunning = clickThread != null;
            bool otherWasRunning = playing || recording;
            bool anyWasRunning = clickWasRunning || otherWasRunning;
            emergencyStopped = clickWasRunning;
            picking = false;
            StopPlay();
            StopRecord();
            StopClick(true);
            if (anyWasRunning)
            {
                if (!IsVisible || WindowState == WindowState.Minimized)
                {
                    Show();
                    WindowState = WindowState.Normal;
                }
                statusText.Text = clickWasRunning ? "急停 · 正在停止…" : "急停 · 已停止所有任务";
                if (cfg.Beep) ThreadPool.QueueUserWorkItem(delegate { Common.Beep(520); });
            }
            else
            {
                statusText.Text = "急停键已按下 · 当前没有任务";
            }
        }

        private void StartRecord()
        {
            if (recording) return;
            StopPlay();
            macroEvents.Clear();
            recordWatch = Stopwatch.StartNew();
            recordLast = 0;
            lastMoveRecorded = 0;
            recording = true;
            recordButton.Content = "录制中…";
            macroCurrent.Text = "当前宏：录制中（0 个事件）";
            statusText.Text = "正在录制全局鼠标和键盘";
        }

        private void StopRecord()
        {
            if (!recording) return;
            recording = false;
            recordWatch.Stop();
            recordButton.Content = "开始录制";
            macroCurrent.Text = "当前宏：已录制（" + macroEvents.Count + " 个事件）";
            statusText.Text = "录制结束 · 共 " + macroEvents.Count + " 个事件";
        }

        private void StartPlay()
        {
            if (playing) return;
            StopRecord();
            if (macroEvents.Count == 0)
            {
                MessageBox.Show("没有可回放的宏，请先录制或读取。", "宏回放", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Commit();
            playing = true;
            playStop = false;
            playButton.IsEnabled = false;
            statusText.Text = "回放中…";
            playThread = new Thread(PlayLoop);
            playThread.IsBackground = true;
            playThread.Start();
        }

        private void PlayLoop()
        {
            int executed = 0;
            try
            {
                for (int loop = 0; loop < cfg.MacroLoops && !playStop; loop++)
                {
                    foreach (MacroEvent e in macroEvents)
                    {
                        if (playStop) break;
                        int delay = (int)(e.Delay / Math.Max(0.1, cfg.MacroSpeed));
                        int slept = 0;
                        while (slept < delay && !playStop)
                        {
                            int step = Math.Min(10, delay - slept);
                            Thread.Sleep(step);
                            slept += step;
                        }
                        if (playStop) break;
                        Native.PlayEvent(e);
                        executed++;
                    }
                }
            }
            catch { }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                playing = false;
                playButton.IsEnabled = true;
                statusText.Text = "回放结束 · 共执行 " + executed + " 步";
            }));
        }

        private void StopPlay()
        {
            playStop = true;
        }

        private void RefreshMacros()
        {
            macroList.Items.Clear();
            try
            {
                foreach (string file in Directory.GetFiles(Common.MacroDir, "*.json"))
                    macroList.Items.Add(Path.GetFileNameWithoutExtension(file));
            }
            catch { }
        }

        private void SaveMacro()
        {
            if (macroEvents.Count == 0)
            {
                MessageBox.Show("没有可保存的录制内容。", "宏", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string name = Microsoft.VisualBasic.Interaction.InputBox("宏名称：", "保存宏", "我的宏");
            if (string.IsNullOrWhiteSpace(name)) return;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            try
            {
                MacroFile data = new MacroFile { Name = name, Events = macroEvents };
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                File.WriteAllText(Path.Combine(Common.MacroDir, name + ".json"), js.Serialize(data), Encoding.UTF8);
                RefreshMacros();
                statusText.Text = "已保存宏：" + name;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadSelectedMacro()
        {
            string name = macroList.SelectedItem as string;
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                string path = Path.Combine(Common.MacroDir, name + ".json");
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                MacroFile data = js.Deserialize<MacroFile>(File.ReadAllText(path, Encoding.UTF8));
                if (data != null && data.Events != null)
                {
                    macroEvents = data.Events;
                    macroCurrent.Text = "当前宏：" + name + "（" + macroEvents.Count + " 个事件）";
                    statusText.Text = "已加载宏：" + name;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "读取宏失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteMacro()
        {
            string name = macroList.SelectedItem as string;
            if (string.IsNullOrEmpty(name)) return;
            if (MessageBox.Show("确定删除宏「" + name + "」？", "删除宏", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { File.Delete(Path.Combine(Common.MacroDir, name + ".json")); } catch { }
            RefreshMacros();
        }

        private void RefreshToolPaths()
        {
            string geek = Common.FindTool(cfg, true);
            string seven = Common.FindTool(cfg, false);
            if (geek != null) cfg.GeekPath = geek;
            if (seven != null) cfg.SevenZipPath = seven;
            geekPathText.Text = ToolLabel(cfg.GeekPath, "Geek");
            sevenPathText.Text = ToolLabel(cfg.SevenZipPath, "7-Zip");
        }

        private string ToolLabel(string path, string name)
        {
            if (string.IsNullOrEmpty(path)) return "未找到，点「选择路径」手动指定";
            string bundled = Path.Combine(Common.BaseDir, "tools") + Path.DirectorySeparatorChar;
            if (path.StartsWith(bundled, StringComparison.OrdinalIgnoreCase))
                return "内置 " + name + "（随猫窝一起安装）";
            return path;
        }

        private void OpenTool(bool geek)
        {
            string path = geek ? cfg.GeekPath : cfg.SevenZipPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                PickTool(geek);
                path = geek ? cfg.GeekPath : cfg.SevenZipPath;
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    WorkingDirectory = Path.GetDirectoryName(path),
                    UseShellExecute = true
                });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "启动失败"); }
        }

        private void PickTool(bool geek)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = geek ? "选择 Geek Uninstaller" : "选择 7-Zip (7zFM.exe)",
                Filter = "程序|*.exe|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            if (geek)
            {
                cfg.GeekPath = dialog.FileName;
                cfg.UseExternalGeek = true;
            }
            else
            {
                cfg.SevenZipPath = dialog.FileName;
                cfg.UseExternalSeven = true;
            }
            Common.Save(cfg);
            RefreshToolPaths();
        }

        // ── 音频解密（猫窝原生界面，解密交给 tools\musicdec\music_unlock.py）──
        private string DecryptRoot()
        {
            if (!string.IsNullOrEmpty(cfg.DecryptDir) &&
                File.Exists(Path.Combine(cfg.DecryptDir, "music_unlock.py")))
                return cfg.DecryptDir;
            return Path.Combine(Common.BaseDir, "tools", "musicdec");
        }

        private void OpenDecryptGui()
        {
            if (decryptWindow != null)
            {
                try
                {
                    if (decryptWindow.IsLoaded)
                    {
                        if (decryptWindow.WindowState == WindowState.Minimized)
                            decryptWindow.WindowState = WindowState.Normal;
                        decryptWindow.Activate();
                        return;
                    }
                }
                catch { }
                decryptWindow = null;
            }

            string root = DecryptRoot();
            if (!File.Exists(Path.Combine(root, "music_unlock.py")))
            {
                MessageBox.Show("没找到内置的「音乐解密工具」，请重新安装猫窝，或指定工具所在文件夹。", "解密组件缺失");
                using (Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog())
                {
                    dialog.Description = "选择「音乐解密工具」文件夹（内有 music_unlock.py）";
                    if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                    if (!File.Exists(Path.Combine(dialog.SelectedPath, "music_unlock.py")))
                    {
                        MessageBox.Show("这个文件夹里没有 music_unlock.py。", "目录不对");
                        return;
                    }
                    cfg.DecryptDir = dialog.SelectedPath;
                    Common.Save(cfg);
                    root = dialog.SelectedPath;
                }
            }

            string pythonDir = DecryptWindow.FindPythonDir(root);
            if (pythonDir == null)
            {
                // 手动指定的目录只放了脚本、没有运行时：回退到内置目录，别让入口直接卡死
                string builtin = Path.Combine(Common.BaseDir, "tools", "musicdec");
                string builtinDir = DecryptWindow.FindPythonDir(builtin);
                if (File.Exists(Path.Combine(builtin, "music_unlock.py")) && builtinDir != null &&
                    !string.Equals(Path.GetFullPath(builtin), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
                {
                    root = builtin;
                    cfg.DecryptDir = "";
                    Common.Save(cfg);
                }
                else
                {
                    MessageBox.Show("解密工具缺少 Python 运行时（runtime 文件夹），请重新安装猫窝。", "运行时不完整");
                    return;
                }
            }

            decryptWindow = new DecryptWindow(root, cfg);
            decryptWindow.Owner = this;
            decryptWindow.Closed += delegate { decryptWindow = null; };
            decryptWindow.Show();
            if (statusText != null) statusText.Text = "已打开音频解密界面";
        }

        private void OpenDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        private void ShowInAppUninstall()
        {
            StopClick(true);
            StopPlay();
            StopRecord();
            UninstallWindow window = new UninstallWindow();
            window.Owner = this;
            window.ShowDialog();
            if (window.Confirmed) ExitApplication();
        }

        private void ManageGallerySources()
        {
            GallerySourceDialog dialog = new GallerySourceDialog(cfg);
            dialog.Owner = this;
            dialog.ShowDialog();
            if (!dialog.Changed) return;
            cfg.GalleryCustomSources = dialog.Sources;
            if (!string.IsNullOrWhiteSpace(dialog.SelectedSourceName)) cfg.GallerySource = dialog.SelectedSourceName;
            if (!GallerySourceCatalog.NameExists(cfg, cfg.GallerySource)) cfg.GallerySource = GallerySourceCatalog.DefaultName;
            Common.Save(cfg);
            RefreshGallerySourceCombo();
            gallerySuccessCount = 0;
            ShowRandomGalleryImage(true);
            if (statusText != null) statusText.Text = "图源已更新";
        }

        private void RefreshGallerySourceCombo()
        {
            if (cbGallerySource == null) return;
            refreshingGallerySources = true;
            try
            {
                GallerySourceDefinition selected = GallerySourceCatalog.Find(cfg, cfg.GallerySource);
                string selectedName = selected == null ? GallerySourceCatalog.DefaultName : selected.Name;
                cfg.GallerySource = selectedName;
                cbGallerySource.Items.Clear();
                foreach (string name in GallerySourceCatalog.Names(cfg)) cbGallerySource.Items.Add(name);
                cbGallerySource.SelectedItem = selectedName;
            }
            finally
            {
                refreshingGallerySources = false;
            }
        }

        private void ShowRandomGalleryImage()
        {
            ShowRandomGalleryImage(false);
        }

        private void ShowRandomGalleryImage(bool force)
        {
            if (galleryLoading && !force) return;
            GallerySourceDefinition selected = GallerySourceCatalog.Find(cfg, cfg.GallerySource);
            if (selected == null) return;
            if (cfg.GallerySource != selected.Name) cfg.GallerySource = selected.Name;
            galleryLoading = true;
            int requestId = ++galleryRequestId;
            string sourceName = selected.Name;
            string sourceUrl = selected.Url;
            string referer = selected.Referer;
            int timeout = selected.Timeout;
            int mode = selected.Mode;

            galleryChangeButton.Content = "加载中…";
            galleryChangeButton.IsEnabled = false;
            galleryLoadingText.Text = timeout >= 35000
                ? "正在获取 " + sourceName + "…\n该图源可能较慢，请稍候"
                : "正在获取 " + sourceName + "…";
            galleryLoadingText.Visibility = Visibility.Visible;
            galleryImage.Opacity = galleryImage.Source == null ? 0 : 0.25;
            galleryCounterText.Text = "正在向 " + sourceName + " 请求图片";

            ThreadPool.QueueUserWorkItem(delegate
            {
                BitmapSource bitmap = null;
                byte[] imageData = null;
                string error = null;
                try
                {
                    string imageUrl = mode == GallerySourceCatalog.ModePixivThumb
                        ? FetchPixivThumbUrl(sourceUrl, referer, timeout)
                        : sourceUrl;
                    imageData = DownloadGalleryImage(imageUrl, referer, timeout);
                    bitmap = CreateGalleryBitmap(imageData);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (requestId != galleryRequestId) return;
                    galleryLoading = false;
                    galleryChangeButton.Content = "换一张";
                    galleryChangeButton.IsEnabled = true;
                    if (error != null || bitmap == null)
                    {
                        galleryLoadingText.Text = "加载失败\n点「换一张」重试";
                        galleryLoadingText.Visibility = Visibility.Visible;
                        galleryImage.Opacity = galleryImage.Source == null ? 0 : 0.45;
                        galleryCounterText.Text = sourceName + " · 暂时不可用";
                        if (statusText != null) statusText.Text = "图片加载失败，点「换一张」重试";
                        return;
                    }

                    gallerySuccessCount++;
                    galleryCurrentSourceName = sourceName;
                    galleryImageBytes = imageData;
                    galleryImageExtension = GalleryImageExtension(imageData);
                    galleryBackdropImage.Source = bitmap;
                    galleryImage.Source = bitmap;
                    galleryImage.Opacity = 1;
                    galleryLoadingText.Visibility = Visibility.Collapsed;
                    galleryCounterText.Text = "第 " + gallerySuccessCount + " 张 · " + sourceName;
                    if (statusText != null) statusText.Text = "已换一张二次元美图";
                }));
            });
        }

        private void ShowFullscreenGallery()
        {
            BitmapSource bitmap = galleryImage == null ? null : galleryImage.Source as BitmapSource;
            if (bitmap == null) return;
            GalleryFullscreenWindow viewer = new GalleryFullscreenWindow(bitmap, galleryCurrentSourceName);
            viewer.Owner = this;
            viewer.ShowDialog();
        }

        private void SaveCurrentGalleryImage()
        {
            if (galleryImage == null || galleryImage.Source == null)
            {
                if (statusText != null) statusText.Text = "还没有可保存的图片";
                return;
            }
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "猫窝图片");
                Directory.CreateDirectory(dir);
                string ext = string.IsNullOrWhiteSpace(galleryImageExtension) ? ".png" : galleryImageExtension;
                string baseName = "猫窝图片_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string path = Path.Combine(dir, baseName + ext);
                int suffix = 2;
                while (File.Exists(path))
                {
                    path = Path.Combine(dir, baseName + "_" + suffix + ext);
                    suffix++;
                }

                if (galleryImageBytes != null && galleryImageBytes.Length > 0)
                {
                    File.WriteAllBytes(path, galleryImageBytes);
                }
                else
                {
                    BitmapSource bitmap = galleryImage.Source as BitmapSource;
                    if (bitmap == null) throw new InvalidOperationException("当前图片不可保存");
                    using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write))
                    {
                        PngBitmapEncoder encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        encoder.Save(stream);
                    }
                }
                if (statusText != null) statusText.Text = "图片已保存：" + path;
            }
            catch (Exception ex)
            {
                if (statusText != null) statusText.Text = "保存失败：" + ex.Message;
            }
        }

        private static string GalleryImageExtension(byte[] data)
        {
            if (data == null || data.Length < 4) return ".png";
            if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return ".png";
            if (data[0] == 0xFF && data[1] == 0xD8) return ".jpg";
            if (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46) return ".gif";
            if (data[0] == 0x42 && data[1] == 0x4D) return ".bmp";
            return ".png";
        }

        private static string FetchPixivThumbUrl(string apiUrl, string referer, int timeout)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(apiUrl);
            request.Method = "GET";
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/124.0 Safari/537.36 CatNest/1.0";
            request.Accept = "application/json";
            request.Referer = referer;
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                PixivThumbEnvelope envelope = serializer.Deserialize<PixivThumbEnvelope>(reader.ReadToEnd());
                string thumb;
                if (envelope == null || envelope.code != 0 || envelope.res == null ||
                    envelope.res.thumb == null ||
                    !envelope.res.thumb.TryGetValue("480", out thumb) ||
                    string.IsNullOrWhiteSpace(thumb))
                    throw new InvalidOperationException("P站速览没有返回图片");
                return thumb;
            }
        }

        private static byte[] DownloadGalleryImage(string url, string referer, int timeout)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/124.0 Safari/537.36 CatNest/1.0";
            request.Accept = "image/jpeg,image/png";
            if (!string.IsNullOrWhiteSpace(referer)) request.Referer = referer;
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            {
                using (Stream input = response.GetResponseStream())
                using (MemoryStream output = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int read;
                    long total = 0;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > 20L * 1024 * 1024) throw new InvalidOperationException("图片文件过大");
                        output.Write(buffer, 0, read);
                    }
                    return output.ToArray();
                }
            }
        }

        private static BitmapSource CreateGalleryBitmap(byte[] data)
        {
            using (MemoryStream stream = new MemoryStream(data))
            {
                BitmapImage bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        private void FullScreenshot()
        {
            try
            {
                string file = Screenshot.CaptureFull(this);
                if (file != null) statusText.Text = "截图已保存：" + file;
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "截图失败"); }
        }

        private void RegionScreenshot()
        {
            try
            {
                string file = Screenshot.CaptureRegion(this);
                if (file != null) statusText.Text = "截图已保存：" + file;
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "截图失败"); }
        }

        private string CurrentWallpaper()
        {
            if (!string.IsNullOrEmpty(cfg.Wallpaper) && File.Exists(cfg.Wallpaper)) return cfg.Wallpaper;
            return Path.Combine(Common.AssetsDir, "default_wallpaper.png");
        }

        private void RefreshBackground()
        {
            string path = CurrentWallpaper();
            string key = path + "|" + cfg.Bright;
            try
            {
                if (wallpaperSource == null || wallpaperCacheKey != key)
                {
                    try
                    {
                        wallpaperSource = LoadAdjustedBitmap(path, cfg.Bright / 100.0f);
                    }
                    catch
                    {
                        path = Path.Combine(Common.AssetsDir, "default_wallpaper.png");
                        wallpaperSource = LoadAdjustedBitmap(path, cfg.Bright / 100.0f);
                    }
                    wallpaperCacheKey = key;
                }
                baseImage.Source = wallpaperSource;
                heroImage.Source = wallpaperSource;
                heroImage.Effect = cfg.Blur > 0 ? new System.Windows.Media.Effects.BlurEffect { Radius = cfg.Blur } : null;
                veil.Opacity = Math.Max(0, Math.Min(0.8, cfg.Trans / 100.0));
                ApplyAccent(ComputeAccent(path));
            }
            catch { }
        }

        private BitmapSource LoadAdjustedBitmap(string path, float brightness)
        {
            using (Drawing.Bitmap src = ImagingUtil.LoadDrawingBitmap(path))
            {
                int width = src.Width;
                int height = src.Height;
                if (width > 1800)
                {
                    height = (int)(height * 1800.0 / width);
                    width = 1800;
                }
                using (Drawing.Bitmap dest = new Drawing.Bitmap(width, height))
                {
                    using (Drawing.Graphics g = Drawing.Graphics.FromImage(dest))
                    {
                        float b = Math.Max(0.05f, Math.Min(1.0f, brightness));
                        Drawing.Imaging.ColorMatrix matrix = new Drawing.Imaging.ColorMatrix();
                        matrix.Matrix00 = b;
                        matrix.Matrix11 = b;
                        matrix.Matrix22 = b;
                        Drawing.Imaging.ImageAttributes attrs = new Drawing.Imaging.ImageAttributes();
                        attrs.SetColorMatrix(matrix);
                        g.DrawImage(src, new Drawing.Rectangle(0, 0, width, height), 0, 0, src.Width, src.Height,
                            Drawing.GraphicsUnit.Pixel, attrs);
                    }
                    IntPtr hbitmap = dest.GetHbitmap(Drawing.Color.FromArgb(0));
                    try
                    {
                        BitmapSource result = Imaging.CreateBitmapSourceFromHBitmap(hbitmap, IntPtr.Zero,
                            Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        result.Freeze();
                        return result;
                    }
                    finally { DeleteObject(hbitmap); }
                }
            }
        }

        private Color ComputeAccent(string path)
        {
            try
            {
                using (Drawing.Bitmap src = ImagingUtil.LoadDrawingBitmap(path))
                using (Drawing.Bitmap tiny = new Drawing.Bitmap(1, 1))
                {
                    using (Drawing.Graphics g = Drawing.Graphics.FromImage(tiny))
                        g.DrawImage(src, 0, 0, 1, 1);
                    Drawing.Color c = tiny.GetPixel(0, 0);
                    float hue = c.GetHue() / 360.0f;
                    float sat = Math.Max(0.42f, Math.Min(0.72f, c.GetSaturation()));
                    float light = 0.43f;
                    return HslColor(hue, sat, light);
                }
            }
            catch { return (Color)ColorConverter.ConvertFromString("#d1447a"); }
        }

        private static Color HslColor(float h, float s, float l)
        {
            float q = l < 0.5f ? l * (1 + s) : l + s - l * s;
            float p = 2 * l - q;
            Func<float, float> channel = delegate(float t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0f / 6) return p + (q - p) * 6 * t;
                if (t < 0.5f) return q;
                if (t < 2.0f / 3) return p + (q - p) * (2.0f / 3 - t) * 6;
                return p;
            };
            return Color.FromRgb((byte)(channel(h + 1.0f / 3) * 255), (byte)(channel(h) * 255), (byte)(channel(h - 1.0f / 3) * 255));
        }

        private void ApplyAccent(Color color)
        {
            accent = color;
            foreach (Button b in primaryButtons) b.Background = new SolidColorBrush(color);
            foreach (Button b in ghostButtons) b.Foreground = new SolidColorBrush(color);
            if (accentSwatch != null) accentSwatch.Fill = new SolidColorBrush(color);
            if (accentText != null) accentText.Text = "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
            RefreshTabs();
        }

        private void UpdateGlass()
        {
            double opacity = 0.35 + 0.55 * Math.Max(0, Math.Min(100, cfg.Glass)) / 100.0;
            foreach (Border card in cards)
            {
                SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(255, 250, 253));
                brush.Opacity = opacity;
                card.Background = brush;
            }
        }

        private void LookChanged(bool reloadImage)
        {
            cfg.Trans = (int)slTrans.Value;
            cfg.Bright = (int)slBright.Value;
            cfg.Blur = (int)slBlur.Value;
            cfg.Glass = (int)slGlass.Value;
            Common.Save(cfg);
            veil.Opacity = Math.Max(0, Math.Min(0.8, cfg.Trans / 100.0));
            heroImage.Effect = cfg.Blur > 0 ? new System.Windows.Media.Effects.BlurEffect { Radius = cfg.Blur } : null;
            UpdateGlass();
            if (reloadImage) RefreshBackground();
        }

        private void ResetLook()
        {
            slTrans.Value = 30;
            slBright.Value = 78;
            slBlur.Value = 0;
            slGlass.Value = 55;
            LookChanged(true);
        }

        private void ChooseWallpaper()
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "选择壁纸",
                Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                string dest = Path.Combine(Common.DataDir, "wallpaper.png");
                using (Drawing.Bitmap im = ImagingUtil.LoadDrawingBitmap(dialog.FileName))
                    im.Save(dest, Drawing.Imaging.ImageFormat.Png);
                cfg.Wallpaper = dest;
                wallpaperCacheKey = null;
                wallpaperText.Text = WallpaperText();
                Common.Save(cfg);
                RefreshBackground();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "壁纸无法读取"); }
        }

        private void ResetWallpaper()
        {
            cfg.Wallpaper = "";
            wallpaperCacheKey = null;
            wallpaperText.Text = WallpaperText();
            Common.Save(cfg);
            RefreshBackground();
        }

        private void SetDesktop()
        {
            if (string.IsNullOrEmpty(cfg.Wallpaper) || !File.Exists(cfg.Wallpaper))
            {
                MessageBox.Show("请先在左侧选择一张图片。", "桌面壁纸", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            bool ok = Common.SetDesktopWallpaper(cfg.Wallpaper);
            statusText.Text = ok ? "已设置为桌面壁纸" : "桌面壁纸设置失败";
        }

        private void MakeShortcut(bool desktop)
        {
            string lnk = desktop ? Path.Combine(Common.DesktopDir(), "猫窝.lnk") :
                Path.Combine(Common.ProgramsDir(), "猫窝", "猫窝.lnk");
            bool ok = Common.CreateShortcut(lnk, Common.ExePath(), "", Common.BaseDir, Common.CurrentIcon(cfg), "猫窝 工具箱");
            statusText.Text = ok ? (desktop ? "已创建桌面快捷方式" : "已创建开始菜单项") : "快捷方式创建失败";
        }

        private void ApplyIconEverywhere(string path, bool custom)
        {
            List<string> applied = new List<string>();
            try
            {
                Icon = BitmapFrame.Create(new Uri(path, UriKind.Absolute));
                applied.Add("窗口");
            }
            catch { }
            try
            {
                if (tray != null)
                {
                    tray.Icon = new Drawing.Icon(path);
                    applied.Add("托盘");
                }
            }
            catch { }
            string[] links = {
                Path.Combine(Common.DesktopDir(), "猫窝.lnk"),
                Path.Combine(Common.ProgramsDir(), "猫窝", "猫窝.lnk")
            };
            foreach (string lnk in links)
            {
                if (File.Exists(lnk))
                {
                    if (Common.CreateShortcut(lnk, Common.ExePath(), "", Common.BaseDir, path, "猫窝 工具箱") && !applied.Contains("快捷方式"))
                        applied.Add("快捷方式");
                }
            }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Common.UninstallKey, true))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayIcon", custom ? path : Common.ExePath());
                        applied.Add("应用列表");
                    }
                }
            }
            catch { }
            statusText.Text = (custom ? "图标已应用到：" : "已恢复默认猫爪图标：") + string.Join("/", applied.ToArray());
        }

        private void ChooseIcon()
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "选择图标图片",
                Filter = "图片或图标|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.ico|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                Common.MakeIcon(dialog.FileName, Common.CustomIcon);
                cfg.CustomIcon = true;
                Common.Save(cfg);
                ApplyIconEverywhere(Common.CustomIcon, true);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "图标转换失败"); }
        }

        private void ResetIcon()
        {
            cfg.CustomIcon = false;
            Common.Save(cfg);
            try { if (File.Exists(Common.CustomIcon)) File.Delete(Common.CustomIcon); } catch { }
            ApplyIconEverywhere(Common.DefaultIcon, false);
        }

        private void EnsureTray()
        {
            if (tray != null) return;
            tray = new Forms.NotifyIcon
            {
                Text = "猫窝 · 工具箱（左键打开，右键退出）",
                Icon = new Drawing.Icon(Common.CurrentIcon(cfg)),
                Visible = true
            };
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示主界面", null, delegate { ShowFromTray(); });
            menu.Items.Add("退出猫窝", null, delegate { ExitApplication(); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) ShowFromTray();
            };
        }

        private void ShowFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        private void OnClosingWindow(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (quitting) return;
            e.Cancel = true;
            if (capturingHotkey || capturingStopHotkey) CancelHotkeyCapture();
            Commit();
            try
            {
                EnsureTray();
                Hide();
            }
            catch
            {
                ExitApplication();
            }
        }

        private void ExitApplication()
        {
            if (quitting) return;
            quitting = true;
            clickStop = true;
            playStop = true;
            recording = false;
            try { if (hook != null) hook.Dispose(); } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HotkeyId); } catch { }
            try { UnregisterHotKey(new WindowInteropHelper(this).Handle, StopHotkeyId); } catch { }
            Application.Current.Shutdown();
        }
    }
}
