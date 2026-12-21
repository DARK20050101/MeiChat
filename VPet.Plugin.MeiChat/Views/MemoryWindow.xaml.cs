using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace VPet.Plugin.MeiChat.Views
{
    /// <summary>一次问答轮次（用户消息 + AI 回复）</summary>
    public class ConversationTurn
    {
        public int Index { get; set; }
        public string UserText { get; set; } = "";
        public string AiText { get; set; } = "";
        public bool IsSelected { get; set; } = true; // 默认选中
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public partial class MemoryWindow : Window
    {
        private readonly Memory.MemoryManager _manager;
        private readonly Main? _plugin;
        private List<ConversationTurn> _turns = new();
        private bool _allSelected = true;

        public MemoryWindow(Memory.MemoryManager manager, Main? plugin = null)
        {
            InitializeComponent();
            _manager = manager;
            _plugin = plugin;
            if (Application.Current?.MainWindow != null)
                Owner = Application.Current.MainWindow;
            LoadConversations();
        }

        private void LoadConversations()
        {
            if (_plugin == null)
            {
                StatsText.Text = "⚠️ 无法获取聊天记录";
                EmptyHint.Visibility = Visibility.Visible;
                return;
            }

            var history = _plugin.GetMessageHistory();
            _turns = new List<ConversationTurn>();

            // 按问答配对分组
            for (int i = 0; i < history.Count - 1; i++)
            {
                if (history[i].IsUser && !history[i + 1].IsUser)
                {
                    _turns.Add(new ConversationTurn
                    {
                        Index = _turns.Count + 1,
                        UserText = history[i].Content,
                        AiText = history[i + 1].Content,
                        IsSelected = true
                    });
                    i++; // 跳过已配对的 AI 回复
                }
            }

            // 如果最后一条是用户消息（无回复），也加进去
            if (history.Count > 0 && history[^1].IsUser)
            {
                _turns.Add(new ConversationTurn
                {
                    Index = _turns.Count + 1,
                    UserText = history[^1].Content,
                    AiText = "（等待回复…）",
                    IsSelected = false
                });
            }

            ConversationList.ItemsSource = _turns;

            // 统计
            var memCount = _manager?.Count ?? 0;
            StatsText.Text = $"共 {_turns.Count} 次问答　|　记忆 {memCount} 条";

            EmptyHint.Visibility = _turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = "";
        }

        // ===== 全选/取消 =====

        private void BtnToggleAll_Click(object sender, RoutedEventArgs e)
        {
            _allSelected = !_allSelected;
            foreach (var turn in _turns)
                turn.IsSelected = _allSelected;
            ConversationList.Items.Refresh();
            StatusText.Text = _allSelected ? "☑️ 已全选" : "⬜ 已取消全选";
        }

        // ===== 导出 =====

        private void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            if (_plugin == null)
            {
                StatusText.Text = "⚠️ 无法获取数据";
                return;
            }

            var selected = _turns.Where(t => t.IsSelected).ToList();
            if (selected.Count == 0 && (_manager?.Count ?? 0) == 0)
            {
                StatusText.Text = "📭 没有选中任何内容，也没有记忆可导出";
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出聊天记录与记忆",
                Filter = "文本文件|*.txt|所有文件|*.*",
                DefaultExt = ".txt",
                FileName = $"MeiChat记录_{DateTime.Now:yyyyMMdd_HHmm}.txt"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"============================================");
                    sb.AppendLine($"  MeiChat 聊天记录与记忆");
                    sb.AppendLine($"  导出时间: {DateTime.Now:yyyy-MM-dd HH:mm}");
                    sb.AppendLine($"  选中问答: {selected.Count} 条");
                    sb.AppendLine($"============================================");
                    sb.AppendLine();

                    // 第一部分：选中的聊天记录
                    if (selected.Count > 0)
                    {
                        sb.AppendLine($"【聊天记录】");
                        sb.AppendLine();
                        foreach (var turn in selected)
                        {
                            sb.AppendLine($"━━━ 第 {turn.Index} 轮 ━━━");
                            sb.AppendLine($"🧑 我:");
                            sb.AppendLine(turn.UserText);
                            sb.AppendLine();
                            var petName = _plugin?.Config.PetName ?? "芽衣";
                            sb.AppendLine($"🌸 {petName}:");
                            sb.AppendLine(turn.AiText);
                            sb.AppendLine();
                        }
                    }

                    // 第二部分：有意义的记忆
                    if (_manager != null)
                    {
                        var facts = _manager.GetAllFacts()
                            .Where(f => f.Type is "preference" or "project" or "fact" or "user_info")
                            .ToList();
                        if (facts.Count > 0)
                        {
                            sb.AppendLine($"【记忆信息】");
                            sb.AppendLine();
                            foreach (var f in facts.OrderByDescending(f => f.Timestamp))
                            {
                                var typeLabel = f.Type switch
                                {
                                    "preference" => "💙偏好",
                                    "project" => "💚项目",
                                    "fact" => "💜事实",
                                    "user_info" => "❤️用户",
                                    _ => f.Type
                                };
                                sb.AppendLine($"  {typeLabel} | {f.Content}（{f.Timestamp:yyyy-MM-dd HH:mm}）");
                            }
                            sb.AppendLine();
                        }
                    }

                    sb.AppendLine("============================================");
                    sb.AppendLine("  导出完成");

                    File.WriteAllText(dialog.FileName, sb.ToString(), Encoding.UTF8);
                    StatusText.Text = $"✅ 已导出 {selected.Count} 条问答 + 记忆";
                    MessageBox.Show($"已导出到：\n{dialog.FileName}", "导出成功",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"导出失败：{ex.Message}", "错误",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadConversations();
            StatusText.Text = "🔄 已刷新";
        }
    }
}
