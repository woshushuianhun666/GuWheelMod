using System;
using System.Collections.Generic;
using System.Linq;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    public enum BuyResult
    {
        Ok,             // 买/合成成功
        NotEnoughGold,  // 金币不够
        NoSpace,        // 装备栏满（6 格）
        AlreadyOwned,   // 已有同名装备
        UnknownItem     // 数据表里没有
    }

    /// <summary>
    /// 装备栏与购买/合成逻辑。纯业务，不碰游戏 API（金币走 HokApi）。
    /// ★R296：装备改成「当遗物用」—— 不限件数、同名可重复买并叠加属性（王者的 6 格上限取消）。
    ///   SlotCount 只作为 UI 一屏显示几格（HUD 顶栏 6 格、商店头部 6 格 + 「另有 N 件」）。
    /// </summary>
    public sealed class HokEquipEngine
    {
        /// <summary>UI 一屏显示的格数（不是上限）。</summary>
        public const int SlotCount = 6;

        private static readonly HokEquipEngine _instance = new HokEquipEngine();
        public static HokEquipEngine Instance => _instance;

        private readonly List<string> _slots = new();
        private readonly Dictionary<string, int> _activeCd = new();

        public event Action Changed;

        public IReadOnlyList<EquipDef> Equipped =>
            _slots.Select(EquipIndex.Get).Where(d => d != null).ToList();

        public int Used => _slots.Count;
        /// <summary>剩余格数：R296 起不限件数，恒为「无限」的哨兵值（旧代码拿它判满格会永远放行）。</summary>
        public int Free => int.MaxValue / 2;

        public DerivedStats Stats { get; private set; } = new DerivedStats();

        /// <summary>贤者的庇护整局只能救一次。</summary>
        public bool ReviveUsed { get; set; }

        public bool IsEquipped(string id) => _slots.Contains(id);

        // ───────── 购买 / 合成 ─────────

        /// <summary>
        /// 距离买下该装备还差多少金币（合成时只补差价）。
        /// ★ 差价有 15% 底价兜底：防止「组件合计 > 成品全价」时算出 0 或负数，把成品白送。
        /// （这是《王者荣耀装备模组 AI 交接文档》里 v1 踩过的坑，这里按同一口径处理）
        /// </summary>
        public int PriceGap(EquipDef def)
        {
            if (def == null) return int.MaxValue;
            int full = HokStats.PriceToGold(def.Price);
            int owned = MaterialsValue(def);
            // ★R313：王者口径里「组件价之和 = 成品价」，合成不用再补钱，所以下限改成 0。
            //   旧版 15% 底价兜底是按换算价算的，照搬原价后会变成「合成反而多收 15%」。
            return Math.Max(0, full - owned);
        }

        private int MaterialsValue(EquipDef def)
        {
            if (def.From == null || def.From.Length == 0) return 0;
            if (!CanCombine(def)) return 0;
            return def.From.Sum(id => HokStats.PriceToGold(EquipIndex.Get(id)?.Price ?? 0));
        }

        /// <summary>材料是否齐（按数量匹配，破军要两把雷鸣刃）。</summary>
        public bool CanCombine(EquipDef def)
        {
            if (def?.From == null || def.From.Length == 0) return false;
            var need = def.From.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var have = _slots.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            return need.All(kv => have.TryGetValue(kv.Key, out int n) && n >= kv.Value);
        }

        /// <summary>合并 vs 首购：合并会释放格子（R296 起不限格，这两个值只用于提示文案）。</summary>
        public int SlotsAfterBuy(EquipDef def) =>
            CanCombine(def) ? Free + def.From.Length : Free;

        public BuyResult CanBuy(EquipDef def, object player)
        {
            if (def == null) return BuyResult.UnknownItem;
            // R296：不再判「已有同名」「格满」——装备当遗物，可以无限买、重复买、叠层
            if (HokApi.GetGold(player) < PriceGap(def)) return BuyResult.NotEnoughGold;
            return BuyResult.Ok;
        }

        public BuyResult Buy(EquipDef def, object player)
        {
            var r = CanBuy(def, player);
            if (r != BuyResult.Ok) return r;

            int gap = PriceGap(def);
            if (!HokApi.SpendGold(player, gap)) return BuyResult.NotEnoughGold;

            if (CanCombine(def))
                foreach (var m in def.From)
                {
                    int idx = _slots.IndexOf(m);
                    if (idx >= 0) _slots.RemoveAt(idx);
                }
            _slots.Add(def.Id);
            Recompute();
            return BuyResult.Ok;
        }

        /// <summary>免费入装（击杀掉落 / 事件奖励）。不花金币；R296 起不限格、允许重复。</summary>
        public bool GiveFree(string id)
        {
            var def = EquipIndex.Get(id);
            if (def == null) return false;
            _slots.Add(id);
            Recompute();
            return true;
        }

        public int Sell(string id, object player)
        {
            int idx = _slots.IndexOf(id);
            if (idx < 0) return 0;
            var def = EquipIndex.Get(id);
            _slots.RemoveAt(idx);
            int gold = def == null ? 0 : HokStats.SellValue(def);
            if (gold > 0) HokApi.AddGold(player, gold);
            _activeCd.Remove(id);
            Recompute();
            return gold;
        }

        public void Clear()
        {
            _slots.Clear();
            _activeCd.Clear();
            Recompute();
        }

        public void Recompute()
        {
            // ★R313：总开关关掉＝属性归零（伤害管线读到的是空加成，等于这套系统不存在）
            Stats = HokEquipConfig.SystemOn ? HokStats.Compute(Equipped) : new DerivedStats();
            Changed?.Invoke();
        }

        // ───────── 主动装备冷却 ─────────
        // 口径改成「剩余回合数」而不是「就绪回合号」：参考圣主模组十二符咒的写法
        // （_cooldownTurnsRemaining 递减、BeforeCombatStart 清零），好处是战斗中途买装、
        // 换战斗、重开一局都不会出现「就绪回合号比当前回合小很多导致瞬间可用」的错算。

        /// <summary>还剩几回合可用（0 = 现在就能按）。</summary>
        public int ActiveCdLeft(string id) => _activeCd.TryGetValue(id, out int t) ? Math.Max(0, t) : 0;

        public bool ActiveReady(string id) => ActiveCdLeft(id) <= 0;

        /// <summary>按下主动：从这一刻起进入冷却（cd 回合）。</summary>
        public bool StartActiveCd(EquipDef def)
        {
            if (def == null || !def.IsActive) return false;
            if (!ActiveReady(def.Id)) return false;
            _activeCd[def.Id] = Math.Max(1, def.ActiveCd);
            Changed?.Invoke();
            return true;
        }

        /// <summary>每个玩家回合开始掉 1 回合冷却（由 HokCombatHooks.OnTurnStart 调）。</summary>
        public void TickActiveCooldowns()
        {
            if (_activeCd.Count == 0) return;
            bool dirty = false;
            foreach (var k in _activeCd.Keys.ToList())
            {
                int left = _activeCd[k];
                if (left <= 0) continue;
                _activeCd[k] = left - 1;
                dirty = true;
            }
            if (dirty) Changed?.Invoke();
        }

        public void OnCombatEnd() => _activeCd.Clear();

        // ───────── 存档（未验证 API 的兜底：静态 + 预留接口）─────────

        public string[] ExportSlots() => _slots.ToArray();

        public void ImportSlots(IEnumerable<string> ids)
        {
            _slots.Clear();
            foreach (var id in ids ?? Enumerable.Empty<string>())
            {
                if (EquipIndex.Get(id) != null) _slots.Add(id);   // R296：不限件数
            }
            Recompute();
        }

        /// <summary>整局永久保留：新战斗开始不重置，只在换角色/重开一局时 Clear。</summary>
        public void OnNewRun()
        {
            Clear();
            HokEconomy.ResetRun();
            HokCombatHooks.ResetStarter();   // 新开一局重新送一次出门装
        }

        // ───────── 推荐出装 ─────────

        public static IReadOnlyList<string> RecommendedSets =>
            EquipCatalog.Recommended.Keys.ToList();

        public static bool IsRecommended(string id) =>
            EquipCatalog.Recommended.Values.Any(v => v.Contains(id));

        /// <summary>按推荐套装的顺序自动买，钱不够就停（返回买到的件数）。</summary>
        public static int ApplyRecommended(string setName, object player)
        {
            if (setName == null || !EquipCatalog.Recommended.TryGetValue(setName, out var ids))
                return -1;
            return BuySequence(ids, player);
        }

        private static int BuySequence(IEnumerable<string> ids, object player)
        {
            int bought = 0;
            var eng = Instance;
            foreach (var id in ids)
            {
                var def = EquipIndex.Get(id);
                // ★R313：不再跳过「已有」——预设/推荐也可以重复买（同名叠加）
                if (def == null) continue;
                if (eng.Buy(def, player) == BuyResult.Ok) bought++;
                else if (eng.CanBuy(def, player) == BuyResult.NotEnoughGold) break;
            }
            return bought;
        }

        // ───────── 3 套预设 ─────────

        public sealed class Preset
        {
            public string Name = "";
            public string[] Ids = System.Array.Empty<string>();
            public bool IsEmpty => Ids.Length == 0;
        }

        private readonly Preset[] _presets = { new Preset(), new Preset(), new Preset() };

        public Preset GetPreset(int index) =>
            index >= 0 && index < _presets.Length ? _presets[index] : null;

        public void SavePreset(int index, string name)
        {
            if (index < 0 || index >= _presets.Length) return;
            _presets[index] = new Preset
            {
                Name = string.IsNullOrWhiteSpace(name) ? $"方案{index + 1}" : name,
                Ids = ExportSlots()
            };
            Changed?.Invoke();
        }

        public int ApplyPreset(int index, object player)
        {
            var p = GetPreset(index);
            return p == null || p.IsEmpty ? -1 : BuySequence(p.Ids, player);
        }
    }
}