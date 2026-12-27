// GuNarrEnginePatches —— 主树里唯一需要新增的引擎侧文件（只新增，不改任何现有 .cs）。
//
// 它干的事极窄：把本体 Hook 里的几个标量抠出来，装进 HookSignal，交给 GuHookRouter。
// 判断、措辞、冷却全在 Router 与台词表里，这里一行 if 都不写业务逻辑。
// 所以这个文件可以脱离主树单独编译（只依赖 sts2.dll + 0Harmony.dll + GuHookRouter.cs），
// 编译通过就说明接线签名是对的——这是"没进游戏也能证明接得上"的唯一办法。
//
// 接入方式（主树 Init 里三行）：
//   GuNarrBridge.Router = new GuHookRouter(msg => GD.Print(msg));
//   GuNarrBridge.IsOurHost = p => GuWheelChars.IsWuji(p);
//   GuNarrBridge.Say = req => GuNarrBridgePresenter.Say(req);   // 交给 GuSystemPresenter / GuNarrator
// 未设置时整个文件静默（所有 patch 直接 return），装进主树也不会有副作用。

using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using GuTianJi.Route;

namespace GuWheelMod.TianJi
{
    /// <summary>
    /// 引擎与系统之间的唯一接口。未 Attach 时全部静默——这点很重要：
    /// 主树被别的会话共用，任何人编译进去也不该突然开始说话。
    /// </summary>
    public static class GuNarrBridge
    {
        public static GuHookRouter? Router;
        /// <summary>这个 Player 是不是"宿主"（我们的角色）。主树用 GuWheelChars.IsWuji 填。</summary>
        public static Func<Player, bool>? IsOurHost;
        /// <summary>说出去：由主树接到 GuSystemPresenter → GuNarrator → 气泡。</summary>
        public static Action<SayReq>? Say;

        /// <summary>旁路观察者：每一个进来的信号原样给一份，不经过 Router、不看 Say 是否就绪。
        /// 给三志层（R976）这类「只记账、不说话」的观察者用。抛异常只记 LastError，不影响说话通路。</summary>
        public static Action<HookSignal>? OnFed;

        public static bool Ready => Router is not null && Say is not null;

        /// <summary>诊断用：最近一条被吞掉的原因。</summary>
        public static string LastError = "";

        internal static void Feed(HookSignal sig)
        {
            if (sig is null) return;

            // 观察者先拿：它们不依赖 Router，也不该被 Router 的异常连坐
            if (OnFed is not null)
            {
                try { OnFed.Invoke(sig); }
                catch (Exception e) { LastError = "fed:" + e.Message; }
            }

            if (!Ready) return;
            try
            {
                int before = sig.Floor;
                foreach (var req in Router!.Dispatch(sig))
                {
                    try { Say!.Invoke(req); }
                    catch (Exception e) { LastError = "say:" + e.Message; }
                }
                _ = before;
            }
            catch (Exception e) { LastError = "router:" + e.Message; }
        }

        /// <summary>取宿主玩家；不是我们的角色就返回 null，所有 patch 据此静默。</summary>
        internal static Player? Host(IRunState? runState)
        {
            if (runState is null) return null;
            Player? p = LocalContext.GetMe(runState);
            if (p is null) return null;
            if (IsOurHost is not null && !IsOurHost(p)) return null;
            return p;
        }

        internal static double Ratio(Creature? c)
        {
            if (c is null) return 1.0;
            decimal max = c.MaxHp;
            if (max <= 0m) return 1.0;
            double r = (double)(c.CurrentHp / max);
            if (r < 0) r = 0;
            if (r > 1) r = 1;
            return r;
        }

        internal static RoomKind KindOf(AbstractRoom? room)
        {
            if (room is null) return RoomKind.Other;
            switch (room.RoomType)
            {
                case RoomType.Monster: return RoomKind.Combat;
                case RoomType.Elite: return RoomKind.Elite;
                case RoomType.Boss: return RoomKind.Boss;
                case RoomType.Shop: return RoomKind.Shop;
                case RoomType.RestSite: return RoomKind.Rest;
                case RoomType.Event: return RoomKind.Event;
                case RoomType.Treasure: return RoomKind.Chest;
                default: return RoomKind.Other;
            }
        }

        internal static int Act(IRunState? runState)
        {
            if (runState is null) return 1;
            return runState.CurrentActIndex + 1;
        }
    }

    // ===== ① 进房间：商店/火堆/事件/宝箱的"预告" =====
    // Hook.BeforeRoomEntered(IRunState runState, AbstractRoom room)
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeRoomEntered))]
    public static class GuNarrRoomEnterPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, AbstractRoom room)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "BeforeRoomEntered",
                    Room = GuNarrBridge.KindOf(room),
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(p.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "room:" + e.Message; }
        }
    }

    // ===== ② 开战：普通/精英/BOSS 在这里一分为三 =====
    // Hook.BeforeCombatStart(IRunState runState, ICombatState? combatState)
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
    public static class GuNarrCombatStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null) return;
                RoomKind kind = GuNarrBridge.KindOf(runState.CurrentRoom);
                // 战斗房间的 RoomType 可能是 Monster/Elite/Boss；其他类型不开战，直接不发声
                if (kind != RoomKind.Combat && kind != RoomKind.Elite && kind != RoomKind.Boss) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "BeforeCombatStart",
                    Room = kind,
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(p.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "combat:" + e.Message; }
        }
    }

    // ===== ③ 死亡：玩家的死 / 三种敌人的死 =====
    // Hook.AfterDeath(IRunState runState, ICombatState? combatState, Creature creature, CardModel? source,
    //                 bool wasRemovalPrevented, float deathAnimLength)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterDeath))]
    public static class GuNarrDeathPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Creature creature)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null || creature is null) return;
                bool isMe = ReferenceEquals(creature, p.Creature);
                RoomKind kind = GuNarrBridge.KindOf(runState.CurrentRoom);
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterDeath",
                    Room = kind,
                    IsPlayer = isMe,
                    Alive = !isMe,
                    HpRatio = GuNarrBridge.Ratio(p.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                    Tag = creature.Name ?? "",
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "death:" + e.Message; }
        }
    }

    // ===== ④ 血量：挨打 / 濒死 / 满血 =====
    // Hook.AfterCurrentHpChanged(IRunState runState, ICombatState? combatState, Creature creature, decimal delta)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
    public static class GuNarrHpPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Creature creature, decimal delta)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null || creature is null) return;
                if (!ReferenceEquals(creature, p.Creature)) return;   // 只关心宿主自己
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterCurrentHpChanged",
                    Room = GuNarrBridge.KindOf(runState.CurrentRoom),
                    IsPlayer = true,
                    Alive = creature.IsAlive,
                    HpRatio = GuNarrBridge.Ratio(creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                    Value = delta < 0 ? (int)(-delta) : 0,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "hp:" + e.Message; }
        }
    }

    // ===== ⑤ 商店：买成了 =====
    // Hook.AfterItemPurchased(IRunState runState, Player player, MerchantEntry itemPurchased, int goldSpent)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterItemPurchased))]
    public static class GuNarrShopPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player, int goldSpent)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterItemPurchased",
                    Room = RoomKind.Shop,
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(player.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = player.Gold,
                    Cost = goldSpent,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "shop:" + e.Message; }
        }
    }

    // ===== ⑥ 火堆：回血 / 锻造（两张牌） =====
    // Hook.AfterRestSiteHeal(IRunState runState, Player player, bool isMimicked)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteHeal))]
    public static class GuNarrRestHealPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterRestSiteHeal",
                    Room = RoomKind.Rest,
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(player.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = player.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "heal:" + e.Message; }
        }
    }

    // Hook.AfterRestSiteSmith(IRunState runState, Player player)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteSmith))]
    public static class GuNarrRestSmithPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterRestSiteSmith",
                    Room = RoomKind.Rest,
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(player.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = player.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "smith:" + e.Message; }
        }
    }

    // ===== ⑦ 奖励：拿到遗物才算（拿金币/卡走别的键） =====
    // Hook.AfterRewardTaken(IRunState runState, Player player, Reward reward)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
    public static class GuNarrRewardPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player, Reward reward)
        {
            try
            {
                if (player is null || reward is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                string tag = reward is RelicReward ? "relic" : (reward is CardReward ? "card" : "other");
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterRewardTaken",
                    Room = GuNarrBridge.KindOf(runState.CurrentRoom),
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(player.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = player.Gold,
                    DeckSize = 0,
                    Tag = tag,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "reward:" + e.Message; }
        }
    }

    // ===== ⑧ 药水：喝下去 =====
    // Hook.AfterPotionUsed(IRunState runState, ICombatState? combatState, PotionModel potion, Creature? target)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
    public static class GuNarrPotionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterPotionUsed",
                    Room = GuNarrBridge.KindOf(runState.CurrentRoom),
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(p.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "potion:" + e.Message; }
        }
    }

    // ===== ⑨ 金币：多到没处花 =====
    // Hook.AfterGoldGained(IRunState runState, Player player)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterGoldGained))]
    public static class GuNarrGoldPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterGoldGained",
                    Room = GuNarrBridge.KindOf(runState.CurrentRoom),
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(player.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = player.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "gold:" + e.Message; }
        }
    }

    // ===== ⑩ 换幕：幕数当参数递给台词 =====
    // Hook.AfterActEntered(IRunState runState)
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterActEntered))]
    public static class GuNarrActPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState)
        {
            try
            {
                Player? p = GuNarrBridge.Host(runState);
                if (p is null) return;
                GuNarrBridge.Router!.Beat();
                GuNarrBridge.Feed(new HookSignal
                {
                    Point = "AfterActEntered",
                    Room = RoomKind.Other,
                    IsPlayer = true,
                    HpRatio = GuNarrBridge.Ratio(p.Creature),
                    Floor = runState.TotalFloor,
                    Act = GuNarrBridge.Act(runState),
                    Gold = p.Gold,
                });
            }
            catch (Exception e) { GuNarrBridge.LastError = "act:" + e.Message; }
        }
    }
}
