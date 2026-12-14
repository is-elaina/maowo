using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace CatNest
{
    public static class Program
    {
        private const string SingleInstanceMutexName = @"Local\CatNestToolbox_1_0";
        private const int ShowWindowMessage = 0x8000 + 1;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private static void ActivateExistingInstance()
        {
            for (int attempt = 0; attempt < 25; attempt++)
            {
                IntPtr hwnd = FindWindow(null, "猫窝 · 工具箱");
                if (hwnd != IntPtr.Zero)
                {
                    PostMessage(hwnd, (uint)ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Thread.Sleep(100);
            }
        }

        private static void LogError(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Common.EnsureData();
                System.IO.File.AppendAllText(System.IO.Path.Combine(Common.DataDir, "error.log"),
                    DateTime.Now.ToString("s") + Environment.NewLine + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            Common.EnsureData();
            bool uninstall = string.Equals(System.IO.Path.GetFileName(Common.ExePath()), "uninstall.exe", StringComparison.OrdinalIgnoreCase);
            bool silent = false;
            foreach (string a in args)
            {
                if (a == "--uninstall") uninstall = true;
                if (a == "--silent") silent = true;
            }
            if (uninstall && silent)
            {
                Common.UninstallCleanup(Common.BaseDir);
                return;
            }
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                LogError(e.Exception);
                e.Handled = true;
                MessageBox.Show("运行异常已记录到 data\\error.log。\n" + e.Exception.Message, "猫窝", MessageBoxButton.OK, MessageBoxImage.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                LogError(e.ExceptionObject as Exception);
            };
            if (uninstall)
            {
                app.Run(new UninstallWindow());
                return;
            }
            bool createdNew;
            Mutex singleInstance = new Mutex(true, SingleInstanceMutexName, out createdNew);
            if (!createdNew)
            {
                ActivateExistingInstance();
                try { singleInstance.Dispose(); } catch { }
                return;
            }
            try
            {
                app.Run(new MainWindow());
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "猫窝启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                try { singleInstance.ReleaseMutex(); } catch { }
                try { singleInstance.Dispose(); } catch { }
            }
        }
    }
}
