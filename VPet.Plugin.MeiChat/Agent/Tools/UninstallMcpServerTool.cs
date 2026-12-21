using VPet.Plugin.MeiChat.MCP;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    public class UninstallMcpServerTool : ITool
    {
        private readonly McpPackageManager _manager;
        public string Name => "uninstall_mcp_server";
        public string Description => "卸载一个已安装的 MCP 服务器扩展（删除文件、停止进程）。使用前先调用 list_mcp_servers 查看已安装的列表";
        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                name = new
                {
                    type = "string",
                    description = "要卸载的 MCP 服务器名称"
                }
            },
            required = new[] { "name" }
        };

        public UninstallMcpServerTool(McpPackageManager manager) => _manager = manager;

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(argumentsJson);
                var name = args?.GetValueOrDefault("name") ?? "";
                if (string.IsNullOrWhiteSpace(name))
                    return Task.FromResult(ToolResult.Fail("请指定要卸载的 MCP 服务器名称"));

                var (success, message) = _manager.Uninstall(name);
                return Task.FromResult(success ? ToolResult.Ok(message) : ToolResult.Fail(message));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolResult.Fail($"卸载失败: {ex.Message}"));
            }
        }
    }
}
