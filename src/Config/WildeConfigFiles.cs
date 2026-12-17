using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WildeHumanMod.Config
{
    internal static class WildeConfigFiles
    {
        internal static string ReadVersioned<T>(
            string modId, string path, string schemaVersion, Func<T, string> getVersion, out string source,
            Func<string, string> migrate = null) where T : class
        {
            bool exists = ModHelper.ModDataFileExists(modId, path);
            var saved = exists ? ModHelper.ReadModDataFileText(modId, path) : null;
            return ResolveVersioned(path, schemaVersion, exists, saved,
                json => getVersion(JsonConvert.DeserializeObject<T>(json)),
                migrate, () => ModHelper.ModFileExists(modId, path) ? ModHelper.ReadModFileText(modId, path) : null,
                (name, text) => ModHelper.WriteModDataFileText(modId, name, text),
                message => Debug.LogWarning(message), out source);
        }

        private static string ResolveVersioned(string path, string schema, bool exists, string saved,
            Func<string, string> parseVersion, Func<string, string> migrate, Func<string> bundle,
            Action<string, string> write, Action<string> warn, out string source)
        {
            source = null;
            string version = "unknown";
            bool Current(string json) => string.Equals(parseVersion(json), schema, StringComparison.OrdinalIgnoreCase);
            if (exists)
            {
                string upgraded = null;
                try
                {
                    // Field initializers may supply the current version even when the file has none.
                    version = (string)JObject.Parse(saved).GetValue("version", StringComparison.OrdinalIgnoreCase) ?? "missing";
                    if (version == schema && Current(saved))
                    {
                        source = "ModDataFolder";
                        return saved;
                    }
                    var candidate = migrate?.Invoke(saved);
                    if (candidate != null && Current(candidate)) upgraded = candidate;
                }
                catch (Exception e) { warn($"[Wilde] Cannot load {path} ({version}): {e.Message}"); }
                if (upgraded != null)
                {
                    write(path, upgraded);
                    source = "MigratedModDataFolder";
                    return upgraded;
                }
            }

            var defaults = bundle();
            if (string.IsNullOrWhiteSpace(defaults))
            {
                if (!exists) return null;
                throw new InvalidOperationException($"Missing bundled {path}. Existing file preserved.");
            }
            if (!Current(defaults)) throw new InvalidOperationException($"Unexpected default schema for {path}");
            if (exists)
            {
                var backup = path + ".legacy.bak";
                try { write(backup, saved); }
                catch (Exception e)
                {
                    source = "BundleMemoryOnly";
                    warn($"[Wilde] Backup {backup} failed ({e.Message}). Preserved {path} v{version}, using v{schema} in memory only.");
                    return defaults;
                }
                warn($"[Wilde] Backed up {path} v{version} to {backup}. Using bundled v{schema}.");
            }
            write(path, defaults);
            source = exists ? "ModBundleUpgradedToDataFolder" : "ModBundleSeededToDataFolder";
            return defaults;
        }

        internal static void WriteDefault<T>(string modId, string path, T config)
        {
            if (!ModHelper.ModDataFileExists(modId, path))
                ModHelper.WriteModDataFileText(modId, path, JsonConvert.SerializeObject(config, Formatting.Indented));
        }
    }
}
