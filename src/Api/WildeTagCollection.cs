using System;
using System.Collections.Generic;

namespace WildeHumanMod.Api
{
    public static class WildeTagCollection
    {
        public static bool ContainsIgnoreCase(IList<string> tags, string target)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        internal static bool ContainsNonEmptyIgnoreCase(IList<string> tags, string target) =>
            tags != null && !string.IsNullOrEmpty(target) && ContainsIgnoreCase(tags, target);
    }
}
