// 修为晋升总调度（用户 2026-11-26 计划1/3）。
// 把「空窍 1→5」「升仙之劫」「仙窍 6→9」的晋升检查统一收在这里，
// 由战斗胜利与进入房间两处调用 —— 此前只在 AfterRoomEntered 检查，
// 且仙窍替换后没人再驱动它，导致六转以上走不通。
//
// 门槛照参考模组 miku332/STS2-GuZhenRen（见 guzhenren\参考模组分析-灾劫与杀招.md）：
//   空窍 1→2:1  2→3:2  3→4:3  4→5:4  5→6:5（5→6 需过平衡三气）
//   仙窍 6→7:2  7→8:2  8→9:3  9→10:18（我们九转封顶，不做十转）
// 与参考的差异（刻意）：参考在 5 转把溢出经验硬截断丢弃，我们**保留溢出结转**，避免 BOSS 战丢经验。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuProgress
{
    /// <summary>各转晋升所需修为点数（索引=当前转数）。</summary>
    internal static int Needed(int rank) => rank switch
    {
        1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5,
        6 => 10, 7 => 20, 8 => 30,
        _ => int.MaxValue,   // 九转封顶
    };

    /// <summary>
    /// 检查并执行晋升。空窍阶段自动升到 5 转；5 转圆满引动升仙小游戏；
    /// 升仙后由仙窍继续 6→9。幂等：够条件才动，不够直接返回。
    /// </summary>
    internal static void Check(Player? p)
    {
        try
        {
            if (p?.Relics is null) return;

            // 2026-11-27 去重：晋升驱动已移交角色工程的「空窍链」遗物（GuKongQiaoChain.cs，
            // 1→5 自动晋升、5 转反射引动升仙、6→9 链内渡劫晋升）。这里不再改遗物字段，
            // 只做经济侧对账：GuEconomy.Rank 始终以玩家身上链遗物/旧遗物的转数为准。
            //
            // ★★ R192 改法（用户实测「升仙了右键仙窍进不去福地」）：
            //   原来**首个命中就 return**，而链换转用 RelicCmd.Replace（异步），
            //   换转瞬间身上会**同时残留** GuKongQiao5 与 GuXianQiao6（同现象另见
            //   EnsureChengZunRelic 第37轮注释）。列表里旧的 5 排在前就会被当成真值，
            //   把已经抬到 6 的 Rank 又压回 5 ⇒ 右键判定 `GuFuDi.Unlocked` 恒 false。
            //   改为**遍历全部链遗物取最大转数**（与 GuFuDi.HighestRank 同一口径），
            //   顺带补上此前漏掉的十转 `GuXianQiao10`。
            //   ⚠ 局内不存在「掉转」机制（链只有 Promote 一条路），取最大值不会掩盖正常降档。
            int best = 0;
            foreach (var r in p.Relics)
            {
                if (r is null) continue;
                int rank = RankOf(r.GetType().Name);
                if (rank > best) best = rank;
            }
            // 无链遗物（老档/未装链）→ 回退旧字段读取，保持 Rank 有效。
            // R192：这个回退**不能在 `best > 0` 分支里**，否则身上同时有链遗物和旧仙窍时
            // 旧仙窍的独立账本（GuXianQiaoRelic.Rank，上限 9）就完全不被采信。
            foreach (var r in p.Relics)
            {
                if (r is GuXianQiaoRelic xq) { if (xq.Rank > best) best = xq.Rank; }
                else if (r is GuKongQiaoRelic kq) { if (kq.Rank > best) best = kq.Rank; }
            }
            // 身上确实一件链遗物/旧空窍都没有（新局首帧等）→ best=0，保持既有 Rank 不动。
            if (best > 0 && GuEconomy.Rank != best) GuEconomy.Rank = best;

            // 八转起发放「成尊劫」遗物（2026-11-29 第36轮：八转升九转需自行渡成尊劫）。
            // R192：必须排在转数对账**之后** —— 它判的是 `GuEconomy.Rank < 8`，
            // 排在前面会拿上一次的旧转数判定，把该发的成尊劫漏掉。
            EnsureChengZunRelic(p);

            // 两件尊者六转稀有遗物：星宿仙尊/盗天魔尊六转后按角色自动发放（幂等）。
            GuZunzheSixTurnGrant.Ensure(p);
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 转数对账失败: " + e.Message); }
    }

    /// <summary>
    /// R192：按类型名读链遗物转数（跨 assembly，只能靠名字）。
    /// 十转 `GuXianQiao10` 此前不在表内，会让九转以上的玩家被算成 0 档。
    /// </summary>
    private static int RankOf(string t) => t switch
    {
        "GuKongQiao1" => 1,
        "GuKongQiao2" => 2,
        "GuKongQiao3" => 3,
        "GuKongQiao4" => 4,
        "GuKongQiao5" => 5,
        "GuXianQiao6" => 6,
        "GuXianQiao7" => 7,
        "GuXianQiao8" => 8,
        "GuXianQiao9" => 9,
        "GuXianQiao10" => 10,
        _ => 0,
    };


    /// <summary>
    /// 八转起发放「成尊劫」遗物（幂等）。用户 2026-11-29 第36轮：八转升九转必须自行渡成尊劫，
    /// 所以到八转就得把这个入口交给玩家；已持有则跳过。
    /// </summary>
    private static void EnsureChengZunRelic(Player p)
    {
        try
        {
            if (p.Relics is null) return;
            // ⚠ 第37轮修正（用户实测：6 转玩家被授予了「已入八转」的成尊劫）：
            //   原来判「身上有没有 GuXianQiao8」。但空窍链换转用 RelicCmd.Replace，
            //   读档/异步结算时身上可能**同时残留多个仙窍**（日志里 6/7/8 转三条 Tick 同时打），
            //   只看"有没有八转"会把 6 转玩家也算成八转。
            //   改为按**玩家实际转数**（GuEconomy.Rank，高于 9 转的 10 转同样满足）判。
            bool maxed = false;
            foreach (var r in p.Relics)
            {
                if (r is null) continue;
                if (r is GuChengZunRelic) return;                       // 已有，幂等跳过
                if (r.GetType().Name == "GuXianQiao10") maxed = true;    // 十转：已过成尊劫，不必再发
            }
            if (maxed) return;
            if (GuEconomy.Rank < 8) return;                             // 还没到八转

            var model = MegaCrit.Sts2.Core.Models.ModelDb.Relic<GuChengZunRelic>();
            if (model is null) return;
            _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(model, p);
            GD.Print("[成尊劫] 已入八转（当前 " + GuEconomy.Rank + " 转），授予「成尊劫」遗物：右键可开启渡劫");
        }
        catch (Exception e) { GD.PrintErr("[成尊劫] 发放遗物失败: " + e.Message); }
    }
}

/// <summary>修为入账后即时驱动角色工程的空窍链结算（反射，链不在则静默）。</summary>
internal static class GuChainNudge
{
    private static System.Reflection.MethodInfo? _nudge;
    private static bool _probed;

    internal static void Go(Player? p)
    {
        try
        {
            if (p is null) return;
            if (!_probed)
            {
                _probed = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("GuKongQiaoChain.GuChainBridge");
                    if (t is null) continue;
                    _nudge = t.GetMethod("Nudge", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    break;
                }
            }
            _nudge?.Invoke(null, new object?[] { p });
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 链即时结算失败: " + e.Message); }
    }
}
