using Newtonsoft.Json;
using UnityEngine;

namespace WildeHumanMod.Config
{
    public sealed class BuyerRiskCurve
    {
        public static BuyerRiskCurve Default { get; } = new BuyerRiskCurve();

        [JsonProperty("at_60_and_above")] public float At60 { get; set; } = 0.01f;
        [JsonProperty("at_0")] public float AtZero { get; set; } = 0.02f;
        [JsonProperty("at_minus_60")] public float AtMinus60 { get; set; } = 0.08f;
        [JsonProperty("at_minus_120")] public float AtMinus120 { get; set; } = 0.16f;
        [JsonProperty("at_minus_200")] public float AtMinus200 { get; set; } = 0.28f;

        public float Evaluate(int reputation)
        {
            float chance;
            if (reputation >= 60) chance = At60;
            else if (reputation >= 0) chance = AtZero;
            else if (reputation >= -60) chance = Mathf.Lerp(AtZero, AtMinus60, -reputation / 60f);
            else if (reputation >= -120) chance = Mathf.Lerp(AtMinus60, AtMinus120, (-reputation - 60) / 60f);
            else chance = Mathf.Lerp(AtMinus120, AtMinus200, (-Mathf.Clamp(reputation, -200, -120) - 120) / 80f);
            return Mathf.Clamp01(chance);
        }
    }
}
