using System.Text.Json;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>
    /// 辩论工具 — AI 参与多桌宠辩论时使用
    /// </summary>
    public class DebateTool : ITool
    {
        private readonly Main _plugin;

        public DebateTool(Main plugin) => _plugin = plugin;

        public string Name => "debate_speak";
        public string Description => "在多桌宠辩论中发言。辩论进行中时，调用此工具发表你的论点，系统会自动广播给所有参与者。";

        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                argument = new
                {
                    type = "string",
                    description = "你的辩论发言内容，要有理有据"
                }
            },
            required = new[] { "argument" }
        };

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = JsonSerializer.Deserialize<Dictionary<string, string>>(argumentsJson);
                if (args == null || !args.TryGetValue("argument", out var argument) || string.IsNullOrWhiteSpace(argument))
                    return Task.FromResult(ToolResult.Fail("缺少参数: argument"));

                var debate = _plugin.Debate;
                if (debate == null || !debate.IsInDebate)
                    return Task.FromResult(ToolResult.Fail("当前没有进行中的辩论"));

                debate.Speak(argument);
                return Task.FromResult(ToolResult.Ok($"✅ 已发表辩论发言"));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolResult.Fail($"发言失败: {ex.Message}"));
            }
        }
    }
}
