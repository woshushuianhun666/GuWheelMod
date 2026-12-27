#nullable disable
// 食道/星道 基础设施（源自 R421 机制逆向；R429 独立库，R431 并入主工程）
// 本文件不依赖 Godot/sts2，可单独编译与自测。
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuShiXing
{
    /// <summary>
    /// 战斗内状态快照（可序列化，对应 BattleState）。存档/联机同步都靠它。
    /// 只放数据，不放游戏对象引用。
    /// </summary>
    public sealed class ShiXingState
    {
        [JsonPropertyName("boostAmounts")] public List<int> BoostAmounts { get; set; } = new List<int>();
        [JsonPropertyName("boostUses")] public List<int> BoostUses { get; set; } = new List<int>();
        [JsonPropertyName("array")] public List<SealSnapshot> Array { get; set; } = new List<SealSnapshot>();
        [JsonPropertyName("lastArray")] public List<SealSnapshot> LastArray { get; set; } = new List<SealSnapshot>();
        [JsonPropertyName("extraSlots")] public int ExtraSlots { get; set; }
        [JsonPropertyName("arrays")] public int Arrays { get; set; }
        [JsonPropertyName("sealPercent")] public int SealPercent { get; set; }
        [JsonPropertyName("nextSealPercent")] public int NextSealPercent { get; set; }
        [JsonPropertyName("flat")] public int Flat { get; set; }
        [JsonPropertyName("eaten")] public List<string> Eaten { get; set; } = new List<string>();
        [JsonPropertyName("returns")] public List<ReturnTicket> Returns { get; set; } = new List<ReturnTicket>();

        public sealed class SealSnapshot
        {
            [JsonPropertyName("kind")] public int Kind { get; set; }
            [JsonPropertyName("values")] public Dictionary<string, int> Values { get; set; } = new Dictionary<string, int>();
        }

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        public static SealSnapshot ToSnapshot(Seal s) =>
            new SealSnapshot { Kind = (int)s.Kind, Values = new Dictionary<string, int>(s.Values) };

        public static Seal FromSnapshot(SealSnapshot snap)
        {
            var s = new Seal((SealKind)snap.Kind);
            if (snap.Values != null)
                foreach (var kv in snap.Values) s.Values[kv.Key] = kv.Value;
            return s;
        }

        /// <summary>从运行时对象生成快照。</summary>
        public static ShiXingState Capture(BoostPool pool, StarArray array, PlayBoostContext ctx, EatService eat)
        {
            var st = new ShiXingState();
            if (pool != null)
                foreach (var b in pool.Entries)
                {
                    st.BoostAmounts.Add(b.Amount);
                    st.BoostUses.Add(b.Uses);
                }
            if (array != null)
            {
                foreach (var s in array.Array) st.Array.Add(ToSnapshot(s));
                foreach (var s in array.LastArray) st.LastArray.Add(ToSnapshot(s));
                st.ExtraSlots = array.ExtraSlots;
                st.Arrays = array.Arrays;
                st.SealPercent = array.SealPercent;
                st.NextSealPercent = array.NextSealPercent;
            }
            if (ctx != null) st.Flat = ctx.Flat;
            if (eat != null)
            {
                foreach (var id in eat.Returns) { /* 票据另存 */ }
                st.Returns.AddRange(eat.Returns);
            }
            return st;
        }

        public string ToJson() => JsonSerializer.Serialize(this, Options);

        public static ShiXingState FromJson(string json) =>
            JsonSerializer.Deserialize<ShiXingState>(json, Options) ?? new ShiXingState();

        /// <summary>把快照写回运行时对象（读档/同步后调用）。</summary>
        public void Restore(BoostPool pool, StarArray array, PlayBoostContext ctx)
        {
            if (pool != null)
            {
                pool.Clear();
                for (int i = 0; i < BoostAmounts.Count; i++)
                {
                    int uses = i < BoostUses.Count ? BoostUses[i] : 1;
                    pool.Add(BoostAmounts[i], uses);
                }
            }
            if (array != null)
            {
                array.Array.Clear();
                array.LastArray.Clear();
                foreach (var s in Array) array.Array.Add(FromSnapshot(s));
                foreach (var s in LastArray) array.LastArray.Add(FromSnapshot(s));
                array.ExtraSlots = ExtraSlots;
                array.Arrays = Arrays;
                array.SealPercent = SealPercent;
                array.NextSealPercent = NextSealPercent;
            }
            if (ctx != null)
            {
                ctx.Flat = Flat;
                ctx.Reset();
            }
        }
    }
}
