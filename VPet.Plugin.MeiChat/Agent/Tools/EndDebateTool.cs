using System.Text.Json;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>
    /// 结束辩论工具 — AI 在用户说「停」「结束」「不辩了」时调用
    /// </summary>
    public class EndDebateTool : ITool
    {
        private readonly Main _plugin;

        public EndDebateTool(Main plugin) => _plugin = plugin;

        public string Name => "end_debate";
        public string Description => "结束当前进行的辩论。当用户说「停」「结束辩论」「不辩了」「就到这吧」时调用。";

        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                summary = new
                {
                    type = "string",
                    description = "辩论总结（可选），简单概括双方观点"
                }
            },
            required = Array.Empty<string>()
        };

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            var debate = _plugin.Debate;
            if (debate == null || !debate.IsInDebate)
                return Task.FromResult(ToolResult.Fail("当前没有进行中的辩论"));

            debate.Stop();
            return Task.FromResult(ToolResult.Ok("✅ 辩论已结束"));
        }
    }
}
