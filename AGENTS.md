# AGENTS.md

## 项目工作流

详见 [WORKFLOW.md](./WORKFLOW.md) — 完整的 Plan → Implement → Verify → Test → Ship 流程。

## 快速命令

```powershell
# 构建（关掉 VPet 再跑）
dotnet build VPet.Plugin.MeiChat/VPet.Plugin.MeiChat.csproj -c Release

# 构建+安装
.\build.bat
```

## 铁律

1. **改完必须 `dotnet build`，0 错误才能提交**
2. **永不空 `catch { }`** — 至少写 `Debug.WriteLine`
3. **所有共享状态必须加锁** — `MemoryManager._facts`、`AgentEngine._messages` 等
4. **不改业务逻辑的重构 = 编译通过 = 功能正常**（纯加法改动无需完整测试）
5. **改业务逻辑的改动 = 必须走测试清单**

## 项目说明

VPet 插件（Mod），不可独立运行。构建后启动 VPet 加载。

远程仓库：`https://github.com/DARK20050101/Mei.git`（origin）
