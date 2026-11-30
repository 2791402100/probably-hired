# 文本润色方案计划（TEXT_POLISH_PLAN）

> **状态（2026-11-26 审查侧更新）**：本文件与开发侧 `tasks/LOCALIZATION_PLAN.md` 经审核合并——**后者为唯一执行蓝本**（盘点更细、含 zh 变体回退与台词变体设计）；本文件保留两项被并入的资产：① §三 的分域批次纪律（R4-2 应按其 §1 九大业务域分小批推进，每批编译+扫描+冒烟）；② `collab/tools/text_audit.py`（已升级 v2：新增重复键检测，官方解析器同键后行覆盖）。下游键名政策与长度预算见 DECISIONS #11。

> 提出方：审查 Agent，2026-11-26。执行方：开发 Agent。
> 现状盘点（只读取证）：**636 条内嵌中文字面量，分布 15 个文件**（ClientOperations 94 / ContainerService 94 / ManualUI 66 / DevMenu 63 / LifeSupport 56 / Sanye 54 / Pricing 44 / ItemRegistry 43 / TradePatches 31 / TechTree 30 / SupplyAndVendor 15 / ModEntry 12 / SaveRepo 8 / Settings 7 / Briefing 5）；官方本地化通道（`Localization/*.csv` + `ModHelper.GetLocalized`）零使用；部署目录无 Localization 文件夹。

---

## 一、三种文本替换路线对比

| | A. 官方 CSV 本地化通道（推荐） | B. 外置 JSON 自研表 | C. 硬编码直改润色 |
|---|---|---|---|
| 做法 | `Localization/zh.csv + en.csv` + `ModHelper.GetLocalized(modId, key, args)` | 自建 JSON 文本表 + `ReadModFileText` 自研解析 | 直接改 C# 字符串 |
| 多语言 | ✅ 工坊英文/日文玩家原生可玩 | ⚠️ 要自建回退链 | ❌ 仅中文 |
| 润色迭代成本 | ✅ **改 CSV 重启即见，零重编译** | ✅ 同 | ❌ 每个字都要编译+部署 |
| 信任/审查影响 | ✅ **CSV 不参与 DLL 哈希，润色不触发信任 Changed 重审** | 同左 | ❌ DLL 哈希每次变 |
| 官方行为保障 | ✅ 缺键回退 en → 回显键名+一次警告（漏网之鱼自动显形） | 需自建 | — |
| 条件台词（按阵营/状态） | 交给现有 `RegisterLineOverride` 台词池（它本来就是干这个的） | 重复建设 | ❌ |
| 社区兼容 | ✅ 官方文档背书的标准姿势 | ⚠️ 非标 | ❌ |

**结论：A 为主体；条件性台词维持现有台词池；B/C 否决**（B 的"条件选词"职责已被台词池承担；C 在 636 条规模下不可维护，且每次润色都改变 DLL 哈希）。

## 二、实施架构

### 2.1 WildeText 薄包装（唯一新增代码基建）

```csharp
public static class WildeText
{
    // GetLocalized 官方链：当前 locale → en 回退 → 缺失回显键名并警告一次
    public static string Get(string key, params object[] args)
        => ModHelper.GetLocalized(ModEntry.ModId, key, args);
}
```

- 迁移后**所有用户可见文本**走 `WildeText.Get("wilde_…")`；
- **不迁移**：`Debug.Log/LogWarning`（开发者日志）、内部状态机字符串、原版物品名（游戏自带本地化）、`manifest.xml` Description（XML 不可本地化，保持双语一行）。

### 2.2 键命名规范（CSV 分区即注释分区）

`wilde_<域>_<名>`，七域前缀：

| 前缀 | 覆盖 | 示例 |
|---|---|---|
| `wilde_item_` | 物品名/短述/风味（ItemRegistry 43 条） | `wilde_item_dispenser_name` |
| `wilde_negot_` | 原版交易平板 GunRequirementRow 行（TradePatches 31 条） | `wilde_negot_req_rent_days` |
| `wilde_reject_` | GetNotBuyingReason 拒因 | `wilde_reject_dead_container` |
| `wilde_line_` | 客户台词（买家/求职者/归还/续约/三叶） | `wilde_line_buyer_arrive` |
| `wilde_brief_` | 夜间简报/晨报行 | `wilde_brief_fed_all` |
| `wilde_ui_` | 手册面板、容器窗口标签、按钮、Dev 菜单 | `wilde_ui_manual_title` |
| `wilde_tip_` | 物品 tooltip 附加行 | `wilde_tip_worker_sat` |

插值改造：`$"限 {a}/{b} 人"` → 键值 `"限 {0}/{1} 人"`，调用 `WildeText.Get(key, a, b)`。

### 2.3 CSV 书写规范（官方解析规则，写错即乱码/断行）

- UTF-8 编码；每行 `key,value`，首逗号分隔；**含逗号/引号的值用 `"…"` 包裹，内部引号写 `""`**；换行写 `\n`；
- **仅支持 `{0}` 式占位**（禁 SmartString；复数/单数用独立键）；
- `#` 开头为注释行——用作批次与润色标记（如 `# B2 交易层`）；
- 文件名 `zh.csv` + `en.csv`；**en 必须存在**（官方回退链是 en，缺 en 则其他语言环境玩家直接看到键名）。

## 三、分批迁移计划（每批：编译零警告 → ScanProbe 复扫 → 场景冒烟 → audit 零孤儿）

| 批次 | 内容 | 涉及文件 | 验收场景 |
|---|---|---|---|
| **B0 基建** | Localization 目录 + 双 CSV 骨架 + WildeText 包装类 | 新增 `src/Text/WildeText.cs` | 编译+扫描通过；无行为变化 |
| **B1 物品层** | 物品名/短述/风味 → `wilde_item_*` | ItemRegistry、ItemIds | 商人货架/容器内 tooltip 全中文正常 |
| **B2 交易层** | 平板行 + 拒因 → `wilde_negot_*`/`wilde_reject_*` | TradePatches、ClientOperations(部分) | 买家平板行、普通客拒因文案正常；插值数字对位 |
| **B3 台词层** | 全部客户/三叶台词 → `wilde_line_*`；与 `RegisterLineOverride` 打通（L2 覆写 = 注册调自己 GetLocalized 的 lineFactory） | ClientOperations、Sanye | 三叶开局、买家到访、归还、续约台词正常 |
| **B4 简报层** | 夜报/晨报/即时日志 → `wilde_brief_*`（多行用 `\n`） | Briefing、Pricing、LifeSupport(用户可见部分) | 一夜简报聚合渲染无断行 |
| **B5 UI 层** | 手册、容器窗口、按钮、Dev 菜单 → `wilde_ui_*` | ManualUI、DevMenu、ModEntry | 读档后按钮文案仍刷新（T1-2 回归） |
| **B6 清扫** | tooltip + audit 脚本扫剩余字面量（排除 Debug.Log 白名单） | 全量 | `collab/tools/text_audit.py` 双向零孤儿 |

## 四、校验工具（已随本计划提供）

`collab/tools/text_audit.py`：
- 键侧：解析 `Localization/*.csv` 全部键；
- 用键侧：grep 源码 `WildeText.Get("…")` / `GetLocalized(…, "…")` 调用；
- 报告：**缺失键**（代码用了 CSV 没有）/ **孤儿键**（CSV 有代码没用）/ **硬编码残留**（非 Debug 白名单的中文字面量清单）。
- 用法：`python collab/tools/text_audit.py <工程根>`，零依赖。

游戏内兜底：官方缺键行为 = 控制台警告一次 + UI 显示键名，漏网自动显形。

## 五、润色工作流（迁移完成后）

1. **润色者只改 CSV**：改 `zh.csv` → 重启游戏 → 现场看效果；不动代码、不编译、不触发 DLL 哈希变化（本地测试无需重走信任审批）。
2. **风格基调**（对齐原版中文文案）：赛博朋克"高科技、低福利"的冷幽默电报体——简报行短促（"维生池 -2000 kcal，全员开饭"式）、拒因一句话、台词可带黑话；三叶保持人设口吻（病弱、低声下气但坚韧）。en 先机翻占位防漏，发版前人工过一遍。
3. **发布节奏**：润色定稿后随版本一次性编译发布（Workshop 新版本本来就要走 Changed 复审，别让每个错别字都触发一次）。

## 六、风险与坑（执行时核对）

1. **locale 文件名唯一硬不确定点**：官方指南示例为 `en.csv/fr.csv…`；中文应为 `zh.csv`，**若冒烟时中文仍回显键名/英文**，查 `ModHelper.GetCurrentLocale()` 实际代码（F8 控制台可查）并改用对应文件名（如 `zh-Hans.csv`）。
2. **菜单阶段禁调**：本地化随 Mod 资产加载，晚于 `Init/OnEnable`；现有工厂/窗口都在店内场景调用（安全），DevMenu 若涉及主菜单渲染需留意。
3. **格式化异常回退**：占位符数量不匹配时官方返回原文不崩溃；audit 脚本会比对占位符数量。
4. **`string.Join` 拼接**：只包标签部分，成员（物品名）保持原样。
5. **636 条的边界**：先跑 audit 脚本得到真实"用户可见"清单（预计 Debug.Log 类占两成），再按批次消化，不要一次性全量替换。

## 七、验收总流程

1. B0~B6 每批：`dotnet build -c Release` 零错误零新警告 → ScanProbe 复扫 `REFUSED=False` → 对应验收场景冒烟 → PROGRESS.md 登记；
2. B6 收口：audit 脚本三向零报告；游戏内完整流程（开局流派→灯牌→三叶→同行商→外派→归还→续约）文案全链目检；
3. 润色期开始后：PROGRESS 不再登记（无代码变化），润色定稿随下个版本号发布。
