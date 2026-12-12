namespace WildeHumanMod.Items
{
    /// <summary>
    /// 《劳务派遣》L1 通用物品 ID 与 Tag 常量表（已剥离成人/违禁垂类至 L2《皮条客》）
    /// </summary>
    public static class WildeItemIds
    {
        // --- 原版直接复用的合法物品 ID ---
        public const string VanillaBirthControlPill = "birth_control_pill";
        public const string VanillaPackCondom = "pack_condom";
        public const string VanillaToothpaste = "toothpaste";
        public const string VanillaToiletPaper = "toilet_paper";
        public const string VanillaImmunivaxInjector = "large_purple_injector";
        public const string VanillaWaterRation = "water_ration";
        public const string VanillaWaterRationSmall = "water_ration_small";

        // --- 双态灯牌贴图与模式常量 ---
        public const string SpriteColorSignSolicit = "wilde_color_sign_solicit";
        public const string SpriteColorSignRecruit = "wilde_color_sign_recruit";
        public const string SpriteScenarioLaborDispatch = "wilde_scenario_labor_dispatch";
        public const string TagColorSignMode = "WILDE_SIGN_MODE_STR";
        public const string SignModeSolicit = "solicit";
        public const string SignModeRecruit = "recruit";

        // --- L1 通用设施与工具 ---
        public const string EmployeeContainer = "wilde_employee_container";
        public const string ColorSign = "wilde_color_sign";
        public const string StarterStorage = "wilde_starter_storage";
        public const string EvacBeacon = "wilde_evac_beacon";
        public const string AutoCareCabinet = "wilde_auto_care_cabinet";
        public const string NutrientDispenser = "wilde_nutrient_dispenser";
        public const string EmployeeManual = "wilde_employee_manual";

        // --- L1 通用补给、耗材与特殊物品 ---
        public const string HighEnergyPack = "wilde_high_energy_pack";
        public const string AntiFatigueDrug = "wilde_anti_fatigue_drug";
        public const string AntiFatigueLite = "wilde_anti_fatigue_lite";
        public const string PlasticBag = "wilde_plastic_bag";
        public const string SanyeCloverHairpin = "wilde_sanye_clover_hairpin";

        // --- L1-1 人形装备首装与部位槽常量 ---
        public const string Exoskeleton = "wilde_exoskeleton";
        public const string DisguiseSticker = "wilde_disguise_sticker";
        public const string HeadBeautifier = "wilde_head_beautifier";
        public const string PostureCorrector = "wilde_posture_corrector";
        public const string TeleprompterGoggles = "wilde_teleprompter_goggles";
        public const string EquipSlotHead = "head";
        public const string EquipSlotTorso = "torso";
        public const string EquipSlotArms = "arms";
        public const string EquipSlotLegs = "legs";
        public const string EquipSlotGeneral = "general";

        // --- L1 通用功能 Tag ---
        public const string TagWildeItem = "WILDE_HR_ITEM";
        public const string TagEmployeeContainer = "WILDE_EMPLOYEE_CONTAINER";
        public const string TagEmployeeIdKey = "WILDE_EMPLOYEE_ID";
        public const string TagAntiFatigue = "wilde_anti_fatigue_drug";
        public const string TagSanyeRelic = "wilde_sanye_relic";
        public const string TagNutrientPack = "wilde_nutrient_pack";
        public const string TagNutrientDispenser = "wilde_nutrient_dispenser";
        public const string TagEmployeeManual = "wilde_employee_manual";
        public const string TagColorSign = "wilde_color_sign";
        public const string TagEquipmentItem = "WILDE_EQUIPMENT_ITEM";
        public const string TagEquipmentDurability = "WILDE_EQUIP_DURABILITY";

        // --- L1 种族类型常量（同步写入 GameItemType 与功能 Tag，供 L2/L3 多物种扩展） ---
        public const string TypeRaceHuman = "HUMAN";
        public const string TagRacePrefix = "WILDE_RACE_";
        public const string TagRaceHuman = "WILDE_RACE_HUMAN";

        // --- 预留给 L2/L3 扩展识别的标准 Tag 键 ---
        public const string TagForgeryItem = "wilde_forgery_item";

        public static readonly string[] AllModItemIds =
        {
            ColorSign,
            StarterStorage,
            NutrientDispenser,
            EvacBeacon,
            AutoCareCabinet,
            EmployeeManual,
            HighEnergyPack,
            AntiFatigueDrug,
            AntiFatigueLite,
            SanyeCloverHairpin,
            Exoskeleton,
            DisguiseSticker,
            HeadBeautifier,
            PostureCorrector,
            TeleprompterGoggles
        };
    }
}
