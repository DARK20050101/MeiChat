using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPet.Plugin.MeiChat.MCP
{
    public enum McpServerType
    {
        Node,    // Node.js server（npm install）
        DotNet,  // .NET tool（dotnet tool install）
        Exe      // 独立可执行文件
    }

    public enum McpServerStatus
    {
        Installed,
        Error,
        Disabled
    }

    public enum McpTransportType
    {
        Stdio,  // 标准输入输出
        Http    // HTTP SSE
    }

    /// <summary>一个已安装的 MCP 服务器记录</summary>
    public class McpPackage
    {
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public McpServerType ServerType { get; set; } = McpServerType.Node;
        public McpServerStatus Status { get; set; } = McpServerStatus.Installed;
        public McpTransportType Transport { get; set; } = McpTransportType.Stdio;
        public string InstallPath { get; set; } = "";
        public string Command { get; set; } = "";
        public string Args { get; set; } = "";
        public string Url { get; set; } = "";
        public DateTime InstalledAt { get; set; } = DateTime.Now;
    }

    /// <summary>内置已知的 MCP 服务器定义</summary>
    public class McpPackageDefinition
    {
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public McpServerType ServerType { get; set; } = McpServerType.Node;
        public bool RequiresNode { get; set; }
        public bool RequiresPlaywright { get; set; }
        public string InstallGuide { get; set; } = "";

        public static readonly McpPackageDefinition[] All = {
            new()
            {
                Name = "playwright",
                DisplayName = "Playwright 浏览器控制",
                Description = "让 AI 能控制浏览器：打开网页、点击、截图、填写表单等",
                ServerType = McpServerType.Node,
                RequiresNode = true,
                RequiresPlaywright = true,
                InstallGuide = "需要 Node.js 18+，安装后运行 playwright install 下载浏览器"
            }
        };

        public static McpPackageDefinition? Find(string name) =>
            All.FirstOrDefault(p => p.Name == name);
    }

    /// <summary>本地 MCP 包注册表（持久化到 %APPDATA%）</summary>
    public class McpPackageRegistry
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MeiChat", "mcp_packages.json");

        public List<McpPackage> Servers { get; set; } = new();

        public static McpPackageRegistry Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    return JsonSerializer.Deserialize<McpPackageRegistry>(json) ?? new();
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
            return new();
        }

        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(FilePath, json);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }
        }

        public McpPackage? Find(string name) =>
            Servers.FirstOrDefault(s => s.Name == name);

        public bool IsInstalled(string name) =>
            Servers.Any(s => s.Name == name && s.Status == McpServerStatus.Installed);

        public void Add(McpPackage pkg)
        {
            Servers.RemoveAll(s => s.Name == pkg.Name);
            Servers.Add(pkg);
            Save();
        }

        public void Remove(string name)
        {
            Servers.RemoveAll(s => s.Name == name);
            Save();
        }
    }
}
