---
name: mei-chat-mod-integration
description: MeiChat Mod 集成管理功能的开发状态和待办事项
metadata:
  type: project
  domain: vpet-mod
---

# MeiChat Mod 集成管理功能

## 当前完成的功能

### 文件结构

| 文件 | 说明 |
|------|------|
| `Models/ModConfig.cs` | Mod 配置模型，持久化到 `%APPDATA%/MeiChat/mod_configs/{name}.json` |
| `Agent/Tools/ModManager.cs` | 生命周期管理：扫描 `MW.Plugins`（代码插件）+ 文件系统（所有 Mod 目录） |
| `Agent/Tools/CallModFunctionTool.cs` | AI 工具：`call_mod_function(mod_name, function_name, arguments)` |
| `Views/ModSettingsWindow.xaml/.cs` | `/mod` 管理界面 |

### 扫描机制

1. **MW.Plugins** — 代码插件（MainPlugin 子类），可反射调用公开方法
2. **文件系统扫描** — `VPet/mod/` + Workshop 目录，通过 `info.lps` 解析名称

### 指令提示词格式

- 代码插件：`说「关键词」→ call_mod_function(function_name="方法名" [参数=值])`
- 资源/动画包：`说「名称」与此 Mod 相关。此 Mod 是资源/动画包（无代码接口）`

### 启动流程

1. `LoadPlugin()` → 创建 `ModManager` 实例（不扫描）
2. `GameLoaded()` → `ModManager.ScanAndSync()` 扫描 Mod
3. `InitializeAgentEngine()` → `EnsureScanned()` 确保已扫描 + `GetModInstructions()` 注入指令到 AI 提示词

## 待解决

- **非代码 Mod（动画/资源包）无法被 `call_mod_function` 调用** — 需要不同机制（如通过 VPet 原生 API 触发）
- **用户需要在 `/mod` 手动编写有效的调用指令** — 自动生成的只是初始模板
- `call_mod_function` 只能调用 `MainPlugin` 子类的公开方法

## 已知问题（已修复历史）

1. ~~路径计算少一层 `..`，Workshop Mod 没扫到~~ ✅
2. ~~`ModName` 用了数字目录名而非实际名称~~ ✅
3. ~~时序 bug：`ScanAndSync` 在 `GameLoaded` 中执行，但引擎可能提前初始化~~ ✅
4. ~~自动生成的技术签名用户看不懂~~ ✅
5. ~~`_pollThread` 空指针导致 IPC 无法初始化~~ ✅
6. ~~配置文件存 DLL 目录被 Steam Workshop 还原~~ ✅
