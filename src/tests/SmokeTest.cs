using System;
using System.IO;
using System.Windows.Forms;
using CatNest;

public class ClickForm : Form
{
    public int Downs;
    public int Ups;
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0201) Downs++;
        if (m.Msg == 0x0202) Ups++;
        base.WndProc(ref m);
    }
}

public static class SmokeTest
{
    [STAThread]
    public static int Main(string[] args)
    {
        string temp = Path.Combine(Path.GetTempPath(), "CatNestSmoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string icon = Path.Combine(temp, "test.ico");
            Common.MakeIcon(args[0], icon);
            byte[] head = File.ReadAllBytes(icon);
            if (head.Length < 6 || head[0] != 0 || head[1] != 0 || head[2] != 1 || head[3] != 0)
                throw new Exception("ICO header invalid");
            string lnk = Path.Combine(temp, "test.lnk");
            if (!Common.CreateShortcut(lnk, args[1], "", temp, icon, "smoke"))
                throw new Exception("Shortcut creation failed");

            ClickForm form = new ClickForm();
            form.Width = 320;
            form.Height = 200;
            form.Show();
            Application.DoEvents();
            Native.PostClick(form.Handle, 40, 40, "left", 0);
            for (int i = 0; i < 30; i++)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(20);
            }
            if (form.Downs < 1 || form.Ups < 1)
                throw new Exception("PostClick was not received");
            Console.WriteLine("ICO=OK; SHORTCUT=OK; POSTCLICK=OK (" + form.Downs + "/" + form.Ups + ")");
            form.Close();
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            return 1;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }
}
