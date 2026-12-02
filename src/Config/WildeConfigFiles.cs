using System;
using Newtonsoft.Json;

namespace WildeHumanMod.Config
{
    internal static class WildeConfigFiles
    {
        internal static string ReadVersioned<T>(
            string modId, string path, string schemaVersion, Func<T, string> getVersion, out string source,
            Func<string, string> migrate = null) where T : class
        {
            source = null;
            bool hasSavedConfig = ModHelper.ModDataFileExists(modId, path);
            if (hasSavedConfig)
            {
                string savedJson = ModHelper.ReadModDataFileText(modId, path);
                var existing = string.IsNullOrWhiteSpace(savedJson) ? null : JsonConvert.DeserializeObject<T>(savedJson);
                if (existing != null && string.Equals(getVersion(existing), schemaVersion, StringComparison.OrdinalIgnoreCase))
                {
                    source = "ModDataFolder";
                    return savedJson;
                }
                string upgraded = existing == null ? null : migrate?.Invoke(savedJson);
                if (upgraded != null)
                {
                    ModHelper.WriteModDataFileText(modId, path, upgraded);
                    source = "MigratedModDataFolder";
                    return upgraded;
                }
            }

            if (!ModHelper.ModFileExists(modId, path)) return null;
            string bundledJson = ModHelper.ReadModFileText(modId, path);
            source = hasSavedConfig ? "ModBundleUpgradedToDataFolder" : "ModBundleSeededToDataFolder";
            if (!string.IsNullOrWhiteSpace(bundledJson))
            {
                ModHelper.WriteModDataFileText(modId, path, bundledJson);
            }
            return bundledJson;
        }

        internal static void WriteDefault<T>(string modId, string path, T config) =>
            ModHelper.WriteModDataFileText(modId, path, JsonConvert.SerializeObject(config, Formatting.Indented));
    }
}
