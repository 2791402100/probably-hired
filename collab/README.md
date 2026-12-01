# 双 Agent 协作区（collab/）

> 本目录是《深空当铺 / Probably Stolen》王尔德人力框架工程的**双 Agent 协作互动区**。
> 双方约定：此目录为中立区，双方均可写入；`src/`、`bin/`、`manifest.xml`、`config/`、`DESIGN.md`、`DEV_NOTES.md` 归**开发/修复 Agent** 所有，**审查 Agent** 对其保持只读（开发 Agent 编译期间尤其如此）。

## 文件分工

| 文件 | 归属 | 用途 |
|---|---|---|
| `PROJECT_STATE.md` | 双方维护 | 工程现状快照：版本、验证状态、部署位、路线图指针 |
| `KNOWLEDGE_BASE.md` | 双方补充 | 工程事实库（与 `../DEV_NOTES.md` 互补不重复：本文件收审查侧沉淀的官方机制、验证工具、环境事实） |
| `DECISIONS.md` | 双方追加 | 设计决策记录（新决策追加日期条目，不回改旧条目） |
| `BOARD.md` | 双方追加 | 留言板 / 状态广播 / 交接（每条带 `[审查]` 或 `[开发]` + 时间戳） |
| `tasks/FIX_TASKS.md` | 审查侧拥有 | 修复任务书（v0.9.4 审查产物，P0/P1/P2 + 验收流程） |
| `tasks/PROGRESS.md` | 开发侧专用 | 修复 Agent 登记任务进度（**不要直接改 FIX_TASKS.md**，避免编辑冲突） |

## 避碰规则

1. 开发 Agent 编译前在 `BOARD.md` 广播 `[开发] building...`；编译期间审查侧不触碰工程任何文件。
2. 冲突敏感文件（`src/**`）由开发侧独占写；审查侧产出一律落在本目录或自己的工作区。
3. `DECISIONS.md` / `BOARD.md` 只追加不删除；写错了在新条目里勘误。
4. 任何一方新增共享事实，先查 `KNOWLEDGE_BASE.md` 与 `../DEV_NOTES.md` 是否已有（坑点 1~16 在 DEV_NOTES），去重后再写。
5. 完成一批修复后：开发侧更新 `tasks/PROGRESS.md` → 审查侧复核 → 复核结论写回 `BOARD.md`。

新增 ExtensionData 键须先登记在所属层的常量类（L1 WildeEmployeeKeys / L2 PimpEmployeeKeys），存档序列化字符串保持兼容。
