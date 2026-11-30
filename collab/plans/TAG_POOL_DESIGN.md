# 《劳务派遣》自定义 Tag 池与雇主台词挂钩设计方案（R4 前置）

> **状态**：草案待审（开发 Agent 起草，已同步至 `collab/` 供用户与审查 Agent 评审；获批后再动 `src/`）
> **目标**：先于 R4 文本迁移（B0~B6）落地数据驱动的「自定义 Tag 池」，打通 **Tag 池 ↔ 阵营权重 ↔ 雇主多句委托台词 ↔ L2/L3 扩展接口** 的全链路。

---

## 1. 现状痛点
1. 当前 `BuyerTagPool` 仅硬编码 6 个泛化形容词（`gentle/tidy/efficient/polite/hardworking/punctual`），无法由配置文件自由增删扩展；
2. `DispatchTagDefinition.PoolWeight` 虽已定义却未参与实际加权随机抽选，也没有按阵营区分需求权重；
3. 雇主进门台词固定为通用一句话，与本次抽中的 `LikedTag` / `DislikedTag` 脱节，缺乏具体业务场景（如金属卸货、临时接待、暗街清账）；
4. 若先做 R4 文本迁出再改 Tag 挂钩，会导致台词键结构返工；因此按 `DECISIONS.md` #11 先落地本架构。

---

## 2. 数据驱动架构：`config/wilde_tags.json` + 扩展 `DispatchTagDefinition`

### 2.1 独立外置配置文件：`config/wilde_tags.json`
沿用 `wilde_balance.json` 同款零权限加载链路（`ModHelper.ModDataFileExists` / `ReadModFileText` / `WriteModDataFileText`，带 `version` 平滑升级机制），允许玩家或二创作者无需重编 DLL 即可自由新增/调整 Tag 与对应雇主台词。

每条 Tag 档案结构示例：
```json
{
  "tag_id": "strong",
  "display_name": "体格健壮",
  "display_name_key": "wilde_tag_strong",
  "category": "physical",
  "pool_weight": 1.0,
  "candidate_weight": 1.0,
  "can_be_liked": true,
  "can_be_disliked": true,
  "opposite_tags": ["frail"],
  "faction_liked_weights": {
    "FACTION_LOWER_LEVEL": 2.2,
    "FACTION_BLACK_MARKET": 1.2,
    "FACTION_UPPER_LEVEL": 0.4
  },
  "faction_disliked_weights": {
    "FACTION_LOWER_LEVEL": 0.5,
    "FACTION_BLACK_MARKET": 0.8,
    "FACTION_UPPER_LEVEL": 1.6
  },
  "buyer_request_lines": {
    "FACTION_LOWER_LEVEL": [
      "船坞刚卸下来一批精炼金属，我手下人全累趴了。|找个手脚麻利、扛得动重货的跟我顶 {days} 天，工钱现结。",
      "货舱里堆了几吨废钢急着清场，细皮嫩肉的可吃不消。|来个力气大的干 {days} 天，要求都写平板上了。"
    ],
    "FACTION_BLACK_MARKET": [
      "有几箱不好走明面的重货要连夜倒腾。|挑个身板结实、扛得住折腾的借我 {days} 天。"
    ],
    "default": [
      "手头有批重体力活缺人手。|帮我挑个力气大、能干 {days} 天的员工吧。"
    ]
  },
  "buyer_liked_lines": {
    "default": [
      "这身板一看就能扛货，正合我意！报价开在平板上了。"
    ]
  },
  "buyer_disliked_lines": {
    "default": [
      "我这次要的是精细活，这种大老粗手脚太重，我可给不出高价。"
    ]
  }
}
```
> **多句结构约定**：单条字符串内使用 `|` 分隔为多句，构造原版 `Dialogue` 时自动链式调用 `.NextDialogue().SetText(...)`，完美还原原版 NPC 多句对话节奏！同时保留 `display_name_key` / 台词键支持，与后续 R4 `Localization/zh.csv + en.csv` 无缝衔接。

### 2.2 升级 `DispatchTagDefinition`（与 L2 `RegisterKinkProfile` 同构）
在 `src/Api/LaborDispatchInterfaces.cs` 中向 `DispatchTagDefinition` 追加可选字段（**全向后兼容，不破坏已有 `WildePimpR0` 调用**）：
- `Category`、`CandidateWeight`、`CanBeLiked`、`CanBeDisliked`、`OppositeTags`
- `FactionLikedWeights`、`FactionDislikedWeights`
- `BuyerRequestLines`、`BuyerLikedLines`、`BuyerDislikedLines`
- 并在 `ILaborDispatchApi` 新增便捷查询：`TryGetTagDefinition(string tagId, out DispatchTagDefinition def)` 与 `GetAllTagDefinitions()`。

### 2.3 抽选与台词解析管线
1. **求职者 / 贫穷者卖身契抽 Tag**：按 `CandidateWeight` 加权抽取 1~2 个 Tag，自动跳过 `OppositeTags` 互斥冲突（并保留旧存档未知 Tag 兜底显示）；
2. **外派雇主抽偏好与厌恶 Tag**：
   - 先决定雇主阵营（下层区 / 黑市 / 上层区）；
   - 按 `PoolWeight * FactionLikedWeights[faction]` 加权抽取 `LikedTag`（仅从 `CanBeLiked == true` 池抽）；
   - 按 `PoolWeight * FactionDislikedWeights[faction]` 加权抽取 `DislikedTag`（仅从 `CanBeDisliked == true` 且不等于 `LikedTag` 的池抽）；
3. **雇主进门台词解析顺序**：
   - ① 先查 `ILaborDispatchApi.ResolveLine("buyer_request_" + likedTag, faction, ...)`（给 L2/L3 最高覆写权）；
   - ② 再查 `LikedTag` 档案的 `BuyerRequestLines[faction]` → `BuyerRequestLines["default"]` 随机抽取一条（支持 `{days}` 替换与 `|` 多句拆分）；
   - ③ 最后回退至阵营通用开场白；
4. **台面放人反馈台词解析顺序**（喜好 / 厌恶 / 中立）：
   - 优先查 `ResolveLine` → 再查命中 Tag 对应的 `BuyerLikedLines` / `BuyerDislikedLines` → 最后回退至阵营口吻通用反应句（上层区自傲挑剔 / 黑市冷漠务实 / 下层区直白实在）。

---

## 3. L1 建议默认 Tag 池（10 个合规职场/劳务特质，零直接性内容）

| 分类 | TagId | 显示名 | 典型委托场景（L1 合规） | 阵营倾向 |
| :--- | :--- | :--- | :--- | :--- |
| **体力重活** | `strong` | 体格健壮 | 码头金属卸货、重箱搬运 | 下层区↑↑ / 黑市↑ |
| **体力重活** | `enduring` | 吃苦耐劳 | 连轴夜班值守、清扫货舱 | 下层区↑↑ / 黑市↑ |
| **接待门面** | `presentable` | 仪态得体 | 临时接待、商业晚宴迎宾门面 | 上层区↑↑ / 黑市→ |
| **接待门面** | `polite` | 礼貌周到 | 贵宾端茶倒水、前厅客服 | 上层区↑↑ / 下层区→ |
| **专业办事** | `efficient` | 高效干练 | 账目整理、仓库分拣盘点 | 上层区↑ / 下层区↑ |
| **专业办事** | `tidy` | 细致整洁 | 贵重展柜保洁、仪器擦拭归档 | 上层区↑↑ / 下层区→ |
| **专业办事** | `tech_handy` | 懂点机械 | 管线检修打杂、机房辅助维护 | 下层区↑ / 黑市↑ |
| **性格风控** | `discreet` | 口风严实 | 暗街清点敏感货、机密跑腿 | 黑市↑↑ / 上层区↑ |
| **性格风控** | `gentle` | 温和耐心 | 照料伤病老人、后院看护安抚 | 上层区↑ / 下层区↑ |
| **性格风控** | `punctual` | 守时守信 | 准点交接班、跟单押运盯梢 | 全阵营均衡 |

> **向后兼容旧存档**：原 `hardworking`（勤恳踏实）自动保留别名映射至 `enduring` 或保留为第 11 个 Tag，确保既有存档（含三叶的 `gentle / tidy`）零断档！

---

## 4. 待确认问题（请用户拍板，也欢迎审查侧补充 L2/L3 衔接建议）
1. **配置文件拆分**：独立使用 `config/wilde_tags.json`（推荐），还是合入 `config/wilde_balance.json`？
2. **默认 Tag 池构成**：上述 10~11 个中性特质（互相可被抽为喜好或厌恶）是否合适？是否需要额外加入 2~3 个**纯负面特质**（如 `talkative` 话多、`clumsy` 毛手毛脚，只会被雇主厌恶、不会被喜好）？
3. **多句对话长度**：雇主进门用 **2 句结构**（第 1 句交代具体活计/风味，第 2 句点明租期与核心偏好），是否贴合您的预期？
