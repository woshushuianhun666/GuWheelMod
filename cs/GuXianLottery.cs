#nullable enable
// 仙元石抽奖 v2（用户 2026-11-28 第 2 轮定稿）：
//   参照赛尔号「泰坦之灵房间抽奖」的**权重池 + 四道独立保底闸门 + 阶梯清零**，
//   把原来的 ★5/★4/★3 三档池，改成 **19 档等权池（每档基础 5%，★3 六选一 10%）**。
//
// 概率口径（用户原话：「就是所有档位基础概率 5%，然后你合理分配不同档位奖励」）：
//   · 19 个档位里 18 个各占 500/10000 = 5%
//   · ★3 六选一（永久 +1 力量/敏捷/荆棘/无实体/缓冲/滑溜）单独占 1000/10000 = 10%（用户三次强调保留）
//   · Σ = 18×500 + 1000 = 10000，正好闭合，无余额可贪。
//
// 保底（对齐赛尔号 SeerBossShopSpinAction 的 IncrementAllPity / ResetPityOnStar 语义）：
//   四道闸门各自累计、各自清零，互不干扰 —— 抽中任一档只重置"它自己"那一道，不是清全部。
//     手牌上限（12 抽）→ 能量上限（15 抽）→ 永久减伤（20 抽）→ 最多道痕+500（25 抽）
//   判定顺序从最稀有开始，先保底后权重。
//   ⚠ UI 必须明写「当前保底计数」（原版文案 SEER_ENGRAVING_FLAG_SPIN_PITY：「还需 {0} 次抽奖」）。
//
// 抽奖本体改为 GameAction（GuXianLotteryAction.cs），不再从 UI 回调直接跑，
// 这样天然支持多人同步、可回放、可单测。
using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Relics;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>20 档奖池。数值即权重下标，勿随意重排（存档里不存它，但日志靠它对账）。</summary>
internal enum GuLotteryTier
{
    ThreeStar = 0,   // ★3 六选一：永久 +1 力/敏/棘/无实体/缓冲/滑溜
    Enchant,         // 随机一张未附魔的牌附一种随机附魔
    Vigor,           // 最大体力值 +12
    DamageReduce,    // 永久减伤 +1 层（每层 -2%，上限 -60%）
    MaxEnergy,       // 能量上限 +1
    HandLimit,       // 天外道痕：手牌上限 +3
    Summon,          // 开局召唤一位古人助战
    Shazhao,         // 仙道杀招：随机获得一张杀招卡
    Regen,           // 开局再生 +3
    Ritual,          // 开局仪式 +1
    Artifact,        // 开局人工制品 +1
    Catalyst,        // 开局触媒 +1（毒翻倍）
    OrbSlot,         // 开局充能球栏位 +1
    Grimoire,        // 禁忌魔典：永久 +1 层禁忌魔典 BUFF（不再发那张卡）
    StarterRelic,    // 获得其他角色的初始遗物
    RareRelic,       // 随机获得一个未拥有的稀有遗物（稀有→罕见→商店→普通 四级降级）
    AncientRelic,    // 随机获得一个未拥有的先古遗物
    Normality,       // 牌组加入 2 张诅咒「凡庸」
    Battle,          // 立即进入一场战斗
    MaxDaoHen,       // 当前持有最多的那道道痕 +500
}

internal static class GuXianLottery
{
    // ================= 权重表（Σ 必须 = 10000）=================
    internal const int WeightTotal = 10000;

    /// <summary>20 档权重。索引与 <see cref="GuLotteryTier"/> 严格对齐。</summary>
    private static readonly int[] Weights =
    {
        1000,  // ThreeStar     10%  ★3 六选一（用户明确保留 10%）
         500,  // Enchant        5%
         500,  // Vigor          5%
         500,  // DamageReduce   5%
         500,  // MaxEnergy      5%
         500,  // HandLimit      5%
         500,  // Summon         5%
         500,  // Shazhao        5%
         500,  // Regen          5%
         500,  // Ritual         5%
         500,  // Artifact       5%
         500,  // Catalyst       5%
         500,  // OrbSlot        5%
         500,  // Grimoire       5%
         500,  // StarterRelic   5%
         500,  // RareRelic      5%   随机未拥有稀有遗物（稀有→罕见→商店→普通 降级）
         400,  // AncientRelic   4%   随机未拥有先古遗物（原 9%，让 5% 给稀有遗物）
         100,  // Normality      1%   凡庸×2（4% 已并入先古遗物）
         500,  // Battle         5%
         500,  // MaxDaoHen      5%
    };

    // ================= 四道独立保底闸门 =================
    internal const int PityHandNeed = 12;
    internal const int PityEnergyNeed = 15;
    internal const int PityDamageNeed = 20;
    internal const int PityDaoHenNeed = 25;

    // ================= 各档数值 =================
    internal const int VigorAmount = 12;        // 最大体力 +12
    internal const int ReducePerHit = 1;        // 永久减伤每次 +1 层
    internal const int EnergyPerHit = 1;        // 能量上限每次 +1
    internal const int HandPerHit = 3;          // 手牌上限每次 +3
    internal const int RegenPerHit = 3;         // 再生每次 +3 层
    internal const int RitualPerHit = 1;        // 仪式每次 +1 层
    internal const int ArtifactPerHit = 1;      // 人工制品每次 +1 层
    internal const int CatalystPerHit = 1;      // 触媒每次 +1 层
    internal const int OrbSlotPerHit = 1;       // 充能球栏位 +1
    internal const int MaxDaoHenAmount = 500;   // 最多道痕 +500

    /// <summary>最近一次抽奖的结果文本（UI 在动作完成后读它）。</summary>
    internal static string LastResult = "";

    /// <summary>最近一次抽到的高档位（用于判定要不要接着开战）。</summary>
    internal static GuLotteryTier? LastTier;

    /// <summary>
    /// 手牌上限加成（遗物 Hand3 层数×3）。转发到 GuHandLimit.Lottery，
    /// 与逍遥智心体的 +2×份数共用同一汇总口，避免两边互相覆盖。
    /// </summary>
    internal static int HandBonus
    {
        get => GuHandLimit.Lottery;
        set => GuHandLimit.Lottery = value;
    }

    internal static GuXianYuanShiRelic? RecordOf(Player? p)
    {
        try
        {
            if (p?.Relics is null) return null;
            foreach (var r in p.Relics)
                if (r is GuXianYuanShiRelic x) return x;
        }
        catch { }
        return null;
    }

    // ================= 抽奖主流程 =================

    /// <summary>
    /// 抽一次。<paramref name="free"/>=true 为十连赠送抽，不校验余额也不扣费，但保底计数照常累加。
    /// 返回结果行；仙元石不足返回 null。发奖内部要 await（加牌/给遗物/召唤都是异步命令），故为 async。
    /// </summary>
    internal static async Task<string?> PullAsync(Player p, bool free = false)
    {
        var rel = RecordOf(p);
        if (rel is null) return "▸ 未持有仙元石遗物";
        if (!free && GuEconomy.XianYuanShi < 1) return null;

        if (!free) GuEconomy.XianYuanShi -= 1;

        // 四道闸门全部先 ++，再判是否触发（赛尔号 IncrementAllPity 同序）
        rel.PityHand++;
        rel.PityEnergy++;
        rel.PityDamage++;
        rel.PityDaoHen++;
        rel.TotalSpins++;

        GuLotteryTier tier = RollTier(p, rel);

        // 阶梯清零：只清这一道，绝不清其它（独立闸门的核心语义）
        switch (tier)
        {
            case GuLotteryTier.HandLimit: rel.PityHand = 0; break;
            case GuLotteryTier.MaxEnergy: rel.PityEnergy = 0; break;
            case GuLotteryTier.DamageReduce: rel.PityDamage = 0; break;
            case GuLotteryTier.MaxDaoHen: rel.PityDaoHen = 0; break;
        }

        string line = await GrantAsync(p, rel, tier);

        GuEconomy.Save(); GuEconomy.Notify();
        rel.NotifyAmount();

        LastResult = line;
        LastTier = tier;
        GD.Print("[仙元抽奖] " + tier + " → " + line);
        return line;
    }

    /// <summary>十连：付 10 抽 11 次（第 11 发赠送）。返回汇总行。</summary>
    internal static async Task<string> TenPullAsync(Player p)
    {
        if (GuEconomy.XianYuanShi < 10) return "▸ 仙元石不足 10 枚，无法十连";

        var lines = new List<string>();
        int n = 0;
        for (int i = 0; i < 11; i++)
        {
            bool last = i == 10;
            string? line = await PullAsync(p, free: last);
            if (line is null) break;
            n++;
            lines.Add(line);
        }

        // 汇总：★3 与其它档分开计数，十连结果逐行列出（面板一次显示不下就取前 6 行）
        int three = lines.Count(l => l.StartsWith("★3", StringComparison.Ordinal));
        int other = n - three;
        string head = "══ 十连（送1）共 " + n + " 抽：高档 ×" + other + "　★3 ×" + three;
        if (lines.Count == 0) return head;
        var show = lines.Count > 6 ? lines.GetRange(0, 6) : lines;
        return head + "\n" + string.Join("\n", show)
             + (lines.Count > 6 ? "\n……其余 " + (lines.Count - 6) + " 抽见日志" : "");
    }

    /// <summary>
    /// 掷档位：先查四道保底闸门（从最稀有往下），都没触发才按权重掷。
    /// </summary>
    private static GuLotteryTier RollTier(Player p, GuXianYuanShiRelic rel)
    {
        if (rel.PityDaoHen >= PityDaoHenNeed) return GuLotteryTier.MaxDaoHen;
        if (rel.PityDamage >= PityDamageNeed) return GuLotteryTier.DamageReduce;
        if (rel.PityEnergy >= PityEnergyNeed) return GuLotteryTier.MaxEnergy;
        if (rel.PityHand >= PityHandNeed) return GuLotteryTier.HandLimit;

        int roll = Rnd(p, WeightTotal);
        int acc = 0;
        for (int i = 0; i < Weights.Length; i++)
        {
            acc += Weights[i];
            if (roll < acc) return (GuLotteryTier)i;
        }
        return GuLotteryTier.ThreeStar;   // 理论不可达（Σ=10000）
    }

    // ================= 发奖总入口 =================

    private static async Task<string> GrantAsync(Player p, GuXianYuanShiRelic rel, GuLotteryTier tier)
    {
        try
        {
            switch (tier)
            {
                case GuLotteryTier.ThreeStar: return GiveThreeStar(p, rel);
                case GuLotteryTier.Enchant: return await GiveEnchantAsync(p, rel);
                case GuLotteryTier.Vigor: return await GiveVigorAsync(p, rel);
                case GuLotteryTier.DamageReduce:
                    rel.PermDamageReduce += ReducePerHit;
                    return "★ 永久减伤 +" + ReducePerHit + "%（累计 -" + Math.Min(60, rel.PermDamageReduce * 2) + "%）";
                case GuLotteryTier.MaxEnergy:
                    rel.PermMaxEnergy += EnergyPerHit;
                    return "★ 永久能量上限 +" + EnergyPerHit + "（累计 +" + rel.PermMaxEnergy + "）";
                case GuLotteryTier.HandLimit:
                    rel.Hand3++;
                    HandBonus = rel.Hand3 * HandPerHit;
                    return "★ 天外道痕 手牌上限 +" + HandPerHit + "（累计 +" + HandBonus + "）";
                case GuLotteryTier.Summon:
                    rel.PermSummon++;
                    return "★ 召唤：每场战斗开始额外召唤 " + rel.PermSummon + " 位古人助战";
                case GuLotteryTier.Shazhao: return await GiveShazhaoAsync(p);
                case GuLotteryTier.Regen:
                    rel.PermRegen += RegenPerHit;
                    return "★ 再生 +" + RegenPerHit + "（开局发放，累计 " + rel.PermRegen + " 层）";
                case GuLotteryTier.Ritual:
                    rel.PermRitual += RitualPerHit;
                    return "★ 仪式 +" + RitualPerHit + "（开局发放，累计 " + rel.PermRitual + " 层）";
                case GuLotteryTier.Artifact:
                    rel.PermArtifact += ArtifactPerHit;
                    return "★ 人工制品 +" + ArtifactPerHit + "（开局发放，累计 " + rel.PermArtifact + " 层）";
                case GuLotteryTier.Catalyst:
                    rel.PermCatalyst += CatalystPerHit;
                    return "★ 触媒 +" + CatalystPerHit + "（开局发放，累计 " + rel.PermCatalyst + " 层）";
                case GuLotteryTier.OrbSlot:
                    rel.PermOrbSlot += OrbSlotPerHit;
                    return "★ 充能球栏位 +" + OrbSlotPerHit + "（开局发放，累计 +" + rel.PermOrbSlot + "）";
                case GuLotteryTier.Grimoire:
                    // 用户 2026-11-28：抽到禁忌魔典**不再发那张卡**，改为直接累加永久 BUFF 层数。
                    // 口径参考赛尔号——它给的也是永久计数（GetPermanentForbiddenGrimoire），
                    // 不是塞一张卡进牌组；具体 BUFF 由 ApplyAtCombatStart 每场开战挂成
                    // 本体 ForbiddenGrimoirePower（每层＝战后多 1 次移除牌组奖励）。
                    rel.PermGrimoire++;
                    return "★ 禁忌魔典 +" + rel.PermGrimoire + " 层（每层＝每场战斗结束多 1 次移除牌组一张牌）";
                case GuLotteryTier.StarterRelic: return await GiveStarterRelicAsync(p, rel);
                case GuLotteryTier.RareRelic: return await GiveRareRelicAsync(p, rel);
                case GuLotteryTier.AncientRelic: return await GiveAncientRelicAsync(p, rel);
                case GuLotteryTier.Normality: return await GiveNormalityAsync(p);
                case GuLotteryTier.Battle:
                    rel.PendingBattle++;
                    return "★ 进入一场战斗（面板关闭后立即触发）";
                case GuLotteryTier.MaxDaoHen:
                    GuDaoHen.AddMaxSchool(MaxDaoHenAmount);
                    return "★ 当前最多那道道痕 +" + MaxDaoHenAmount;
                default: return GiveThreeStar(p, rel);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙元抽奖] 发奖失败(" + tier + "): " + e.Message);
            // 降级兜底：任何一档发奖炸了都退成 ★3，绝不让一次抽奖白抽
            try { return "（降级）" + GiveThreeStar(p, rel); }
            catch { return "▸ 发奖异常（见日志）"; }
        }
    }

    // ================= 各档实现 =================

    private static string GiveThreeStar(Player p, GuXianYuanShiRelic rel)
    {
        switch (Rnd(p, 6))
        {
            case 0: rel.PermStrength++; return "★3 永久 力量 +1（共 " + rel.PermStrength + "）";
            case 1: rel.PermDexterity++; return "★3 永久 敏捷 +1（共 " + rel.PermDexterity + "）";
            case 2: rel.PermThorns++; return "★3 永久 荆棘 +1（共 " + rel.PermThorns + "）";
            case 3: rel.PermIntangible++; return "★3 永久 无实体 +1（共 " + rel.PermIntangible + "）";
            case 4: rel.PermBuffer++; return "★3 永久 缓冲 +1（共 " + rel.PermBuffer + "）";
            default: rel.PermSlippery++; return "★3 永久 滑溜 +1（共 " + rel.PermSlippery + "）";
        }
    }

    /// <summary>
    /// 随机给一张牌附一种随机可用附魔。2026-11-28 起支持一牌多附魔：
    /// 不再要求「牌上没附魔」，只要求「这张牌还没被这种附魔碰过」（同类不重复抽，避免全是同一张）。
    /// 全不可附 → 降级 ★3。
    /// </summary>
    private static async Task<string> GiveEnchantAsync(Player p, GuXianYuanShiRelic rel)
    {
        var cards = (p.Deck?.Cards ?? Array.Empty<CardModel>())
            .Where(c => c is not null).ToList();

        for (int i = cards.Count - 1; i > 0; i--)   // 洗乱
        {
            int j = Rnd(p, i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }

        var enchants = new List<EnchantmentModel>();
        try
        {
            foreach (var e in ModelDb.DebugEnchantments)
                if (e is not null && !e.IsMock && e.Id.Entry != "DEPRECATED_ENCHANTMENT")
                    enchants.Add(e);
        }
        catch { }

        foreach (var c in cards)
        {
            var avail = new List<EnchantmentModel>();
            foreach (var e in enchants)
                try
                {
                    // 只按「卡牌类型」判可附，绕开本体「已有附魔就否决」那条；
                    // 再把这张牌已经带过的类型剔掉，避免同一张牌反复抽到同一种。
                    if (!e.CanEnchantCardType(c.Type)) continue;
                    if (GuMultiEnchant.AlreadyHas(c, e.GetType())) continue;
                    avail.Add(e);
                }
                catch { }
            if (avail.Count == 0) continue;

            var pickE = avail[Rnd(p, avail.Count)];
            try
            {
                if (GuMultiEnchant.Add(c, pickE, 1) is not null)
                    return "★ 附魔「" + SafeTitle(pickE.Title, pickE.Id.Entry) + "」→「" + c.Title + "」"
                         + (GuMultiEnchant.Count(c) > 1 ? "（现共 " + GuMultiEnchant.Count(c) + " 个附魔）" : "");
            }
            catch (Exception ex) { GD.PrintErr("[仙元抽奖] 附魔失败: " + ex.Message); }
        }
        return "（无可附魔之牌）" + GiveThreeStar(p, rel);
    }

    private static async Task<string> GiveVigorAsync(Player p, GuXianYuanShiRelic rel)
    {
        rel.Vigor12++;
        var c = p.Creature;
        if (c is not null) await CreatureCmd.SetMaxHp(c, c.MaxHp + VigorAmount);
        return "★ 最大体力值 +" + VigorAmount + "（现生命上限 " + (c?.MaxHp ?? 0) + "，共加 "
             + (rel.Vigor12 * VigorAmount) + "）";
    }

    /// <summary>仙道杀招：随机给一张蛊界现有的杀招卡（前有古人 / 命败）。</summary>
    private static async Task<string> GiveShazhaoAsync(Player p)
    {
        if (Rnd(p, 2) == 0)
        {
            await AddCardToDeckAsync<GuQianYouGuRen>(p);
            return "★ 仙道杀招「前有古人」入牌组";
        }
        await AddCardToDeckAsync<GuMingBaiCard>(p);
        return "★ 仙道杀招「命败」入牌组";
    }

    private static async Task AddCardToDeckAsync<T>(Player p) where T : CardModel
    {
        var canonical = ModelDb.Card<T>();
        var inst = p.RunState.CreateCard(canonical, p);
        await CardPileCmd.Add(inst, PileType.Deck);
    }

    // 2026-11-28：禁忌魔典改走永久 BUFF 层数（见 GuLotteryTier.Grimoire 分支），
    // 原本「塞一张 ForbiddenGrimoire 卡进牌组」的实现已按用户要求删除。

    private static async Task<string> GiveNormalityAsync(Player p)
    {
        var curses = new List<CardModel> { ModelDb.Card<Normality>(), ModelDb.Card<Normality>() };
        await CardPileCmd.AddCursesToDeck(curses, p);
        return "★ 诅咒「凡庸」×2 入牌组（每回合出满 3 张即不能再出牌）";
    }

    /// <summary>获得其他角色的初始遗物（只给未拥有的）。</summary>
    private static async Task<string> GiveStarterRelicAsync(Player p, GuXianYuanShiRelic rel)
    {
        var owned = new HashSet<ModelId>();
        try { foreach (var r in p.Relics) owned.Add(r.Id); } catch { }

        var pool = new List<RelicModel>();
        try
        {
            var myChar = p.Character;
            // 用 ModelDb.All 而非 ModelDb.AllCharacters：后者是硬编码的 6 个本体角色
            //（ModelDb.cs:146），遍历它取不到任何模组角色的初始遗物。
            foreach (var ch in ModelDb.All.OfType<CharacterModel>())
            {
                if (ch is null || ReferenceEquals(ch, myChar)) continue;
                if (myChar is not null && ch.Id == myChar.Id) continue;
                IReadOnlyList<RelicModel>? starters = null;
                try { starters = ch.StartingRelics; } catch { }
                if (starters is null) continue;
                foreach (var sr in starters)
                {
                    if (sr is null || owned.Contains(sr.Id)) continue;
                    if (pool.Any(x => x.Id == sr.Id)) continue;   // 多角色共用同一初始遗物时去重
                    pool.Add(sr);
                }
            }
        }
        catch { }

        if (pool.Count == 0)
            return "（其他角色的初始遗物已全部拥有）" + GiveThreeStar(p, rel);

        var pick = pool[Rnd(p, pool.Count)];
        await RelicCmd.Obtain(pick.ToMutable(), p);
        return "★ 获得他人初始遗物「" + SafeTitle(pick.Title, pick.Id.Entry) + "」";
    }

    /// <summary>
    /// 随机未拥有的稀有遗物。用户 2026-11-28 指定的降级链：
    ///   **稀有（Rare）→ 罕见（Uncommon）→ 商店（Shop）→ 普通（Common）**
    /// 即上一档池子抽空就顺延下一档，四档全空才降级 ★3。
    /// 机制取自赛尔号 CustomRarity 的多级回退思路（只借思路，不复制代码）。
    /// </summary>
    private static async Task<string> GiveRareRelicAsync(Player p, GuXianYuanShiRelic rel)
    {
        var owned = new HashSet<ModelId>();
        try { foreach (var r in p.Relics) owned.Add(r.Id); } catch { }

        var skip = SkipPrefix.Split('|');

        // 顺序 = 降级顺序，勿随意重排
        RelicRarity[] chain =
        {
            RelicRarity.Rare,       // 稀有
            RelicRarity.Uncommon,   // 罕见
            RelicRarity.Shop,       // 商店
            RelicRarity.Common,     // 普通
        };
        string[] chainName = { "稀有", "罕见", "商店", "普通" };

        for (int i = 0; i < chain.Length; i++)
        {
            var pool = new List<RelicModel>();
            try
            {
                foreach (var r in ModelDb.AllRelics)
                {
                    if (r is null || r.Rarity != chain[i]) continue;
                    if (owned.Contains(r.Id)) continue;
                    string n = r.GetType().Name;
                    if (Array.Exists(skip, s => n.StartsWith(s, StringComparison.Ordinal))) continue;
                    pool.Add(r);
                }
            }
            catch { }

            if (pool.Count == 0) continue;   // 这一档已抽空，顺延下一档

            var pick = pool[Rnd(p, pool.Count)];
            await RelicCmd.Obtain(pick.ToMutable(), p);
            string title = SafeTitle(pick.Title, pick.Id.Entry);
            return i == 0
                ? "★ 获得稀有遗物「" + title + "」"
                : "★（" + chainName[i - 1] + "遗物已集齐，降级）获得" + chainName[i] + "遗物「" + title + "」";
        }

        // 四档全空：稀有/罕见/商店/普通遗物全部拥有
        return "（稀有、罕见、商店、普通遗物已全部拥有）" + GiveThreeStar(p, rel);
    }

    /// <summary>随机未拥有的先古遗物。</summary>
    private static async Task<string> GiveAncientRelicAsync(Player p, GuXianYuanShiRelic rel)
    {
        var owned = new HashSet<ModelId>();
        try { foreach (var r in p.Relics) owned.Add(r.Id); } catch { }

        var pool = new List<RelicModel>();
        var skip = SkipPrefix.Split('|');
        try
        {
            foreach (var r in ModelDb.AllRelics)
            {
                if (r is null || r.Rarity != RelicRarity.Ancient) continue;
                if (owned.Contains(r.Id)) continue;
                string n = r.GetType().Name;
                if (Array.Exists(skip, s => n.StartsWith(s, StringComparison.Ordinal))) continue;
                pool.Add(r);
            }
        }
        catch { }

        if (pool.Count == 0)
            return "（先古遗物已全部拥有）" + GiveThreeStar(p, rel);

        var pick = pool[Rnd(p, pool.Count)];
        await RelicCmd.Obtain(pick.ToMutable(), p);
        return "★ 获得先古遗物「" + SafeTitle(pick.Title, pick.Id.Entry) + "」";
    }

    /// <summary>蛊界自身功能件遗物不入池（货币/手册/胎/劫/背道痕等）。</summary>
    private const string SkipPrefix = "GuKongQiao|GuXianQiao|GuYuanShi|GuXianYuanShi|GuManual|GuTianYi|GuXianJi|GuBeiDaoHen";

    /// <summary>
    /// 安全取模型显示名。遗物（RelicModel.cs:50）与附魔（EnchantmentModel.cs:37）的 Title 是 LocString，
    /// 需要 GetFormattedText()；卡牌的 Title 已经是 string（CardModel.cs:132），直接拼。
    /// </summary>
    private static string SafeTitle(LocString loc, string fallback)
    {
        try { return loc.GetFormattedText(); } catch { return fallback; }
    }

    // ================= 战斗开始统一发放 =================

    /// <summary>每场战斗开始（首回合块调用）：按遗物记录发放所有"开局"类永久增益。</summary>
    internal static void ApplyAtCombatStart(Player p)
    {
        var rel = RecordOf(p);
        if (rel is null) return;
        HandBonus = rel.Hand3 * HandPerHit;
        var c = p.Creature;
        if (c is null || !c.IsAlive) return;

        try
        {
            var ctx = new ThrowingPlayerChoiceContext();

            // —— ★3 六选一 ——
            if (rel.PermStrength > 0) Fire<StrengthPower>(ctx, c, rel.PermStrength, "力量");
            if (rel.PermDexterity > 0) Fire<DexterityPower>(ctx, c, rel.PermDexterity, "敏捷");
            if (rel.PermThorns > 0) Fire<ThornsPower>(ctx, c, rel.PermThorns, "荆棘");
            if (rel.PermIntangible > 0) Fire<IntangiblePower>(ctx, c, rel.PermIntangible, "无实体");
            if (rel.PermBuffer > 0) Fire<BufferPower>(ctx, c, rel.PermBuffer, "缓冲");
            if (rel.PermSlippery > 0) Fire<SlipperyPower>(ctx, c, rel.PermSlippery, "滑溜");

            // —— 新档位的开局增益 ——
            if (rel.PermMaxEnergy > 0) Fire<GuMaxEnergyPower>(ctx, c, rel.PermMaxEnergy, "能量上限");
            if (rel.PermDamageReduce > 0) Fire<GuDamageReducePower>(ctx, c, rel.PermDamageReduce, "减伤");
            // 2026-11-28 第 3 轮：永久增伤（参考赛尔号 SeerPermanentDamageBoostPower + BeforeCombatStart 重挂范式）
            if (rel.PermDamageBoost > 0) Fire<GuDamageBoostPower>(ctx, c, rel.PermDamageBoost, "增伤");
            if (rel.PermRegen > 0) Fire<RegenPower>(ctx, c, rel.PermRegen, "再生");
            if (rel.PermRitual > 0) Fire<RitualPower>(ctx, c, rel.PermRitual, "仪式");
            if (rel.PermArtifact > 0) Fire<ArtifactPower>(ctx, c, rel.PermArtifact, "人工制品");
            if (rel.PermCatalyst > 0) Fire<AccelerantPower>(ctx, c, rel.PermCatalyst, "触媒");
            // 2026-11-28：抽奖抽到的禁忌魔典＝永久 BUFF 层数（用户要求不再发那张卡）。
            // 本体 ForbiddenGrimoirePower 的 AfterCombatEnd 按 Amount 逐层加
            // 「移除牌组一张牌」奖励 ⇒ 层数 N = 每场战后 N 次移除。
            if (rel.PermGrimoire > 0) _ = PowerCmd.Apply<ForbiddenGrimoirePower>(ctx, c, rel.PermGrimoire, c, null, true);

            // 充能球栏位（本体上限 10，OrbCmd.AddSlots 内部已钳制）
            if (rel.PermOrbSlot > 0)
                try { _ = OrbCmd.AddSlots(p, rel.PermOrbSlot); }
                catch (Exception e) { GD.PrintErr("[仙元抽奖] 充能球栏位发放失败: " + e.Message); }

            // 召唤：开局额外召唤 N 位古人（受战场上限约束，已有存活古人则不重复召唤）
            if (rel.PermSummon > 0)
                for (int i = 0; i < rel.PermSummon; i++)
                    _ = GuGurenSummon.SpawnAsync(p);

            GD.Print("[仙元抽奖] 开战发放 → 力" + rel.PermStrength + " 敏" + rel.PermDexterity
                + " 棘" + rel.PermThorns + " 无实体" + rel.PermIntangible + " 缓冲" + rel.PermBuffer
                + " 滑溜" + rel.PermSlippery + " 减伤" + rel.PermDamageReduce + " 增伤" + rel.PermDamageBoost
                + " 能量上限" + rel.PermMaxEnergy
                + " 再生" + rel.PermRegen + " 仪式" + rel.PermRitual + " 人工制品" + rel.PermArtifact
                + " 触媒" + rel.PermCatalyst + " 球栏" + rel.PermOrbSlot + " 召唤" + rel.PermSummon
                + " 手牌上限+" + HandBonus);

            // R1020 诊断（2026-12-26 用户反馈「抽到的无实体/缓冲/荆棘没生效」）：
            // 把「发放之后玩家身上真实存在的 Power」原样打出来，用来区分
            //   ① 根本没挂上（列表里没有）  ② 挂上了但图标/数值看不见（列表里有、层数对）
            try
            {
                var dump = new List<string>();
                foreach (var pw in c.Powers)
                    if (pw is not null) dump.Add(pw.GetType().Name + "×" + pw.Amount);
                GD.Print("[仙元抽奖] 发放后玩家 Power（" + dump.Count + " 条）："
                         + (dump.Count == 0 ? "（空）" : string.Join("/", dump)));
            }
            catch (Exception e2) { GD.PrintErr("[仙元抽奖] Power dump 失败: " + e2.Message); }
        }
        catch (Exception e) { GD.PrintErr("[仙元抽奖] 永久发放失败: " + e.Message); }
    }

    /// <summary>
    /// R1021（2026-12-26）发放单个开局 Power，并把失败**显式**打出来。
    /// <para>
    /// 旧写法 <c>_ = PowerCmd.Apply&lt;T&gt;(...)</c> 直接把 Task 丢掉：Apply 内部抛的任何异常
    /// 都被 TaskHelper 吞进未观察任务列表，一行都不会出现在 [仙元抽奖] 的日志里 ——
    /// 用户报「抽到的无实体/缓冲/荆棘没生效」时，日志上看不出到底是没挂上还是挂上了看不见。
    /// 这里接住异常并连同层数一起打，下一局抽完再打一场就能一眼定性。
    /// </para>
    /// </summary>
    private static void Fire<T>(PlayerChoiceContext ctx, Creature c, int amount, string what) where T : PowerModel
    {
        try
        {
            Task t = PowerCmd.Apply<T>(ctx, c, amount, c, null, true);
            _ = t.ContinueWith(x =>
            {
                var ex = x.Exception?.GetBaseException();
                if (ex != null) GD.PrintErr("[仙元抽奖] " + what + "×" + amount + " 发放失败: " + ex.Message);
            }, TaskScheduler.Default);
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙元抽奖] " + what + "×" + amount + " 调用即失败: " + e.Message);
        }
    }

    // ================= UI 文案 =================

    /// <summary>福地面板用的记录汇总（含四道保底计数，用户明确要求显式写出）。</summary>
    internal static string RecordSummary(Player? p)
    {
        var rel = RecordOf(p);
        if (rel is null) return "（未持有仙元石遗物）";

        var parts = new List<string>();
        void Add(string name, int v) { if (v > 0) parts.Add(name + "+" + v); }
        Add("力", rel.PermStrength); Add("敏", rel.PermDexterity); Add("棘", rel.PermThorns);
        Add("无实体", rel.PermIntangible); Add("缓冲", rel.PermBuffer); Add("滑溜", rel.PermSlippery);
        Add("减伤", rel.PermDamageReduce * 2); Add("增伤", rel.PermDamageBoost * 2);
        Add("能量上限", rel.PermMaxEnergy);
        Add("手牌上限", rel.Hand3 * HandPerHit);
        Add("体力上限", rel.Vigor12 * VigorAmount);
        Add("再生", rel.PermRegen); Add("仪式", rel.PermRitual);
        Add("人工制品", rel.PermArtifact); Add("触媒", rel.PermCatalyst);
        Add("球栏位", rel.PermOrbSlot); Add("召唤", rel.PermSummon);
        Add("待战", rel.PendingBattle);

        string acc = parts.Count == 0 ? "尚未抽到永久增益" : string.Join(" ", parts);
        return "累计 " + rel.TotalSpins + " 抽　" + acc + "\n" + PityLines(rel);
    }

    /// <summary>四道保底闸门的「还需 N 抽」文案（对齐原版 SEER_ENGRAVING_FLAG_SPIN_PITY）。</summary>
    internal static string PityLines(GuXianYuanShiRelic rel)
    {
        int a = Math.Max(0, PityHandNeed - rel.PityHand);
        int b = Math.Max(0, PityEnergyNeed - rel.PityEnergy);
        int c = Math.Max(0, PityDamageNeed - rel.PityDamage);
        int d = Math.Max(0, PityDaoHenNeed - rel.PityDaoHen);
        return "保底：手牌上限 还需 " + a + " 抽（" + rel.PityHand + "/" + PityHandNeed + "）"
             + "　能量上限 还需 " + b + " 抽（" + rel.PityEnergy + "/" + PityEnergyNeed + "）"
             + "\n　　　永久减伤 还需 " + c + " 抽（" + rel.PityDamage + "/" + PityDamageNeed + "）"
             + "　最多道痕 还需 " + d + " 抽（" + rel.PityDaoHen + "/" + PityDaoHenNeed + "）";
    }

    /// <summary>按钮 tooltip 用的概率表（改权重时同步这里）。</summary>
    internal static string RateText()
    {
        return "20 档权重：★3 六选一 10%，随机稀有遗物 5%，随机先古遗物 4%，凡庸诅咒 1%，其余 16 档各 5%。\n"
             + "★3 六选一（10%）：永久 +1 力量/敏捷/荆棘/无实体/缓冲/滑溜\n"
             + "永久减伤 5%　能量上限+1 5%　天外道痕手牌上限+3 5%\n"
             + "召唤 5%　仙道杀招 5%　再生 5%　仪式 5%　人工制品 5%\n"
             + "触媒 5%　充能球栏位 5%　禁忌魔典BUFF+1层 5%　他人初始遗物 5%\n"
             + "附魔 5%　体力上限+12 5%　进入一场战斗 5%　最多道痕+500 5%\n"
             + "随机稀有遗物 5%（稀有→罕见→商店→普通 逐级降级）\n"
             + "随机先古遗物 4%（优先给未拥有的）　凡庸诅咒×2 1%\n"
             + "保底四道独立：手牌 12 抽／能量 15 抽／减伤 20 抽／道痕 25 抽";
    }

    // ================= 「进入一场战斗」实际触发 =================

    /// <summary>
    /// 若遗物上挂着待触发的战斗，就抽一场遭遇战打起来。
    /// 参照 DevConsole FightConsoleCmd.cs:88 的用法：`RunManager.EnterRoomDebug(RoomType.Monster, MapPointType.Unassigned, encounterModel)`。
    /// ⚠ 必须由 UI 在**关闭福地面板之后**调用：EnterRoomDebug 会 ClearScreens，
    /// 面板还开着的话会跟着被清掉，且玩家看不到战斗转场。
    /// </summary>
    internal static async Task<bool> TriggerPendingBattleAsync(Player p)
    {
        var rel = RecordOf(p);
        if (rel is null || rel.PendingBattle <= 0) return false;

        EncounterModel? pick = null;
        try
        {
            var pool = new List<EncounterModel>();
            foreach (var e in ModelDb.AllEncounters)
            {
                if (e is null) continue;
                if (e.RoomType != RoomType.Monster && e.RoomType != RoomType.Elite) continue;
                pool.Add(e);
            }
            if (pool.Count == 0) return false;
            pick = pool[Rnd(p, pool.Count)];
        }
        catch (Exception e) { GD.PrintErr("[仙元抽奖] 取遭遇战失败: " + e.Message); }

        if (pick is null) return false;

        rel.PendingBattle = Math.Max(0, rel.PendingBattle - 1);
        GuEconomy.Save();

        try
        {
            GD.Print("[仙元抽奖] 进入战斗 → " + pick.Id.Entry);
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is null) return false;
            await rm.EnterRoomDebug(RoomType.Monster, MapPointType.Unassigned, pick.ToMutable(), true);
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙元抽奖] 进入战斗失败: " + e.Message);
            return false;
        }
    }

    // ================= 随机 =================

    internal static int Rnd(Player p, int maxExclusive)
    {
        if (maxExclusive <= 1) return 0;
        try
        {
            var rng = p.RunState?.Rng?.Niche;
            if (rng is not null)
            {
                int v = rng.NextInt(maxExclusive);
                // R1020（2026-12-26）：实测 godot.log 里 50 次 RareRelic / 33 次 AncientRelic /
                // 26 次 StarterRelic 发奖失败，报的都是
                //   Index must be within the bounds of the List. (Parameter 'index')
                // 根因就是这个 NextInt 的区间语义与 List 下标不齐（返回了 == Count 的值）。
                // 这里统一夹到 [0, maxExclusive-1]，任何 RNG 语义下都不会再越界。
                if (v < 0) v = 0;
                if (v >= maxExclusive) v = maxExclusive - 1;
                return v;
            }
        }
        catch { }
        return new Random().Next(maxExclusive);
    }
}

/// <summary>手牌上限补丁：本体 CardPile.MaxCardsInHand 是静态常量属性(=10)，唯一加口是 getter。</summary>
[HarmonyPatch(typeof(CardPile), nameof(CardPile.MaxCardsInHand), MethodType.Getter)]
public static class GuHandLimitPatch
{
    [HarmonyPostfix]
    private static void AfterGet(ref int __result)
    {
        int add = GuHandLimit.Total;   // 抽奖 +3×层 与 逍遥智心体 +2×份 汇总
        if (add > 0) __result += add;
    }
}