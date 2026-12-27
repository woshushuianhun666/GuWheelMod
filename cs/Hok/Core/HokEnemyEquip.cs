using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 怪物装备负载：怪物吃到的是同一套换算（HokStats.Compute），再按 <see cref="HokEnemyConfig.ScalePct"/> 缩放。
    /// 思路参考「怪物也携带遗物」类 Mod —— 战斗开始时把装备挂到怪物身上，效果统一走 HokDamagePipeline。
    /// </summary>
    public sealed class EnemyLoadout
    {
        public Creature Creature;
        public int Archetype;
        public string ArchetypeLabel = "";
        public List<string> Ids = new();
        public DerivedStats Stats = new();
        public bool ReviveUsed;          // Boss 的贤者的庇护（默认关闭）
        public bool IsElite;
        public bool IsBoss;

        public IReadOnlyList<EquipDef> Items =>
            Ids.Select(EquipIndex.Get).Where(d => d != null).ToList();

        public string Summary =>
            $"{ArchetypeLabel}·{Items.Count}件 " + string.Join("/", Items.Select(d => d.Name));
    }

    /// <summary>
    /// 怪物装备的实际生效半径（护甲、暴击、吸血、穿透、反伤），全部缩放后的数值。
    /// </summary>
    public sealed class EnemyEffective
    {
        public int AttackBonus;
        public int SkillBonus;
        public int MaxHpBonus;
        public int FlatArmor;
        public int FlatMr;
        public int CritChance;
        public int CritMultPct = 150;
        public int LifestealPct;
        public int ArmorPenPct;
        public int ArmorBreakStacks;
        public int RegenPerTurn;
        public int ThornsDamage;      // 反伤刺甲：受击反弹
        public int AuraDamage;        // 红莲斗篷：每个自身回合开始烧玩家
        public int LowHpDamagePct;
        public bool HasDeathImmune;
        public bool HasRevive;
    }

    public sealed class HokEnemyConfig
    {
        public bool Enabled = true;
        /// <summary>pool = 按原型给；mirror = 复制玩家已购装备；both = 先原型再补镜像。</summary>
        public string Mode = "pool";
        public int MaxItemsNormal = 1;
        public int MaxItemsElite = 2;
        public int MaxItemsBoss = 3;
        /// <summary>怪物吃到属性的百分比（缩放），默认 55。</summary>
        public int ScalePct = 55;
        public int MirrorCount = 1;
        public int GoldPerItem = 6;
        /// <summary>击杀掉落：打赢后把怪物装备免费收进装备栏（参考「怪物也带遗物」的传承思路）。</summary>
        public bool LootEnabled = true;
        public int LootPerEnemy = 1;
        public bool AllowBossRevive = false;

        private static HokEnemyConfig _cur;

        public static HokEnemyConfig Current
        {
            get
            {
                if (_cur != null) return _cur;
                _cur = new HokEnemyConfig();
                try
                {
                    var path = Path.Combine(AppContext.BaseDirectory, "enemy_equip.json");
                    if (File.Exists(path))
                    {
                        var loaded = JsonSerializer.Deserialize<HokEnemyConfig>(
                            File.ReadAllText(path),
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (loaded != null) _cur = loaded;
                    }
                }
                catch (Exception e)
                {
                    HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] enemy_equip.json 读取失败，用默认值：" + e.Message);
                }
                return _cur;
            }
        }
    }

    /// <summary>
    /// 怪物装备的分配、缓存与结算。只碰 Creature，不碰 UI。
    /// </summary>
    public static class HokEnemyStore
    {
        private static readonly Dictionary<Creature, EnemyLoadout> Map = new();
        private static readonly Random Rng = new();

        public static IReadOnlyCollection<EnemyLoadout> All => Map.Values;

        public static bool TryGet(Creature c, out EnemyLoadout loadout)
        {
            loadout = null;
            return c != null && Map.TryGetValue(c, out loadout);
        }

        public static void Clear() => Map.Clear();

        // ───────── 分配 ─────────

        public static void AssignTo(Creature[] enemies, Creature player)
        {
            Map.Clear();
            var cfg = HokEnemyConfig.Current;
            if (!cfg.Enabled || enemies == null) return;

            bool single = enemies.Length == 1;
            foreach (var e in enemies)
            {
                if (e == null) continue;
                var l = new EnemyLoadout
                {
                    Creature = e,
                    IsBoss = single && FlagOn(e, "IsBoss", "IsBossMonster"),
                    IsElite = FlagOn(e, "IsElite", "IsEliteMonster")
                };
                if (!l.IsBoss && !l.IsElite && single) l.IsElite = true;   // 单人战默认按精英算

                l.Archetype = GuessArchetype(e);
                l.ArchetypeLabel = EnemyPools.Labels[l.Archetype];

                int want = l.IsBoss ? cfg.MaxItemsBoss : l.IsElite ? cfg.MaxItemsElite : cfg.MaxItemsNormal;
                if (want <= 0) continue;

                var ids = new List<string>();
                if (cfg.Mode == "pool" || cfg.Mode == "both")
                    ids.AddRange(PickFromPool(l.Archetype, want));

                if (cfg.Mode == "mirror" || cfg.Mode == "both")
                {
                    var mine = HokEquipEngine.Instance.ExportSlots().Where(id => !ids.Contains(id)).ToList();
                    for (int i = 0; i < cfg.MirrorCount && mine.Count > 0; i++)
                    {
                        int k = Rng.Next(mine.Count);
                        ids.Add(mine[k]);
                        mine.RemoveAt(k);
                    }
                }

                l.Ids = ids;
                if (l.Ids.Count == 0) continue;

                l.Stats = HokStats.Compute(l.Items);
                var eff = Scale(l, cfg.ScalePct);
                ApplyOnSpawn(l, eff);
                Map[e] = l;

                HokLog.Info($"[GuZhenRenWujiGuzhenrenChar.Hok] 怪物装备 {NameOf(e)}：{l.Summary}");
            }
        }

        private static IEnumerable<string> PickFromPool(int archetype, int want)
        {
            var pool = EnemyPools.Items[archetype];
            var picked = new List<string>();
            var bag = pool.ToList();
            while (picked.Count < want && bag.Count > 0)
            {
                int k = Rng.Next(bag.Count);
                picked.Add(bag[k]);
                bag.RemoveAt(k);
            }
            return picked;
        }

        /// <summary>原型判定：名字关键词优先，命中不到就按名字哈希固定分配（同一怪物每局一致）。</summary>
        public static int GuessArchetype(Creature c)
        {
            string name = NameOf(c);
            foreach (var kv in EnemyPools.Keywords)      // 已按关键词长度降序
                if (name.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return kv.Value;

            int h = 0;
            foreach (char ch in name) h = (h * 31 + ch) & 0x7fffffff;
            return h % EnemyPools.Archetypes.Length;
        }

        private static string NameOf(Creature c)
        {
            if (c == null) return "enemy";
            foreach (var pn in new[] { "Name", "MonsterName", "DisplayName", "Title" })
            {
                var v = c.GetType().GetProperty(pn)?.GetValue(c)?.ToString();
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return c.GetType().Name;
        }

        private static bool FlagOn(Creature c, params string[] names)
        {
            foreach (var n in names)
            {
                var v = c.GetType().GetProperty(n)?.GetValue(c);
                if (v is bool b) return b;
            }
            return false;
        }

        // ───────── 缩放 ─────────

        public static EnemyEffective Scale(EnemyLoadout l, int pct)
        {
            var s = l.Stats;
            var e = new EnemyEffective
            {
                AttackBonus = s.AttackBonus * pct / 100,
                SkillBonus = s.SkillBonus * pct / 100,
                MaxHpBonus = s.MaxHpBonus * pct / 100,
                FlatArmor = Math.Min(4, s.FlatArmor * pct / 100),
                FlatMr = Math.Min(4, s.FlatMr * pct / 100),
                CritChance = s.CritChance * pct / 100,
                CritMultPct = s.CritMultPct,
                LifestealPct = s.LifestealPct * pct / 100,
                ArmorPenPct = Math.Min(60, s.ArmorPenPct * pct / 100),
                ArmorBreakStacks = s.ArmorBreakStacks,
                RegenPerTurn = s.RegenPerTurn * pct / 100,
                LowHpDamagePct = s.LowHpDamagePct,
                HasDeathImmune = s.HasDeathImmune,
                HasRevive = s.HasRevive && HokEnemyConfig.Current.AllowBossRevive
            };

            foreach (var d in l.Items)
            {
                switch (d.Id)
                {
                    case "hok_fanshangcijia": e.ThornsDamage = 3 * pct / 100 + 1; break;
                    case "hok_hongliandoupeng": e.AuraDamage = 2 * pct / 100 + 1; break;
                }
            }
            return e;
        }

        private static void ApplyOnSpawn(EnemyLoadout l, EnemyEffective eff)
        {
            if (eff.MaxHpBonus > 0)
                l.Creature.GetType().GetMethod("GainMaxHp")?.Invoke(l.Creature, new object[] { eff.MaxHpBonus });
            if (eff.HasDeathImmune)
                HokApi.AddPower<Powers.HokDeathImmunePower>(l.Creature, 1);
        }

        // ───────── 结算辅助 ─────────

        public static EnemyEffective EffectiveOf(Creature c) =>
            TryGet(c, out var l) ? Scale(l, HokEnemyConfig.Current.ScalePct) : null;

        /// <summary>本场战斗因怪物装备额外掉多少金币（战斗结束时发）。</summary>
        public static int BonusGold() =>
            Map.Values.Sum(l => l.Ids.Count) * Math.Max(0, HokEnemyConfig.Current.GoldPerItem);

        /// <summary>击杀掉落：每个带装怪物按 lootPerEnemy 把装备免费塞进玩家栏位（空格不够就跳过）。</summary>
        public static List<string> Loot()
        {
            var got = new List<string>();
            var cfg = HokEnemyConfig.Current;
            if (!cfg.LootEnabled || cfg.LootPerEnemy <= 0) return got;

            var eng = HokEquipEngine.Instance;
            foreach (var l in Map.Values)
            {
                int take = 0;
                foreach (var id in l.Ids)
                {
                    if (take >= cfg.LootPerEnemy) break;
                    if (eng.GiveFree(id)) { got.Add(id); take++; }
                }
            }
            return got;
        }

        /// <summary>Boss 贤者的庇护：整场一次复活。</summary>
        public static bool TryRevive(Creature c)
        {
            if (!TryGet(c, out var l) || !l.Stats.HasRevive || l.ReviveUsed) return false;
            if (!HokEnemyConfig.Current.AllowBossRevive) return false;
            l.ReviveUsed = true;
            HokDamagePipeline.Heal(c, Math.Max(1, MaxHp(c) * 3 / 10));
            return true;
        }

        private static int MaxHp(Creature c) =>
            Convert.ToInt32(c.GetType().GetProperty("MaxHp")?.GetValue(c) ?? 50);
    }
}