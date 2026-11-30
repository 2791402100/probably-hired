namespace WildeHumanMod.Data
{
    /// <summary>
    /// 货物类型三元分类枚举（预留外部伪人/非人 Mod 扩展）
    /// </summary>
    public enum CargoCategory
    {
        Human = 0,
        PseudoHuman = 1,
        NonHuman = 2
    }

    /// <summary>
    /// 员工容器四档可视状态
    /// </summary>
    public enum EmployeeVisualTier
    {
        Green_Comfort = 0,
        Black_Normal = 1,
        Red_Discomfort = 2,
        Grey_Dead = 3
    }

    /// <summary>
    /// 怀孕机制三档模式（对应 Mod 设置 UI 开关）
    /// </summary>
    public enum PregnancyMode
    {
        /// <summary>关闭怀孕机制</summary>
        Disabled = 0,
        /// <summary>怀孕后允许免费解约</summary>
        CancelableOnPregnant = 1,
        /// <summary>完整怀孕玩法（开启怀孕 Tag、客群喜恶及 30 天产出事件接口）</summary>
        FullGameplay = 2
    }

    /// <summary>
    /// 员工健康异常标记（与原版医疗及 v1.1 补丁规则对齐）
    /// </summary>
    public enum HealthConditionType
    {
        Healthy = 0,
        Injured = 1,
        DrugOverdoseInjury = 2,
        Insomnia = 3,
        Disease = 4,
        SentinelSyndrome = 5,
        BodyDiscomfort = 6
    }
}
