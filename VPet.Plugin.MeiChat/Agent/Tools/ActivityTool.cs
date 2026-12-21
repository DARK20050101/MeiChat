using System.Text;
using System.Text.Json;
using VPet_Simulator.Core;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>
    /// 活动工具 — 列出工作/学习/玩耍，用户选数字就执行
    /// AI 只需要调用这一个工具，不需要自己串联 list_work → work
    /// </summary>
    public class ActivityTool : ITool
    {
        private readonly Main _plugin;

        public ActivityTool(Main plugin) => _plugin = plugin;

        public string Name => "start_activity";
        public string Description => "让桌宠开始一个活动（工作/学习/玩耍）。不传编号时列出所有活动让用户选择，传编号就执行对应活动。";

        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                type = new
                {
                    type = "string",
                    description = "活动类型: work（工作）| study（学习）| play（玩耍）| all（全部）"
                },
                number = new
                {
                    type = "integer",
                    description = "活动编号（从1开始）。传编号时直接开始对应活动，不传时只列出活动让用户选。"
                },
                name = new
                {
                    type = "string",
                    description = "活动名称关键词。直接按名称匹配活动并开始，不需要用户选编号。如：看电视、学习、工作。"
                }
            },
            required = new[] { "type" }
        };

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argumentsJson);
                if (args == null) return Task.FromResult(ToolResult.Fail("无法解析参数"));

                if (!args.TryGetValue("type", out var typeEl))
                    return Task.FromResult(ToolResult.Fail("缺少参数: type"));
                var type = typeEl.GetString() ?? "all";

                // 获取编号或名称（选其一即可执行）
                int? number = null;
                string? directName = null;
                if (args.TryGetValue("number", out var numEl) && numEl.ValueKind == JsonValueKind.Number)
                    number = numEl.GetInt32();
                if (args.TryGetValue("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    directName = nameEl.GetString();

                return Task.FromResult(_plugin.MW.Dispatcher.Invoke(() =>
                {
                    var main = _plugin.MW.Main;

                    // 获取所有活动
                    main.WorkList(out var works, out var studies, out var plays);

                    // 按类型筛选
                    var items = new List<(string type, GraphHelper.Work work)>();

                    if (type == "all" || type == "work")
                        if (works != null)
                            foreach (var w in works) items.Add(("work", w));

                    if (type == "all" || type == "study")
                        if (studies != null)
                            foreach (var s in studies) items.Add(("study", s));

                    if (type == "all" || type == "play")
                        if (plays != null)
                            foreach (var p in plays) items.Add(("play", p));

                    if (items.Count == 0)
                        return ToolResult.Ok("当前没有可用的活动，让桌宠休息一下吧。");

                    // 如果传了活动名称 → 按名称匹配执行
                    if (!string.IsNullOrWhiteSpace(directName))
                    {
                        var matched = items.FirstOrDefault(item =>
                            (item.work.NameTrans ?? item.work.Name).Contains(directName, StringComparison.OrdinalIgnoreCase));

                        if (matched.work == null)
                            return ToolResult.Fail($"找不到名为「{directName}」的活动。用 start_activity(type={type}) 查看所有活动。");

                        var (actType, target) = matched;
                        StopWork(main);
                        main.StartWork(target);
                        var typeName = actType switch { "work" => "💼 工作", "study" => "📚 学习", "play" => "🎮 玩耍", _ => "📋 活动" };
                        main.Say($"开始{typeName}：{target.NameTrans ?? target.Name}！");
                        return ToolResult.Ok($"✅ 已开始{typeName}：{target.NameTrans ?? target.Name}\n时长：{target.Time}分钟  |  奖励：{target.MoneyBase}");
                    }

                    // 如果传了编号 → 执行
                    if (number.HasValue)
                    {
                        var idx = number.Value - 1;
                        if (idx < 0 || idx >= items.Count)
                            return ToolResult.Fail($"编号超出范围，请输入1-{items.Count}之间的数字。");

                        var (actType, target) = items[idx];
                        StopWork(main);
                        main.StartWork(target);
                        var typeName = actType switch { "work" => "💼 工作", "study" => "📚 学习", "play" => "🎮 玩耍", _ => "📋 活动" };
                        main.Say($"开始{typeName}：{target.NameTrans ?? target.Name}！");
                        return ToolResult.Ok($"✅ 已开始{typeName}：{target.NameTrans ?? target.Name}\n时长：{target.Time}分钟  |  奖励：{target.MoneyBase}");
                    }

                    // 没传编号 → 列出所有活动
                    var sb = new StringBuilder();
                    sb.AppendLine($"📋 可用的活动（共{items.Count}项）：");
                    sb.AppendLine();

                    int i = 1;
                    foreach (var (actType, item) in items)
                    {
                        var icon = actType switch
                        {
                            "work" => "💼",
                            "study" => "📖",
                            "play" => "🎮",
                            _ => "📋"
                        };
                        var typeLabel = actType switch
                        {
                            "work" => "工作",
                            "study" => "学习",
                            "play" => "玩耍",
                            _ => ""
                        };
                        sb.AppendLine($"{i}. {icon} {item.NameTrans ?? item.Name} ({typeLabel})");
                        sb.AppendLine($"   等级{item.LevelLimit}  {item.Time}分钟  基础{item.MoneyBase}");
                        i++;
                    }

                    sb.AppendLine();
                    sb.AppendLine($"回复编号1-{items.Count}开始对应活动。");
                    sb.AppendLine("例如：start_activity(type=\"" + type + "\", number=1)");

                    return ToolResult.Ok(sb.ToString().TrimEnd());
                }));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolResult.Fail($"活动操作失败: {ex.Message}"));
            }
        }

        private void StopWork(VPet_Simulator.Core.Main main) =>
            WorkHelper.StopWork(main, "user_stop");
    }
}
