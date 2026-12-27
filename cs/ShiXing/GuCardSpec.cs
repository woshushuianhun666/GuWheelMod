#nullable disable
// 食道/星道 基础设施（源自 R421 机制逆向；R429 独立库，R431 并入主工程）
// 本文件不依赖 Godot/sts2，可单独编译与自测。
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuShiXing
{
    /// <summary>一张牌的定义（字段与逆向的 cards.json 对齐，键名小写）。</summary>
    public sealed class GuCardSpec
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("group")] public string Group { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "";
        [JsonPropertyName("rarity")] public string Rarity { get; set; } = "";
        [JsonPropertyName("cost")] public int Cost { get; set; }
        [JsonPropertyName("costX")] public bool CostX { get; set; }
        [JsonPropertyName("target")] public string Target { get; set; } = "";
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        [JsonPropertyName("ops")] public string[][] Ops { get; set; } = Array.Empty<string[]>();
        [JsonPropertyName("values")] public Dictionary<string, int> Values { get; set; } = new Dictionary<string, int>();
        [JsonPropertyName("upgrades")] public Dictionary<string, int> Upgrades { get; set; } = new Dictionary<string, int>();

        /// <summary>产物牌的「滋味」（= Nutrition）；普通牌为 null。</summary>
        public int? Nutrition =>
            Values != null && Values.TryGetValue("Nutrition", out int n) ? n : (int?)null;

        public bool IsFood => Nutrition.HasValue;

        /// <summary>可增幅数值（用于算供给量与出牌应用）。</summary>
        public IEnumerable<KeyValuePair<string, int>> EligibleNumbers()
        {
            if (Values == null) yield break;
            foreach (var kv in Values)
                if (BoostMath.IsEligible(kv.Key)) yield return kv;
        }

        public int BaseValue(string key, bool upgraded = false)
        {
            if (Values != null && Values.TryGetValue(key, out int v))
            {
                if (upgraded && Upgrades != null && Upgrades.TryGetValue(key, out int u)) return u;
                return v;
            }
            return 0;
        }
    }

    /// <summary>
    /// 卡表装载：走 JSON（大小写不敏感，注意 E-409：先看首条键名再写解析）。
    /// </summary>
    public static class GuCatalog
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public static List<GuCardSpec> LoadFromJson(string json)
        {
            var list = JsonSerializer.Deserialize<List<GuCardSpec>>(json, Options);
            return list ?? new List<GuCardSpec>();
        }

        /// <summary>诊断：打印首条记录的键名，杜绝"猜键名写解析"（E-409）。</summary>
        public static string DescribeKeys(string json)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return "(不是非空数组)";
            var first = doc.RootElement[0];
            var keys = new List<string>();
            foreach (var p in first.EnumerateObject()) keys.Add(p.Name + ":" + p.Value.ValueKind);
            return string.Join(", ", keys);
        }
    }

    /// <summary>吃完之后的去向（对应 ReturnTicket）。</summary>
    public enum ReturnMode
    {
        None = 0,
        /// <summary>下回合回抽牌堆（默认）。</summary>
        DrawPile = 1,
        /// <summary>下回合直接回手（打包明天）。</summary>
        Hand = 2,
        /// <summary>下回合置顶（甜味收据类）。</summary>
        Top = 3
    }

    public sealed class ReturnTicket
    {
        public string CardId = "";
        public int Turn;
        public ReturnMode Mode = ReturnMode.DrawPile;
        /// <summary>R482：真正要回堆的卡实例（游戏侧登记；纯数据层可留空）。</summary>
        public object Card;
    }

    /// <summary>
    /// 食用队列：吃掉一张牌 → 算供给 → 进增幅池 → 牌的去向。
    /// 铁律：产物/状态/诅咒 = 直接消耗；普通牌 = 下回合返回；同一张牌只能吃一次。
    /// </summary>
    public sealed class EatService
    {
        private readonly HashSet<string> _eaten = new HashSet<string>(StringComparer.Ordinal);

        public readonly List<ReturnTicket> Returns = new List<ReturnTicket>();

        public bool AlreadyEaten(string cardId) => _eaten.Contains(cardId);

        /// <summary>
        /// 吃一张牌。返回本次供给的增幅点数（0 表示没吃到）。
        /// consume=true 表示这张牌直接消耗（产物/状态/诅咒）。
        /// </summary>
        public int Eat(GuCardSpec card, BoostPool pool, bool consume, int currentTurn, ReturnMode returnMode = ReturnMode.DrawPile)
        {
            if (card == null || pool == null) return 0;
            if (!_eaten.Add(card.Id)) return 0;

            int supply = BoostMath.SupplyOf(card.Nutrition, card.Values);
            pool.Add(supply);

            if (!consume && returnMode != ReturnMode.None)
                Returns.Add(new ReturnTicket { CardId = card.Id, Turn = currentTurn + 1, Mode = returnMode });

            return supply;
        }

        /// <summary>回合开始时的返回结算，返回本回合要回堆的票据。</summary>
        public List<ReturnTicket> TakeReturnsForTurn(int turn)
        {
            var due = new List<ReturnTicket>();
            for (int i = Returns.Count - 1; i >= 0; i--)
            {
                if (Returns[i].Turn <= turn)
                {
                    due.Add(Returns[i]);
                    Returns.RemoveAt(i);
                }
            }
            return due;
        }
    }

    /// <summary>op 执行宿主：真正的出牌效果由外部（游戏侧）实现。</summary>
    public interface IOpHost
    {
        void DealDamage(int amount, int hits, bool allEnemies, int vulnerable);
        void GainBlock(int amount);
        void Draw(int count);
        void GainEnergy(int amount);
        void MakeFood(string foodId, int count);
        void AddSeal(int kind, int count);
        int ChooseSeal(int count);
        void EnhanceSeal(int percent, int count);
        void AddSlots(int count);
        int Eat(string pile, int count, bool attackOnly, bool viaFortune);
        void ExhaustExtra(int count);
        void ApplyPower(string key, int amount);
        void Custom(string key, int amount);
    }

    /// <summary>
    /// op 执行器骨架：按 JSON 里的指令序列逐条派发。
    /// 已实现：hit / allHit / pierce / block / draw / energy / food / make / seal / chooseSeal /
    ///         enhanceSeal / slots / eat / eatFortune / eatReturn / exhaust / power / custom。
    /// 遇到未知动词不静默吞掉：记入 Unhandled，由调用方打日志或抛错。
    /// </summary>
    public sealed class OpRunner
    {
        public readonly List<string> Unhandled = new List<string>();

        public void Run(GuCardSpec card, IOpHost host, Action<string, int> log = null)
        {
            if (card == null || host == null) return;
            if (card.Ops == null) return;

            foreach (var op in card.Ops)
            {
                if (op == null || op.Length == 0) continue;
                string verb = op[0];
                int a1 = op.Length > 1 ? TryInt(op[1], card, log) : 0;
                int a2 = op.Length > 2 ? TryInt(op[2], card, log) : 0;
                int a3 = op.Length > 3 ? TryInt(op[3], card, log) : 0;

                switch (verb.ToLowerInvariant())
                {
                    case "hit":
                        host.DealDamage(a1, a2 > 0 ? a2 : 1, false, a3);
                        break;
                    case "allhit":
                        host.DealDamage(a1, a2 > 0 ? a2 : 1, true, a3);
                        break;
                    case "pierce":
                        host.DealDamage(a1, a2 > 0 ? a2 : 1, false, a3);
                        break;
                    case "block":
                        host.GainBlock(a1);
                        break;
                    case "draw":
                        host.Draw(a1);
                        break;
                    case "energy":
                        host.GainEnergy(a1);
                        break;
                    case "food":
                        host.MakeFood(card.Id, 1);
                        break;
                    case "make":
                        host.MakeFood(op.Length > 1 ? op[1] : "Any", a2 > 0 ? a2 : 1);
                        break;
                    case "seal":
                        host.AddSeal(a1, a2 > 0 ? a2 : 1);
                        break;
                    case "chooseseal":
                        host.ChooseSeal(a1 > 0 ? a1 : 1);
                        break;
                    case "enhanceseal":
                        host.EnhanceSeal(a1, a2 > 0 ? a2 : 1);
                        break;
                    case "slots":
                        host.AddSlots(a1);
        break;
                    case "eat":
                        host.Eat(op.Length > 1 ? op[1] : "Hand", a2 > 0 ? a2 : 1, a3 > 0, false);
                        break;
                    case "eatfortune":
                        host.Eat("Hand", a1 > 0 ? a1 : 1, false, true);
                        break;
                    case "eatreturn":
                        host.Eat("Hand", a1 > 0 ? a1 : 1, false, true);
                        break;
                    case "exhaust":
                        host.ExhaustExtra(a1 > 0 ? a1 : 1);
                        break;
                    case "power":
                        host.ApplyPower(op.Length > 1 ? op[1] : "?", a1);
                        break;
                    case "custom":
                        host.Custom(op.Length > 1 ? op[1] : "?", a1);
                        break;
                    default:
                        Unhandled.Add(string.Join(" ", op));
                        log?.Invoke("未实现 op", a1);
                        break;
                }
            }
        }

        private static int TryInt(string token, GuCardSpec card, Action<string, int> log)
        {
            if (int.TryParse(token, out int v)) return v;
            // 允许 op 里直接引用牌面数值键（例如 "Damage"），取基础值
            if (card != null && card.Values.TryGetValue(token, out int nv)) return nv;
            log?.Invoke("无法解析的 op 参数：" + token, 0);
            return 0;
        }
    }
}
