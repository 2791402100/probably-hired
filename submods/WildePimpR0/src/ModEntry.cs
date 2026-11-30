using System;
using UnityEngine;
using WildeHumanMod.Api;

namespace WildePimpR0
{
    public class ModEntry : IMod
    {
        public void Init(ModManifest manifest)
        {
            Debug.Log("[WildePimpR0] Init 完成，准备验证跨 Mod 强类型依赖。");
        }

        public void OnEnable()
        {
            try
            {
                var ext = ModHelper.Lookup<IWildeExtensionService>("wilde_human_mod", WildeExtensionRegistry.ExposedServiceKey);
                var api = ModHelper.Lookup<ILaborDispatchApi>("wilde_human_mod", LaborDispatchRegistry.ExposedServiceKey);
                if (ext != null && api != null)
                {
                    Debug.Log($"[WildePimpR0] R0 跨 Mod 验证成功！已强类型连接 L1 (ExtApi={ext.ApiVersion}, DispatchApi={api.FrameworkVersion})。");
                }
                else
                {
                    Debug.LogWarning("[WildePimpR0] ModHelper.Lookup 未完整获取到 L1 公开接口（可能加载顺序或类型转换未命中）。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[WildePimpR0] R0 跨 Mod 调用异常: {ex}");
            }
        }

        public void OnDisable()
        {
            Debug.Log("[WildePimpR0] 已停用。");
        }
    }
}
