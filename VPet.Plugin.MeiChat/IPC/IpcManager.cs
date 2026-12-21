using System.IO;
using System.Text;
using System.Text.Json;

namespace VPet.Plugin.MeiChat.IPC
{
    public class IpcMessage
    {
        public string Type { get; set; } = "";
        public string PetId { get; set; } = "";
        public string PetName { get; set; } = "";
        public string Topic { get; set; } = "";
        public string Content { get; set; } = "";
        public string TargetPetId { get; set; } = "";
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    /// <summary>共享文件 IPC — 所有实例读写同一文件实现通信</summary>
    public class IpcManager : IDisposable
    {
        private static readonly string IpcDir = Path.Combine(Path.GetTempPath(), "MeiChat_Ipc");
        private static readonly string MsgFile = Path.Combine(IpcDir, "messages.json");
        private static readonly string PeerDir = Path.Combine(IpcDir, "peers");

        private readonly string _petId;
        private readonly string _petName;
        private CancellationTokenSource? _cts;
        private Thread? _pollThread;
        private DateTime _lastMsgRead = DateTime.MinValue;
        private bool _disposed;

        public event Action<IpcMessage>? OnMessageReceived;
        public event Action<List<PeerInfo>>? OnPeersUpdated;

        public string PetId => _petId;
        public string PetName => _petName;
        public bool IsHost => true; // 共享文件模式没有主从之分
        public List<PeerInfo> Peers { get; } = new();

        public IpcManager(string petId, string petName)
        {
            _petId = petId;
            _petName = petName;
            try { Directory.CreateDirectory(IpcDir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            try { Directory.CreateDirectory(PeerDir); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            // 清理上一次残留的 peer 文件（超过30秒的都清理）
            try
            {
                if (Directory.Exists(PeerDir))
                {
                    foreach (var f in Directory.GetFiles(PeerDir, "*.json"))
                    {
                        try
                        {
                            var info = new FileInfo(f);
                            if ((DateTime.Now - info.LastWriteTime).TotalSeconds > 30)
                                File.Delete(f);
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 清理30秒前的旧消息，避免重启后读到上次辩论的记录
            try
            {
                if (File.Exists(MsgFile))
                {
                    SafeWriteMessages(messages =>
                    {
                        var cutoff = DateTime.Now.AddSeconds(-30);
                        return messages.Where(m => m.Timestamp > cutoff).ToList();
                    });
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            _lastMsgRead = DateTime.Now; // 跳过此时间点之前的所有消息

            // 注册自身
            WritePeerInfo();
            _pollThread = new Thread(() => PollLoop(ct));
            _pollThread.IsBackground = true;
            _pollThread.Name = "MeiChat-IPC";
            _pollThread.Start();
        }

        /// <summary>对消息文件执行原子化读-改-写（跨进程安全）</summary>
        private static List<IpcMessage> SafeReadMessages()
        {
            return SafeModifyFile(m => m);
        }

        private static void SafeWriteMessages(Func<List<IpcMessage>, List<IpcMessage>> modifier)
        {
            SafeModifyFile(modifier);
        }

        private static List<IpcMessage> SafeModifyFile(Func<List<IpcMessage>, List<IpcMessage>> modifier)
        {
            for (int retry = 0; retry < 10; retry++)
            {
                try
                {
                    // 读
                    List<IpcMessage> messages;
                    if (File.Exists(MsgFile))
                    {
                        using var readFs = new FileStream(MsgFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var reader = new StreamReader(readFs);
                        messages = JsonSerializer.Deserialize<List<IpcMessage>>(reader.ReadToEnd()) ?? new();
                    }
                    else
                    {
                        messages = new();
                    }

                    var result = modifier(messages);

                    // 写（独占锁）
                    using var writeFs = new FileStream(MsgFile, FileMode.Create, FileAccess.Write, FileShare.None);
                    using var writer = new StreamWriter(writeFs);
                    writer.Write(JsonSerializer.Serialize(result));
                    return result;
                }
                catch (IOException)
                {
                    Thread.Sleep(200);
                }
            }
            return new();
        }

        /// <summary>轮询新消息和 peers</summary>
        private void PollLoop(CancellationToken ct)
        {
            var errorCount = 0;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // 读取新消息
                    var newMsgs = ReadNewMessages();
                    foreach (var msg in newMsgs)
                    {
                        if (msg.PetId != _petId)
                            OnMessageReceived?.Invoke(msg);
                    }

                    // 更新 peers 列表
                    UpdatePeers();
                    errorCount = 0;
                    Thread.Sleep(1500); // 1.5秒轮询一次
                }
                catch (OperationCanceledException) { break; }
                catch
                {
                    errorCount++;
                    if (errorCount > 10)
                    {
                        System.Diagnostics.Debug.WriteLine("[MeiChat] IPC轮询连续失败超过10次，停止轮询");
                        break;
                    }
                    Thread.Sleep(3000);
                }
            }
        }

        /// <summary>读取新消息（_lastMsgRead 之后的消息）</summary>
        private List<IpcMessage> ReadNewMessages()
        {
            try
            {
                var all = SafeReadMessages();
                var newer = all.Where(m => m.Timestamp > _lastMsgRead).ToList();
                if (newer.Count > 0)
                    _lastMsgRead = newer.Max(m => m.Timestamp);
                return newer;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); return new(); }
        }

        /// <summary>更新 peers 列表（读取 peers 目录）</summary>
        private void UpdatePeers()
        {
            try
            {
                if (!Directory.Exists(PeerDir)) return;
                var currentPeers = new List<PeerInfo>();

                foreach (var file in Directory.GetFiles(PeerDir, "*.json"))
                {
                    try
                    {
                        var json = File.ReadAllText(file);
                        var peer = JsonSerializer.Deserialize<PeerInfo>(json);
                        if (peer != null && peer.PetId != _petId)
                            currentPeers.Add(peer);
                    }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
                }

                lock (Peers)
                {
                    bool changed = Peers.Count != currentPeers.Count ||
                                   Peers.Any(p => !currentPeers.Any(c => c.PetId == p.PetId));
                    if (changed)
                    {
                        Peers.Clear();
                        Peers.AddRange(currentPeers);
                        OnPeersUpdated?.Invoke(Peers.ToList());
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>把自己的信息写入 peers 目录</summary>
        private void WritePeerInfo()
        {
            try
            {
                var path = Path.Combine(PeerDir, $"{_petId}.json");
                var json = JsonSerializer.Serialize(new PeerInfo { PetId = _petId, PetName = _petName });
                File.WriteAllText(path, json);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>发送消息</summary>
        public void Send(IpcMessage message)
        {
            message.PetId = _petId;
            message.PetName = _petName;
            message.Timestamp = DateTime.Now;

            // 追加到消息文件
            AppendMessage(message);

            // 本地触发
            OnMessageReceived?.Invoke(message);
        }

        /// <summary>追加一条消息到共享文件（原子化读写，跨进程安全）</summary>
        private void AppendMessage(IpcMessage message)
        {
            try
            {
                SafeWriteMessages(messages =>
                {
                    messages.Add(message);
                    return messages.Count > 200 ? messages.Skip(messages.Count - 200).ToList() : messages;
                });
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _cts?.Cancel();

            // 清理自己的 peer 文件
            try { File.Delete(Path.Combine(PeerDir, $"{_petId}.json")); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }
    }

    public class PeerInfo
    {
        public string PetId { get; set; } = "";
        public string PetName { get; set; } = "";
    }
}
