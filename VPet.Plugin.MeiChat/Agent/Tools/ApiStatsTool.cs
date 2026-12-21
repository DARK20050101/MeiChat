namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>
    /// API 统计查询工具
    /// </summary>
    public class ApiStatsTool : ITool
    {
        private readonly ApiStats _stats;

        public ApiStatsTool(ApiStats stats) => _stats = stats;

        public string Name => "get_stats";
        public string Description => "查看当前的 API 使用统计：token 消耗、缓存命中率、请求次数等。";

        public object Parameters => new
        {
            type = "object",
            properties = new { },
            required = Array.Empty<string>()
        };

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            return Task.FromResult(ToolResult.Ok(_stats.GetSummary()));
        }
    }
}
