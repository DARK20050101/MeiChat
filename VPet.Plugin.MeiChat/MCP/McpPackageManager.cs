using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace VPet.Plugin.MeiChat.MCP
{
    /// <summary>
    /// MCP 服务器包管理器
    /// 负责安装、卸载、查询，记录到 %APPDATA%/MeiChat/mcp_packages.json
    /// </summary>
    public class McpPackageManager
    {
        private readonly McpPackageRegistry _registry;

        public McpPackageManager()
        {
            _registry = McpPackageRegistry.Load();
        }

        public McpPackageRegistry Registry => _registry;

        /// <summary>获取所有已知的 MCP 服务器（内置 + 已安装）</summary>
        public List<McpPackageDefinition> GetKnownServers() =>
            McpPackageDefinition.All.ToList();

        /// <summary>获取已安装的服务器列表</summary>
        public List<McpPackage> GetInstalledServers() =>
            _registry.Servers.Where(s => s.Status == McpServerStatus.Installed).ToList();

        /// <summary>安装一个 MCP 服务器</summary>
        public async Task<(bool success, string message)> InstallAsync(string name)
        {
            var def = McpPackageDefinition.Find(name);
            if (def == null)
                return (false, $"未知的 MCP 服务器: {name}");

            if (_registry.IsInstalled(name))
                return (false, $"{def.DisplayName} 已经安装过了");

            // 检查依赖
            if (def.RequiresNode)
            {
                var hasNode = await CheckNodeInstalled();
                if (!hasNode)
                    return (false, "需要 Node.js 18+，请先安装 Node.js (https://nodejs.org)");
            }

            try
            {
                var baseDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MeiChat", "mcp_servers", name);

                if (Directory.Exists(baseDir))
                    Directory.Delete(baseDir, true);
                Directory.CreateDirectory(baseDir);

                var installResult = await InstallServer(def, baseDir);
                if (!installResult.success)
                    return installResult;

                var pkg = new McpPackage
                {
                    Name = def.Name,
                    DisplayName = def.DisplayName,
                    Description = def.Description,
                    Version = "1.0.0",
                    ServerType = def.ServerType,
                    Status = McpServerStatus.Installed,
                    InstallPath = baseDir,
                    Command = GetStartCommand(def, baseDir),
                    Args = "",
                    InstalledAt = DateTime.Now
                };

                _registry.Add(pkg);
                return (true, $"{def.DisplayName} 安装成功！{def.InstallGuide}");
            }
            catch (Exception ex)
            {
                return (false, $"安装失败: {ex.Message}");
            }
        }

        /// <summary>卸载一个 MCP 服务器</summary>
        public (bool success, string message) Uninstall(string name)
        {
            var pkg = _registry.Find(name);
            if (pkg == null)
                return (false, $"未找到已安装的 {name}");

            try
            {
                // 删除目录（如有进程占用文件，用户需重启后目录才完全消失）
                if (Directory.Exists(pkg.InstallPath))
                    Directory.Delete(pkg.InstallPath, true);

                _registry.Remove(name);
                return (true, $"{pkg.DisplayName} 已卸载");
            }
            catch (Exception ex)
            {
                return (false, $"卸载失败: {ex.Message}");
            }
        }

        /// <summary>获取状态摘要文本</summary>
        public string GetSummary()
        {
            var installed = GetInstalledServers();
            if (installed.Count == 0)
                return "📦 未安装任何 MCP 服务器";

            var lines = installed.Select(p =>
                $"  • {p.DisplayName} (`{p.Name}`) - 已安装");
            return $"📦 已安装的 MCP 服务器:\n{string.Join("\n", lines)}";
        }

        /// <summary>获取可用的 MCP 服务器列表文本</summary>
        public string GetAvailableSummary()
        {
            var lines = McpPackageDefinition.All.Select(d =>
            {
                var installed = _registry.IsInstalled(d.Name) ? " ✅ 已安装" : "";
                return $"  • {d.DisplayName} (`{d.Name}`) - {d.Description}{installed}";
            });
            return $"📦 可用的 MCP 服务器:\n{string.Join("\n", lines)}";
        }

        // ===== 内部 =====

        private static async Task<bool> CheckNodeInstalled()
        {
            try
            {
                var psi = new ProcessStartInfo("node", "--version")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return false;
                var output = await proc.StandardOutput.ReadToEndAsync();
                await proc.WaitForExitAsync();
                return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output);
            }
            catch { return false; }
        }

        private static async Task<(bool success, string message)> InstallServer(McpPackageDefinition def, string targetDir)
        {
            return def.Name switch
            {
                "playwright" => await InstallPlaywright(targetDir),
                _ => (false, $"未知的安装方式: {def.Name}")
            };
        }

        private static async Task<(bool success, string message)> InstallPlaywright(string targetDir)
        {
            // 生成 package.json
            var packageJson = JsonSerializer.Serialize(new
            {
                name = "mei-mcp-playwright",
                version = "1.0.0",
                type = "module",
                dependencies = new Dictionary<string, string>
                {
                    ["@playwright/mcp"] = "latest"
                }
            }, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(targetDir, "package.json"), packageJson);

            // 生成启动脚本
            var serverJs = @"import { startServer } from '@playwright/mcp';
startServer().catch(console.error);
";
            await File.WriteAllTextAsync(Path.Combine(targetDir, "server.mjs"), serverJs);

            // 运行 npm install
            var npmResult = await RunProcessAsync("npm", "install", targetDir);
            if (!npmResult.success)
                return (false, $"npm install 失败: {npmResult.output}");

            // 安装浏览器
            var pwResult = await RunProcessAsync("npx", "playwright install chromium", targetDir);
            if (!pwResult.success)
                return (false, $"playwright install 失败: {pwResult.output}");

            return (true, "");
        }

        private static string GetStartCommand(McpPackageDefinition def, string baseDir)
        {
            return def.Name switch
            {
                "playwright" => $"node \"{Path.Combine(baseDir, "server.mjs")}\"",
                _ => ""
            };
        }

        private static async Task<(bool success, string output)> RunProcessAsync(string command, string args, string workDir)
        {
            try
            {
                var psi = new ProcessStartInfo(command, args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = workDir
                };
                using var proc = Process.Start(psi);
                if (proc == null) return (false, "进程启动失败");
                var output = await proc.StandardOutput.ReadToEndAsync();
                var error = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                return (proc.ExitCode == 0, output + error);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
    }
}
