using System.Text.Json;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>通用 Mod 函数调用工具 — AI 根据 Mod 指令提示词决定何时调用</summary>
    public class CallModFunctionTool : ITool
    {
        private readonly ModManager _manager;

        public CallModFunctionTool(ModManager manager) => _manager = manager;

        public string Name => "call_mod_function";

        public string Description => "调用其他 VPet Mod 的公开函数。当用户需要用到其他 Mod 的功能时（根据 Mod 指令提示词的描述），使用此工具来调用对应的函数。先通过 Mod 指令了解各 Mod 能做什么，再选择合适的函数调用。";

        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                mod_name = new
                {
                    type = "string",
                    description = "目标 Mod 的名称，必须与 Mod 指令中显示的名称一致"
                },
                function_name = new
                {
                    type = "string",
                    description = "要调用的函数名"
                },
                arguments = new
                {
                    type = "object",
                    description = "函数参数，JSON 对象格式。key 为参数名，value 为参数值。例如：{\"name\": \"test\", \"count\": 3}"
                }
            },
            required = new[] { "mod_name", "function_name" }
        };

        public async Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argumentsJson);
                if (args == null)
                    return ToolResult.Fail("无法解析参数");

                if (!args.TryGetValue("mod_name", out var modNameEl))
                    return ToolResult.Fail("缺少参数: mod_name");
                var modName = modNameEl.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(modName))
                    return ToolResult.Fail("mod_name 不能为空");

                if (!args.TryGetValue("function_name", out var funcNameEl))
                    return ToolResult.Fail("缺少参数: function_name");
                var functionName = funcNameEl.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(functionName))
                    return ToolResult.Fail("function_name 不能为空");

                var funcArgsJson = "{}";
                if (args.TryGetValue("arguments", out var funcArgsEl))
                    funcArgsJson = funcArgsEl.GetRawText();

                ct.ThrowIfCancellationRequested();
                return await _manager.CallFunction(modName, functionName, funcArgsJson);
            }
            catch (OperationCanceledException)
            {
                return ToolResult.Fail("操作已取消");
            }
            catch (Exception ex)
            {
                return ToolResult.Fail($"调用 Mod 失败: {ex.Message}");
            }
        }
    }
}
