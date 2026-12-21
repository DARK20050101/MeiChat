using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.MeiChat.Memory
{
    /// <summary>
    /// 持久记忆管理器
    /// - 对话结束后自动提取
    /// - 重启/崩溃不丢失
    /// - 最多 5000 条，自动淘汰最旧
    /// - 注入到 Agent 系统提示词
    /// </summary>
    public class MemoryManager
    {
        private string _filePath;
        private readonly object _factsLock = new();
        private readonly object _filePathLock = new();
        private DateTime _lastSave = DateTime.MinValue;
        private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(3);
        private volatile bool _saveDirty;
        private volatile bool _saveScheduled;
        private readonly object _saveLock = new();
        private List<MemoryFact> _facts = new();
        private const int MaxFacts = 5000;

        /// <summary>最近一次提取时间，用于限频</summary>
        public DateTime LastExtractTime { get; set; } = DateTime.MinValue;

        public MemoryManager(string configDir)
        {
            _filePath = Path.Combine(configDir, "MeiChat.memory.json");
            Load();
        }

        /// <summary>加载记忆</summary>
        public void Load()
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    var json = File.ReadAllText(_filePath);
                    lock (_factsLock)
                    {
                        _facts = JsonSerializer.Deserialize<List<MemoryFact>>(json) ?? new();
                        _facts.RemoveAll(f => f.Deleted);
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>标记数据已变更（延迟写入，每 3 秒最多写一次，不丢数据）</summary>
        public void Save()
        {
            _saveDirty = true;
            if (_saveScheduled) return;
            lock (_saveLock)
            {
                if (_saveScheduled) return;
                _saveScheduled = true;
                var delay = DateTime.Now - _lastSave < SaveInterval
                    ? SaveInterval - (DateTime.Now - _lastSave)
                    : TimeSpan.Zero;
                if (delay <= TimeSpan.Zero)
                {
                    _saveScheduled = false;
                    _lastSave = DateTime.Now;
                    FlushSaveInternal();
                }
                else
                {
                    Task.Delay(delay).ContinueWith(_ =>
                    {
                        _saveScheduled = false;
                        if (_saveDirty)
                        {
                            _saveDirty = false;
                            _lastSave = DateTime.Now;
                            FlushSaveInternal();
                        }
                    });
                }
            }
        }

        private void FlushSaveInternal()
        {
            try
            {
                string filePath;
                lock (_filePathLock) { filePath = _filePath; }

                List<MemoryFact> snapshot;
                lock (_factsLock)
                {
                    _facts.RemoveAll(f => f.Deleted);
                    snapshot = new List<MemoryFact>(_facts);
                }
                var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(filePath, json);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        /// <summary>添加一条记忆</summary>
        public void AddFact(string type, string content)
        {
            lock (_factsLock)
            {
                _facts.Add(new MemoryFact
                {
                    Type = type,
                    Content = content,
                    Timestamp = DateTime.Now
                });

                while (_facts.Count > MaxFacts)
                    _facts.RemoveAt(0);
            }

            Save();
        }

        /// <summary>批量添加（AI 提取后调用）</summary>
        public void AddFacts(IEnumerable<MemoryFact> facts)
        {
            lock (_factsLock)
            {
                foreach (var f in facts)
                {
                    if (!string.IsNullOrWhiteSpace(f.Content))
                    {
                        f.Timestamp = DateTime.Now;
                        _facts.Add(f);
                    }
                }

                while (_facts.Count > MaxFacts)
                    _facts.RemoveAt(0);
            }

            Save();
        }

        /// <summary>删除记忆（AI 可调用）</summary>
        public void Forget(string keyword)
        {
            lock (_factsLock)
            {
                _facts.RemoveAll(f =>
                    f.Content.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            }
            Save();
        }

        /// <summary>获取有意义的记忆（排除自动生成的互动和作息记录）</summary>
        private static readonly HashSet<string> MeaningfulTypes = new()
        {
            "preference", "project", "fact", "user_info"
        };

        private List<MemoryFact> GetMeaningfulFacts()
        {
            lock (_factsLock)
            {
                return _facts.Where(f => MeaningfulTypes.Contains(f.Type)).ToList();
            }
        }

        /// <summary>获取记忆上下文文本（注入到系统提示词，只包含有意义的记忆）</summary>
        public string GetMemoryContext()
        {
            var meaningful = GetMeaningfulFacts();
            if (meaningful.Count == 0) return "";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("\n\n===== 我的记忆 =====");
            sb.AppendLine("以下是之前记住的信息（按时间排列）：");

            for (int i = 0; i < meaningful.Count; i++)
            {
                sb.AppendLine(meaningful[i].ToContextLine(i + 1));
            }

            sb.AppendLine("你可以自然地在对话中使用这些记忆。");
            sb.AppendLine("如果用户提到新的重要信息，你可以用 remember 工具记住。");
            return sb.ToString();
        }

        /// <summary>获取有意义的记忆数量（排除互动/作息记录）</summary>
        public int Count => GetMeaningfulFacts().Count;

        /// <summary>获取所有记忆（副本，含互动/作息记录）</summary>
        public List<MemoryFact> GetAllFacts()
        {
            lock (_factsLock)
            {
                return new List<MemoryFact>(_facts);
            }
        }

        /// <summary>搜索记忆</summary>
        public List<MemoryFact> Search(string keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword)) return GetAllFacts();
            lock (_factsLock)
            {
                return _facts.Where(f =>
                    f.Content.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    f.Type.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();
            }
        }

        /// <summary>按索引删除记忆</summary>
        public bool DeleteAt(int index)
        {
            lock (_factsLock)
            {
                if (index < 0 || index >= _facts.Count) return false;
                _facts.RemoveAt(index);
            }
            Save();
            return true;
        }

        /// <summary>批量删除</summary>
        public int DeleteRange(IEnumerable<int> indices)
        {
            List<int> sorted;
            lock (_factsLock)
            {
                sorted = indices.Where(i => i >= 0 && i < _facts.Count)
                                .Distinct().OrderByDescending(i => i).ToList();
                foreach (var i in sorted)
                    _facts.RemoveAt(i);
            }
            Save();
            return sorted.Count;
        }

        /// <summary>清空所有记忆</summary>
        public void ClearAll()
        {
            lock (_factsLock) { _facts.Clear(); }
            Save();
        }

        /// <summary>导出记忆到 JSON 文件（只导出有意义的记忆，不含互动/作息记录）</summary>
        public string Export(string filePath)
        {
            var meaningful = GetMeaningfulFacts();
            var json = JsonSerializer.Serialize(meaningful, new JsonSerializerOptions { WriteIndented = true });
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(filePath, json);
            return filePath;
        }

        /// <summary>获取记忆类型统计（只统计有意义的记忆）</summary>
        public Dictionary<string, int> GetTypeStats()
        {
            return GetMeaningfulFacts().GroupBy(f => f.Type)
                                       .ToDictionary(g => g.Key, g => g.Count());
        }

        /// <summary>强制立即写入磁盘（EndGame 时调用，不等待节流延迟）</summary>
        public void FlushSaveNow()
        {
            FlushSaveInternal();
            _saveDirty = false;
            _saveScheduled = false;
        }

        /// <summary>迁移到新的配置目录（改宠物名时调用）</summary>
        public void ChangeDirectory(string newConfigDir)
        {
            lock (_filePathLock)
            {
                var newPath = Path.Combine(newConfigDir, "MeiChat.memory.json");
                // 保存到新路径
                var dir = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string json;
                lock (_factsLock) { json = JsonSerializer.Serialize(_facts, new JsonSerializerOptions { WriteIndented = true }); }
                File.WriteAllText(newPath, json);
                _filePath = newPath;
            }
        }
    }
}
