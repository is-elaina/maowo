using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CatNest
{
    public class UninstallWindow : Window
    {
        public bool Confirmed { get; private set; }

        public UninstallWindow()
        {
            Title = "猫窝 · 卸载";
            Width = 480;
            Height = 340;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff0f6"));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            string icon = File.Exists(Common.CustomIcon) ? Common.CustomIcon : Common.DefaultIcon;
            if (File.Exists(icon))
            {
                try { Icon = BitmapFrame.Create(new Uri(icon, UriKind.Absolute)); } catch { }
            }

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            root.RowDefinitions.Add(new RowDefinition());
            Content = root;

            Border head = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd9e7")) };
            Grid.SetRow(head, 0);
            root.Children.Add(head);
            TextBlock title = new TextBlock
            {
                Text = "猫窝 · 卸载",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                FontSize = 20,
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
                Margin = new Thickness(18, 16, 18, 16)
            };
            Grid.SetRow(card, 1);
            root.Children.Add(card);

            StackPanel stack = new StackPanel { Margin = new Thickness(18, 14, 18, 12) };
            card.Child = stack;
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(row);
            if (File.Exists(icon))
            {
                try
                {
                    row.Children.Add(new Image
                    {
                        Source = BitmapFrame.Create(new Uri(icon, UriKind.Absolute)),
                        Width = 64,
                        Height = 64,
                        Margin = new Thickness(0, 0, 14, 0)
                    });
                }
                catch { }
            }
            row.Children.Add(new TextBlock
            {
                Text = "真的要用完就抛弃本喵吗？",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                TextWrapping = TextWrapping.Wrap,
                Width = 330,
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(new TextBlock
            {
                Text = "卸载会删除程序文件、桌面与开始菜单快捷方式、卸载登记，\n壁纸、宏和设置也会一起清掉，无法恢复。",
                FontSize = 12,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")),
                Margin = new Thickness(2, 12, 0, 0)
            });

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 22, 0, 0)
            };
            stack.Children.Add(buttons);
            Button yes = new Button
            {
                Content = "狠心卸载",
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 8, 18, 8),
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 12, 0)
            };
            Button no = new Button
            {
                Content = "再想想",
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffeaf3")),
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#d1447a")),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 8, 18, 8)
            };
            buttons.Children.Add(yes);
            buttons.Children.Add(no);
            no.Click += delegate { Close(); };
            yes.Click += delegate
            {
                yes.IsEnabled = false;
                no.IsEnabled = false;
                yes.Content = "正在收拾猫窝…";
                Confirmed = true;
                DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                timer.Tick += delegate
                {
                    timer.Stop();
                    Common.UninstallCleanup(Common.BaseDir);
                    Close();
                };
                timer.Start();
            };
        }
    }
}
