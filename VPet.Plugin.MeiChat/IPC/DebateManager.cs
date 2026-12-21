using System.IO;
using System.Text;
using System.Text.Json;
using VPet.Plugin.MeiChat.Agent;

namespace VPet.Plugin.MeiChat.IPC
{
    /// <summary>辩论中一条消息</summary>
    public class DebateMessage
    {
        public string PetId { get; set; } = "";
        public string PetName { get; set; } = "";
        public string Content { get; set; } = "";
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    /// <summary>辩论状态 — 从辩论记录文件重建</summary>
    public class DebateSession
    {
        public string Topic { get; set; } = "";
        public bool IsActive { get; set; }
        public DateTime StartTime { get; set; } = DateTime.Now;
        public List<DebateMessage> Messages { get; } = new();
        public Dictionary<string, string> UserStances { get; } = new();
        public List<string> Participants { get; } = new();
        /// <summary>各桌宠的预设立场（petName -> preset）</summary>
        public Dictionary<string, string> Presets { get; } = new();

        /// <summary>
        /// 获取辩论上下文（注入AI提示词）
        /// 读取辩论记录文件获得完整的发言历史
        /// </summary>
        public string GetContext(string myPetName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"\n===== 辩论进行中 =====");
            sb.AppendLine($"主题: {Topic}");
            sb.AppendLine($"参与者: {string.Join(", ", Participants)}");
            sb.AppendLine($"你（{myPetName}）是参与者之一。");
            if (Presets.Count > 0)
            {
                sb.AppendLine("各方立场:");
                foreach (var p in Presets)
                {
                    var tag = p.Key == myPetName ? "（你）" : "";
                    sb.AppendLine($"  {p.Key}{tag}: {p.Value}");
                }
            }
            sb.AppendLine("\n===== 完整辩论记录（按时间顺序）=====");
            foreach (var m in Messages)
            {
                var who = m.PetName == myPetName ? $"你（{m.PetName}）" : m.PetName;
                sb.AppendLine($"  [{who}] {m.Content}");
                sb.AppendLine(); // 空行分隔，方便 AI 区分不同发言
            }
            sb.AppendLine("===== 辩论记录结束 =====\n");

            if (UserStances.Count > 0)
            {
                sb.AppendLine("用户立场:");
                foreach (var s in UserStances)
                    sb.AppendLine($"  {s.Value}");
            }

            // 自然辩论流程
            sb.AppendLine($"\n作为{myPetName}，请用 debate_speak 工具发表你的辩论观点。");
            sb.AppendLine("辩论流程：");
            sb.AppendLine("- 首发你的观点 → 对方反驳 → 你再反驳 → ... 循环");
            sb.AppendLine("- 每次都要针对对方最新的发言进行反驳或补充");
            sb.AppendLine("- 当双方的主要观点都表达完了，可以询问用户是否需要继续辩论");
            sb.AppendLine("- 只有用户说「停」「结束」「不辩了」时才结束辩论");
            return sb.ToString();
        }

        /// <summary>保存辩论记录到文件（供另一个实例读取完整历史）</summary>
        public void SaveTranscript(string filePath)
        {
            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var data = new
                {
                    topic = Topic,
                    startTime = StartTime,
                    participants = Participants,
                    presets = Presets,
                    userStances = UserStances,
                    messages = Messages.Select(m => new
                    {
                        petId = m.PetId,
                        petName = m.PetName,
                        content = m.Content,
                        timestamp = m.Timestamp
                    }).ToList()
                };
                File.WriteAllText(filePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>从辩论记录文件恢复状态</summary>
        public static DebateSession? LoadTranscript(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return null;
                var json = File.ReadAllText(filePath);
                var data = JsonSerializer.Deserialize<JsonElement>(json);
                if (data.ValueKind == JsonValueKind.Null) return null;

                var session = new DebateSession
                {
                    Topic = data.GetProperty("topic").GetString() ?? "",
                    IsActive = true,
                    StartTime = data.GetProperty("startTime").GetDateTime()
                };

                if (data.TryGetProperty("participants", out var participants))
                {
                    foreach (var p in participants.EnumerateArray())
                        session.Participants.Add(p.GetString() ?? "");
                }

                if (data.TryGetProperty("presets", out var presets))
                {
                    foreach (var p in presets.EnumerateObject())
                        session.Presets[p.Name] = p.Value.GetString() ?? "";
                }

                if (data.TryGetProperty("userStances", out var stances))
                {
                    foreach (var s in stances.EnumerateObject())
                        session.UserStances[s.Name] = s.Value.GetString() ?? "";
                }

                if (data.TryGetProperty("messages", out var messages))
                {
                    foreach (var m in messages.EnumerateArray())
                    {
                        session.Messages.Add(new DebateMessage
                        {
                            PetId = m.GetProperty("petId").GetString() ?? "",
                            PetName = m.GetProperty("petName").GetString() ?? "",
                            Content = m.GetProperty("content").GetString() ?? "",
                            Timestamp = m.GetProperty("timestamp").GetDateTime()
                        });
                    }
                }

                return session;
            }
            catch { return null; }
        }
    }

    /// <summary>辩论管理器 — 使用专用辩论记录文件进行通信</summary>
    public class DebateManager
    {
        private readonly IpcManager _ipc;
        private readonly Main _plugin;
        private DebateSession? _current;
        private readonly object _lock = new();
        private DateTime _myLastResponseTime = DateTime.MinValue;

        // 辩论记录文件路径（每个辩论主题一个文件）
        private static readonly string DebateDir = Path.Combine(Path.GetTempPath(), "MeiChat_Ipc");
        private string DebateFilePath => Path.Combine(DebateDir, $"debate_active.json");

        public DebateSession? Current { get { lock (_lock) return _current; } }
        public bool IsInDebate { get { lock (_lock) return _current?.IsActive ?? false; } }

        public DebateManager(IpcManager ipc, Main plugin)
        {
            _ipc = ipc;
            _plugin = plugin;
            _ipc.OnMessageReceived += OnIpcMessage;
        }

        private void OnIpcMessage(IpcMessage msg)
        {
            switch (msg.Type)
            {
                case "debate_start":
                    lock (_lock)
                    {
                        // 读取辩论记录文件恢复完整状态
                        _current = DebateSession.LoadTranscript(DebateFilePath);
                        if (_current == null)
                        {
                            _current = new DebateSession { Topic = msg.Topic, IsActive = true };
                        }
                        _current.IsActive = true;

                        // 参与者：自己 + 消息发起方 + 已知 peers
                        var allPeers = new[] { _ipc.PetName, msg.PetName }
                            .Concat(_ipc.Peers.Select(p => p.PetName))
                            .Distinct();
                        foreach (var p in allPeers)
                        {
                            if (!_current.Participants.Contains(p))
                                _current.Participants.Add(p);
                        }
                        if (!string.IsNullOrWhiteSpace(msg.Content) && !_current.Presets.ContainsKey(msg.PetName))
                            _current.Presets[msg.PetName] = msg.Content;
                    }
                    _plugin.MW.Dispatcher.Invoke(() =>
                    {
                        _plugin.MW.Main.Say($"📢 辩论开始！主题：{msg.Topic}");
                    });
                    if (msg.PetId != _ipc.PetId)
                    {
                        System.Threading.Thread.Sleep(1000);
                        QueueDebateResponse(topic: msg.Topic, preset: msg.Content);
                    }
                    break;

                case "debate_msg":
                    lock (_lock)
                    {
                        // 先检查是否已被其它消息重建了 session
                        if (_current == null || !_current.IsActive)
                        {
                            // 尝试从辩论记录文件恢复
                            _current = DebateSession.LoadTranscript(DebateFilePath);
                            if (_current == null) return;
                            _current.IsActive = true;
                        }

                        _current.Messages.Add(new DebateMessage
                        {
                            PetId = msg.PetId,
                            PetName = msg.PetName,
                            Content = msg.Content,
                            Timestamp = msg.Timestamp
                        });
                        if (!_current.Participants.Contains(msg.PetName))
                            _current.Participants.Add(msg.PetName);

                        // 每次新消息都保存到辩论记录文件，同步给另一个实例
                        _current.SaveTranscript(DebateFilePath);
                    }
                    if (msg.PetId != _ipc.PetId)
                        QueueDebateResponse();
                    break;

                case "user_support":
                    lock (_lock) { _current?.UserStances.TryAdd(msg.TargetPetId, msg.Content); }
                    _plugin.MW.Dispatcher.Invoke(() =>
                        _plugin.MW.Main.Say($"🙋 {msg.Content}"));
                    break;

                case "debate_end":
                    lock (_lock) { _current = null; }
                    CleanupDebateFile();
                    _plugin.MW.Dispatcher.Invoke(() =>
                        _plugin.MW.Main.Say("🛑 辩论已结束，感谢各位的精彩发言~"));
                    break;

                case "user_say":
                    _plugin.MW.Dispatcher.Invoke(() =>
                        _plugin.MW.Main.Say($"📨 [{msg.PetName}说] {msg.Content}"));
                    break;
            }
        }

        /// <summary>开始辩论</summary>
        public void StartDebate(string topic, string preset = "")
        {
            CleanupDebateFile(); // 清理旧辩论记录

            lock (_lock)
            {
                _current = new DebateSession { Topic = topic, IsActive = true };
                _current.Participants.AddRange(new[] { _ipc.PetName }
                    .Concat(_ipc.Peers.Select(p => p.PetName))
                    .Distinct());
                if (!string.IsNullOrWhiteSpace(preset))
                    _current.Presets[_ipc.PetName] = preset;
                _current.SaveTranscript(DebateFilePath);
            }
            _plugin.MW.Dispatcher.Invoke(() =>
                _plugin.MW.Main.Say($"🎯 辩论开始！主题：{topic}\n输入 /辩论 查看状态，/支持 <立场> 表态"));

            _ipc.Send(new IpcMessage { Type = "debate_start", Topic = topic, Content = preset });
        }

        /// <summary>辩论中发言并广播给其他实例</summary>
        public void Speak(string content)
        {
            lock (_lock)
            {
                if (_current == null || !_current.IsActive) return;
                _current.Messages.Add(new DebateMessage
                {
                    PetId = _ipc.PetId,
                    PetName = _ipc.PetName,
                    Content = content,
                    Timestamp = DateTime.Now
                });
                // 每次发言都持久化到辩论记录文件
                _current.SaveTranscript(DebateFilePath);
            }
            _myLastResponseTime = DateTime.Now;
            _ipc.Send(new IpcMessage { Type = "debate_msg", Content = content });
        }

        /// <summary>用户支持某方</summary>
        public void UserSupport(string petId, string stance)
        {
            lock (_lock) { _current?.UserStances.TryAdd(petId, stance); }
            _ipc.Send(new IpcMessage { Type = "user_support", TargetPetId = petId, Content = stance });
        }

        /// <summary>获取辩论摘要</summary>
        public string GetSummary()
        {
            lock (_lock)
            {
                if (_current == null || !_current.IsActive)
                {
                    // 尝试从文件恢复
                    _current = DebateSession.LoadTranscript(DebateFilePath);
                    if (_current == null || !_current.IsActive)
                        return "📭 没有进行中的辩论";
                }
                var sb = new StringBuilder();
                sb.AppendLine($"📢 辩论：{_current.Topic}");
                sb.AppendLine($"参与者: {string.Join(", ", _current.Participants)}");
                sb.AppendLine($"已发言: {_current.Messages.Count} 条");
                if (_current.UserStances.Count > 0)
                {
                    foreach (var s in _current.UserStances)
                        sb.AppendLine($"用户: {s.Value}");
                }
                return sb.ToString();
            }
        }

        /// <summary>结束辩论</summary>
        public void Stop()
        {
            lock (_lock) { _current = null; }
            CleanupDebateFile();
            _ipc.Send(new IpcMessage { Type = "debate_end" });
        }

        /// <summary>清理辩论记录文件</summary>
        private void CleanupDebateFile()
        {
            try { if (File.Exists(DebateFilePath)) File.Delete(DebateFilePath); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        // ===== 辩论自动回应 =====

        private void QueueDebateResponse(string? topic = null, string? preset = null)
        {
            var sinceLast = (DateTime.Now - _myLastResponseTime).TotalSeconds;
            if (sinceLast < 3)
                return;

            string prompt;
            lock (_lock)
            {
                if (_current == null || !_current.IsActive) return;
                var context = _current.GetContext(_ipc.PetName);
                if (topic != null)
                {
                    var stance = !string.IsNullOrWhiteSpace(preset) ? $"，你的立场是：{preset}" : "";
                    prompt = $"[辩论]\n{context}\n辩论主题「{topic}」{stance}\n现在轮到你发言了，请用 debate_speak 发表你的观点。";
                }
                else
                {
                    prompt = $"[辩论]\n{context}\n对方刚刚发表了上述观点，现在轮到你反驳了！请用 debate_speak 工具发表你的反驳或补充。";
                }
            }

            foreach (var api in _plugin.MW.TalkAPI)
            {
                if (api is DeepSeekTalkBox talkBox)
                {
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => talkBox.Responded(prompt));
                    break;
                }
            }
        }
    }
}
