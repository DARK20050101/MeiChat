using VPet.Plugin.MeiChat.MCP;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    public class ListMcpServersTool : ITool
    {
        private readonly McpPackageManager _manager;
        public string Name => "list_mcp_servers";
        public string Description => "列出可用的和已安装的 MCP 服务器扩展。MCP 服务器可以让 AI 获得额外能力，如控制浏览器、操作数据库等";
        public object Parameters => new
        {
            type = "object",
            properties = new Dictionary<string, object>(),
            required = new string[0]
        };

        public ListMcpServersTool(McpPackageManager manager) => _manager = manager;

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            var installed = _manager.GetInstalledServers();
            var available = _manager.GetKnownServers();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("📦 可用的 MCP 服务器：");
            foreach (var s in available)
            {
                var mark = _manager.Registry.IsInstalled(s.Name) ? " ✅ 已安装" : "";
                var deps = new System.Text.StringBuilder();
                if (s.RequiresNode) deps.Append("Node.js");
                var depStr = deps.Length > 0 ? $" (需要: {deps})" : "";
                sb.AppendLine($"  • {s.DisplayName} (`{s.Name}`){depStr}{mark}");
                sb.AppendLine($"    {s.Description}");
            }

            if (installed.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("已安装：");
                foreach (var p in installed)
                    sb.AppendLine($"  • {p.DisplayName} — 安装于 {p.InstalledAt:yyyy-MM-dd HH:mm}");
            }

            return Task.FromResult(ToolResult.Ok(sb.ToString()));
        }
    }
}
