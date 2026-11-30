# 《劳务派遣 / Human Resources》文本外置替换与润色方案计划（R4）

> **状态**：草案待审（由开发 Agent 起草，已同步至 `collab/` 供用户与审查 Agent 共同评审；**未获批前不动 `src/`**）
> **目标版本**：`v0.9.8`（R4 文案外置、统一润色与双语基础收口）
> **基线版本**：`v0.9.7`（`wilde_balance.json v1.2.5`，ScanProbe 1046 方法全绿 `REFUSED=False`）

---

## 1. 现状盘点

扫描当前 `src/` 共计约 **530 处** 中文字符串，可分为两类：
- **A. 面向玩家的正式游戏文案（约 320 条，需全部外置与润色）**：
  1. 物品名称、风味文本、Tooltip（含清理残留的 `[王尔德人力]` 旧称谓，统一为《劳务派遣》口径）
  2. 「劳务派遣」开局流派文案 & 王尔德科技树 8 节点名称/描述
  3. 默认员工「三叶」强制收留剧情、启动物资包弹窗与四叶草发夹遗物文案
  4. 顾客对话与交易平板提示（外派雇主、求职签约客、周一同行商、贫穷者以物换契、归还代表、到期续约）
  5. 员工容器分栏面板（状态栏、按钮、Tooltip、主动用药反馈）
  6. 营养膏发放机面板（电源/储料仓/控制栏状态、扩容提示、手动喂满提示）
  7. 员工管理手册多页签 UI（名册、外派在途、维生与宿舍、辞退二次确认）
  8. 每日运营简报 & 夜日志（维生、外派小费、叛逃、哨兵综合征、归还/续约/收尸）
  9. 特征 Tag、雇主阵营与随机求职者姓名池
- **B. 内部开发日志与 F9 调试面板（约 210 条，建议保留代码内中文不进 CSV）**：
  - `Debug.Log` 诊断日志与 `WildeDevMenuDriver.cs`（63 条，发版前将默认关闭）不面向普通玩家，不进本地化表以免平白膨胀近 40% 维护与翻译成本。

---

## 2. 三种文本替换方式对比与推荐

经核查官方反编译源码（`.local_ref/game/ModLoader.cs:1783-1837` 与 `ModHelper.cs:107-150`），游戏引擎原生支持从 Mod 根目录的 **`Localization/*.csv`** 自动加载多语言键值表，并由 `ModHelper.GetLocalized(modId, key, args)` 按当前游戏语言检索（支持 `\n` 换行转义、`{0}` 占位符格式化、双引号与 `""` 转义）。

| 对比维度 | 方案 A：官方原生 `Localization/*.csv` + 轻量 `WildeLoc` 封装（**推荐**） | 方案 B：自建 `config/wilde_texts.json` 外置文本表 | 方案 C：仅直接修改 C# 代码内中文字符串 |
| :--- | :--- | :--- | :--- |
| **原版机制契合度** | **100% 官方原生**，`ModLoader` 启动自动载入 `Localization/zh.csv`、`en.csv` | 非官方约定，需自行读取解析 JSON | 无外置化 |
| **多语言与工坊扩展** | 玩家切换游戏语言自动切中/英；社区做日/俄/德翻译只需丢一个 `ja.csv` | 需自己写多语种探测与切表逻辑 | 无法多语言 |
| **文案润色与热改效率** | 用户/协作者可直接用 Excel / VS Code 集中审阅改词，**改文案无需重编 DLL** | 也可改文件不重编，但 JSON 多行/引号易写错 | 每次改字都必须改代码并重编 |
| **零权限与扫描器安全** | `ModHelper.GetLocalized` 零权限；`ScanProbe` 零隐患 | `ModHelper.ReadModFileText` 同样零权限 | 零权限 |
| **防裸键与变体保护** | `WildeLoc.T(key, fallback, args)` 处理 `zh-Hans` 回退与缺键兜底，绝不向玩家显示裸 `key`；支持 `WildeLoc.Pick` 多句随机变体 | 需手写同样封装 | 仅支持代码内硬改 |

### 推荐方案：**方案 A（官方 `Localization/*.csv` + `WildeLoc` 轻量封装层）**

#### 技术落地设计
1. **文件结构**（与官方 `ModLoader.LoadLocalization` 100% 对齐）：
   - `Localization/zh.csv`：主润色中文权威文本表（UTF-8，每行 `key,value`，换行用 `\n` 转义，含逗号文本用双引号包裹）
   - `Localization/en.csv`：英文基础对照表（先同步生成完整英文版，避免非中文玩家看到裸键或回退失败）
   - 部署同步：将 `Localization/` 目录一并部署至 `F:\Games\Probably Stolen\Mods\WildeHumanMod\Localization\`
2. **键名分层规范（兼顾 L2/L3 子 Mod 统一约定）**：
   - `hr_item_<id>_name` / `_flavor` / `_tooltip`：物品名称、风味文本、动态 Tooltip 模板
   - `hr_tech_<id>_title` / `_desc` / `_group`：王尔德科技树分页、分组与 8 节点
   - `hr_scenario_<key>`：开局流派标题、简介与 `startWith` 条目
   - `hr_story_sanye_<key>`：三叶收留剧情、启动包弹窗
   - `hr_dlg_<role>_<scene>[_1..3]`：顾客对话（雇主、求职者、同行商、以物换契、归还、续约；高频台词配 2~3 句变体增加活人感）
   - `hr_tablet_<key>`：原版交易平板 Tag 行与拒单理由
   - `hr_ui_container_<key>` / `hr_ui_dispenser_<key>` / `hr_ui_manual_<key>`：三大机器/手册 UI 控件与状态文本
   - `hr_log_<key>`：每日运营简报与夜日志
   - `hr_tag_<id>` / `hr_faction_<id>` / `hr_names_pool`：特征 Tag、阵营与随机求职者姓名池
3. **`WildeLoc.cs` 轻量安全层**（放 `src/Config/WildeLoc.cs`，零权限零反射）：
   - `WildeLoc.T(string key, string fallback, params object[] args)`：
     1. 调用 `ModHelper.GetLocalized(ModEntry.ModId, key, args)`；
     2. 若当前语种为 `zh-Hans` 等变体未命中而原版回退失败（返回了 `key` 本体），自动补查 `loadedMod.Localization["zh"]`（再失败则补查 `"en"`）；
     3. 若仍未找到，安全使用 `fallback` 格式化返回，**绝不向玩家暴露裸 key**；
   - `WildeLoc.Pick(string keyPrefix, int count, string fallback, params object[] args)`：用于雇主/求职/归还等多句随机台词变体；
   - 继续完全兼容 `ILaborDispatchApi.ResolveLine(...)`：先给 L2/L3 子 Mod 覆写机会，未覆写时走 `WildeLoc` 读取 L1 润色台词。
4. **语言切换与读档一致性说明**：
   - 科技树、开局流派、Tooltip、手册 UI、交易平板均为**动态回调实时取值**，切语言后立刻生效；
   - 物品 `name` / `flavorText` 在生成与读档重绑（`RebindAllLoadedContainers` / `RebindAllLoadedColorSigns`）时走 `WildeLoc` 刷新，同步保持一致。

---

## 3. 文案润色方向与风格准则

参考《深空当铺（Probably Stolen）》原版译文基调——**冷峻、务实、略带黑色幽默与底层空间站烟火气**（既不过度二次元，也不写成生硬的程序说明书）：

1. **术语彻底统一（消灭历史旧称）**：
   - 全部残留的 `[王尔德人力]` / `王尔德员工容器` 统一替换为 **「劳务派遣」 / 「员工档案箱（或劳务容器）」**，仅保留游戏原版渠道称呼 **「王尔德网络 / 文化部人脉」**；
   - 严格沿用 [DESIGN.md](file:///e:/AI/Antigravitymod/wildehumanmod/DESIGN.md) 已定稿术语：**派遣费**、**疲惫清**、**员工管理手册**、**道具槽**、**身体强化手术**、**集装箱宿舍**。
2. **去“程序说明书味”，拆分为“风味描写 + 清晰机制提示”**：
   - 物品 `flavorText` 走空间站工业风短句（简短有画面感）；
   - Tooltip 机制行保持直观数据清晰（kcal/mL/kJ/百分比），让玩家一眼读懂规则。
3. **角色与顾客台词活人化（增加多句变体）**：
   - **三叶**：克制、疲惫、带点卑微却倔强的底层女孩语气，突出四叶草发夹与绿针伏笔；
   - **外派雇主**：按阵营（下层区苦力/黑市掮客/上层区体面人）区分口吻，喜好/厌恶/拒单台词更有性格；
   - **求职者 & 贫穷者卖身契**：突出空间站底层讨生活的现实感与无奈感；
   - **周一同行商人**：熟络老练的灰色跑腿商人口吻；
   - **归还与续约**：顺带优化之前 `DEV_NOTES.md` 记录的“同台 1 有效 + 1 无效员工时重复拒收台词”体验小瑕疵（可选顺手修）。

---

## 4. 分阶段实施节奏（待审批后执行）

1. **Phase R4-1（底座搭建）**：新增 `src/Config/WildeLoc.cs`，建立 `Localization/zh.csv` 与 `Localization/en.csv` 骨架并验证 `ModLoader` 加载与 `ScanProbe` 全绿；
2. **Phase R4-2（全量抽离）**：按 9 大业务域把 `src/` 中约 320 条玩家可见文案全部迁移至 `WildeLoc.T` / `WildeLoc.Pick`，同时保留中文 fallback；
3. **Phase R4-3（精修润色与人工校审）**：集中润色 `Localization/zh.csv`（并同步精译 `en.csv`），把完整中文文案表提交给用户逐区审阅、微调口吻；
4. **Phase R4-4（编译部署 + 扫雷验收）**：`dotnet build -c Release` + `ScanProbe.exe` 零警告零硬拒 + 部署测试目录（含 `Localization/`）实机核验中英文显示、换行、富文本颜色标签与占位符无错位。

---

## 5. 待用户与审查侧确认的 4 个问题

1. **替换方式**：是否批准采用 **方案 A（官方原生 `Localization/zh.csv` + `en.csv` + `WildeLoc` 封装层）**？
2. **英文表范围**：本轮 R4 是 **同步产出完整 `zh.csv` + `en.csv`**，还是 **先专心打磨 `zh.csv`，`en.csv` 先用机翻/精简英文占位待发布前再润色**？
3. **文案风格偏好**：整体语气是偏 **原版冷峻黑色幽默工业风**，还是偏 **简洁清晰功能直白风**？对「员工容器」的显示名称，继续叫 **「员工容器」** 还是改成更有代入感的名称（如 **「劳务档案盒 / 员工名牌 / 契约箱」**）？
4. **F9 调试菜单与日志**：是否同意 `Debug.Log` 与 `WildeDevMenuDriver.cs`（F9 调试面板）保持代码内中文、不进入 `Localization/*.csv`？
