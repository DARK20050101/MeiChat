# MeiChat

MeiChat 是一个基于 VPet（虚拟桌宠模拟器）的 Windows 桌面插件，为桌宠提供 AI 对话、Agent 工具调用、记忆与作息管理等功能。

> **从这里开始：** `VPet.Plugin.MeiChat/Main.cs` 是插件入口；聊天 API 当前默认使用 DeepSeek 的 OpenAI 兼容接口。项目目标框架为 .NET 8 / Windows。

## 功能表

| 功能 | 说明 |
|---|---|
| AI 对话 | 使用 OpenAI Chat Completions 兼容格式进行对话；支持流式响应。 |
| API 配置 | 可配置 API Key、Base URL、模型名称、最大 Token 数与温度。默认地址为 `https://api.deepseek.com/v1`，默认模型为 `deepseek-v4-flash`。 |
| 模型预设 | 设置页列出 DeepSeek、OpenAI、Anthropic、Google、阿里通义千问、智谱、月之暗面、百度和 SiliconFlow 的模型名称。它们是预设项，不是各厂商独立的 API 客户端；需要服务端兼容 OpenAI Chat Completions 格式，并按该服务配置 Base URL 和模型。 |
| Agent 工具 | `Agent/Tools` 下有 **23 个**实现 `ITool` 的工具，包括文件读写、命令执行、网页/代码搜索、记忆和 Mod 操作；典型工具有 `ReadFileTool`、`WriteFileTool`、`RunCommandTool`、`SearchCodeTool`。 |
| 记忆与作息 | 插件使用 `Memory` 保存和检索记忆，并使用 `Schedule` 管理作息与主动互动。 |
| 多实例通信 | 插件使用 `IPC` 模块进行实例间通信，并包含辩论和多桌宠聊天管理。 |
| MCP 包管理 | Agent 提供 MCP 包的列出、安装和卸载工具。 |
| TTS | 仓库中有 TTS 实现代码，但当前未接入 `Main.cs` 的插件运行流程；不属于当前可用功能。 |

设置页中的模型预设仅提供模型名称。实际可用性取决于所配置的 API 服务是否支持对应模型及 OpenAI 兼容接口。

## 安装配置

### 环境要求

- Windows x64
- VPet（虚拟桌宠模拟器）
- .NET 8 SDK
- 可访问的 OpenAI Chat Completions 兼容 API 及其 API Key

### 构建和安装

在仓库根目录运行：

```powershell
dotnet build VPet.Plugin.MeiChat/VPet.Plugin.MeiChat.csproj -c Release
```

或在 Windows 上运行 `build.bat`。脚本会尝试检测 VPet 的常见安装目录，构建后将插件 DLL 安装到：

```text
<VPet目录>\mod\MeiChat\plugin\
```

若自动检测不到 VPet 安装目录，请手动将构建产物复制到上述目录：

```text
VPet.Plugin.MeiChat\bin\Release\net8.0-windows\VPet.Plugin.MeiChat.dll
```

构建使用 NuGet 包 `VPet-Simulator.Windows.Interface`（版本 `1.1.0.66`）。

### API 配置

在 VPet 中打开 MeiChat 插件设置，填写：

1. **API Key**：由你使用的 API 服务提供。
2. **API 地址**：OpenAI Chat Completions 兼容的 Base URL，例如 `https://api.deepseek.com/v1`；客户端会在末尾追加 `/chat/completions`。
3. **模型名称**：从预设中选择，或输入服务端支持的模型 ID。

点击“测试 API 连接”确认配置后保存。首次启动默认使用 `deepseek-v4-flash` 和 `https://api.deepseek.com/v1`。

## 快速上手

1. 安装 VPet 与 .NET 8 SDK，下载或克隆本仓库。
2. 按“安装配置”构建并安装插件；如果 `build.bat` 没有检测到安装目录，手动复制 DLL。
3. 启动或重启 VPet，在 MeiChat 插件设置中填写 API Key、Base URL 和模型，然后测试并保存。
4. 打开 MeiChat 聊天窗口开始对话。输入 `/agent` 或 `/思考` 切换 Agent 模式。

Agent 的命令执行可能会修改系统或文件。默认情况下命令执行需要用户确认；启用 Auto 模式会减少确认，但危险操作仍需确认。请只配置可信的 API 服务，并仔细检查执行请求。

## 项目结构

```text
VPet.Plugin.MeiChat/
├── Main.cs                 # VPet 插件入口、模块生命周期与 API/Agent 初始化
├── DeepSeekClient.cs       # OpenAI Chat Completions 兼容客户端
├── DeepSeekTalkBox.cs      # VPet 原生聊天接入
├── Agent/
│   ├── AgentEngine.cs      # Agent 执行流程
│   └── Tools/              # 23 个 ITool 工具实现
├── IPC/                    # 多实例通信、辩论与多聊天
├── MCP/                    # MCP 包定义与安装管理
├── Memory/                 # 记忆管理
├── Models/                 # 应用配置、消息与主题模型
├── Schedule/               # 作息和主动互动
├── TTS/                    # TTS 实现代码（当前未接入主流程）
└── Views/                  # WPF 聊天、记忆与设置窗口
```

仓库根目录还包含 `MeiPetMod/` 角色 Mod 资源、`TestPlugin/` 独立测试插件项目，以及 `build.bat` 构建安装脚本。

## 架构简述

- `Main` 管理 VPet 插件生命周期，并初始化聊天 API、Agent、记忆、作息、IPC 和 Mod 集成。
- `DeepSeekClient` 通过 OpenAI Chat Completions 兼容协议发送请求。模型服务厂商由 Base URL 与模型 ID 决定；设置页预设不代表每个厂商都有专用客户端。
- Agent 由 `AgentEngine`、`ToolRegistry` 和 `ITool` 实现组成。工具注册后，模型可提出工具调用，再由插件执行对应操作。
- `Memory`、`Schedule`、`IPC` 和 `MCP` 都在 `Main.cs` 或其初始化的 Agent 工具流程中实际使用。
- `TTS/` 下虽然有提供者与服务实现，但当前 `Main.cs` 没有创建或调用 TTS 服务，因此它尚未接入插件运行流程。

## FAQ

**Q: 默认使用什么 API 和模型？**

A: 默认 Base URL 是 `https://api.deepseek.com/v1`，默认模型是 `deepseek-v4-flash`。可在插件设置中修改。

**Q: 选择了其他厂商的模型预设就一定能调用吗？**

A: 不一定。聊天客户端使用 OpenAI Chat Completions 兼容协议；你需要填写能提供该协议的服务 Base URL，并确认服务端支持所选模型 ID。

**Q: API Key 保存在哪里？**

A: 配置保存在当前 Windows 用户的 `%APPDATA%\MeiChat\` 目录下。代码将配置序列化为 JSON；不要分享配置文件或将真实 API Key 提交到仓库。

**Q: 为什么构建或安装失败？**

A: 确认安装了 .NET 8 SDK 与 VPet；构建失败时检查 NuGet 还原输出。若 `build.bat` 未检测到 VPet 路径，请按上文手动复制 DLL。

**Q: TTS 能在当前版本中使用吗？**

A: 不能从当前主插件流程中启用。仓库有 TTS 源码，但 `Main.cs` 未接入它。

## 历史版本

### v1.0

当前仓库没有可核实的 v1.0 发布标签、Release 或变更说明，因此不列出未经验证的 v1.0 功能或发布日期。当前项目文件中的版本号为 `2.2.0`。

## License

许可证条款以仓库根目录的 `LICENSE` 文件为准。若该文件尚未合入当前分支，请先确认授权后再使用或分发。

## 致谢

- [VPet-Simulator.Windows.Interface](https://github.com/LorisYounger/VPet) — VPet 插件接口。
- DeepSeek 及其他 API 服务提供方 — AI 模型与兼容接口服务。
- **DARK20050101** — 项目维护。
