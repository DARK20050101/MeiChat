using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using VPet_Simulator.Windows.Interface;
using VPet.Plugin.MeiChat.Agent;
using VPet.Plugin.MeiChat.Agent.Tools;
using VPet.Plugin.MeiChat.Memory;
using VPet.Plugin.MeiChat.Models;
using VPet.Plugin.MeiChat.Schedule;
using VPet.Plugin.MeiChat.Views;

namespace VPet.Plugin.MeiChat
{
    internal static class StringExtensions
    {
        public static string SanitizeForPath(this string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(name ?? "default");
            foreach (var c in invalid) sb.Replace(c, '_');
            var result = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? "default" : result;
        }
    }

    public class Main : MainPlugin
    {
        public override string PluginName => "MeiChat";

        public AppConfig Config { get; set; } = new();
        public DeepSeekClient? ApiClient { get; private set; }
        private string _configDir = string.Empty;
        private readonly List<DeepSeekClient.ChatMessage> _messages = new();
        private readonly object _messagesLock = new();
        private bool _talkBoxRegistered;

        // ===== Agent 引擎 =====
        /// <summary>Agent 引擎（lazy init，首次进入 Agent 模式时创建）</summary>
        public AgentEngine? AgentEngine { get; private set; }
        /// <summary>工具注册中心</summary>
        public ToolRegistry? ToolRegistry { get; private set; }

        // ===== 持久化模块 =====
        /// <summary>持久记忆</summary>
        public MemoryManager? Memory { get; private set; }
        /// <summary>作息调度</summary>
        public ScheduleManager? Scheduler { get; private set; }
        /// <summary>主动互动</summary>
        public ProactiveInteraction? Proactive { get; private set; }
        /// <summary>IPC 多实例通信</summary>
        public IPC.IpcManager? Ipc { get; private set; }
        /// <summary>辩论管理器</summary>
        public IPC.DebateManager? Debate { get; private set; }
        /// <summary>多桌宠闲聊管理器</summary>
        public IPC.MultiChatManager? MultiChat { get; private set; }
        /// <summary>Mod 集成管理器</summary>
        public Agent.Tools.ModManager? ModManager { get; private set; }
        /// <summary>API 用量统计</summary>
        public ApiStats Stats { get; private set; } = new();
        /// <summary>AI 正在处理中（防止主动互动打断）</summary>
        public bool IsAiProcessing { get; set; }
        /// <summary>是否处于 Agent 模式</summary>
        public bool IsAgentMode
        {
            get => Config.AgentMode;
            set
            {
                Config.AgentMode = value;
                Config.Save();
            }
        }
        /// <summary>是否自动执行命令</summary>
        public bool IsAutoMode
        {
            get => Config.AutoMode;
            set
            {
                Config.AutoMode = value;
                if (AgentEngine != null) AgentEngine.AutoMode = value;
                Config.Save();
            }
        }

        public Main(IMainWindow mainwin) : base(mainwin)
        {
        }

        /// <summary>
        /// 获取持久化配置目录（%APPDATA%/MeiChat/），重启不丢失
        /// 不依赖 DLL 所在目录（Steam Workshop 会还原该目录导致配置丢失）
        /// </summary>
        private static string GetAppDataConfigDir()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "MeiChat");
        }

        /// <summary>
        /// 从持久化目录加载配置，首次使用时迁移旧配置（DLL 目录下的）
        /// 宠物名由根配置文件 %APPDATA%/MeiChat/MeiChat.config.json 中的 PetName 决定
        /// </summary>
        private static (string configDir, AppConfig config) LoadOrMigrateConfig()
        {
            var appDataBase = GetAppDataConfigDir();

            // 1) 读取根配置获取宠物名（不存在则默认"芽衣"并自动创建）
            var rootConfigPath = Path.Combine(appDataBase, AppConfig.ConfigFileName);
            var petName = "芽衣";
            if (File.Exists(rootConfigPath))
            {
                try
                {
                    var rootJson = File.ReadAllText(rootConfigPath);
                    var rootConfig = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(rootJson);
                    if (rootConfig != null && !string.IsNullOrWhiteSpace(rootConfig.PetName))
                        petName = rootConfig.PetName;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }

            var petFolder = petName.SanitizeForPath();
            var newConfigDir = CombineAndCreate(appDataBase, "pets", petFolder);
            var config = AppConfig.Load(newConfigDir);
            var configPath = Path.Combine(newConfigDir, AppConfig.ConfigFileName);

            // 2) 如果新路径已有配置 → 直接用
            if (File.Exists(configPath))
            {
                config.ConfigDirectory = newConfigDir;
                return (newConfigDir, config);
            }

            // 3) 从旧 DLL 目录迁移（兼容升级）
            var oldBase = Path.GetDirectoryName(typeof(Main).Assembly.Location) ?? AppContext.BaseDirectory;
            var oldConfigPath = Path.Combine(oldBase, "pets", petFolder, AppConfig.ConfigFileName);
            if (!File.Exists(oldConfigPath))
            {
                // 遍历旧 pets/ 目录找第一个有效配置
                var oldPets = Path.Combine(oldBase, "pets");
                if (Directory.Exists(oldPets))
                {
                    foreach (var dir in Directory.GetDirectories(oldPets))
                    {
                        var candidate = Path.Combine(dir, AppConfig.ConfigFileName);
                        if (File.Exists(candidate))
                        {
                            oldConfigPath = candidate;
                            // 从旧目录的宠物名更新
                            var dirName = Path.GetFileName(dir);
                            if (!string.IsNullOrWhiteSpace(dirName))
                                petName = dirName;
                            break;
                        }
                    }
                }
            }

            if (File.Exists(oldConfigPath))
            {
                try
                {
                    var oldJson = File.ReadAllText(oldConfigPath);
                    File.WriteAllText(configPath, oldJson);
                    System.Diagnostics.Debug.WriteLine("[MeiChat] 已从旧路径迁移配置到 %APPDATA%/MeiChat/");
                    config = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(oldJson) ?? config;
                    config.ConfigDirectory = newConfigDir;

                    // 迁移记忆和历史文件
                    var oldDir = Path.GetDirectoryName(oldConfigPath)!;
                    foreach (var f in Directory.GetFiles(oldDir, "*.*"))
                    {
                        var name = Path.GetFileName(f);
                        if (name == AppConfig.ConfigFileName) continue;
                        var dest = Path.Combine(newConfigDir, name);
                        if (!File.Exists(dest))
                            File.Copy(f, dest);
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }

            // 4) 保存根配置（记录宠物名供下次加载）
            try
            {
                if (!Directory.Exists(appDataBase))
                    Directory.CreateDirectory(appDataBase);
                var rootConfig = new AppConfig { PetName = petName };
                File.WriteAllText(rootConfigPath,
                    System.Text.Json.JsonSerializer.Serialize(rootConfig, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            if (string.IsNullOrWhiteSpace(config.WorkingDirectory))
                config.WorkingDirectory = AppConfig.GetDefaultWorkingDirectory();
            config.ConfigDirectory = newConfigDir;
            config.Save();
            return (newConfigDir, config);
        }

        public override void LoadPlugin()
        {
            base.LoadPlugin();

            // 配置目录：使用 %APPDATA%/MeiChat/，不受 Steam Workshop 还原影响
            try { (_configDir, Config) = LoadOrMigrateConfig(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MeiChat] 配置加载失败: {ex.Message}");
                Config = new AppConfig();
                _configDir = GetAppDataConfigDir();
            }

            // 初始化持久模块
            try { Memory = new MemoryManager(_configDir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            try { Scheduler = new ScheduleManager(this, Memory); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            try { Proactive = new ProactiveInteraction(this, Memory); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            try { Stats = new ApiStats(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 初始化 IPC 多实例通信
            try
            {
                var petId = Guid.NewGuid().ToString("N")[..8];
                Ipc = new IPC.IpcManager(petId, Config.PetName);
                Ipc.Start();
                Debate = new IPC.DebateManager(Ipc, this);
                MultiChat = new IPC.MultiChatManager(Ipc, this);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 初始化 Mod 集成管理器（扫描延后到 GameLoaded 中执行）
            try { ModManager = new Agent.Tools.ModManager(this); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 加载历史聊天记录
            try { LoadHistory(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 初始化 API 客户端（核心功能，失败要记录）
            try { InitializeApiClient(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MeiChat] API客户端初始化失败: {ex.Message}");
            }

            // 注册 TalkBox — 如果失败 GameLoaded 会重试
            if (!_talkBoxRegistered)
            {
                try
                {
                    var talkBox = new DeepSeekTalkBox(this);
                    MW.TalkAPI.Add(talkBox);
                    _talkBoxRegistered = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MeiChat] TalkBox注册失败，稍后重试: {ex.Message}");
                }
            }
        }

        public override void GameLoaded()
        {
            base.GameLoaded();

            // 重启后重新从磁盘加载配置（VPet 可能只调 GameLoaded 不调 LoadPlugin）
            try
            {
                var (loadedDir, loadedConfig) = LoadOrMigrateConfig();
                if (!string.IsNullOrWhiteSpace(loadedConfig.ApiKey))
                {
                    _configDir = loadedDir;
                    Config = loadedConfig;
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // EndGame 销毁了 ApiClient，这里重建
            if (ApiClient == null && Config != null && !string.IsNullOrWhiteSpace(Config.ApiKey))
            {
                try
                {
                    InitializeApiClient();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MeiChat] API客户端重初始化失败: {ex.Message}");
                }
            }

            // 启动作息调度和主动互动（游戏加载完成后）
            try { Scheduler?.Start(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            try { Proactive?.Start(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 注册 TalkBox 接入 VPet 原生聊天框
            if (!_talkBoxRegistered)
            {
                try
                {
                    var talkBox = new DeepSeekTalkBox(this);
                    MW.TalkAPI.Add(talkBox);
                    _talkBoxRegistered = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[MeiChat] TalkBox注册失败: {ex.Message}");
                }
            }

            // 注册拖放文件支持
            RegisterFileDrop();

            // 游戏加载完成后，再扫描 Mod（避免启动时卡住）
            try { ModManager?.ScanAndSync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>注册拖放文件到桌宠窗口上的功能</summary>
        private void RegisterFileDrop()
        {
            try
            {
                if (Application.Current?.MainWindow is Window mainWin)
                {
                    mainWin.AllowDrop = true;
                    mainWin.DragEnter += (s, e) =>
                    {
                        if (e.Data.GetDataPresent(DataFormats.FileDrop))
                            e.Effects = DragDropEffects.Copy;
                    };
                    mainWin.Drop += async (s, e) =>
                    {
                        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
                            e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                        {
                            var path = files[0];
                            var name = Path.GetFileName(path);

                            // 告知用户收到文件
                            MW.Main.Say($"收到文件 {name}，让我看看~");

                            // 延迟一下让前一条消息显示
                            await System.Threading.Tasks.Task.Delay(500);

                            // 判断是文件还是文件夹
                            if (File.Exists(path))
                            {
                                var ext = Path.GetExtension(path).ToLower();
                                var textExts = new HashSet<string> {
                                    ".cs", ".py", ".js", ".ts", ".cpp", ".c", ".h", ".java",
                                    ".txt", ".md", ".json", ".xml", ".yaml", ".yml", ".toml",
                                    ".html", ".css", ".scss", ".php", ".rb", ".go", ".rs",
                                    ".sh", ".bat", ".ps1", ".sql", ".cfg", ".ini", ".conf",
                                    ".sln", ".csproj", ".xaml"
                                };

                                if (textExts.Contains(ext))
                                {
                                    var content = await File.ReadAllTextAsync(path);
                                    var maxLen = 3000;
                                    if (content.Length > maxLen)
                                        content = content[..maxLen] + $"\n\n...（文件较长，仅显示前 {maxLen} 字符）";

                                    var msg = $"帮我分析这个文件 {name}，内容如下：\n```\n{content}\n```";
                                    System.Threading.Tasks.Task.Run(() =>
                                    {
                                        try
                                        {
                                            foreach (var api in MW.TalkAPI)
                                            {
                                                if (api is DeepSeekTalkBox talkBox)
                                                {
                                                    talkBox.Responded(msg);
                                                    break;
                                                }
                                            }
                                        }
                                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                                    });
                                }
                                else
                                {
                                    MW.Main.Say($"这是 {name}，我暂时只能分析文本文件哦~");
                                }
                            }
                            else if (Directory.Exists(path))
                            {
                                // 是文件夹：列出结构交给 AI
                                var dirInfo = new DirectoryInfo(path);
                                var dirTree = new System.Text.StringBuilder();
                                dirTree.AppendLine($"项目文件夹: {name}");
                                dirTree.AppendLine($"完整路径: {path}");
                                dirTree.AppendLine();

                                // 列出顶层文件和子文件夹
                                try
                                {
                                    foreach (var d in dirInfo.GetDirectories().Take(20))
                                        dirTree.AppendLine($"  📁 {d.Name}/");
                                    foreach (var f in dirInfo.GetFiles().Take(30))
                                        dirTree.AppendLine($"  📄 {f.Name} ({(f.Length > 1024 ? $"{f.Length / 1024}KB" : $"{f.Length}B")})");
                                }
                                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

                                var msg = $"帮我看看这个项目 {name}，目录结构如下，总结一下这是什么项目：\n```\n{dirTree}\n```";
                                System.Threading.Tasks.Task.Run(() =>
                                {
                                    try
                                    {
                                        foreach (var api in MW.TalkAPI)
                                        {
                                            if (api is DeepSeekTalkBox talkBox)
                                            {
                                                talkBox.Responded(msg);
                                                break;
                                            }
                                        }
                                    }
                                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                                });
                            }
                            else
                            {
                                MW.Main.Say($"没找到这个文件或文件夹...");
                            }
                        }
                    };
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        public override void Setting()
        {
            base.Setting();
            var settingsWindow = new SettingsWindow(Config, OnConfigSaved);
            settingsWindow.Owner = Application.Current?.MainWindow;

            if (settingsWindow.ShowDialog() == true && Config.IsValid())
            {
                OpenChatWindow();
            }
        }

        /// <summary>
        /// 打开或激活聊天窗口
        /// </summary>
        /// <returns>聊天窗口实例（新创建或已存在的）</returns>
        public ChatWindow? OpenChatWindow()
        {
            if (ApiClient == null)
            {
                MessageBox.Show("请先在设置中配置 API Key",
                    "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }

            // 查找是否已有聊天窗口
            foreach (var w in MW.Windows)
            {
                if (w is ChatWindow chatWin)
                {
                    chatWin.Activate();
                    return chatWin;
                }
            }

            // 创建常驻聊天窗口
            var window = new ChatWindow(this);
            window.Closed += (s, e) => MW.Windows.Remove(window);
            MW.Windows.Add(window);
            window.Show();
            return window;
        }

        public void OpenModWindow()
        {
            if (ModManager == null) return;
            var accessor = new Views.ModSettingsWindow.ModManagerAccessor
            {
                GetAll = () => ModManager.GetAllConfigs(),
                Update = (cfg) => ModManager.UpdateConfig(cfg)
            };
            var w = new Views.ModSettingsWindow(accessor);
            w.Owner = Application.Current?.MainWindow;
            w.ShowDialog();
        }

        public MemoryWindow? OpenMemoryWindow()
        {
            if (Memory == null) return null;

            // 如果已有窗口，激活并置前
            foreach (var w in MW.Windows)
            {
                if (w is MemoryWindow memWin)
                {
                    memWin.Activate();
                    memWin.Topmost = true;
                    memWin.Topmost = false; // 置前但不一直保持在最前
                    return memWin;
                }
            }

            // 创建新窗口
            var window = new MemoryWindow(Memory, this);
            window.Closed += (s, e) => MW.Windows.Remove(window);
            MW.Windows.Add(window);

            // 定位到 VPet 主窗口附近，并确保在屏幕范围内
            try
            {
                if (Application.Current?.MainWindow is Window mainWin && mainWin.Visibility == Visibility.Visible)
                {
                    window.Left = mainWin.Left + 30;
                    window.Top = mainWin.Top + 30;
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 确保在屏幕内
            try
            {
                var wa = SystemParameters.WorkArea;
                if (window.Left + window.Width > wa.Right) window.Left = wa.Right - window.Width - 10;
                if (window.Left < wa.Left) window.Left = wa.Left + 10;
                if (window.Top + window.Height > wa.Bottom) window.Top = wa.Bottom - window.Height - 10;
                if (window.Top < wa.Top) window.Top = wa.Top + 10;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            window.Show();
            window.Activate();
            return window;
        }

        public override void Save()
        {
            base.Save();
            Config.Save();
            ModManager?.SaveAll();

            // 保存后确保 API 客户端和 Agent 引擎可用
            // 解决重启后需手动点保存才能调用 API 的问题
            if (ApiClient == null && Config != null && !string.IsNullOrWhiteSpace(Config.ApiKey))
            {
                try { InitializeApiClient(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }
            if (AgentEngine == null && ApiClient != null)
            {
                try { InitializeAgentEngine(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }
        }

        public override void EndGame()
        {
            base.EndGame();
            Proactive?.Stop();
            Proactive?.Dispose();
            Scheduler?.Stop();
            Scheduler?.Dispose();
            Debate?.Stop();
            MultiChat?.Stop();
            Ipc?.Dispose();
            ModManager?.SaveAll();
            Memory?.FlushSaveNow();
            Config.Save();
            ApiClient?.Dispose();
            ApiClient = null;
        }

        // ===== 对话历史（持久化，重启不丢失） =====
        private static readonly string HistoryFileName = "MeiChat.history.json";
        private const int MaxHistory = 100;

        public List<DeepSeekClient.ChatMessage> GetMessageHistory()
        {
            lock (_messagesLock) { return new List<DeepSeekClient.ChatMessage>(_messages); }
        }

        public void AddMessage(bool isUser, string content)
        {
            lock (_messagesLock)
            {
                _messages.Add(new DeepSeekClient.ChatMessage { IsUser = isUser, Content = content });
                while (_messages.Count > MaxHistory) _messages.RemoveAt(0);
            }
            SaveHistory();
        }

        public void ClearHistory()
        {
            lock (_messagesLock) { _messages.Clear(); }
            SaveHistory();
        }

        private void LoadHistory()
        {
            try
            {
                var path = Path.Combine(_configDir, HistoryFileName);
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var loaded = System.Text.Json.JsonSerializer.Deserialize<List<DeepSeekClient.ChatMessage>>(json);
                    if (loaded != null)
                    {
                        lock (_messagesLock) { _messages.AddRange(loaded); }
                    }
                    lock (_messagesLock) { while (_messages.Count > MaxHistory) _messages.RemoveAt(0); }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        private void SaveHistory()
        {
            try
            {
                var path = Path.Combine(_configDir, HistoryFileName);
                string json;
                lock (_messagesLock) { json = System.Text.Json.JsonSerializer.Serialize(_messages); }
                File.WriteAllText(path, json);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        public void ReinitializeApiClient()
        {
            ApiClient?.Dispose();
            InitializeApiClient();
        }

        private void InitializeApiClient()
        {
            if (!string.IsNullOrWhiteSpace(Config.ApiKey))
            {
                var client = new DeepSeekClient(Config.ApiKey, Config.Model,
                    Config.MaxTokens, Config.Temperature, Config.ApiBaseUrl);

                // 用量追踪
                client.OnUsage = (prompt, completion, cacheHit, cacheMiss) =>
                    Stats.RecordUsage(prompt, completion, cacheHit, cacheMiss);

                ApiClient = client;
            }
        }

        // ===== Agent 引擎初始化 =====

        /// <summary>
        /// 初始化 Agent 引擎（需要在 ApiClient 可用时调用）
        /// </summary>
        public void InitializeAgentEngine()
        {
            // 防御性：ApiClient 被销毁了但配置还在，重建
            if (ApiClient == null && Config != null && !string.IsNullOrWhiteSpace(Config.ApiKey))
            {
                try { InitializeApiClient(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }

            if (ApiClient == null) return;

            if (AgentEngine != null) return;

            ToolRegistry = new ToolRegistry();
            var workingDir = GetWorkingDirectory();

            // 注册工具
            ToolRegistry.Register(new ReadFileTool());
            ToolRegistry.Register(new WriteFileTool());
            ToolRegistry.Register(new EditFileTool());
            ToolRegistry.Register(new ListDirectoryTool());
            ToolRegistry.Register(new SearchCodeTool());
            ToolRegistry.Register(new RunCommandTool());
            ToolRegistry.Register(new ReadWebTool());
            //ToolRegistry.Register(new SearchWebTool()); // 联网搜索暂时禁用，需要时可取消注释
            if (Memory != null)
            {
                ToolRegistry.Register(new MemoryTool(Memory));
                ToolRegistry.Register(new ReadMemoryTool(Memory));
            }
            ToolRegistry.Register(new ApiStatsTool(Stats));
            ToolRegistry.Register(new PetControlTool(this));
            ToolRegistry.Register(new SetPetNameTool(this));
            ToolRegistry.Register(new ShowHistoryTool(this));
            ToolRegistry.Register(new OpenMemoryWindowTool(this));
            ToolRegistry.Register(new DebateTool(this));
            ToolRegistry.Register(new EndDebateTool(this));

            // ===== Mod 集成工具 =====
            if (ModManager != null)
            {
                ToolRegistry.Register(new Agent.Tools.CallModFunctionTool(ModManager));
                ToolRegistry.Register(new Agent.Tools.PlayModContentTool(this, ModManager));
                ToolRegistry.Register(new Agent.Tools.ActivityTool(this));
            }

            // ===== MCP 服务器管理工具 =====
            try
            {
                var mcpManager = new MCP.McpPackageManager();
                ToolRegistry.Register(new Agent.Tools.InstallMcpServerTool(mcpManager));
                ToolRegistry.Register(new Agent.Tools.UninstallMcpServerTool(mcpManager));
                ToolRegistry.Register(new Agent.Tools.ListMcpServersTool(mcpManager));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] MCP管理器初始化失败: {ex.Message}"); }

            var fullPrompt = Config.SystemPrompt;
            if (Memory != null)
                fullPrompt += Memory.GetMemoryContext();
            if (Scheduler != null)
                fullPrompt += Scheduler.GetScheduleContext();
            if (ModManager != null)
            {
                // 确保 Mod 已扫描（避免 GameLoaded 前引擎就初始化导致指令为空）
                ModManager.EnsureScanned();
                var modCtx = ModManager.GetModInstructions();
                if (!string.IsNullOrWhiteSpace(modCtx))
                    fullPrompt += "\n" + modCtx;
            }

            AgentEngine = new AgentEngine(ApiClient, ToolRegistry, fullPrompt,
                workingDirectory: workingDir)
            {
                AutoMode = Config.AutoMode,
                WorkingDirectory = workingDir
            };
        }

        /// <summary>
        /// 清理 Agent 引擎状态
        /// </summary>
        public void ResetAgentEngine()
        {
            AgentEngine?.ClearHistory();
        }

        /// <summary>
        /// 销毁并重建 Agent 引擎（API 配置变更时调用）
        /// </summary>
        public void ReinitializeAgentEngine()
        {
            AgentEngine = null;
            ToolRegistry = null;
            InitializeAgentEngine();
        }

        /// <summary>
        /// 获取有效的工作目录
        /// </summary>
        public string GetWorkingDirectory()
        {
            if (!string.IsNullOrWhiteSpace(Config.WorkingDirectory) &&
                Directory.Exists(Config.WorkingDirectory))
                return Config.WorkingDirectory;

            return AppConfig.GetDefaultWorkingDirectory();
        }

        /// <summary>
        /// 获取文件保存目录（桌面路径下自动使用 VPet/ 子文件夹）
        /// </summary>
        public string GetSaveDirectory()
        {
            var dir = GetWorkingDirectory();
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

            // 如果工作目录是桌面，文件保存到桌面/VPet/
            if (!string.IsNullOrEmpty(desktop) &&
                string.Equals(dir.TrimEnd('\\'), desktop.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                dir = Path.Combine(desktop, "VPet");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            }

            return dir;
        }

        private static string CombineAndCreate(string baseDir, string sub1, string sub2)
        {
            var dir = Path.Combine(baseDir, sub1, sub2);
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            return dir;
        }

        private void OnConfigSaved(AppConfig newConfig)
        {
            // 如果桌宠改名了，迁移配置目录（使用 AppData 持久化目录）
            if (newConfig.PetName != Config.PetName)
            {
                try
                {
                    var appDataBase = GetAppDataConfigDir();
                    var newDir = CombineAndCreate(appDataBase, "pets", newConfig.PetName.SanitizeForPath());
                    // 复制旧配置到新目录
                    if (Directory.Exists(_configDir))
                    {
                        foreach (var f in Directory.GetFiles(_configDir, "*.*"))
                        {
                            try { File.Copy(f, Path.Combine(newDir, Path.GetFileName(f)), true); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                        }
                    }
                    _configDir = newDir;

                    // 迁移记忆文件到新路径（复用 MemoryManager 实例，避免 Scheduler/Proactive 引用变脏）
                    try { Memory?.ChangeDirectory(_configDir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] 迁移记忆失败: {ex.Message}"); }

                    // 更新根配置文件中的宠物名
                    SaveRootPetName(newConfig.PetName);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] 配置迁移失败: {ex.Message}"); }
            }

            Config = newConfig;
            Config.ConfigDirectory = _configDir;
            Config.Save();
            ReinitializeApiClient();
            ReinitializeAgentEngine();
        }

        /// <summary>保存根配置中的宠物名</summary>
        private void SaveRootPetName(string petName)
        {
            try
            {
                var rootConfigPath = Path.Combine(GetAppDataConfigDir(), AppConfig.ConfigFileName);
                var dir = Path.GetDirectoryName(rootConfigPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var rootConfig = new AppConfig { PetName = petName };
                File.WriteAllText(rootConfigPath,
                    System.Text.Json.JsonSerializer.Serialize(rootConfig, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }
    }
}
