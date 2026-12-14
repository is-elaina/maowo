using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using CatNest;
using Microsoft.Win32;

public static class IntegrationSmoke
{
    public static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "CatNestUninstallSmoke_" + Guid.NewGuid().ToString("N"));
        string menuRoot = @"Software\CatNestSmoke\Classes";
        try
        {
            ShellMenu.RegisterAt(menuRoot, @"C:\Tools\7zFM.exe");
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(menuRoot + @"\*\shell\CatNest.7Zip\command"))
            {
                if (key == null || !Convert.ToString(key.GetValue("")).Contains("7zFM.exe"))
                    throw new Exception("7-Zip menu registration failed");
            }
            ShellMenu.UnregisterAt(menuRoot);
            if (Registry.CurrentUser.OpenSubKey(menuRoot + @"\*\shell\CatNest.7Zip") != null)
                throw new Exception("7-Zip menu cleanup failed");

            Directory.CreateDirectory(root);
            string dummy = Path.Combine(root, "DummyApp.exe");
            File.Copy(args[0], dummy);
            File.WriteAllText(Path.Combine(root, "keep.txt"), "smoke");
            Process p = Process.Start(dummy);
            Thread.Sleep(400);
            Common.UninstallCleanup(root, false);
            for (int i = 0; i < 200 && Directory.Exists(root); i++) Thread.Sleep(100);
            if (Directory.Exists(root)) throw new Exception("Uninstall directory cleanup timed out");
            if (!p.HasExited) throw new Exception("Uninstall did not close the occupying process");
            Console.WriteLine("SHELL_MENU_REGISTER/CLEANUP=OK; PROCESS_CLOSE=OK; DIRECTORY_DELETE=OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            return 1;
        }
        finally
        {
            ShellMenu.UnregisterAt(menuRoot);
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\CatNestSmoke", false); } catch { }
        }
    }
}
