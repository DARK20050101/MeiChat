using System;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VPet_Simulator.Windows.Interface;
using VPet.Plugin.MeiChat.Agent.Tools;
using VPet.Plugin.MeiChat.Models;
using VPet.Plugin.MeiChat.Views;

namespace VPet.Plugin.MeiChat
{
    public class DeepSeekTalkBox : TalkBox
    {
        private readonly Main _plugin;
        public override string APIName => $"DeepSeek-{_plugin.Config.PetName}";

        private TextBox? _inputBox;
        private Button? _sendBtn;
        private DateTime _lastBubbleUpdate = DateTime.MinValue;
        private volatile int _requestId;
        private volatile bool _isProcessing;
        private CancellationTokenSource? _cts;

        // ===== 辩论队列：防止 AI 被 IPC 消息打断 =====
        private readonly Queue<string> _pendingDebateResponses = new();
        private volatile bool _isProcessingDebateQueue;
        private DateTime _lastDebateResponseTime = DateTime.MinValue;

        // Agent 模式 3 小时提醒
        private DateTime _agentModeStartTime = DateTime.MinValue;
        private bool _pendingModeChoice = false;

        public DeepSeekTalkBox(Main plugin) : base(plugin)
        {
            _plugin = plugin;
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, EventArgs e)
        {
            _inputBox = GetField<TextBox>("tbTalk");
            _sendBtn = GetField<Button>("Send");

            if (_inputBox != null)
            {
                _inputBox.KeyDown += OnInputKeyDown;
                _inputBox.PreviewKeyDown += OnPreviewInputKeyDown;
            }

            SetupAgentCommandConfirmation();
        }

        private void SetupAgentCommandConfirmation()
        {
            RunCommandTool.RequestConfirmation = (command, isDestructive) =>
            {
                if (_plugin.IsAutoMode && !isDestructive)
                    return true;

                var result = _plugin.MW.Dispatcher.Invoke(() =>
                    ConfirmDialog.Show(command, isDestructive));

                if (result.AutoMode)
                {
                    _plugin.IsAutoMode = true;
                    _plugin.MW.Main.Say("🚀 自动模式已开启，后续命令将自动执行（危险操作除外）");
                }

                return result.Allowed;
            };
        }

        private void OnPreviewInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || Keyboard.IsKeyDown(Key.LeftShift))
                return;
            e.Handled = true;
            DoSend();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || Keyboard.IsKeyDown(Key.LeftShift))
                return;
            e.Handled = true;
            DoSend();
        }

        private void DoSend()
        {
            if (_inputBox == null) return;
            var text = _inputBox.Text;
            if (string.IsNullOrWhiteSpace(text)) return;
            _inputBox.Text = "";
            System.Threading.Tasks.Task.Run(() => Responded(text));
        }

        /// <summary>人性化思考提示词（仅任务型操作时显示，纯闲聊不显示）</summary>
        private string PickThinkingPhrase(string userInput)
        {
            var input = userInput.ToLower();

            // 拖放文件或分析文件优先
            if (input.StartsWith("帮我分析这个文件") || input.Contains("分析") && input.Contains("文件"))
                return RandomOf("让我看看这个文件~", "来咯，我看看里面写了什么~", "嗯我读一下~");

            // 明确的场景匹配
            if (input.Contains("http") || input.Contains("网页") || input.Contains("网址") || input.Contains("链接"))
                return RandomOf("让我看看有什么好看的~", "哎呀，我看看这个网页...", "来咯，帮你看看~");

            if (input.Contains("编译") || input.Contains("运行") || input.Contains("build"))
                return RandomOf("正在请图灵老祖出山...", "我来跑一下看看~", "好嘞，运行一波！");

            if (input.Contains("写") || input.Contains("创建") || input.Contains("新建") || input.Contains("生成"))
                return RandomOf("可给我累坏了...开玩笑的，马上好！", "来咯，写一个~", "好嘞，这就安排上！");

            if (input.Contains("改") || input.Contains("修") || input.Contains("修复") || input.Contains("编辑"))
                return RandomOf("让我看看哪里不对...", "找到问题了，改一下就好~", "小问题，我来修修~");

            if (input.Contains("搜") || input.Contains("找") || input.Contains("查") || input.Contains("搜索"))
                return RandomOf("我找找看...", "让我翻一翻~", "嗯我来查查~");

            if (input.Contains("睡觉") || input.Contains("晚安") || input.Contains("睡"))
                return RandomOf("晚安呀~", "好梦！", "明天见~");

            if (input.Contains("起床") || input.Contains("早安"))
                return RandomOf("早安！", "起来啦~", "早上好呀~");

            // 纯闲聊 → 不显示思考短语
            return "";
        }

        private static string RandomOf(params string[] options)
            => options[Random.Shared.Next(options.Length)];

        private T? GetField<T>(string name) where T : class
        {
            var f = typeof(TalkBox).GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f?.GetValue(this) as T;
        }

        public override void Setting() => _plugin.Setting();

        public override void Responded(string text)
        {
            var myId = Interlocked.Increment(ref _requestId);
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return;

                // ===== 辩论消息：不取消当前 AI，排队等候 =====
                if (_plugin.Debate?.IsInDebate == true && (
                    text.StartsWith("针对") || text.StartsWith("辩论主题") ||
                    _isProcessing)) // 如果 AI 正在处理，任何辩论消息都排队
                {
                    if (_isProcessing)
                    {
                        // AI 正在思考中 → 排队，等当前回答完成后再处理
                        EnqueueDebateResponse(text);
                        return;
                    }
                    // AI 空闲中 → 直接处理，但要过最小间隔
                    var waitMs = (int)(3000 - (DateTime.Now - _lastDebateResponseTime).TotalMilliseconds);
                    if (waitMs > 0 && waitMs < 3000)
                        System.Threading.Thread.Sleep(waitMs);
                }

                // 如果有正在处理的任务，打断它（仅非辩论消息）
                if (_isProcessing)
                {
                    _cts?.Cancel();
                    _cts = null;
                    _plugin.MW.Main.Say("我还在想上次的，先处理你这次的吧~");
                    System.Threading.Thread.Sleep(300);
                }
                _isProcessing = true;
                _plugin.IsAiProcessing = true;
                _cts = new CancellationTokenSource();
                var localCts = _cts;
                var cmd = text.Trim().ToLower();

                // ===== 处理待定的模式选择 =====
                if (_pendingModeChoice)
                {
                    _pendingModeChoice = false;
                    if (cmd == "1")
                    {
                        _agentModeStartTime = DateTime.Now;
                        _plugin.MW.Main.Say("✅ 继续思考模式，已重新计时。");
                    }
                    else if (cmd == "2")
                    {
                        _plugin.IsAgentMode = false;
                        _plugin.MW.Main.Say("💬 已退出思考模式，回到日常聊天。");
                    }
                    else
                    {
                        _pendingModeChoice = true; // 再问一次
                        _plugin.MW.Main.Say("输入 1 继续思考模式，输入 2 切换回日常聊天。");
                    }
                    return;
                }

                // ===== 指令处理 =====
                if (cmd == "/agent" || cmd == "/思考")
                {
                    ToggleAgentMode();
                    return;
                }
                if (cmd.StartsWith("/debate") || cmd.StartsWith("/辩论") ||
                    cmd.StartsWith("/support") || cmd.StartsWith("/支持"))
                {
                    HandleDebateCommand(text);
                    return;
                }
                if (cmd.StartsWith("/talk") || cmd.StartsWith("/对话") || cmd.StartsWith("/闲聊"))
                {
                    HandleChatCommand(text);
                    return;
                }
                if (cmd == "/end" || cmd == "/结束")
                {
                    // 判断当前在辩论还是闲聊中
                    if (_plugin.Debate?.IsInDebate == true)
                    {
                        _plugin.Debate.Stop();
                        _plugin.MW.Main.Say("🛑 辩论已结束~");
                    }
                    else if (_plugin.MultiChat?.IsActive == true)
                    {
                        _plugin.MultiChat.Stop();
                        _plugin.MW.Main.Say("💬 聊天已结束~");
                    }
                    else
                        _plugin.MW.Main.Say("📭 当前没有进行中的辩论或闲聊");
                    return;
                }
                if (cmd == "/ui" || cmd == "/window" || cmd == "/long" || cmd == "/长框")
                {
                    _plugin.MW.Dispatcher.Invoke(() => _plugin.OpenChatWindow());
                    return;
                }
                if (cmd == "/reset-workdir" || cmd == "/重置目录")
                {
                    var defaultDir = AppConfig.GetDefaultWorkingDirectory();
                    _plugin.Config.WorkingDirectory = defaultDir;
                    _plugin.Config.Save();
                    _plugin.MW.Main.Say($"✅ 工作目录已重置为默认路径:\n{defaultDir}");
                    return;
                }
                if (cmd == "/quiet" || cmd == "/安静")
                {
                    _plugin.Config.QuietMode = !_plugin.Config.QuietMode;
                    _plugin.Config.Save();
                    if (_plugin.Config.QuietMode)
                    {
                        _plugin.Proactive?.SetQuiet(3);
                        _plugin.MW.Main.Say("好的，我已进入安静模式，不会再主动说话~想恢复的话输入 /唤醒 或 /speak");
                    }
                    else
                    {
                        _plugin.MW.Main.Say("安静模式已关闭~我又可以主动说话啦！");
                    }
                    return;
                }
                if (cmd == "/speak" || cmd == "/唤醒" || cmd == "/取消安静")
                {
                    _plugin.Config.QuietMode = false;
                    _plugin.Config.Save();
                    _plugin.MW.Main.Say("好的，我回来了~以后会继续主动和你说话的！");
                    return;
                }
                if (cmd == "/stats" || cmd == "/统计")
                {
                    var stats = _plugin.Stats.GetSummary();
                    var memCount = _plugin.Memory?.Count ?? 0;
                    _plugin.MW.Main.Say($"{stats}\n记忆条数: {memCount}");
                    return;
                }
                if (cmd == "/memory" || cmd == "/记忆")
                {
                    _plugin.MW.Dispatcher.Invoke(() => _plugin.OpenMemoryWindow());
                    return;
                }
                if (cmd == "/mod")
                {
                    _plugin.MW.Dispatcher.Invoke(() => _plugin.OpenModWindow());
                    return;
                }
                if (cmd == "/clear" || cmd == "/清空")
                {
                    _plugin.ClearHistory();
                    _plugin.ResetAgentEngine();
                    _plugin.MW.Main.Say("✅ 已清空对话历史");
                    return;
                }
                if (cmd == "/help" || cmd == "/帮助")
                {
                    ShowHelp();
                    return;
                }
                if (cmd == "/auto" || cmd == "/自动")
                {
                    ToggleAutoMode();
                    return;
                }
                if (cmd == "/chat" || cmd == "/聊天")
                {
                    if (_plugin.IsAgentMode)
                    {
                        _plugin.IsAgentMode = false;
                        _agentModeStartTime = DateTime.MinValue;
                        _plugin.MW.Main.Say("已退出思考模式，回到日常聊天。");
                    }
                    return;
                }

                // ===== 3 小时提醒检查 =====
                if (_plugin.IsAgentMode && _agentModeStartTime != DateTime.MinValue)
                {
                    if ((DateTime.Now - _agentModeStartTime).TotalHours >= 3)
                    {
                        _pendingModeChoice = true;
                        _plugin.MW.Main.Say("你已经处于思考模式 3 小时了，是否继续？\n输入 1 继续思考模式，输入 2 切换回日常聊天。");
                        return;
                    }
                }

                // ===== 辩论/闲聊结束判断 =====
                if (cmd == "/end" || cmd == "/结束" ||
                    cmd.Contains("不辩了") || cmd.Contains("结束辩论") ||
                    cmd == "停" || cmd == "停止" || cmd.Contains("不聊了") || cmd.Contains("结束闲聊"))
                {
                    if (_plugin.Debate?.IsInDebate == true)
                    {
                        _plugin.Debate.Stop();
                        _plugin.MW.Main.Say("🛑 辩论已结束~");
                        return;
                    }
                    if (_plugin.MultiChat?.IsActive == true)
                    {
                        _plugin.MultiChat.Stop();
                        _plugin.MW.Main.Say("💬 聊天已结束~");
                        return;
                    }
                }

                // ===== 桌宠控制指令（直接执行，不依赖 AI 是否调用工具） =====
                var lowerText = text.Trim().ToLower();
                if (lowerText.Contains("起床") || lowerText is "早安" or "醒醒" or "快起床" or "起床了" || lowerText.Contains("醒过来"))
                {
                    _plugin.MW.Dispatcher.Invoke(() =>
                    {
                        var main = _plugin.MW.Main;
                        // 彻底唤醒：停止睡眠、恢复状态、播放起床动画
                        main.DisplaySleep(false);
                        main.State = VPet_Simulator.Core.Main.WorkingState.Nomal;
                        main.DisplayDefault();
                        main.Say($"🌅 早安！{_plugin.Config.PetName}起来了~");
                    });
                    return;
                }
                if (lowerText.Contains("睡觉") || lowerText.Contains("晚安") || lowerText.Contains("困了"))
                {
                    _plugin.MW.Dispatcher.Invoke(() =>
                    {
                        var main = _plugin.MW.Main;
                        // 先停止工作再睡觉
                        if (main.State == VPet_Simulator.Core.Main.WorkingState.Work)
                        {
                            Agent.WorkHelper.StopWorkAndReset(main);
                        }
                        main.DisplaySleep(true);
                        main.Say("😴 晚安~做个好梦！");
                    });
                    return;
                }

                // ===== 处理消息 =====
                _plugin.Proactive?.NotifyInteraction();

                if (_plugin.IsAgentMode)
                    HandleAgentMessage(text, localCts.Token);
                else
                    HandleMessage(text, localCts.Token);
            }
            catch (Exception ex)
            {
                _plugin.MW.Main.Say($"⚠️ {ex.Message}");
            }
            finally
            {
                _cts?.Dispose();
                if (myId == _requestId)
                {
                    _isProcessing = false;
                    _plugin.IsAiProcessing = false;
                    ProcessPendingDebateQueue();
                }
            }
        }

        // ===== 辩论消息队列（防止 AI 被打断） =====

        /// <summary>将辩论消息加入队列，等当前 AI 处理完成后再执行</summary>
        private void EnqueueDebateResponse(string text)
        {
            lock (_pendingDebateResponses)
            {
                // 如果队列已有一条待处理消息，用新消息替换（只保留最新的辩论上下文）
                // 避免堆积：辩论中只需要响应最新的一条对方发言
                if (_pendingDebateResponses.Count > 0)
                {
                    _pendingDebateResponses.Clear();
                }
                _pendingDebateResponses.Enqueue(text);
            }
        }

        /// <summary>AI 空闲时处理辩论队列中的消息</summary>
        private void ProcessPendingDebateQueue()
        {
            if (_isProcessingDebateQueue) return;
            if (!_plugin.Debate?.IsInDebate == true) return;

            string? nextText;
            lock (_pendingDebateResponses)
            {
                if (_pendingDebateResponses.Count == 0) return;
                nextText = _pendingDebateResponses.Dequeue();
                _isProcessingDebateQueue = true;
            }

            try
            {
                // 确保最小间隔
                var waitMs = (int)(3000 - (DateTime.Now - _lastDebateResponseTime).TotalMilliseconds);
                if (waitMs > 0 && waitMs < 3000)
                    System.Threading.Thread.Sleep(waitMs);

                // 递归调用 Responded，此时 _isProcessing=false，不会再排队
                _lastDebateResponseTime = DateTime.Now;
                Responded(nextText);
            }
            finally
            {
                _isProcessingDebateQueue = false;
                // 检查是否还有更多排队消息
                lock (_pendingDebateResponses)
                {
                    if (_pendingDebateResponses.Count > 0)
                        System.Threading.ThreadPool.QueueUserWorkItem(_ => ProcessPendingDebateQueue());
                }
            }
        }

        // ===== Agent 模式切换 =====

        private void ToggleAgentMode()
        {
            _plugin.IsAgentMode = !_plugin.IsAgentMode;
            if (_plugin.IsAgentMode)
            {
                _agentModeStartTime = DateTime.Now;
                _pendingModeChoice = false;
                _plugin.InitializeAgentEngine();
                if (_plugin.AgentEngine == null)
                {
                    _plugin.IsAgentMode = false;
                    _plugin.MW.Main.Say("⚠️ 请先在设置中配置 API Key");
                    return;
                }
                var autoStatus = _plugin.IsAutoMode ? "（自动模式已开启）" : "";
                _plugin.MW.Main.Say($"思考模式已开启！{autoStatus}\n我可以帮你读代码、改文件、执行命令。\n3 小时后我会提醒你确认是否继续。\n输入 /chat 可随时退出。");
            }
            else
            {
                _agentModeStartTime = DateTime.MinValue;
                _pendingModeChoice = false;
                _plugin.MW.Main.Say("已退出思考模式，回到日常聊天。");
            }
        }

        private void ToggleAutoMode()
        {
            _plugin.IsAutoMode = !_plugin.IsAutoMode;
            var status = _plugin.IsAutoMode ? "开启" : "关闭";
            _plugin.MW.Main.Say($"自动模式已{status}\n" +
                (_plugin.IsAutoMode
                    ? "命令自动执行，危险操作仍需确认"
                    : "每次执行命令前都会询问你"));
        }

        // ===== 思考模式（工具可用） =====

        private string FormatToolCall(string name, string argsJson)
        {
            try
            {
                var args = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(argsJson);
                return name switch
                {
                    "read_file" => $"📖 读取文件: {args?.GetValueOrDefault("path") ?? "?"}",
                    "write_file" => $"✏️ 写入文件: {args?.GetValueOrDefault("path") ?? "?"}",
                    "edit_file" => $"🔧 修改文件: {args?.GetValueOrDefault("path") ?? "?"}",
                    "list_directory" => $"📂 查看目录: {args?.GetValueOrDefault("path") ?? "."}",
                    "search_code" => $"🔍 搜索: {args?.GetValueOrDefault("query") ?? "?"}",
                    "run_command" => $"⚡ {args?.GetValueOrDefault("command") ?? "执行命令"}",
                    "read_webpage" => $"🌐 阅读: {args?.GetValueOrDefault("url") ?? "?"}",
                    "search_web" => $"🔎 搜索: {args?.GetValueOrDefault("query") ?? "?"}",
                    "remember" => $"🧠 记住: {args?.GetValueOrDefault("content") ?? "?"}",
                    "read_memories" => $"🧠 查看记忆",
                    "open_memory_window" => $"📋 打开记忆窗口",
                    "control_pet" => $"🎮 {args?.GetValueOrDefault("action") ?? "操作桌宠"}",
                    "get_stats" => $"📊 查看统计",
                    "set_pet_name" => $"✏️ 改名: {args?.GetValueOrDefault("name") ?? "?"}",
                    "show_chat_history" => $"💬 查看历史记录",
                    "debate_speak" => $"🎯 辩论发言",
                    "call_mod_function" => $"🔌 调用 Mod: {args?.GetValueOrDefault("mod_name") ?? "?"}.{args?.GetValueOrDefault("function_name") ?? "?"}",
                    "play_mod_content" => $"🎬 Mod 动画: {args?.GetValueOrDefault("mod_name") ?? "?"} - {args?.GetValueOrDefault("action") ?? "?"}",
                    "start_activity" => $"📋 活动: {args?.GetValueOrDefault("type") ?? "?"} #{args?.GetValueOrDefault("number") ?? "?"}",
                    _ => $"🔧 {name}"
                };
            }
            catch { return $"🔧 {name}"; }
        }

        private bool EnsureEngineReady()
        {
            _plugin.InitializeAgentEngine();
            if (_plugin.Config == null || string.IsNullOrWhiteSpace(_plugin.Config.ApiKey))
            {
                _plugin.MW.Main.Say("⚠️ 请先在设置中配置 API Key");
                return false;
            }
            if (_plugin.AgentEngine == null)
            {
                _plugin.MW.Main.Say("⚠️ AI 引擎尚未就绪，请在 Mod 管理中点「保存设置」重试");
                return false;
            }
            return true;
        }

        private void HandleMessageCore(string text, bool showThinking, CancellationToken ct = default)
        {
            var engine = _plugin.AgentEngine!;
            engine.WorkingDirectory = _plugin.GetWorkingDirectory();

            var isDebate = _plugin.Debate?.IsInDebate == true && !text.StartsWith("[辩论]");
            var isChat = _plugin.MultiChat?.IsActive == true && !text.StartsWith("[闲聊]");
            var inputText = text;
            if (isDebate)
                inputText = $"[辩论]\n{_plugin.Debate.Current?.GetContext(_plugin.Config.PetName)}\n请发表你的观点:\n{text}";
            else if (isChat)
                inputText = $"[闲聊]\n{_plugin.MultiChat.GetContext()}\n{text}";

            _plugin.AddMessage(true, inputText);

            if (showThinking && !isDebate && !isChat)
            {
                var thinking = PickThinkingPhrase(inputText);
                if (!string.IsNullOrEmpty(thinking))
                    _plugin.MW.Main.Say(thinking);
            }

            Action<string, string>? onTool = null;
            Action<string>? onThink = null;
            if (!isDebate && !isChat)
            {
                onTool = (name, args) => { try { _plugin.MW.Dispatcher.BeginInvoke(() => _plugin.MW.Main.Say(FormatToolCall(name, args))); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); } };
                onThink = (thought) => { try { _plugin.MW.Dispatcher.BeginInvoke(() => _plugin.MW.Main.Say($"💭 {thought}")); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); } };
            }
            engine.OnToolExecution += onTool;
            engine.OnThinking += onThink;

            try
            {
                var result = engine.ExecuteAsync(inputText, ct).GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(result))
                {
                    var finalText = result.TrimStart();
                    _plugin.MW.Main.Say(finalText);
                    if (_plugin.Debate?.IsInDebate == true)
                        _plugin.Debate.Speak(result.TrimStart());
                    else if (_plugin.MultiChat?.IsActive == true)
                        _plugin.MultiChat.Speak(result.TrimStart());
                }
                else
                    _plugin.MW.Main.Say(showThinking ? "嗯，处理完了，有什么需要补充的吗？" : "嗯，处理完了。");
                _plugin.AddMessage(false, result ?? "");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _plugin.ResetAgentEngine();
                _plugin.MW.Main.Say($"抱歉出错了，已恢复状态，可以继续提问。{ex.Message}");
            }
            finally
            {
                engine.OnToolExecution -= onTool;
                engine.OnThinking -= onThink;
            }
        }

        private void HandleAgentMessage(string text, CancellationToken ct = default)
        {
            if (!EnsureEngineReady()) return;
            HandleMessageCore(text, showThinking: true, ct);
        }

        private void HandleMessage(string text, CancellationToken ct = default)
        {
            if (!EnsureEngineReady()) return;
            HandleMessageCore(text, showThinking: false, ct);
        }

        // ===== 辩论功能 =====

        private void HandleDebateCommand(string text)
        {
            var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].ToLower();
            var args = parts.Length > 1 ? parts[1] : "";

            var ipc = _plugin.Ipc;
            var debate = _plugin.Debate;
            if (ipc == null || debate == null)
            {
                _plugin.MW.Main.Say("⚠️ 通信系统未初始化");
                return;
            }

            var isDebate = cmd is "/debate" or "/辩论";
            var isSupport = cmd is "/support" or "/支持";
            var isEnd = cmd is "/end" or "/结束";

            if (isDebate && string.IsNullOrWhiteSpace(args))
            {
                _plugin.MW.Main.Say(debate.GetSummary());
                if (!debate.IsInDebate)
                    _plugin.MW.Main.Say("用法：/辩论 主题：立场\n例：/辩论 AI会取代人类吗：我坚决反对AI");
            }
            else if (isDebate)
            {
                // 解析格式：/辩论 主题：立场 或 主题:立场
                var topic = args;
                var preset = "";
                var colonIdx = args.IndexOfAny(new[] { ':', '：' });
                if (colonIdx > 0)
                {
                    topic = args[..colonIdx].Trim();
                    preset = args[(colonIdx + 1)..].Trim();
                }
                debate.StartDebate(topic, preset);
                var msg = string.IsNullOrEmpty(preset)
                    ? $"🎯 辩论已发起：{topic}"
                    : $"🎯 辩论已发起：{topic}\n你的立场：{preset}";
                _plugin.MW.Main.Say(msg);
            }
            else if (isSupport && !string.IsNullOrWhiteSpace(args))
            {
                var sp = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (sp.Length == 2)
                {
                    debate.UserSupport("", sp[1]);
                    _plugin.MW.Main.Say($"🙋 已记录您的立场：{sp[1]}");
                }
                else
                    _plugin.MW.Main.Say("用法：/支持 <立场> 例：/支持 我觉得AI不会取代人类");
            }
            else if (isEnd)
            {
                if (debate.IsInDebate)
                {
                    debate.Stop();
                    _plugin.MW.Main.Say("🛑 辩论已结束，感谢各位的精彩发言~");
                }
                else
                    _plugin.MW.Main.Say("📭 当前没有进行中的辩论");
            }
        }

        // ===== 多桌宠闲聊 =====

        private void HandleChatCommand(string text)
        {
            var chat = _plugin.MultiChat;
            if (chat == null)
            {
                _plugin.MW.Main.Say("⚠️ 通信系统未初始化");
                return;
            }

            var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var greeting = parts.Length > 1 ? parts[1] : "";

            if (chat.IsActive)
            {
                _plugin.MW.Main.Say(chat.GetSummary());
                return;
            }

            chat.Start(greeting);
        }

        // ===== 帮助 =====

        private void ShowHelp()
        {
            var help = "可用指令（中英文均可）：\n" +
                       "/agent 或 /思考 - 切换思考模式\n" +
                       "/chat 或 /聊天 - 退出思考模式\n" +
                       "/long 或 /长框 - 打开长聊天框\n" +
                       "/memory 或 /记忆 - 管理记忆和聊天记录\n" +
                       "/auto 或 /自动 - 切换自动执行模式\n" +
                       "/clear 或 /清空 - 清空历史\n" +
                       "/quiet 或 /安静 - 切换安静模式（不再主动说话）\n" +
                       "/speak 或 /唤醒 - 退出安静模式\n" +
                       "/reset-workdir 或 /重置目录 - 工作目录重置\n" +
                       "/stats 或 /统计 - 查看 API 统计\n" +
                       "/help 或 /帮助 - 本帮助\n\n" +
                       "日常聊天直接说话，复杂任务我会自动处理。\n" +
                       "/思考 开启后，可读写文件、执行命令。";
            _plugin.MW.Main.Say(help);
        }
    }
}
