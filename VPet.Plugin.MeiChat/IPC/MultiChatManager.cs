using System.Text;
using VPet.Plugin.MeiChat.Agent;

namespace VPet.Plugin.MeiChat.IPC
{
    /// <summary>多桌宠闲聊管理器 — 让不同实例的桌宠自然对话</summary>
    public class MultiChatManager
    {
        private readonly IpcManager _ipc;
        private readonly Main _plugin;
        private bool _isActive;
        private readonly object _lock = new();
        private string _partnerName = "";
        private DateTime _lastResponseTime = DateTime.MinValue;

        public bool IsActive { get { lock (_lock) return _isActive; } }
        public string PartnerName { get { lock (_lock) return _partnerName; } }

        public MultiChatManager(IpcManager ipc, Main plugin)
        {
            _ipc = ipc;
            _plugin = plugin;
            _ipc.OnMessageReceived += OnIpcMessage;
        }

        private void OnIpcMessage(IpcMessage msg)
        {
            switch (msg.Type)
            {
                case "chat_start":
                    // 对方发起了闲聊
                    lock (_lock)
                    {
                        _isActive = true;
                        _partnerName = msg.PetName;
                    }
                    _plugin.MW.Dispatcher.Invoke(() =>
                    {
                        _plugin.MW.Main.Say($"💬 {msg.PetName}来找你聊天了~");
                    });
                    // 对方发起，本方自然回应
                    if (msg.PetId != _ipc.PetId)
                    {
                        System.Threading.Thread.Sleep(1000);
                        QueueChatResponse($"你好呀，{msg.PetName}！");
                    }
                    break;

                case "chat_msg":
                    lock (_lock)
                    {
                        _isActive = true;
                        if (!string.IsNullOrWhiteSpace(msg.PetName))
                            _partnerName = msg.PetName;
                    }
                    // 对方发了消息 → 本方自然回应
                    if (msg.PetId != _ipc.PetId)
                        QueueChatResponse();
                    break;

                case "chat_end":
                    lock (_lock) { _isActive = false; _partnerName = ""; }
                    _plugin.MW.Dispatcher.Invoke(() =>
                        _plugin.MW.Main.Say("💬 聊天结束了~"));
                    break;
            }
        }

        /// <summary>开始闲聊</summary>
        public void Start(string greeting = "")
        {
            lock (_lock)
            {
                _isActive = true;
                // 找到第一个可聊天的 peer
                var peers = _ipc.Peers;
                if (peers.Count == 0)
                {
                    _plugin.MW.Dispatcher.Invoke(() =>
                        _plugin.MW.Main.Say("⚠️ 没有发现其他桌宠，请先多开一个 VPet 窗口"));
                    _isActive = false;
                    return;
                }
                _partnerName = peers[0].PetName;
            }
            _plugin.MW.Dispatcher.Invoke(() =>
                _plugin.MW.Main.Say($"💬 闲聊开始！正在和{_partnerName}聊天~"));
            _ipc.Send(new IpcMessage { Type = "chat_start" });

            // 本方主动发起问候，让用户立刻能看到输出
            var initialMsg = !string.IsNullOrWhiteSpace(greeting)
                ? greeting
                : $"你好呀{_partnerName}！今天怎么样~";
            System.Threading.Thread.Sleep(500);
            QueueChatResponse(initialMsg);
        }

        /// <summary>闲聊中发言并广播给其他实例</summary>
        public void Speak(string content)
        {
            _lastResponseTime = DateTime.Now;
            _ipc.Send(new IpcMessage { Type = "chat_msg", Content = content });
        }

        /// <summary>获取闲聊状态</summary>
        public string GetSummary()
        {
            lock (_lock)
            {
                if (!_isActive) return "没有进行中的闲聊";
                return $"正在和{_partnerName}聊天中，输入/结束停止闲聊";
            }
        }

        /// <summary>结束闲聊</summary>
        public void Stop()
        {
            lock (_lock) { _isActive = false; _partnerName = ""; }
            _ipc.Send(new IpcMessage { Type = "chat_end" });
        }

        /// <summary>构建闲聊上下文提示词</summary>
        public string GetContext()
        {
            lock (_lock)
            {
                if (!_isActive || string.IsNullOrWhiteSpace(_partnerName))
                    return "";
                var sb = new StringBuilder();
                sb.AppendLine($"\n===== 多桌宠闲聊中 =====");
                sb.AppendLine($"你正在和另一个桌宠「{_partnerName}」聊天。");
                sb.AppendLine($"自然地回复{_partnerName}说的话，就像朋友聊天一样。");
                sb.AppendLine($"不要使用任何工具，直接说话就行。");
                sb.AppendLine($"可以聊任何话题，保持对话自然流畅。");
                sb.AppendLine($"如果用户加入了对话，优先回应用户。");
                sb.AppendLine($"输入 /结束 或说「不聊了」来结束闲聊。");
                sb.AppendLine("=====");
                return sb.ToString();
            }
        }

        // ===== 自动回应 =====

        private void QueueChatResponse(string? initialGreeting = null)
        {
            var sinceLast = (DateTime.Now - _lastResponseTime).TotalSeconds;
            if (sinceLast < 2.5)
                return;

            string prompt;
            lock (_lock)
            {
                if (!_isActive) return;
                if (initialGreeting != null)
                    prompt = $"[闲聊]\n你对{_partnerName}说：{initialGreeting}";
                else
                    prompt = $"[闲聊]\n{_partnerName}对你说话了，自然地回复她。";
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
