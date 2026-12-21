using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using VPet.Plugin.MeiChat.Models;

namespace VPet.Plugin.MeiChat.Views
{
    public partial class ChatWindow : Window
    {
        private readonly Main _plugin;
        private readonly List<DeepSeekClient.ChatMessage> _messages = new();
        private bool _isProcessing;

        // 懒加载
        private const int BatchSize = 20;
        private int _loadCount;
        private bool _allLoaded;
        private bool _isLoadingHistory;
        private bool _initialLoadDone;

        // 打字机效果
        private const int TypewriterDelayMs = 12; // 每个字符间隔（毫秒）
        private const int TypewriterBatchSize = 3; // 每批显示几个字符（更快感）

        public ChatWindow(Main plugin)
        {
            InitializeComponent();
            _plugin = plugin;
            Loaded += OnLoaded;

            ApplyTheme();
            UpdateTitle();
        }

        /// <summary>应用主题配色</summary>
        private void ApplyTheme()
        {
            var t = _plugin.Config.ChatTheme;
            if (t == null) return;

            try
            {
                // 背景
                ChatWin.Background = new BrushConverter().ConvertFromString(t.MessageBg) as Brush ?? ChatWin.Background;
                MessageArea.Background = new BrushConverter().ConvertFromString(t.MessageBg) as Brush ?? MessageArea.Background;

                // 头部
                var headerBorder = MessageArea.Parent is Grid grid ? grid.Children[0] as Border : null;
                // Use HeaderTitle's parent as header
                if (HeaderTitle.Parent is Border hdr)
                {
                    hdr.Background = new BrushConverter().ConvertFromString(t.HeaderBg) as Brush ?? hdr.Background;
                }

                HeaderTitle.Foreground = new BrushConverter().ConvertFromString(t.HeaderText) as Brush ?? HeaderTitle.Foreground;

                // 输入区
                if (InputBox.Parent is Border inputBorder && inputBorder.Parent is Border inputContainer)
                {
                    inputContainer.Background = new BrushConverter().ConvertFromString(t.InputBg) as Brush ?? inputContainer.Background;
                }

                // 发送按钮
                BtnSend.Background = new BrushConverter().ConvertFromString(t.SendBtnBg) as Brush ?? BtnSend.Background;

                // 打字指示器
                TypingIndicator.Background = new BrushConverter().ConvertFromString(t.TypingBg) as Brush ?? TypingIndicator.Background;

                // ＋按钮
                if (BtnAttach?.Parent is Border attachBorder)
                    attachBorder.Background = new BrushConverter().ConvertFromString(t.AttachBtnBg) as Brush ?? attachBorder.Background;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>更新窗口标题和头部文字，跟随 PetName</summary>
        private void UpdateTitle()
        {
            var petName = _plugin.Config.PetName;
            Title = $"与 {petName} 对话";
            HeaderTitle.Text = $"{petName}";
        }

        private void OnLoaded(object sender, EventArgs e)
        {
            InputBox.Focus();

            // 定位到 VPet 主窗口附近
            try
            {
                if (Application.Current?.MainWindow is Window mainWin && mainWin.Visibility == Visibility.Visible)
                {
                    double left = mainWin.Left + 20;
                    double top = mainWin.Top + mainWin.Height - this.Height - 80;

                    var wa = SystemParameters.WorkArea;
                    if (left + this.Width > wa.Right) left = wa.Right - this.Width - 10;
                    if (left < wa.Left) left = wa.Left + 10;
                    if (top + this.Height > wa.Bottom) top = wa.Bottom - this.Height - 10;
                    if (top < wa.Top) top = wa.Top + 10;

                    this.Left = left;
                    this.Top = top;
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 加载历史消息
            Dispatcher.BeginInvoke((Action)LoadInitialHistory,
                System.Windows.Threading.DispatcherPriority.Background);
        }

        // ===== 消息加载（从旧到新排列，滚动到底部） =====

        /// <summary>首次加载：显示最后 BatchSize 条并滚到底部</summary>
        private void LoadInitialHistory()
        {
            var history = _plugin.GetMessageHistory();
            var total = history.Count;
            if (total == 0) { _initialLoadDone = true; return; }

            var start = Math.Max(0, total - BatchSize);
            // 确保起始是用户消息，避免第一条显示为"AI说了一句没人回复的话"
            if (start < total && !history[start].IsUser)
                start = Math.Max(0, start - 1);
            _loadCount = total - start;
            _allLoaded = start == 0;

            for (int i = start; i < total; i++)
            {
                var msg = history[i];
                AppendMessage(msg.Content, msg.IsUser, false);
                _messages.Add(new DeepSeekClient.ChatMessage
                {
                    IsUser = msg.IsUser,
                    Content = msg.Content
                });
            }

            _initialLoadDone = true;

            // 确保滚到底部：需要布局更新后再滚一次
            ScrollToBottomDelayed();
        }

        /// <summary>延迟滚到底部，等布局完成后再执行</summary>
        private void ScrollToBottomDelayed()
        {
            // 立即尝试一次
            if (MessageArea.ScrollableHeight > 0)
            {
                MessageArea.ScrollToBottom();
            }

            // 布局完成后再次确保到底
            Dispatcher.BeginInvoke((Action)(() =>
            {
                MessageArea.ScrollToBottom();
            }), System.Windows.Threading.DispatcherPriority.Render);
        }

        /// <summary>滚动到顶部时加载更早的消息</summary>
        private void MessageArea_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            // 检测用户是否手动滚动到顶部（加载更多历史）
            if (!_initialLoadDone || _allLoaded || _isLoadingHistory) return;

            // 用户手动滚到顶部
            if (e.VerticalOffset <= 0 && e.ExtentHeight > e.ViewportHeight)
            {
                LoadMoreHistory();
            }
        }

        /// <summary>加载更早的历史消息</summary>
        private void LoadMoreHistory()
        {
            _isLoadingHistory = true;

            try
            {
                var history = _plugin.GetMessageHistory();
                var total = history.Count;
                if (total <= _loadCount) { _allLoaded = true; return; }

                var remaining = total - _loadCount;
                var batch = Math.Min(BatchSize, remaining);
                var start = total - _loadCount - batch;

                // 记住当前第一条消息的位置
                var firstChild = MessageList.Children.Count > 0 ? MessageList.Children[0] : null;
                var offsetBefore = MessageArea.VerticalOffset;

                // 在顶部插入更早的消息
                for (int i = start; i < start + batch; i++)
                {
                    var msg = history[i];
                    InsertMessageAtTop(msg.Content, msg.IsUser);
                    _messages.Insert(0, new DeepSeekClient.ChatMessage
                    {
                        IsUser = msg.IsUser,
                        Content = msg.Content
                    });
                }

                _loadCount += batch;
                _allLoaded = start == 0;

                // 保持滚动位置不变
                if (firstChild != null)
                {
                    // 让新插入的内容出现在上面，当前第一条保持原位
                    Dispatcher.BeginInvoke((Action)(() =>
                    {
                        MessageArea.ScrollToVerticalOffset(offsetBefore + (MessageList.Children.Count > 0 ? batch * 50 : 0));
                    }), System.Windows.Threading.DispatcherPriority.Render);
                }
            }
            finally
            {
                _isLoadingHistory = false;
            }
        }

        // ===== 消息 UI 构建 =====

        /// <summary>在顶部插入一条消息（加载历史用）</summary>
        private void InsertMessageAtTop(string content, bool isUser)
        {
            var panel = BuildMessagePanel(content, isUser);
            MessageList.Children.Insert(0, panel);
        }

        /// <summary>追加一条消息到底部（新消息）</summary>
        private void AppendMessage(string content, bool isUser, bool scrollToBottom)
        {
            var panel = BuildMessagePanel(content, isUser);
            MessageList.Children.Add(panel);
            if (scrollToBottom) MessageArea.ScrollToBottom();
        }

        /// <summary>追加一条消息并启动打字机动画（仅 AI 消息动画）</summary>
        private async System.Threading.Tasks.Task AppendMessageWithAnimationAsync(string content, bool isUser)
        {
            var panel = BuildMessagePanel(content, isUser);
            MessageList.Children.Add(panel);

            // 获取气泡内的 TextBox
            var textBox = FindTextBoxInPanel(panel);
            if (textBox != null && !isUser)
            {
                // AI 消息先清空文字（UI 已建好但文字为空），然后打字机显示
                textBox.Text = "";
                TypewriterShowText(textBox, content);
            }

            ScrollToBottomDelayed();
            await System.Threading.Tasks.Task.CompletedTask;
        }

        /// <summary>在 TextBox 中逐字显示文本（打字机效果）</summary>
        private async void TypewriterShowText(TextBox textBox, string fullText)
        {
            if (string.IsNullOrEmpty(fullText)) return;

            // 显示打字指示器
            TypingIndicator.Visibility = Visibility.Visible;

            var length = fullText.Length;
            var currentIndex = 0;

            // 使用 DispatcherTimer 做逐字显示（不阻塞 UI）
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(TypewriterDelayMs)
            };

            var completionSource = new System.Threading.Tasks.TaskCompletionSource<bool>();

            EventHandler? tickHandler = null;
            tickHandler = (s, e) =>
            {
                if (currentIndex >= length)
                {
                    timer.Stop();
                    timer.Tick -= tickHandler;
                    TypingIndicator.Visibility = Visibility.Collapsed;
                    completionSource.TrySetResult(true);
                    return;
                }

                // 一次性显示几个字符，提升速度感
                var batchEnd = Math.Min(currentIndex + TypewriterBatchSize, length);
                textBox.Text = fullText[..batchEnd];
                currentIndex = batchEnd;

                // 打到一半时如果用户滚上去了，就不动了（但继续显示文字）
            };

            timer.Tick += tickHandler;
            timer.Start();

            await completionSource.Task;
        }

        /// <summary>从消息面板递归查找 TextBox</summary>
        private static TextBox? FindTextBoxInPanel(Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is TextBox tb) return tb;
                if (child is Border border && border.Child is TextBox tb2) return tb2;
            }
            return null;
        }

        /// <summary>构建单条消息面板（名字标签 + 头像 + 气泡）</summary>
        private Panel BuildMessagePanel(string content, bool isUser)
        {
            var t = _plugin.Config.ChatTheme;
            var nameColor = ParseColor(t?.NameLabel ?? "#999999");
            var userBubbleBg = ParseColor(t?.UserBubbleBg ?? "#C8E0F0");
            var aiBubbleBg = ParseColor(t?.AiBubbleBg ?? "#FFFFFF");
            var textColor = ParseColor(t?.TextColor ?? "#333333");
            var aiAvatarBg = ParseColor(t?.AiAvatarBg ?? "#B0C8E0");
            var userAvatarBg = ParseColor(t?.UserAvatarBg ?? "#B0C8E0");

            // 外层垂直容器
            var block = new StackPanel
            {
                Margin = new Thickness(0, 6, 0, 6),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = 320
            };

            // ===== 名字标签 =====
            block.Children.Add(new TextBlock
            {
                Text = isUser ? "我" : _plugin.Config.PetName,
                FontSize = 11,
                Foreground = nameColor,
                Margin = new Thickness(isUser ? 0 : 40, 0, isUser ? 40 : 0, 3),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
            });

            // ===== 水平行：头像 + 气泡 =====
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };

            if (!isUser)
                row.Children.Add(MakeAvatar(_plugin.Config.PetAvatarPath, aiAvatarBg, _plugin.Config.PetName[..1]));

            // 气泡文字
            var textBox = new TextBox
            {
                Text = content,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                Foreground = textColor,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            textBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
                    e.Handled = false;
            };

            row.Children.Add(new Border
            {
                Background = isUser ? userBubbleBg : aiBubbleBg,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                MaxWidth = 270,
                Child = textBox
            });

            if (isUser)
                row.Children.Add(MakeAvatar(_plugin.Config.UserAvatarPath, userAvatarBg, "我"));

            block.Children.Add(row);
            return block;
        }

        /// <summary>解析颜色</summary>
        private static Brush ParseColor(string hex)
        {
            try { return new BrushConverter().ConvertFromString(hex) as Brush ?? Brushes.Gray; }
            catch { return Brushes.Gray; }
        }

        /// <summary>创建头像圆形（图片优先，无图片显示首字符）</summary>
        private static Border MakeAvatar(string imagePath, Brush fallbackBg, string fallbackText)
        {
            var avatar = new Border
            {
                Width = 28, Height = 28,
                CornerRadius = new CornerRadius(14),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 6, 0)
            };

            if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.UriSource = new Uri(imagePath);
                    img.DecodePixelWidth = 56;
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.EndInit();
                    avatar.Background = Brushes.Transparent;
                    avatar.Child = new Image { Source = img, Width = 28, Height = 28, Stretch = Stretch.UniformToFill };
                    avatar.Clip = new EllipseGeometry { Center = new Point(14, 14), RadiusX = 14, RadiusY = 14 };
                    return avatar;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }

            avatar.Background = fallbackBg;
            avatar.Child = new TextBlock
            {
                Text = fallbackText,
                FontSize = 12,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return avatar;
        }

        // ===== 发送消息 =====

        private async void BtnSend_Click(object sender, RoutedEventArgs e)
            => await SendAsync();

        private void BtnAttach_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择文件发送给桌宠",
                Filter = "所有文件|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };
            if (dialog.ShowDialog() == true)
            {
                var path = dialog.FileName;
                var name = System.IO.Path.GetFileName(path);
                AppendMessage($"📎 {name}", isUser: true, scrollToBottom: true);
                _plugin.AddMessage(true, $"帮我看看这个文件 {name}");

                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        foreach (var api in _plugin.MW.TalkAPI)
                        {
                            if (api is DeepSeekTalkBox talkBox)
                            {
                                talkBox.Responded($"帮我看看这个文件 {path}");
                                break;
                            }
                        }
                    }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                });
            }
        }

        private async void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !Keyboard.IsKeyDown(Key.LeftShift))
            {
                e.Handled = true;
                await SendAsync();
            }
        }

        private async System.Threading.Tasks.Task SendAsync()
        {
            if (_isProcessing) return;

            var text = InputBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(text)) return;

            InputBox.Clear();

            // 显示用户消息（不用动画。消息会通过 TalkBox.Responded 自动持久化到历史）
            AppendMessage(text, isUser: true, scrollToBottom: true);

            _isProcessing = true;
            BtnSend.IsEnabled = false;

            // 创建 AI 占位消息（先建空气泡，等回复来了再打字机填充）
            var placeholderPanel = BuildMessagePanel("", isUser: false);
            MessageList.Children.Add(placeholderPanel);
            var aiTextBox = FindTextBoxInPanel(placeholderPanel);
            ScrollToBottomDelayed();

            // 所有消息都通过 TalkBox 处理
            var tcs = new System.Threading.Tasks.TaskCompletionSource<string?>();
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    foreach (var api in _plugin.MW.TalkAPI)
                    {
                        if (api is DeepSeekTalkBox talkBox)
                        {
                            talkBox.Responded(text);
                            tcs.TrySetResult("");
                            break;
                        }
                    }
                    tcs.TrySetResult("");
                }
                catch (Exception ex) { tcs.TrySetResult($"[错误: {ex.Message}]"); }
            });

            var result = await tcs.Task;

            // 获取 AI 回复并打字机显示
            var history = _plugin.GetMessageHistory();
            if (history.Count >= 2 && history[^1] is var last && !last.IsUser)
            {
                // 用打字机效果显示 AI 回复
                if (aiTextBox != null)
                {
                    TypewriterShowText(aiTextBox, last.Content);
                }
                else
                {
                    // 兜底：直接显示
                    AppendMessage(last.Content, isUser: false, scrollToBottom: true);
                    // 移除占位
                    if (MessageList.Children.Contains(placeholderPanel))
                        MessageList.Children.Remove(placeholderPanel);
                }
            }
            else
            {
                // 没有 AI 回复（可能是纯工具调用无文本），移除占位
                if (MessageList.Children.Contains(placeholderPanel))
                    MessageList.Children.Remove(placeholderPanel);
            }

            _isProcessing = false;
            BtnSend.IsEnabled = true;
            InputBox.Focus();
        }

        /// <summary>外部添加 AI 消息（从其他模块调用）</summary>
        public void AddAiMessage(string content)
        {
            Dispatcher.Invoke(() =>
            {
                AppendMessage(content, isUser: false, scrollToBottom: true);
                _messages.Add(new DeepSeekClient.ChatMessage { IsUser = false, Content = content });
            });
        }

        /// <summary>外部添加用户消息</summary>
        public void AddUserMessage(string content)
        {
            Dispatcher.Invoke(() =>
            {
                AppendMessage(content, isUser: true, scrollToBottom: true);
                _messages.Add(new DeepSeekClient.ChatMessage { IsUser = true, Content = content });
            });
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_plugin.MW.Windows.Contains(this))
                _plugin.MW.Windows.Remove(this);
            base.OnClosing(e);
        }
    }
}
