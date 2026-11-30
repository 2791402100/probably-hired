# 文本扫盲报告（BLIND_SPOT_REPORT）——v0.9.13 全量硬编码中文普查

> 审查侧执行 2026-11-26。方法：`text_audit.py` v3 全量残留扫描（520 条原始命中）+ 三类玩家可见定向分类（对话 SetText / 反馈与简报插值串 / UI 构建字面量）+ 与 `zh.csv`（394 键）交叉比对定性。
> **总结论：玩家可见欠账共约 40 处，分三优先级；全部为"无键欠账"（CSV 没有对应键），未发现"有键未用"型 bug；配置层默认值与调试白名单另有定性。**

---

## 一、真对话残留（A 类，2 处）

| 位置 | 内容 | 状态 |
|---|---|---|
| `WildeClientOperationsService.cs:1660-1663` | 归还交接词（单人/集体两版内联） | 语料已交付（`RETURN_LINES_zh.csv`），待接线 |
| `WildeSupplyAndVendorService.cs:281` | 同行商成交词 `Dialogue().SetText("同行商人","合作愉快，下周一老时间再见。")` | **新发现**——建议键 `wilde_line_peer_accept_1..2`（顺手补变体："钱货两清。|下周一，老时间，老地方。"） |

## 二、玩家可见反馈串（B 类，19 处，高频交互面）

**`WildeEmployeeContainerService.cs` ×18**——主动用药/护理反馈全家：
- 无效员工、未解锁赤脚医生1、已死亡拦截、**疲惫轻成分不足拦截**、过量状态拦截、无疲惫免服、**药物过量警告**、已服用疲惫清（数值播报）、未患哨兵免注、医生反馈、护理品日上限等；
- 特点：全部为 `$"..."` 插值内联，含数值（疲惫减少 N 天、满意度 +N）。
- 建议：键族 `wilde_feedback_meduse_<场景>_<n>`（数值用 {0}/{1} 占位），随 B4 简报批次迁移；文案按风格卡重写（电报体、警告行末句刺）。

**`WildePricingAndDeploymentService.cs` ×1**——外派成交播报：
- `已外派 [{名字}] N 天，成交额 +X 信用点（明细）。`
- 建议：键 `wilde_notify_deal_done`（{0}=名、{1}=天数、{2}=金额；明细 BreakdownText 保留代码拼装或并入占位）。

## 三、UI 构建字面量（C 类，约 12 处）

| 面 | 位置 | 内容 | 优先级 |
|---|---|---|---|
| **续约面板整版** | `WildeClientOperationsService.cs:1838-1846` | 标签（选择期限/和平解约说明）+ 按钮 续7天/续14天/签终身/和平解约 | **P1 玩家每次续约必见**，键族 `wilde_ui_renew_*` |
| **三叶启动面板** | `WildeStarterAndSanyeService.cs:363/505` | 开门预告（含富文本色标签）+ "签下无限期契约，收留三叶" 按钮 | **P1 首次必见**，键族 `wilde_story_sanye_*` |
| 容器面板按钮/状态 | `WildeEmployeeContainerService.cs:627-636/218/314` | "使用/锁(医生1)"、"使用首件药品/需赤脚医生1"、"未绑定档案"、"待绑定员工档案"、"载入中..." | P2，键族 `wilde_ui_container_*` |
| 发放机面板 | `WildeLifeSupportService.cs:220/309/961` | "维生网络就绪"、"载入中..."、"自动投喂: 开/关" | P2，键族 `wilde_ui_dispenser_*` |
| 手册异常兜底 | `WildeEmployeeManualUI.cs:129` | 扩展页签渲染异常提示 | P3 可留（半诊断性质） |

## 四、配置层 CJK（有意设计，判为"可接受"，非债）

- `WildeOccupationConfig.cs`（23 条职业默认名）、`WildeTagPoolConfig.cs`（13 条 Tag 默认名）：**JSON 的 fallback 默认值**——正常路径走 `display_name_key`/键引用（wilde_tags.json 机制已验证），仅在 json 缺失时兜底出现。保留；若追求极致可改为 fallback 也走键。
- `WildeModSettings.cs`（6 条设置面板标签）：**玩家在 Mod 设置面板可见**——严格意义是最低优先级欠账（P3），随发版前统一批处理。
- `LaborDispatchInterfaces.cs:37/205`（人类员工/人类）：数据层默认显示名，同 fallback 定性。

## 五、白名单（用户拍板豁免，无需动作）

- `WildeDevMenuDriver.cs` 全文件（F9 调试面板，发版前默认关闭）；
- 各文件 `Debug.Log` 插值片段（520 条原始命中的大头，含 ModEntry/SaveRepository/BalanceConfig 日志行）。

## 六、处置建议

1. **P1 一批清偿（约 25 键）**：归还交接（语料已在）+ 同行商成交词 + 续约面板 + 三叶面板 + 成交播报——随执行侧下一批，键名按 §一/§三建议；
2. **P2 一批（约 18 键）**：用药反馈 18 条（B 类）——我方可直接按风格卡出语料（电报体+末句刺），执行侧接线即可；
3. **P3 顺手清**：设置面板标签 6 条 + 面板小标签（载入中/未绑定档案等）+ 手册兜底行；
4. 接线完成后以 `text_audit.py` 复扫为收口判据：A/B/C 三类归零，仅剩白名单与 config fallback。
