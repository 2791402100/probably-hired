using HarmonyLib;

namespace WildeHumanMod.Operations
{
    internal static class WildeRecruitPricePatch
    {
        [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetCurrentValue), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long))]
        private static class CurrentValue
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(GameItem __instance, ref long __result) => Apply(__instance, ref __result);
        }

        [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
        private static class NegotiatedValue
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(GameItem __instance, ref long __result) => Apply(__instance, ref __result);
        }

        private static void Apply(GameItem item, ref long price)
        {
            if (item == null || !PlayerStore.HasInstance) return;
            var client = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            if (client == null || !WildeClientOperationsService.TryGetRecruitOffer(client, out var offer) ||
                offer?.TableContainer != item || offer.Purchased || offer.Candidate == null) return;
            price = WildeDispatchEconomy.GetSigningPrice(offer.Candidate, WildeClientOperationsService.GetBargainPriceFactor(item));
        }
    }
}
