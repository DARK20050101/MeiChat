using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VPet.Plugin.MeiChat.Models;

namespace VPet.Plugin.MeiChat.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly AppConfig _config;
        private readonly Action<AppConfig>? _onSaved;

        public SettingsWindow(AppConfig config, Action<AppConfig>? onSaved = null)
        {
            InitializeComponent();
            _config = config;
            _onSaved = onSaved;

            // 限制窗口最大高度不超过屏幕
            this.MaxHeight = SystemParameters.WorkArea.Height - 20;

            // 确保在屏幕范围内
            Loaded += (s, e) =>
            {
                try
                {
                    var wa = SystemParameters.WorkArea;
                    if (this.Left + this.Width > wa.Right) this.Left = wa.Right - this.Width - 10;
                    if (this.Left < wa.Left) this.Left = wa.Left + 10;
                    if (this.Top + this.Height > wa.Bottom) this.Top = wa.Bottom - this.Height - 10;
                    if (this.Top < wa.Top) this.Top = wa.Top + 10;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            };

            // 动态标题
            Title = $"{_config.PetName} · 设置";

            LoadConfig();
        }

        private void LoadConfig()
        {
            // API Key
            ApiKeyBox.Password = _config.ApiKey;

            // API 地址
            ApiUrlBox.Text = _config.ApiBaseUrl;

            // 模型
            ModelBox.Text = _config.Model;

            // 在预设列表中查找匹配项
            foreach (ComboBoxItem item in ModelPresetBox.Items)
            {
                if (item.Tag?.ToString() == _config.Model)
                {
                    item.IsSelected = true;
                    break;
                }
            }

            // 温度
            TempSlider.Value = _config.Temperature;
            TempValue.Text = _config.Temperature.ToString("F1");
            TempSlider.ValueChanged += (s, e) =>
                TempValue.Text = e.NewValue.ToString("F1");

            // Max Tokens
            foreach (ComboBoxItem item in MaxTokensBox.Items)
            {
                if (item.Tag?.ToString() == _config.MaxTokens.ToString())
                {
                    item.IsSelected = true;
                    break;
                }
            }

            PetNameBox.Text = _config.PetName;
            WorkDirBox.Text = _config.WorkingDirectory;
            SystemPromptBox.Text = _config.SystemPrompt;

            // 加载头像路径
            PetAvatarPathBox.Text = GetAvatarDisplayName(_config.PetAvatarPath);
            UserAvatarPathBox.Text = GetAvatarDisplayName(_config.UserAvatarPath);
            LoadAvatarPreview(PetAvatarPreview, _config.PetAvatarPath);
            LoadAvatarPreview(UserAvatarPreview, _config.UserAvatarPath);

            // 加载主题
            LoadThemes();
        }

        private static string GetAvatarDisplayName(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return "（默认）";
            return Path.GetFileName(path);
        }

        private static void LoadAvatarPreview(TextBlock preview, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                preview.Text = preview.Name == "PetAvatarPreview" ? "🐱" : "我";
                return;
            }
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(path);
                img.DecodePixelWidth = 72;
                img.EndInit();

                var parent = preview.Parent as Border;
                if (parent != null)
                {
                    parent.Child = new Image
                    {
                        Source = img,
                        Width = 36,
                        Height = 36,
                        Stretch = Stretch.UniformToFill
                    };
                }
            }
            catch
            {
                preview.Text = preview.Name == "PetAvatarPreview" ? "🐱" : "我";
            }
        }

        /// <summary>把选中的头像复制到持久化目录，返回存储后的文件名</summary>
        private string CopyAvatarToStorage(string sourcePath)
        {
            try
            {
                var dir = _config.AvatarDirectory;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                var ext = Path.GetExtension(sourcePath);
                var name = $"{Guid.NewGuid():N}{ext}";
                var dest = Path.Combine(dir, name);
                File.Copy(sourcePath, dest, true);
                return dest;
            }
            catch
            {
                return sourcePath; // 复制失败就保留原始路径
            }
        }

        private void SelectAvatar(TextBlock preview, TextBox pathBox, Action<string> setter)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择头像图片",
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|所有文件|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };

            if (dialog.ShowDialog() == true)
            {
                var storedPath = CopyAvatarToStorage(dialog.FileName);
                setter(storedPath);
                pathBox.Text = Path.GetFileName(storedPath);
                LoadAvatarPreview(preview, storedPath);
            }
        }

        private void BtnSelectPetAvatar_Click(object sender, RoutedEventArgs e)
        {
            SelectAvatar(PetAvatarPreview, PetAvatarPathBox, path => _config.PetAvatarPath = path);
        }

        private void BtnSelectUserAvatar_Click(object sender, RoutedEventArgs e)
        {
            SelectAvatar(UserAvatarPreview, UserAvatarPathBox, path => _config.UserAvatarPath = path);
        }

        /// <summary>点击主题色块切换主题</summary>
        private void LoadThemes()
        {
            ThemePanel.Children.Clear();
            foreach (var theme in ChatTheme.Presets)
            {
                var block = new Border
                {
                    Width = 56, Height = 56, CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 0, 8, 8), Cursor = System.Windows.Input.Cursors.Hand,
                    BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xCC, 0xCC, 0xCC)),
                    BorderThickness = new Thickness(1.5),
                    Tag = theme,
                    ToolTip = theme.Name
                };
                try { block.Background = new BrushConverter().ConvertFromString(theme.HeaderBg) as Brush; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

                var nameBlock = new TextBlock
                {
                    Text = theme.Name, FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                try { nameBlock.Foreground = new BrushConverter().ConvertFromString(theme.HeaderText) as Brush; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                block.Child = nameBlock;
                block.MouseLeftButtonDown += (s, e) => SelectTheme(theme);
                ThemePanel.Children.Add(block);
            }
            SelectTheme(_config.ChatTheme, updateOnly: true);
        }

        private void SelectTheme(ChatTheme theme, bool updateOnly = false)
        {
            // 克隆预设，避免修改静态实例导致切换后颜色残留
            _config.ChatTheme = theme.Clone();
            // 确保自定义主题名保持不变（供编辑器判断）
            if (theme.Name == "自定义")
                _config.ChatTheme.Name = "自定义";

            SelectedThemeText.Text = $"当前：{_config.ChatTheme.Name}";

            // 高亮选中的预设
            foreach (var child in ThemePanel.Children)
            {
                if (child is Border b)
                {
                    var t = b.Tag as ChatTheme;
                    b.BorderBrush = t?.Name == theme.Name
                        ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x90, 0xD9))
                        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xCC, 0xCC, 0xCC));
                    b.BorderThickness = t?.Name == theme.Name ? new Thickness(2.5) : new Thickness(1.5);
                }
            }

            // 自定义主题时展开编辑器
            if (_config.ChatTheme.Name == "自定义")
            {
                CustomColorPanel.Visibility = Visibility.Visible;
                LoadColorEditors(_config.ChatTheme);
            }
            else
            {
                CustomColorPanel.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>恢复默认主题（淡蓝）</summary>
        private void BtnResetTheme_Click(object sender, RoutedEventArgs e)
        {
            SelectTheme(ChatTheme.LightBlue);
        }

        /// <summary>加载颜色编辑器列表</summary>
        private void LoadColorEditors(ChatTheme theme)
        {
            ColorEditorPanel.Children.Clear();

            var entries = new (string label, string propName, string value)[]
            {
                ("头部背景", "HeaderBg", theme.HeaderBg),
                ("消息区背景", "MessageBg", theme.MessageBg),
                ("头部文字", "HeaderText", theme.HeaderText),
                ("名字标签", "NameLabel", theme.NameLabel),
                ("AI头像底色", "AiAvatarBg", theme.AiAvatarBg),
                ("AI气泡", "AiBubbleBg", theme.AiBubbleBg),
                ("用户气泡", "UserBubbleBg", theme.UserBubbleBg),
                ("用户头像底色", "UserAvatarBg", theme.UserAvatarBg),
                ("文字颜色", "TextColor", theme.TextColor),
                ("输入区背景", "InputBg", theme.InputBg),
                ("发送按钮", "SendBtnBg", theme.SendBtnBg),
            };

            foreach (var (label, propName, hex) in entries)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });

                // Hex输入框（先声明，色块点击回调要用）
                var hexBox = new TextBox
                {
                    Text = hex,
                    FontSize = 11,
                    Height = 22,
                    Padding = new Thickness(2, 0, 2, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDD, 0xDD, 0xDD)),
                    BorderThickness = new Thickness(1,1,1,1),
                    Tag = propName
                };

                // 色块预览（点击弹出调色板）
                var swatch = new Border
                {
                    Width = 24, Height = 24,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(0, 0, 6, 0),
                    BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xCC, 0xCC, 0xCC)),
                    BorderThickness = new Thickness(1,1,1,1),
                    Tag = propName,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "点击选色"
                };
                try { swatch.Background = new BrushConverter().ConvertFromString(hex) as Brush; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                // 用 Preview 事件穿透 ScrollViewer 的拦截
                swatch.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    try
                    {
                        var picker = new ColorPickerWindow(hex);
                        picker.Owner = this;
                        if (picker.ShowDialog() == true && picker.SelectedColor != null)
                        {
                            var prop = typeof(ChatTheme).GetProperty(propName);
                            if (prop != null && prop.CanWrite)
                            {
                                prop.SetValue(_config.ChatTheme, picker.SelectedColor);
                                try { swatch.Background = new BrushConverter().ConvertFromString(picker.SelectedColor) as Brush; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                                hexBox.Text = picker.SelectedColor;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"选色出错：{ex.Message}\n\n{ex.GetType()}\n{ex.StackTrace}",
                            "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                };
                Grid.SetColumn(swatch, 0);
                row.Children.Add(swatch);

                // 标签
                var labelBlock = new TextBlock
                {
                    Text = label,
                    FontSize = 12,
                    Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(labelBlock, 1);
                row.Children.Add(labelBlock);

                // 添加到网格
                Grid.SetColumn(hexBox, 2);
                hexBox.TextChanged += (s, e) =>
                {
                    var box = s as TextBox;
                    if (box == null) return;
                    var prop = typeof(ChatTheme).GetProperty(box.Tag as string ?? "");
                    if (prop != null && prop.CanWrite)
                    {
                        var val = box.Text.Trim();
                        if (val.StartsWith("#") && val.Length >= 4)
                        {
                            prop.SetValue(_config.ChatTheme, val);
                            try { swatch.Background = new BrushConverter().ConvertFromString(val) as Brush; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                        }
                    }
                };
                row.Children.Add(hexBox);
                ColorEditorPanel.Children.Add(row);
            }
        }

        /// <summary>预设选择后自动填充模型名</summary>
        private void ModelPresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ModelBox == null) return;
            if (ModelPresetBox.SelectedItem is ComboBoxItem item)
            {
                var tag = item.Tag?.ToString();
                if (!string.IsNullOrEmpty(tag))
                {
                    ModelBox.Text = tag;
                }
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            var apiKey = ApiKeyBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                MessageBox.Show("请输入 API Key！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                ApiKeyBox.Focus();
                return;
            }

            _config.ApiKey = apiKey;
            _config.ApiBaseUrl = ApiUrlBox.Text.Trim();
            _config.Temperature = TempSlider.Value;
            _config.WorkingDirectory = WorkDirBox.Text.Trim();
            _config.SystemPrompt = SystemPromptBox.Text.Trim();
            _config.PetName = PetNameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(_config.PetName))
                _config.PetName = "芽衣";

            // 更新窗口标题
            Title = $"{_config.PetName} · 设置";

            // 模型
            _config.Model = ModelBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(_config.Model))
                _config.Model = "deepseek-v4-flash";

            // Max Tokens
            if (MaxTokensBox.SelectedItem is ComboBoxItem tokenItem &&
                int.TryParse(tokenItem.Tag?.ToString(), out var maxTokens))
            {
                _config.MaxTokens = maxTokens;
            }

            _onSaved?.Invoke(_config);
            DialogResult = true;
            Close();
        }

        private void BtnBrowseWorkDir_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择工作目录",
                InitialDirectory = !string.IsNullOrWhiteSpace(WorkDirBox.Text)
                    ? WorkDirBox.Text
                    : Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };

            if (dialog.ShowDialog() == true)
                WorkDirBox.Text = dialog.FolderName;
        }

        private void BtnResetPrompt_Click(object sender, RoutedEventArgs e)
        {
            SystemPromptBox.Text = new AppConfig().SystemPrompt;
        }

        private async void BtnTestApi_Click(object sender, RoutedEventArgs e)
        {
            var apiKey = ApiKeyBox.Password.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                TestStatus.Text = "❌ 请先输入 API Key";
                TestStatus.Foreground = System.Windows.Media.Brushes.Red;
                return;
            }

            TestStatus.Text = "🔄 测试连接中...";
            TestStatus.Foreground = System.Windows.Media.Brushes.Gray;

            try
            {
                var model = ModelBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(model)) model = "deepseek-chat";

                var baseUrl = ApiUrlBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "https://api.deepseek.com/v1";

                using var client = new DeepSeekClient(apiKey, model, baseUrl: baseUrl);
                var isValid = await client.ValidateApiKeyAsync();

                if (isValid)
                {
                    TestStatus.Text = "✅ API 连接成功！";
                    TestStatus.Foreground = System.Windows.Media.Brushes.Green;
                }
                else
                {
                    TestStatus.Text = "❌ API 连接失败，请检查 API Key 是否有效";
                    TestStatus.Foreground = System.Windows.Media.Brushes.Red;
                }
            }
            catch (System.Exception ex)
            {
                TestStatus.Text = $"❌ 连接失败: {ex.Message}";
                TestStatus.Foreground = System.Windows.Media.Brushes.Red;
            }
        }
    }
}
