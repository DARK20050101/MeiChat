using VPet.Plugin.MeiChat.MCP;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    public class InstallMcpServerTool : ITool
    {
        private readonly McpPackageManager _manager;
        public string Name => "install_mcp_server";
        public string Description => "安装一个 MCP 服务器扩展（让 AI 获得额外的能力，如控制浏览器）。安装需要 Node.js 环境。使用前先调用 list_mcp_servers 查看可用列表";
        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                name = new
                {
                    type = "string",
                    description = "MCP 服务器名称（如 playwright），通过 list_mcp_servers 获取可用列表"
                }
            },
            required = new[] { "name" }
        };

        public InstallMcpServerTool(McpPackageManager manager) => _manager = manager;

        public async Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(argumentsJson);
                var name = args?.GetValueOrDefault("name") ?? "";
                if (string.IsNullOrWhiteSpace(name))
                    return ToolResult.Fail("请指定要安装的 MCP 服务器名称");

                var (success, message) = await _manager.InstallAsync(name);
                return success ? ToolResult.Ok(message) : ToolResult.Fail(message);
            }
            catch (Exception ex)
            {
                return ToolResult.Fail($"安装失败: {ex.Message}");
            }
        }
    }
}
