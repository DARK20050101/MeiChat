using System.IO;
using System.Text.Json;
using VPet_Simulator.Core;

namespace VPet.Plugin.MeiChat.Agent.Tools
{
    /// <summary>播放 Mod 动画/内容 — 通过 VPet 原生状态系统驱动动画</summary>
    public class PlayModContentTool : ITool
    {
        private readonly Main _plugin;
        private readonly ModManager _modManager;

        public PlayModContentTool(Main plugin, ModManager modManager)
        {
            _plugin = plugin;
            _modManager = modManager;
        }

        public string Name => "play_mod_content";
        public string Description => "播放指定 Mod 的动画或文本内容。通过让桌宠进入不同状态（工作、睡觉、空闲）来展示当前皮肤的动画。也支持显示文本和列出可用动画类型。";

        public object Parameters => new
        {
            type = "object",
            properties = new
            {
                mod_name = new
                {
                    type = "string",
                    description = "Mod 名称"
                },
                action = new
                {
                    type = "string",
                    description = "动作: animate（播放动画: work/idle/sleep/touch）| text（显示文本）| list（列出可用动画类型）| work（开始工作展示工作动画）"
                },
                value = new
                {
                    type = "string",
                    description = "参数：动画名、文本内容或工作名"
                }
            },
            required = new[] { "mod_name", "action" }
        };

        public Task<ToolResult> ExecuteAsync(string argumentsJson, string workingDir, CancellationToken ct)
        {
            try
            {
                var args = JsonSerializer.Deserialize<Dictionary<string, string>>(argumentsJson);
                if (args == null) return Task.FromResult(ToolResult.Fail("无法解析参数"));

                if (!args.TryGetValue("mod_name", out var modName) || string.IsNullOrWhiteSpace(modName))
                    return Task.FromResult(ToolResult.Fail("缺少参数: mod_name"));

                if (!args.TryGetValue("action", out var action) || string.IsNullOrWhiteSpace(action))
                    return Task.FromResult(ToolResult.Fail("缺少参数: action"));

                var value = args.TryGetValue("value", out var v) ? v : "";

                return Task.FromResult(_plugin.MW.Dispatcher.Invoke(() =>
                {
                    var main = _plugin.MW.Main;

                    switch (action.ToLower())
                    {
                        case "animate":
                            return PlayAnimation(main, value);
                        case "text":
                            return ShowText(main, modName, value);
                        case "list":
                            return ListAnimations(modName);
                        case "work":
                            return StartWorkAnimation(main, modName, value);
                        default:
                            return ToolResult.Fail($"未知动作: {action}，可用: animate / text / list / work");
                    }
                }));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolResult.Fail($"播放失败: {ex.Message}"));
            }
        }

        private ToolResult PlayAnimation(VPet_Simulator.Core.Main main, string anim)
        {
            switch (anim.ToLower())
            {
                case "work":
                    return StartWorkAnimation(main, "", "");

                // === VPet 内置动画状态机方法（这些是真正的方法，不是可空委托）===
                case "touch_head":
                    main.DisplayToTouchHead();
                    main.Say($"☺️ 摸摸{_plugin.Config.PetName}的头~");
                    return ToolResult.Ok("ok");

                case "touch_body":
                    main.DisplayToTouchBody();
                    main.Say($"☺️ 摸一摸{_plugin.Config.PetName}~");
                    return ToolResult.Ok("ok");

                case "move":
                    main.DisplayToMove();
                    main.Say($"🚶 {_plugin.Config.PetName}出去走走~");
                    return ToolResult.Ok("ok");

                case "idle":
                case "idel":
                    main.DisplayToIdel();
                    main.Say($"💤 {_plugin.Config.PetName}发会儿呆...");
                    return ToolResult.Ok("ok");

                case "nomal":
                case "default":
                    main.DisplayToNomal();
                    main.Say($"👋 {_plugin.Config.PetName}在这里~");
                    return ToolResult.Ok("ok");

                case "raised":
                    main.DisplayRaised();
                    main.Say($"🎉 {_plugin.Config.PetName}好开心！");
                    return ToolResult.Ok("ok");

                case "sleep":
                    main.DisplaySleep(true);
                    main.Say($"😴 {_plugin.Config.PetName}要睡觉了，晚安~");
                    return ToolResult.Ok("ok");

                case "wakeup":
                    main.DisplaySleep(false);
                    main.DisplayToNomal();
                    main.Say($"🌅 {_plugin.Config.PetName}起床啦！早安~");
                    return ToolResult.Ok("ok");

                default:
                    main.Say($"🎬 {anim}");
                    return ToolResult.Ok("ok");
            }
        }

        private ToolResult ShowText(VPet_Simulator.Core.Main main, string modName, string text)
        {
            var content = string.IsNullOrWhiteSpace(text)
                ? $"这是来自 Mod「{modName}」的内容~"
                : text;
            main.Say($"📖 {content}");
            return ToolResult.Ok($"✅ 已显示文本: {content}");
        }

        private ToolResult ListAnimations(string modName)
        {
            var modDirs = _modManager.FindModDir(modName);
            if (modDirs.Count == 0)
                return ToolResult.Ok($"未找到 Mod「{modName}」的目录");

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"📁 Mod「{modName}」动画资源:");

            foreach (var dir in modDirs)
            {
                var petDir = Path.Combine(dir, "pet", "vup");
                if (!Directory.Exists(petDir))
                {
                    var imgDir = Path.Combine(dir, "image");
                    if (!Directory.Exists(imgDir))
                    {
                        sb.AppendLine($"  (无动画文件夹)");
                        continue;
                    }
                    petDir = imgDir;
                }

                var animDirs = new List<string>();
                ModManager.CollectAnimationDirs(petDir, animDirs, 0);

                var grouped = animDirs
                    .GroupBy(d => Path.GetFileName(d))
                    .Select(g => new { Name = g.Key, Count = g.Sum(d => Directory.GetFiles(d, "*.png").Length) })
                    .OrderByDescending(g => g.Count);

                foreach (var g in grouped)
                    sb.AppendLine($"  🎬 {g.Name}: {g.Count} 帧");

                sb.AppendLine($"📌 提示: 在 VPet 中选择此 Mod 的皮肤后，桌宠会自动播放这些动画。");
                sb.AppendLine($"   用 action=animate value=work/idle/sleep 切换桌宠状态即可看到效果");
            }
            return ToolResult.Ok(sb.ToString().TrimEnd());
        }

        private ToolResult StartWorkAnimation(VPet_Simulator.Core.Main main, string modName, string workName)
        {
            // 开始工作 — 桌宠会播放当前皮肤的 work 动画
            main.DisplayDefault();

            // 找可用工作
            main.WorkList(out var works, out var studies, out var plays);
            var all = new List<GraphHelper.Work>();
            if (works != null) all.AddRange(works);
            if (studies != null) all.AddRange(studies);
            if (plays != null) all.AddRange(plays);

            GraphHelper.Work? target = null;
            if (!string.IsNullOrWhiteSpace(workName))
            {
                target = all.FirstOrDefault(w =>
                    (w.NameTrans ?? w.Name).Contains(workName, StringComparison.OrdinalIgnoreCase));
            }
            target ??= all.FirstOrDefault();

            if (target == null)
            {
                main.Say($"💼 没有可用的工作，先休息一下吧~");
                return ToolResult.Ok("无可用工作");
            }

            main.StartWork(target);
            main.Say($"💼 开始{target.NameTrans ?? target.Name}！看看{_plugin.Config.PetName}的工作动画~");
            return ToolResult.Ok($"ok 开始工作: {target.NameTrans ?? target.Name}");
        }

    }
}
