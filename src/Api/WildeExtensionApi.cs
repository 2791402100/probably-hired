using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Data;

namespace WildeHumanMod.Api
{
    /// <summary>
    /// 外部角色包模板定义（L1 通用角色/剧情覆盖扩展用）
    /// </summary>
    public class ExternalEmployeeTemplate
    {
        public string TemplateId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string UnitTypeId { get; set; } = "human";
        public CargoCategory Category { get; set; } = CargoCategory.Human;
        public int BaseDailyPrice { get; set; } = 65;
        public bool IsNeverDefect { get; set; }
        public List<string> Tags { get; set; } = new List<string>();
    }

    public interface IWildeExtensionService
    {
        string ApiVersion { get; }
        void RegisterCustomEmployeeTemplate(ExternalEmployeeTemplate template);
        void RegisterSanyeOpeningOverride(Func<bool> overrideHandler);
    }

    /// <summary>
    /// L1 通用角色与开局剧情覆盖注册表（已剥离成人/暗街垂类逻辑至 L2《皮条客》）
    /// </summary>
    public class WildeExtensionRegistry : IWildeExtensionService
    {
        public const string ExposedServiceKey = "wilde_extension_api";
        public string ApiVersion => "2.0.0";

        private readonly Dictionary<string, ExternalEmployeeTemplate> _customTemplates =
            new Dictionary<string, ExternalEmployeeTemplate>(StringComparer.OrdinalIgnoreCase);

        private Func<bool> _sanyeOpeningOverride;

        public void RegisterCustomEmployeeTemplate(ExternalEmployeeTemplate template)
        {
            if (template == null || string.IsNullOrWhiteSpace(template.TemplateId)) return;
            _customTemplates[template.TemplateId] = template;
        }

        public bool TryGetTemplate(string templateId, out ExternalEmployeeTemplate template)
        {
            return _customTemplates.TryGetValue(templateId, out template);
        }

        public void RegisterSanyeOpeningOverride(Func<bool> overrideHandler)
        {
            _sanyeOpeningOverride = overrideHandler;
        }

        public bool TryRunSanyeOpeningOverride()
        {
            if (_sanyeOpeningOverride == null) return false;
            try
            {
                return _sanyeOpeningOverride();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 外部开局覆写钩子异常，回退默认三叶事件: {ex.Message}");
                return false;
            }
        }
    }
}
