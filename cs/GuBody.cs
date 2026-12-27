// 十绝体效果实现（2026-11-26）。
// 把用户存档里 11 个「空壳遗物」接上真实效果。数值权威来源：
// guzhenren\设计需求-蛊真人模组.md 第三节（用户口述设定）。
//
// 识别方式：按**遗物类名**匹配（用户存档 ClassName = WujimozunRelic5..15），
// 不依赖名字字符串（名字里有全角括号/空格，不可靠）。
//
// ⚠ 诚实边界（做不到/需变通的，逐条标注）：
//   · 「免疫低级寒冷/魂魄攻击」——本体无寒冷/魂魄伤害分类，无法精确识别 → 仅挂标记状态，不减伤
//   · 「蛊虫冷却减少 0.2 倍」——本体无蛊虫冷却系统 → 用户 2026-11-28 改判为
//     「本场战斗每打出 4 张牌，为所有牌添加 1 层重放」（GuYinhuangReplayPower）
//   · 「念头恢复速度加快」「压力机制」——念头/压力系统尚未建 → 只做上限
//   · 九转至尊仙胎蛊——设计文档无设定 → 未实现，等用户给数值
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuBody
{
    /// <summary>遗物类名 → 体质 key（用户存档里的 ClassName）。</summary>
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WujimozunRelic5"]  = "北冥冰魄体",
        ["WujimozunRelic6"]  = "古月阴荒体",
        ["WujimozunRelic7"]  = "太日阳莽体",
        ["WujimozunRelic8"]  = "森海轮回体",
        ["WujimozunRelic10"] = "炎煌雷泽体",
        ["WujimozunRelic11"] = "万金妙华体",
        ["WujimozunRelic12"] = "大力真武体",
        ["WujimozunRelic13"] = "逍遥智心体",
        ["WujimozunRelic14"] = "厚土元央体",
        ["WujimozunRelic15"] = "宇宙大衍体",
        // WujimozunRelic15X = 九转至尊仙胎蛊：设计文档无设定，暂不实现
    };

    /// <summary>某个遗物是否是十绝体（供获得代价补丁判定）。</summary>
    internal static bool IsBodyRelic(MegaCrit.Sts2.Core.Models.RelicModel? r)
        => r is not null && Map.ContainsKey(r.GetType().Name);

    /// <summary>玩家当前持有的体质 key 集合（可能多个）。</summary>
    internal static HashSet<string> Owned(Player? p)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (p?.Relics is null) return set;
            foreach (var r in p.Relics)
            {
                if (r is null || r.IsMelted) continue;
                if (Map.TryGetValue(r.GetType().Name, out string? key)) set.Add(key);
            }
        }
        catch { }
        return set;
    }

    internal static bool Has(Player? p, string key) => Owned(p).Contains(key);

    /// <summary>
    /// 二选一流派（设定：北冥=冰雪道/魂道，炎煌=雷道/炎道）。
    /// 选择结果写进 BodyPaid（"school:体质:A|B"）并随存档保存 → 同一局每次读取一致，
    /// 不会每场战斗变来变去。
    /// </summary>
    private static string PickSchool(string key, string schoolA, string schoolB)
    {
        string mark = "school:" + key;
        foreach (var s in GuEconomy.BodyPaid)
            if (string.Equals(s, mark + ":A", StringComparison.Ordinal)) return schoolA;
        foreach (var s in GuEconomy.BodyPaid)
            if (string.Equals(s, mark + ":B", StringComparison.Ordinal)) return schoolB;
        bool pickB = new Random(Guid.NewGuid().GetHashCode()).Next(2) == 0;
        GuEconomy.BodyPaid.Add(mark + (pickB ? ":B" : ":A"));
        GuEconomy.Save();
        string got = pickB ? schoolB : schoolA;
        GD.Print("[十绝体] " + key + "：随机主修流派 → " + got);
        return got;
    }

    internal static async Task Give<T>(Player p, int amount) where T : PowerModel
    {
        try
        {
            Creature? c = p?.Creature;
            if (c is null || amount == 0) return;
            var ctx = new HookPlayerChoiceContext(p!, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            await PowerCmd.Apply<T>(ctx, c, amount, c, null, false);
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 施加 " + typeof(T).Name + " 失败: " + e.Message); }
    }

    /// <summary>战斗开始：按持有的体质施加各自 BUFF（每场重新给，符合战斗内状态语义）。</summary>
    internal static async Task OnCombatStart(Player p)
    {
        var own = Owned(p);
        // 手牌上限来源每场重算（体质被熔掉/失去后不再残留 +2×份数）
        GuHandLimit.Body = own.Contains("逍遥智心体") ? GuXiaoyaoMindPower.Bonus() : 0;
        GuHandLimit.Qing = 0;   // 情的手牌上限槽战斗内有效，开战先归零，由情 Power 回合开始回填
        if (own.Count == 0) return;
        int rank = Math.Max(1, GuEconomy.Rank);

        // 道痕永久化（用户 2026-11-26）：首次持有某体质时把 2000 计入**账本**，
        // 之后每场开战都按账本总量重新施加 → 战斗结束不再丢失。
        foreach (string key in own)
            if (GuEconomy.BodyPaid.Add("daohen:" + key)
                && GuDaoHen.BodySchool.TryGetValue(key, out string? sch))
            {
                // 设定：北冥=随机「冰雪道 或 魂道」2000；炎煌=随机「雷道 或 炎道」2000。
                // 北冥 BodySchool=魂道 → 备选冰雪道；炎煌 BodySchool=炎道 → 备选雷道。
                if (key == "北冥冰魄体") sch = PickSchool(key, sch, "冰雪道");
                else if (key == "炎煌雷泽体") sch = PickSchool(key, sch, "雷道");
                GuDaoHen.Add(sch, 2000);   // 按体质主修流派分账（不互斥）
            }
        // 用 Sync（按差额补齐）而不是 Give(Total)：本体现在可能已持有部分层数，
        // 直接给总量会翻倍。Sync 幂等，每场开战都能安全重建永久道痕。
        if (GuDaoHen.Total > 0) GuDaoHenPower.Sync(GuDaoHen.Total);

        foreach (string key in own)
        {
            switch (key)
            {
                case "太日阳莽体":   // 每回合 1 缓冲（回合钩子里给）+ 蛇行附魔/偶数回合限3张
                    await Give<GuShiyangSnakeskinPower>(p, 1);
                    break;
                case "古月阴荒体":   // 3 倍修为 + 每升一转能量上限 +1 + 本场每出4牌全场重放+1
                    await Give<GuXiuWeiRatePower>(p, 3);
                    await Give<GuMaxEnergyPower>(p, Math.Max(0, rank - 1));
                    await Give<GuYinhuangReplayPower>(p, 1);
                    break;
                case "北冥冰魄体":   // 魂魄上限 +400 + 免疫魂缚（真拦侵蚀）+ 魂道 2000
                    await Give<GuHunPoCapPower>(p, 400);
                    await Give<GuColdImmunePower>(p, 1);
                    await Give<GuSoulboundImmunePower>(p, 1);
                    break;
                case "森海轮回体":   // 木道 2000；每回合 2 层再生；+40 上限与升转加血见 GuBodyCost/GuProgress
                    await Give<GuSenghaiRegenPower>(p, 1);
                    break;
                case "炎煌雷泽体":   // 免疫灼烧 + 抽到灼伤抽2张/本回合费用-1 + 炎雷卡翻倍 + 抽牌结束化免费炎雷卡
                    await Give<GuBurnImmunePower>(p, 1);
                    await Give<GuYanhuangBurnPower>(p, 1);
                    await Give<GuSchoolDoublePower>(p, 1);
                    break;
                case "万金妙华体":   // 急迫 6 + 元石 50% 翻倍 + 每打出1张得3活力 + 商店五折(见 GuShopDiscountPatch)
                    await Give<GuJiPoPower>(p, 6);
                    await Give<GuYuanShiDoublePower>(p, 50);
                    await Give<GuWakinVigorPower>(p, 1);
                    break;
                case "大力真武体":   // 永久 5 点力量 + 奇数回合伤害×存活单位 + 每4张牌体力上限+6
                    await Give<StrengthPower>(p, 5);
                    await Give<GuDaliSwarmPower>(p, 1);
                    break;
                case "逍遥智心体":   // 念头上限 2w + 每转累计多抽/手牌上限(2×份数) + 智道 2000
                    await Give<GuNianTouCapPower>(p, 20000);
                    await Give<GuXiaoyaoMindPower>(p, 1);
                    break;
                case "厚土元央体":   // 荆棘 3×转 常驻；覆甲（格挡）每回合开始给 10×转（含首回合，见 OnTurnStart）
                    await Give<ThornsPower>(p, 3 * rank);
                    break;
                case "宇宙大衍体":   // 威力(随转数,加算) + 六转起律道卡翻倍 + 得格挡换上限 + 攻击牌+6律道道痕
                    await Give<GuWeiLiPower>(p, Math.Max(2, rank));
                    if (rank >= 6) await Give<GuLeiSchoolDoublePower>(p, 1);
                    await Give<GuYutianBlockPower>(p, 1);
                    break;
            }
            GD.Print("[十绝体] " + key + " 生效（" + rank + " 转）");
        }
    }

    /// <summary>每回合开始：太日阳莽体 +1 缓冲；万金妙华体急迫给能量；厚土元央体覆甲给格挡。</summary>
    internal static async Task OnTurnStart(Player p)
    {
        var own = Owned(p);
        if (own.Contains("太日阳莽体")) await Give<BufferPower>(p, 1);
        // 北冥冰魄体：回合开始时给**所有敌人**1 层缓慢（用户 2026-11-27 实测反馈补上）。
        // ⚠ 不是给自己——玩家身上的缓慢来自天劫「迟缓」，按用户要求不动。
        if (own.Contains("北冥冰魄体")) await GuShijueSlow.ToAllFoes(p, 1);
        if (own.Contains("万金妙华体"))
        {
            try { await PlayerCmd.GainEnergy(6m, p); }   // 急迫 6 级 → 每回合 +6 能量（近似）
            catch { }
        }
        // 厚土元央体·覆甲：每回合开始获得 10×转数 点格挡（用户 2026-11-27 要求首回合也有）。
        // 2026-11-27 修：原来靠 GuFuJiaPower 自己发格挡，但状态自身要到「下个」回合开始才触发，
        // 首回合永远空窗 → 改在这里直接给，首回合（OnCombatStart 同回合）立即结算一次。
        if (own.Contains("厚土元央体") && p.Creature is { } c && c.IsAlive)
        {
            try
            {
                int blk = 10 * Math.Max(1, GuEconomy.Rank);
                await CreatureCmd.GainBlock(c, blk, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null);
                GD.Print("[十绝体] 厚土元央体：覆甲 → 格挡 +" + blk);
            }
            catch (Exception e) { GD.PrintErr("[十绝体] 覆甲格挡失败: " + e.Message); }
        }
    }

    /// <summary>修为倍率（古月阴荒体 ×3）。</summary>
    internal static int XpMultiplier(Player? p) => Has(p, "古月阴荒体") ? 3 : 1;

    /// <summary>元石是否翻倍（万金妙华体 50%）。</summary>
    internal static bool DoubleYuanShi(Player? p)
        => Has(p, "万金妙华体") && GuChance.Roll(p, 50m);

    /// <summary>森海轮回体升转加血：一转+20 二转+40 三转+60 四转+80 五转+100。</summary>
    internal static int HpBonusOnRank(Player? p, int newRank)
    {
        if (!Has(p, "森海轮回体")) return 0;
        return newRank switch { 1 => 20, 2 => 40, 3 => 60, 4 => 80, 5 => 100, _ => 0 };
    }
}
