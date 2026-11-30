# L2《可能是皮条客》`RegisterKinkProfile` → L1 `DispatchTagDefinition` 接入映射一页契约

> **适用版本**：L1 `wilde_human_mod >= v0.9.8`（`config/wilde_tags.json` 契约 `v1.0.0`）
> **设计依据**：`DECISIONS.md` #3 / #11 / #13 / #14 —— L1 Tag 池为全系列统一核心议价判定与台词挂钩基座，L2/L3 无需重写议价或台词引擎，只需向 `ILaborDispatchApi.RegisterTag` 投递 `DispatchTagDefinition` 即可自动接入全链。

---

## 1. 字段一比一映射表

| L2 `KinkProfile` 概念 | L1 `DispatchTagDefinition` 字段 | 类型与语义 | 备注 |
| :--- | :--- | :--- | :--- |
| 性癖 ID（如 `pimp_bondage`） | `TagId` | `string`（唯一） | 建议带 `pimp_` 前缀防重名 |
| 性癖显示名键 | `DisplayNameKey` + `DisplayName` | `string` | `DisplayNameKey` 填 L2 自家 CSV 键（如 `pimp_tag_bondage`）；L1 按 `OwnerModId` 跨 Mod 解析 |
| 来源 Mod 归属 | `OwnerModId` | `string`（必填） | 填 `"probably_pimp"`；卸载时 `UnregisterAllByMod` + 读档 `RunOrphanUnitTypeSweep` 自动清扫孤儿 Tag |
| 性癖/特质分类 | `Category` | `string` | L2 填 `"kink"` / `"kink_taboo"`（L1 保留 `physical/service/professional/temperament/flaw`） |
| 需求热度权重 | `PoolWeight` & `FactionLikedWeights` | `float` & `Dictionary<string, float>` | L2 行情轮换时动态调权重并重调 `RegisterTag` 即可实时改雇主点单概率 |
| 求职者自然生成权重 | `CandidateWeight` | `float` | 设 `0` 表示仅通过 L2 调教/养成获得，不随普通求职者刷出 |
| 可否喜好 / 可否厌恶 | `CanBeLiked` / `CanBeDisliked` | `bool` | 纯雷区性癖可设 `CanBeLiked=false, CanBeDisliked=true` |
| **分级溢价乘区（必选）** | **`LikedPriceBonus`** | `float?` | 例：普通性癖 `+0.50f`、稀缺 `+1.00f`、禁忌 `+1.50f`；`null` 回退 L1 全局 `+0.20f` |
| **厌恶压价乘区（必选）** | **`DislikedPricePenalty`** | `float?` | 例：`-0.30f` / `-0.40f`；`null` 回退 L1 全局 `-0.25f` |
| **合法性轴（必选）** | **`LegalRiskClass`** | `int` | `0`=合法、`1`=灰色、`2`=禁忌（供 L2 眼线钓鱼 / 治安查扣 / 街声联动直接判定） |
| 互斥性癖/特质 | `OppositeTags` | `List<string>` | 与 L1 或 L2 其他 Tag 双向防冲突 |
| **雇主委托多句台词** | `BuyerRequestLines` | `Dictionary<string, List<string>>` | 键为阵营名或 `"default"`；条目写 **`"key:pimp_kink_xxx_req_1"`** 指向 L2 自家 `Localization/*.csv`（L1 按 `OwnerModId` 解析，禁止读 L1 键），`|` 分隔任意多句，`{0}`=天数 |
| **命中喜好/厌恶台词** | `BuyerLikedLines` / `BuyerDislikedLines` | `Dictionary<string, List<string>>` | 同上，支持 `"key:pimp_..."` 与多句 `|`；若需按复杂上下文（老主顾/街声）动态拼句，仍可用 `RegisterLineOverride` 享最高优先级 |

---

## 2. L2 最小接入代码示例（15 行即跑通议价 + 多句台词 + 治安分级）

```csharp
var api = ModHelper.GetExposed<ILaborDispatchApi>("wilde_human_mod", "labor_dispatch_api");
api.RegisterTag("probably_pimp", new DispatchTagDefinition
{
    TagId = "pimp_velvet_vip",
    DisplayName = "丝绒包厢",
    DisplayNameKey = "pimp_tag_velvet_vip", // 读取 probably_pimp/Localization/zh.csv & en.csv
    Category = "kink",
    PoolWeight = 0.8f,
    CandidateWeight = 0.0f, // 仅养成解锁，不随普通路人生成
    LikedPriceBonus = 0.75f, // 命中喜好 +75%，交易平板自动显示 "+75%"
    DislikedPricePenalty = -0.35f,
    LegalRiskClass = 1, // 灰色业务
    FactionLikedWeights = new Dictionary<string, float> { { "FACTION_UPPER_LEVEL", 2.5f } },
    BuyerRequestLines = new Dictionary<string, List<string>>
    {
        { "FACTION_UPPER_LEVEL", new List<string> { "key:pimp_line_velvet_req_ul_1" } },
        { "default", new List<string> { "key:pimp_line_velvet_req_def_1" } }
    }
});
```

---

## 3. 优先级与热拔插保障
1. **台词解析优先级**：`ILaborDispatchApi.ResolveLine`（L2 动态覆写） → `DispatchTagDefinition` 对应阵营/默认行集（按 `OwnerModId` 解析 `key:`） → L1 阵营通用库；
2. **议价解析**：`EvaluateDeploymentOffer` 逐条累加 `LikedPriceBonus` / `DislikedPricePenalty`，并实时透出给交易平板百分比列；
3. **热拔插安全**：L2 停用卸载后，L1 读档 `RunOrphanUnitTypeSweep` 自动清扫员工 `Tags` 中的已失效 `pimp_*` 孤儿键，零坏档风险。
