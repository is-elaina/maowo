using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CatNest
{
    public class GallerySourceDialog : Window
    {
        public List<GalleryCustomSource> Sources { get; private set; }
        public string SelectedSourceName { get; private set; }
        public bool Changed { get; private set; }

        private Config cfg;
        private ListBox sourceList;
        private TextBox nameBox;
        private TextBox urlBox;
        private TextBox refererBox;
        private TextBlock feedback;

        public GallerySourceDialog(Config config)
        {
            cfg = config;
            Sources = new List<GalleryCustomSource>();
            if (cfg != null && cfg.GalleryCustomSources != null)
            {
                foreach (GalleryCustomSource source in cfg.GalleryCustomSources)
                {
                    if (source != null) Sources.Add(source.Copy());
                }
            }
            SelectedSourceName = cfg == null ? GallerySourceCatalog.DefaultName : cfg.GallerySource;
            BuildWindow();
            RefreshSourceList();
        }

        private void BuildWindow()
        {
            Title = "猫窝 · 添加图源";
            Width = 580;
            Height = 620;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff0f6"));
            FontFamily = new FontFamily("Microsoft YaHei UI");
            string icon = File.Exists(Common.CustomIcon) ? Common.CustomIcon : Common.DefaultIcon;
            if (File.Exists(icon))
            {
                try { Icon = BitmapFrame.Create(new Uri(icon, UriKind.Absolute)); } catch { }
            }

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
            root.RowDefinitions.Add(new RowDefinition());
            Content = root;

            Border head = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffd9e7")) };
            Grid.SetRow(head, 0);
            root.Children.Add(head);
            TextBlock title = new TextBlock
            {
                Text = "猫窝 · 添加图源",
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
                Margin = new Thickness(18, 16, 18, 18)
            };
            Grid.SetRow(card, 1);
            root.Children.Add(card);

            StackPanel stack = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            card.Child = stack;

            TextBlock heading = new TextBlock
            {
                Text = "新增图源",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c"))
            };
            stack.Children.Add(heading);

            TextBlock intro = new TextBlock
            {
                Text = "填写直接返回 JPG / PNG 的 http 或 https 地址；名称可留空，自动使用网址域名。\n来源页 / Referer 可留空；部分图床需要填它所在网站的主页，不是图片地址。\n当前使用：" + (cfg == null ? GallerySourceCatalog.DefaultName : cfg.GallerySource),
                FontSize = 11,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585")),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 9)
            };
            stack.Children.Add(intro);

            Grid form = new Grid { Height = 116 };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
            form.ColumnDefinitions.Add(new ColumnDefinition());
            form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
            form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
            form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
            stack.Children.Add(form);

            AddFormRow(form, 0, "图源名称", out nameBox);
            AddFormRow(form, 1, "图片 API", out urlBox);
            AddFormRow(form, 2, "来源页", out refererBox);
            urlBox.ToolTip = "例如 https://example.com/api/random 或 https://example.com/random.jpg";
            refererBox.ToolTip = "可留空；部分站点需要来源页才能访问图片。";

            feedback = new TextBlock
            {
                Height = 20,
                FontSize = 10,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#c43b6e")),
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(feedback);

            StackPanel addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
            stack.Children.Add(addRow);
            Button addButton = MakeButton("添加并切换", true);
            addButton.Width = 126;
            addButton.Click += delegate { AddSource(); };
            addRow.Children.Add(addButton);

            TextBlock manageTitle = new TextBlock
            {
                Text = "已添加的自定义图源",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                Margin = new Thickness(0, 0, 0, 6)
            };
            stack.Children.Add(manageTitle);

            Border listBorder = new Border
            {
                Height = 132,
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6)
            };
            stack.Children.Add(listBorder);
            sourceList = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 10,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c"))
            };
            listBorder.Child = sourceList;

            StackPanel bottom = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            stack.Children.Add(bottom);
            Button deleteButton = MakeButton("删除选中", false);
            deleteButton.Width = 88;
            deleteButton.Margin = new Thickness(0, 0, 8, 0);
            deleteButton.Click += delegate { DeleteSelected(); };
            bottom.Children.Add(deleteButton);
            Button closeButton = MakeButton("完成", true);
            closeButton.Width = 76;
            closeButton.Click += delegate
            {
                DialogResult = true;
                Close();
            };
            bottom.Children.Add(closeButton);
        }

        private void AddFormRow(Grid form, int row, string labelText, out TextBox box)
        {
            TextBlock label = new TextBlock
            {
                Text = labelText,
                FontSize = 11,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7c5366")),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            form.Children.Add(label);

            box = new TextBox
            {
                Height = 29,
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a2f3c")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f4d7e3")),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 0, 7, 0)
            };
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            form.Children.Add(box);
        }

        private Button MakeButton(string text, bool primary)
        {
            Button button = new Button
            {
                Content = text,
                Height = 32,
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

        private void RefreshSourceList()
        {
            sourceList.Items.Clear();
            if (Sources.Count == 0)
            {
                ListBoxItem empty = new ListBoxItem();
                empty.Content = "还没有自定义图源。";
                empty.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9c7585"));
                empty.IsEnabled = false;
                sourceList.Items.Add(empty);
                return;
            }
            foreach (GalleryCustomSource source in Sources)
            {
                string shownUrl = source.Url;
                if (shownUrl != null && shownUrl.Length > 62) shownUrl = shownUrl.Substring(0, 59) + "…";
                ListBoxItem item = new ListBoxItem();
                item.Content = source.Name + "    " + shownUrl;
                item.Tag = source;
                item.ToolTip = source.Url;
                sourceList.Items.Add(item);
            }
        }

        private void AddSource()
        {
            string name = (nameBox.Text ?? "").Trim();
            string url = (urlBox.Text ?? "").Trim();
            string referer = (refererBox.Text ?? "").Trim();
            if (!GallerySourceCatalog.IsHttpUrl(url))
            {
                feedback.Text = "请填写有效的 http 或 https 图片 API 地址。";
                urlBox.Focus();
                return;
            }
            if (name.Length == 0)
            {
                name = SuggestName(url);
                nameBox.Text = name;
            }
            if (GallerySourceCatalog.IsBuiltInName(name) || NameAlreadyExists(name))
            {
                feedback.Text = "这个名称已经被使用了，请换一个。";
                nameBox.Focus();
                return;
            }
            if (referer.Length > 0 && !GallerySourceCatalog.IsHttpUrl(referer))
            {
                feedback.Text = "来源页需要留空，或填写有效的 http/https 地址。";
                refererBox.Focus();
                return;
            }

            GalleryCustomSource source = new GalleryCustomSource();
            source.Name = name;
            source.Url = url;
            source.Referer = referer;
            source.Timeout = 25000;
            Sources.Add(source);
            Changed = true;
            SelectedSourceName = name;
            DialogResult = true;
            Close();
        }

        private string SuggestName(string url)
        {
            string host = "";
            try { host = new Uri(url).Host; } catch { }
            string baseName = string.IsNullOrWhiteSpace(host) ? "自定义图源" : "自定义 · " + host;
            string name = baseName;
            int suffix = 2;
            while (GallerySourceCatalog.IsBuiltInName(name) || NameAlreadyExists(name))
            {
                name = baseName + " " + suffix;
                suffix++;
            }
            return name;
        }

        private bool NameAlreadyExists(string name)
        {
            foreach (GalleryCustomSource source in Sources)
            {
                if (source != null && source.Name == name) return true;
            }
            return false;
        }

        private void DeleteSelected()
        {
            ListBoxItem item = sourceList.SelectedItem as ListBoxItem;
            GalleryCustomSource source = item == null ? null : item.Tag as GalleryCustomSource;
            if (source == null)
            {
                feedback.Text = "先在下面的列表中选中要删除的图源。";
                return;
            }
            Sources.Remove(source);
            Changed = true;
            if (SelectedSourceName == source.Name) SelectedSourceName = GallerySourceCatalog.DefaultName;
            feedback.Text = "已删除：" + source.Name;
            RefreshSourceList();
        }
    }
}
