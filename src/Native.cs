using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CatNest
{
    public class MacroEvent
    {
        public string Type { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Key { get; set; }
        public int Data { get; set; }
        public int Delay { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    public static class Native
    {
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        public const uint MOUSEEVENTF_XDOWN = 0x0080;
        public const uint MOUSEEVENTF_XUP = 0x0100;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")]
        public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")]
        public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
        private static extern int mciSendString(string command, IntPtr returnString, int returnLength, IntPtr hwndCallback);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
        private static extern int mciSendString(string command, StringBuilder returnString, int returnLength, IntPtr hwndCallback);
        [DllImport("user32.dll")]
        public static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool SystemParametersInfo(uint action, uint param, string value, uint winini);

        public static string WindowTitle(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static bool PlayWav(string file)
        {
            const uint SND_ASYNC = 0x0001;
            const uint SND_NODEFAULT = 0x0002;
            const uint SND_FILENAME = 0x00020000;
            try { return PlaySound(file, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT); }
            catch { return false; }
        }

        private static readonly object MciLock = new object();
        private static string currentMciAlias;

        public static bool PlayMci(string file)
        {
            if (string.IsNullOrEmpty(file)) return false;
            string alias = "cn" + Guid.NewGuid().ToString("N").Substring(0, 8);
            lock (MciLock)
            {
                if (!string.IsNullOrEmpty(currentMciAlias))
                {
                    MciCommand("close " + currentMciAlias);
                    currentMciAlias = null;
                }
                int error = MciCommand("open \"" + file + "\" type mpegvideo alias " + alias);
                if (error != 0) return false;
                error = MciCommand("play " + alias);
                if (error != 0)
                {
                    MciCommand("close " + alias);
                    return false;
                }
                currentMciAlias = alias;
                long length = 0;
                long.TryParse(MciQuery("status " + alias + " length"), out length);
                int closeAfter = 30000;
                if (length > 0) closeAfter = (int)Math.Min(length + 800, 300000);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(closeAfter);
                    lock (MciLock)
                    {
                        if (currentMciAlias == alias)
                        {
                            MciCommand("close " + alias);
                            currentMciAlias = null;
                        }
                    }
                });
                return true;
            }
        }

        private static int MciCommand(string command)
        {
            try { return mciSendString(command, IntPtr.Zero, 0, IntPtr.Zero); }
            catch { return -1; }
        }

        private static string MciQuery(string command)
        {
            try
            {
                StringBuilder sb = new StringBuilder(64);
                int result = mciSendString(command, sb, sb.Capacity, IntPtr.Zero);
                return result == 0 ? sb.ToString().Trim() : "";
            }
            catch { return ""; }
        }

        public static POINT Cursor()
        {
            POINT p;
            GetCursorPos(out p);
            return p;
        }

        public static void ClickFlags(string button, bool down)
        {
            if (button == "right")
                mouse_event(down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
            else if (button == "middle")
                mouse_event(down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
            else if (button == "x1")
                mouse_event(down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, 0, 0, 1, UIntPtr.Zero);
            else if (button == "x2")
                mouse_event(down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, 0, 0, 2, UIntPtr.Zero);
            else
                mouse_event(down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        public static void ClickAt(int x, int y, string button, int holdMs)
        {
            SetCursorPos(x, y);
            ClickFlags(button, true);
            if (holdMs > 0)
                System.Threading.Thread.Sleep(holdMs);
            ClickFlags(button, false);
        }

        public static void PostClick(IntPtr hwnd, int screenX, int screenY, string button, int holdMs)
        {
            POINT p = new POINT();
            p.X = screenX;
            p.Y = screenY;
            ScreenToClient(hwnd, ref p);
            int lp = (p.Y << 16) | (p.X & 0xFFFF);
            uint down = 0x0201, up = 0x0202;
            IntPtr wp = new IntPtr(1);
            if (button == "right") { down = 0x0204; up = 0x0205; wp = new IntPtr(2); }
            else if (button == "middle") { down = 0x0207; up = 0x0208; wp = new IntPtr(0x10); }
            else if (button == "x1" || button == "x2")
            {
                down = 0x020B; up = 0x020C;
                wp = new IntPtr((button == "x1" ? 1 : 2) << 16);
            }
            PostMessage(hwnd, down, wp, new IntPtr(lp));
            if (holdMs > 0)
                System.Threading.Thread.Sleep(holdMs);
            PostMessage(hwnd, up, IntPtr.Zero, new IntPtr(lp));
        }

        public static void PlayEvent(MacroEvent e)
        {
            if (e.Type == "move")
            {
                SetCursorPos(e.X, e.Y);
                return;
            }
            if (e.Type == "wheel")
            {
                SetCursorPos(e.X, e.Y);
                mouse_event(MOUSEEVENTF_WHEEL, 0, 0, (uint)e.Data, UIntPtr.Zero);
                return;
            }
            if (e.Type == "key_down") { keybd_event((byte)e.Key, 0, 0, UIntPtr.Zero); return; }
            if (e.Type == "key_up") { keybd_event((byte)e.Key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero); return; }
            string button = "left";
            bool down = e.Type.EndsWith("down");
            if (e.Type.StartsWith("r_")) button = "right";
            else if (e.Type.StartsWith("m_")) button = "middle";
            else if (e.Type.StartsWith("x1")) button = "x1";
            else if (e.Type.StartsWith("x2")) button = "x2";
            SetCursorPos(e.X, e.Y);
            ClickFlags(button, down);
        }
    }

    public class GlobalHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private IntPtr _kbd;
        private IntPtr _mouse;
        private HookProc _kbdProc;
        private HookProc _mouseProc;
        public event Action<MacroEvent> Captured;

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        public GlobalHook()
        {
            _kbdProc = Keyboard;
            _mouseProc = Mouse;
            IntPtr module = GetModuleHandle(null);
            _kbd = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, module, 0);
            _mouse = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
        }

        private void Emit(MacroEvent e)
        {
            Action<MacroEvent> h = Captured;
            if (h != null) h(e);
        }

        private IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == 0x100 || msg == 0x101 || msg == 0x104 || msg == 0x105)
                {
                    KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    Emit(new MacroEvent { Type = (msg == 0x100 || msg == 0x104) ? "key_down" : "key_up", Key = (int)k.vkCode });
                }
            }
            return CallNextHookEx(_kbd, code, wParam, lParam);
        }

        private IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = wParam.ToInt32();
                MSLLHOOKSTRUCT m = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                string type = null;
                int data = 0;
                if (msg == 0x0200) type = "move";
                else if (msg == 0x0201) type = "l_down";
                else if (msg == 0x0202) type = "l_up";
                else if (msg == 0x0204) type = "r_down";
                else if (msg == 0x0205) type = "r_up";
                else if (msg == 0x0207) type = "m_down";
                else if (msg == 0x0208) type = "m_up";
                else if (msg == 0x020A) { type = "wheel"; data = (short)((m.mouseData >> 16) & 0xFFFF); }
                else if (msg == 0x020B || msg == 0x020C)
                {
                    int x = (int)((m.mouseData >> 16) & 0xFFFF);
                    type = (x == 1 ? "x1" : "x2") + (msg == 0x020B ? "_down" : "_up");
                }
                if (type != null)
                    Emit(new MacroEvent { Type = type, X = m.pt.X, Y = m.pt.Y, Data = data });
            }
            return CallNextHookEx(_mouse, code, wParam, lParam);
        }

        public void Dispose()
        {
            if (_kbd != IntPtr.Zero) UnhookWindowsHookEx(_kbd);
            if (_mouse != IntPtr.Zero) UnhookWindowsHookEx(_mouse);
            _kbd = IntPtr.Zero;
            _mouse = IntPtr.Zero;
        }
    }
}
