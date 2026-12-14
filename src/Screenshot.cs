using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CatNest
{
    public static class Screenshot
    {
        private static string Save(Drawing.Bitmap bitmap)
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "猫窝截图");
            Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            bitmap.Save(file, Drawing.Imaging.ImageFormat.Png);
            return file;
        }

        public static string CaptureFull(Window owner)
        {
            owner.Hide();
            Thread.Sleep(250);
            try
            {
                Drawing.Rectangle area = Forms.SystemInformation.VirtualScreen;
                using (Drawing.Bitmap bitmap = new Drawing.Bitmap(area.Width, area.Height))
                {
                    using (Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap))
                        g.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size);
                    return Save(bitmap);
                }
            }
            finally { owner.Show(); }
        }

        public static string CaptureRegion(Window owner)
        {
            owner.Hide();
            Thread.Sleep(250);
            try
            {
                Overlay overlay = new Overlay();
                bool? ok = overlay.ShowDialog();
                if (ok != true || overlay.Result.Width < 4 || overlay.Result.Height < 4) return null;
                Thread.Sleep(150);
                Drawing.Rectangle r = overlay.Result;
                using (Drawing.Bitmap bitmap = new Drawing.Bitmap(r.Width, r.Height))
                {
                    using (Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap))
                        g.CopyFromScreen(r.Left, r.Top, 0, 0, bitmap.Size);
                    return Save(bitmap);
                }
            }
            finally { owner.Show(); }
        }

        private class Overlay : Window
        {
            private Canvas canvas;
            private Point start;
            private Rectangle selection;
            private double scaleX = 1.0;
            private double scaleY = 1.0;
            public Drawing.Rectangle Result;

            public Overlay()
            {
                Left = SystemParameters.VirtualScreenLeft;
                Top = SystemParameters.VirtualScreenTop;
                Width = SystemParameters.VirtualScreenWidth;
                Height = SystemParameters.VirtualScreenHeight;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                AllowsTransparency = true;
                Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0));
                Topmost = true;
                Cursor = Cursors.Cross;
                canvas = new Canvas { Background = Brushes.Transparent };
                Content = canvas;
                SourceInitialized += delegate
                {
                    PresentationSource source = PresentationSource.FromVisual(this);
                    if (source != null && source.CompositionTarget != null)
                    {
                        scaleX = source.CompositionTarget.TransformToDevice.M11;
                        scaleY = source.CompositionTarget.TransformToDevice.M22;
                    }
                };
                canvas.MouseLeftButtonDown += OnDown;
                canvas.MouseMove += OnMove;
                canvas.MouseLeftButtonUp += OnUp;
                PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) DialogResult = false;
                };
            }

            private void OnDown(object sender, MouseButtonEventArgs e)
            {
                start = e.GetPosition(canvas);
                selection = new Rectangle
                {
                    Stroke = Brushes.White,
                    StrokeThickness = 1.5,
                    Fill = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255))
                };
                canvas.Children.Add(selection);
                Canvas.SetLeft(selection, start.X);
                Canvas.SetTop(selection, start.Y);
                canvas.CaptureMouse();
            }

            private void OnMove(object sender, MouseEventArgs e)
            {
                if (selection == null) return;
                Point p = e.GetPosition(canvas);
                double x = Math.Min(start.X, p.X);
                double y = Math.Min(start.Y, p.Y);
                selection.Width = Math.Abs(p.X - start.X);
                selection.Height = Math.Abs(p.Y - start.Y);
                Canvas.SetLeft(selection, x);
                Canvas.SetTop(selection, y);
            }

            private void OnUp(object sender, MouseButtonEventArgs e)
            {
                if (selection == null) return;
                canvas.ReleaseMouseCapture();
                double x = Canvas.GetLeft(selection);
                double y = Canvas.GetTop(selection);
                Result = new Drawing.Rectangle(
                    (int)((Left + x) * scaleX),
                    (int)((Top + y) * scaleY),
                    (int)(selection.Width * scaleX),
                    (int)(selection.Height * scaleY));
                DialogResult = true;
            }
        }
    }
}
