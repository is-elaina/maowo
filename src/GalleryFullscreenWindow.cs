using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace CatNest
{
    public class GalleryFullscreenWindow : Window
    {
        public GalleryFullscreenWindow(BitmapSource bitmap, string sourceName)
        {
            Title = "猫窝 · 全屏看图";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            Cursor = Cursors.Arrow;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0)
            });

            Grid root = new Grid { Background = Brushes.Black };
            Content = root;

            Image view = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(0)
            };
            RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
            root.Children.Add(view);

            Border hintBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 8, 16, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 28),
                IsHitTestVisible = false
            };
            TextBlock hint = new TextBlock
            {
                Text = (string.IsNullOrWhiteSpace(sourceName) ? "" : sourceName + "  ·  ") + "单击画面或按 Esc 退出全屏",
                Foreground = Brushes.White,
                FontSize = 14
            };
            hintBorder.Child = hint;
            root.Children.Add(hintBorder);

            MouseLeftButtonUp += delegate { Close(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Close();
                }
            };
            Loaded += delegate { Activate(); Focus(); };
        }
    }
}
