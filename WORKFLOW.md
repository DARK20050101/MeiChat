# 项目工作流

> 成熟团队标准：每次改动必须经过 Plan → Implement → Verify → Test → Ship。

## 角色

| 角色 | 职责 |
|------|------|
| **规划** | 分析需求、评估影响、确定优先级、列出改动文件 |
| **实现** | 按规范写代码、编译通过 |
| **审查** | Review diff、检查安全/线程安全问题、确认不破坏现有功能 |
| **测试** | 按测试清单手动验证关键路径 |
| **发布** | 提交 + 推送 + 更新文档 |

---

## 开发流程

### Phase 1: Plan（规划）

每个改动前确认：

```
[ ] 改什么？         → 具体功能点
[ ] 改哪些文件？     → 文件路径列表
[ ] 风险等级？       → P0(安全) / P1(质量) / P2(体验)
[ ] 如何验证不改坏？  → 测试步骤
[ ] 编译能过？       → dotnet build
```

### Phase 2: Implement（实现）

编码规范：

- 不改业务逻辑的重构：`lock` 纯加法、日志纯加法、提取公共方法 → **编译通过 = 功能正常**
- 改业务逻辑的改动：必须走完整测试流程
- 永远不加空 `catch { }`
- 所有共享状态必须加锁

### Phase 3: Verify（验证）

```
1. dotnet build → 0 error
2. git diff → 确认只改了预期文件、无残留调试代码
3. 检查异常路径：如果新增了 catch，是否打了日志？
4. 检查线程安全：如果新增了共享状态，是否加了锁？
```

### Phase 4: Test（测试）

#### 核心测试清单（每次必测）

```
☐ 基础聊天：随便说句话，AI 正常回复
☐ API 持久化：关 VPet → 重开 → 直接聊天（不需重新配置）
☐ /quiet：开关安静模式，重启后保持
☐ /speak：退出安静模式
```

#### 回归测试清单（涉及对应模块时测）

```
☐ Agent 模式：/agent → 读写文件 → 正常执行
☐ 记忆：AI 记住信息 → 重启后能回忆起来
☐ IPC：多开 VPet → 辩论/闲聊正常
☐ 定时作息：到时间桌宠自动工作/睡觉
☐ MCP 包管理：install/uninstall/list 三个工具正常返回
☐ 主动互动：长时间不动，桌宠说话频率符合预期（1h 检查、45min 冷却）
```

### Phase 5: Ship（发布）

```
1. git add -A
2. git commit -m "type: 简短描述"
   type: feat / fix / refactor / chore / docs
3. git push
4. 更新 SKILL.md 中的优化目录（如果完成了新优化项）
```

---

## 优化路线图

### Sprint 1 — 稳定（已完成 ✅）

| 优先级 | 任务 | 状态 |
|--------|------|------|
| P0 | 空 catch 加日志 | ✅ |
| P0 | MemoryManager 加锁 | ✅ |
| P0 | volatile 线程可见性 | ✅ |
| P0 | 抽取 StopWork 反射 | ✅ |
| P0 | Main._messages / AgentEngine._messages 加锁 | ✅ |
| P0 | WPF 属性 Timer 线程安全 | ✅ |
| P0 | CleanupLastTurn 回滚而非清空 | ✅ |
| P0 | 静态工具字段改构造器注入 | ✅ |

### Sprint 2 — 质量（当前）

| 优先级 | 任务 | 改动量 | 状态 |
|--------|------|--------|------|
| P1 | HttpClient Timeout 30s | 1 文件 | ✅ |
| P1 | _cts 泄漏修复 | 1 文件 | ✅ |
| P1 | MemoryManager.ChangeDirectory | 1 文件 | ✅ |
| P1 | Thread.Sleep → Task.Delay | 3-4 处 | ⬜ |
| P1 | MemoryManager 批量保存 | 1 文件 | ⬜ |
| P1 | 拆分 PlayModContentTool | 2 文件 | ⬜ |

### Sprint 3 — 功能

| 优先级 | 任务 | 状态 |
|--------|------|------|
| P2 | MCP 包管理框架 | ✅ |
| P2 | API Key DPAPI 加密 | ⬜ |
| P2 | 文件沙箱 | ⬜ |
| P2 | 单元测试项目 | ⬜ |

---

## 紧急回滚

```powershell
git log --oneline -5          # 看最近提交
git reset --hard HEAD~1       # 回退一个提交（本地）
git push --force              # 覆盖远程（慎用，仅紧急情况）
```

**必须先确认当前工作区干净（`git status` 无改动）再回滚。**
