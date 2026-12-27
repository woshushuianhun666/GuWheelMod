// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度第 3 步 · 低风险批（R172，2026-12-15）
//
//  本文件收录 A21／A22／A23／A24 四项。挂载点全部用**线上 sts2.dll 反编译件**核过，
//  并把方案里原本打算「反射内部字段／猜方法名」的写法换成了本体已有的出口：
//
//  A23 永生诅咒  : 见文件末尾 A23 段。★方案原骨架（自建 CombatsSeen 计数器 ＋ 硬拦
//                  CardPileCmd.RemoveFromDeck）两条都已被实测否掉，改用本体官方钩子。
//
//  A21 蛊材高价  : MerchantRelicEntry.CalcCost Postfix（`MerchantRelicEntry.cs:41`）
//                  ＋ 写 MerchantEntry._cost（`MerchantEntry.cs:19`，protected int，实证存在）
//  A22 货架凋零  : MerchantInventory.GetDefaultRelicEntries Postfix（`MerchantInventory.cs:192` private static）
//                  做法是把某一格的 Model 置 null —— 这正是本体「买完后」的状态，
//                  NMerchantRelic.UpdateVisual 已有 Model==null ⇒ Visible=false 分支
//                  （`NMerchantRelic.cs:122-136`），所以不会留空壳、也不会越界。
//                  ⚠ 不用 Hook.ShouldRefillMerchantEntry：本体 `MerchantEntry.cs:108` 那条
//                    只在持有信使遗物时才补货，默认根本不补 ⇒ 拦它等于零效果（方案原设想有误）。
//  A24 药瓶封量  : Player.AddToMaxPotionCount Prefix（`Player.cs:577` public）
//                  ★比方案原设想干净：读档链路 SyncWithSerializedPlayer 走的是
//                    SetMaxPotionCountInternal（`Player.cs:428`，注释「ONLY save/load」），
//                    本体 A4 减槽走 SubtractFromMaxPotionCount（`AscensionManager.cs:84`）⇒
//                    两者都不经过本补丁 ⇒ 不需要「非读档期」判据。
//                    ★实测：`LoadingPlayer` 在本体与我方全库均**零命中**，那条纪律不是本体 API。
//
//  ⚠ 三个类都必须登记 ModEntry.cs 的 Group1，否则一行日志都不会有（第 40/51/53 轮三次踩坑）。
//  ⚠ 全部 try/catch，异常一律「放行原逻辑」，绝不因难度系统让游戏崩。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════════════════════════════════════════════════════════════════
//  A21 蛊材高价 —— 商店里的遗物涨价
//  源表：赛尔号 A21 = 商店遗物价格 +75（**源表原值，不得自行加钳位**）
//  本体：MerchantRelicEntry.CalcCost() :41
//          _cost = round(Model.MerchantCost * rng(0.85~1.15))
//        MerchantEntry.Cost getter :21-32 读 _cost，再过 Hook.ModifyMerchantPrice
//  做法：Postfix 在 CalcCost 算完后给 _cost 直接 +75。
//        ⚠ 只挂 MerchantRelicEntry（sealed）：
//          - 基类 MerchantEntry.CalcCost 是 abstract（:80）⇒ 挂不到，挂了也无效；
//          - 药水 MerchantPotionEntry:59 / 删卡 MerchantCardRemovalEntry:36 是兄弟实现，
//            源表只说遗物涨价 ⇒ 挂基类会误伤这两类价格。
//        ⚠ CalcCost 会被多次调用（SetModel :50、补货 RestockAfterPurchase :70→FillSlot:36），
//          每次都是「重新算完再 +75」⇒ 语义是"每个定价点都涨"，符合源表。
//  日志：[蛊界难度] A21 蛊材高价命中:
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(MerchantRelicEntry), nameof(MerchantRelicEntry.CalcCost))]
internal static class GuAscA21RelicPricePatch
{
    /// <summary>源表原值：固定加 75 金。</summary>
    private const int PriceAdd = 75;

    /// <summary>_cost 声明在基类 MerchantEntry 上（protected int），全库唯一一份。</summary>
    private static readonly System.Reflection.FieldInfo? CostField =
        AccessTools.Field(typeof(MerchantEntry), "_cost");

    private static void Postfix(MerchantRelicEntry __instance)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvRelicPriceHigh)) return;
            var field = CostField;
            if (field == null)
            {
                Log.Warn("[蛊界难度] A21 找不到 MerchantEntry._cost 字段，本档跳过", 2);
                return;
            }
            if (__instance.Model == null) return;   // 已售罄的空格不定价
            // ★R1086：分档口径 —— 第 14 阶「蛊材腾贵」管**我方蛊界遗物**（+30%，见 GuAscSeerPortPatch），
            //   本档只加征**本体遗物** +75；两类各归各档，不叠加同一条路径。
            if (GuDifficulty.IsOwnRelic(__instance.Model)) return;

            object? raw = field.GetValue(__instance);
            if (raw is not int oldCost) return;

            int newCost = oldCost + PriceAdd;
            field.SetValue(__instance, newCost);
            Log.Info($"[蛊界难度] A21 蛊材高价命中: {__instance.Model.Id} {oldCost}⇒{newCost}（等级 {GuDifficulty.Current()}）");
        }
        catch (Exception ex)
        {
            // 价格算不动就维持原价，绝不能让商店界面打不开
            Log.Warn("[蛊界难度] A21 异常，按原价放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A22 货架凋零 —— 商店遗物格子按概率空着
//  本体：MerchantInventory.GetDefaultRelicEntries(Player) :192 private static
//          array = { RollRarity, RollRarity, RelicRarity.Shop } ⇒ 常规商店固定 3 格遗物
//        MerchantEntry.IsStocked => Model != null（MerchantRelicEntry.cs:22）
//        NMerchantRelic.UpdateVisual :122-136：Model==null ⇒ Visible=false＋MouseFilter=Ignore
//        NMerchantInventory.PopulateInventory :375 按 RelicEntries.Count 循环取子节点
//  做法：**保留格子数量不变**，只按概率把某一格的 Model 置 null。
//        ★为什么不删列表元素：UI 是「按 Count 去 GetChild(k)」，删元素会让多出来的
//          子节点从未被 Initialize/FillSlot，留在场景默认状态 ⇒ 可能露空壳。
//          置 null 则走本体已验证的售罄分支，UI 自己会隐藏那一格。
//        ★保底 1 格有货：三格全空会让整块遗物区变空容器，观感像 bug。
//        掷骰用 GuDifficulty.DeterministicChance ⇒ 不消耗局内随机流、多人一致。
//  ⚠ 源表未给具体概率，此处取每格 35%（见交接单「待用户确认的假设」）。
//  日志：[蛊界难度] A22 货架凋零命中:
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(MerchantInventory), "GetDefaultRelicEntries")]
internal static class GuAscA22ShopWitherPatch
{
    /// <summary>每一格落空的比例（源表未给，取保守值，可后续调）。</summary>
    private const int WitherPercent = 35;

    /// <summary>盐值，避开本模组其它档位的盐。</summary>
    private const int Salt = 909122;

    /// <summary>MerchantRelicEntry.Model 是 { get; private set; }，只能反射写 backing field。</summary>
    private static readonly System.Reflection.FieldInfo? ModelField =
        AccessTools.Field(typeof(MerchantRelicEntry), "<Model>k__BackingField");

    private static void Postfix(Player player, ref List<MerchantRelicEntry> __result)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvShopWither)) return;
            if (!GuModSettings.AscExtraShelfWither) return;   // ★R1086 附加层总闸/单项关掉即不生效
            var list = __result;
            if (list == null || list.Count == 0) return;
            var field = ModelField;
            if (field == null)
            {
                Log.Warn("[蛊界难度] A22 找不到 MerchantRelicEntry.Model 后备字段，本档跳过", 2);
                return;
            }

            var runState = player.RunState;
            int emptied = 0;
            // 从最后一格开始凋零，保底留 1 格有货（至少第 0 格不动）。
            for (int i = list.Count - 1; i >= 1; i--)
            {
                var entry = list[i];
                if (entry?.Model == null) continue;
                if (!GuDifficulty.DeterministicChance(runState, Salt + i, WitherPercent)) continue;
                string goneId = entry.Model.Id.ToString();
                field.SetValue(entry, null);
                emptied++;
                Log.Info($"[蛊界难度] A22 货架凋零命中: 第 {i + 1} 格 {goneId} 无货（等级 {GuDifficulty.Current()}）");
            }
            if (emptied == 0)
            {
                Log.Info($"[蛊界难度] A22 货架凋零本商店未命中（{list.Count} 格全有货，掷骰 {WitherPercent}%）");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A22 异常，按满货架放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A24 药瓶封量 —— 药水上限不能再增加
//  本体：Player.AddToMaxPotionCount(int) :577 public —— 唯一「增大」入口
//          ⇒ SetMaxPotionCountInternal(_potionSlots.Count + 增量) :579
//        调用方只有 PlayerCmd.GainMaxPotionCount :220，再上层是
//          AlchemicalCoffer / PhialHolster / PotionBelt 三件遗物 和 Blitz 商店买瓶 :21
//        读档：SyncWithSerializedPlayer :428 直调 SetMaxPotionCountInternal（不经本补丁）
//        本体 A4：AscensionManager :84 调 SubtractFromMaxPotionCount（不经本补丁）
//  做法：Prefix 返回 false 整个跳过原方法 ⇒ 上限保持不动。
//        ★因为只拦「增大」这一个方法，所以：读档不受影响、本体 A4 减槽照常生效、
//          已经拥有的瓶子不会被吞。方案里那条「必须带非读档期条件」因此不需要
//          （实测 LoadingPlayer 在本体与我方代码里都不存在）。
//  ⚠ 后果如实说明：本档生效时，上述三件遗物与 Blitz 买瓶都拿不到瓶位 —— 这正是"封量"的定义。
//  日志：[蛊界难度] A24 药瓶封量命中:
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Player), nameof(Player.AddToMaxPotionCount))]
internal static class GuAscA24PotionSealPatch
{
    private static bool Prefix(Player __instance, int maxPotionCountIncrease)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvPotionSealed)) return true;
            if (!GuModSettings.AscExtraPotionSeal) return true;   // ★R1086 附加层开关
            Log.Info($"[蛊界难度] A24 药瓶封量命中: 拒绝 +{maxPotionCountIncrease} 瓶位，维持 {__instance.MaxPotionCount}（等级 {GuDifficulty.Current()}）");
            return false;   // 跳过原方法 ⇒ 上限不变
        }
        catch (Exception ex)
        {
            // 判定本身出错时宁可放行原逻辑，不能把玩家瓶位算坏
            Log.Warn("[蛊界难度] A24 异常，放行原逻辑: " + ex.Message, 2);
            return true;
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A23 永生诅咒 —— 开局一段时间内禁止「合法删卡」
//  源表：赛尔号 A23 = 前若干场战斗内不能删卡（"诅咒跟着你，删不掉"）。
//
//  ★★方案原骨架两条都被实测否掉，此处记录以免有人照原方案重做：
//    (1) 硬拦 CardPileCmd.RemoveFromDeck 不可行 —— 该方法的调用方正是**玩家主动合法删卡**：
//        CookRestSiteOption.cs:56（营地）／MerchantCardRemovalEntry.cs:78（商店）／
//        RemoveCardConsoleCmd.cs:66（控制台）。拦它会把玩家自己的删卡一起吞掉。
//    (2) 自建"打过 N 场"计数器也无路可存 —— ExtraRunFields 只有
//        StartedWithNeow／TestSubjectKills／FreedRepy／UsedDebugCommand 四个写死的字段，
//        ToSerializable(:44) 与 FromSerializable(:55) 都是硬编码四字段，没有给 mod 留扩展位。
//        （本体自己的同类需求是把 DynamicVar 挂在遗物/卡上，如 FishingRod.cs:26 CombatsSeen，
//         我方"难度档位"没有这样的载体。）
//
//  ⇒ 改用本体**官方钩子**，两处出口各堵一个，全部是 public static／public override，
//    不需要反射内部成员：
//      · 商店：Hook.ShouldAllowMerchantCardRemoval(IRunState, Player)（Hook.cs:2267）
//        本体消费点 MerchantInventory.cs:156 ——
//          if (CardRemovalEntry != null && !Hook.ShouldAllowMerchantCardRemoval(...)) CardRemovalEntry.SetUsed();
//        ⇒ 返回 false 时本体**自己**把删卡服务标成"已用"，UI 表现与本体逻辑一致，我方不碰节点。
//        （本体自带的 Hoarder.cs:27 就是这么禁的 ⇒ 这是官方设计好的禁删卡通道。）
//      · 营地：CookRestSiteOption.get_IsEnabled（CookRestSiteOption.cs:36，sealed ＋ 自己覆写）
//        ⇒ 挂派生类型的 getter，不动基类 RestSiteOption.IsEnabled（基类默认 true，
//          挂基类会连 Heal/Smith 等其它选项一起灰掉）。
//          ★RestSiteOption.Owner 是 **protected**（`RestSiteOption.cs:25`）⇒ 我方补丁类拿不到玩家，
//            所以局状态改从 RunManager.Instance?.DebugOnlyGetState() 取（与 GuDifficulty.cs:111 同一条路）。
//        附带好处：Description getter（:21-34）读的就是 IsEnabled，禁用时本体自动换用
//        OPTION_COOK.descriptionDisabled 本地化键 ⇒ 不会出现缺文案的空描述。
//
//  闸门解除用**本体已序列化**的现成字段 IRunState.TotalFloor（RunState.cs:161，
//  由 MapPointHistory 派生，随存档保存、多人一致），不自建计数器。
//  ⚠语义偏差如实记录：源表说的是"场**战斗**"，我方用的是**累计层数**（两者不同，
//    一层可能是战斗/事件/商店）。故文案与日志统一写「前 {NeedFloors} 层」，
//    具体值待用户确认；不谎称与源表口径相同。
//  ⚠不封控制台 RemoveCardConsoleCmd —— 那是调试工具，封它只会妨碍排查。
//  ⚠商店闸门在 Setup 时判定一次；若在同一间商店里跨过阈值，需离开再进才生效（可接受）。
//  日志：[蛊界难度] A23 永生诅咒命中: ／ A23 闸门已解除
// ═══════════════════════════════════════════════════════════════════════════
internal static class GuAscA23CurseGate
{
    /// <summary>闸门长度，单位是**累计层数**（不是战斗场次），见上方偏差说明。</summary>
    internal const int NeedFloors = 5;

    /// <summary>闸门是否仍在生效（true＝还不许删卡）。取不到局内状态时保守放行原逻辑。</summary>
    internal static bool IsSealed(IRunState? runState, out int floor)
    {
        floor = 0;
        try
        {
            if (runState == null) return false;              // 没有局 ⇒ 不介入
            floor = runState.TotalFloor;
            return floor < NeedFloors;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A23 闸门判定异常，按放行处理: " + ex.Message, 2);
            return false;
        }
    }
}

//  商店半边：把官方的"是否允许删卡"判成 false ⇒ 本体自己 SetUsed()
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowMerchantCardRemoval))]
internal static class GuAscA23NoMerchantRemovalPatch
{
    private static void Postfix(IRunState runState, ref bool __result)
    {
        try
        {
            if (!GuDifficulty.Has(runState, GuDifficulty.LvEternalCurse)) return;
            if (!GuModSettings.AscExtraEternalCurse) return;   // ★R1086 附加层开关
            if (!GuAscA23CurseGate.IsSealed(runState, out int floor))
            {
                if (__result) return;   // 闸门已解除且不限制 ⇒ 原样交还（可能已被其它模组禁掉）
                Log.Info($"[蛊界难度] A23 闸门已解除: 第 {floor} 层 ≥ {GuAscA23CurseGate.NeedFloors}，但本体判定仍为 false（另有来源限制）");
                return;
            }
            if (!__result) return;      // 本来就被禁（如 Hoarder）⇒ 不重复声明是我方生效
            __result = false;
            Log.Info($"[蛊界难度] A23 永生诅咒命中: 商店删卡服务关闭（第 {floor} 层 ＜ {GuAscA23CurseGate.NeedFloors} 层，等级 {GuDifficulty.Current()}）");
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A23 商店半边异常，放行原逻辑: " + ex.Message, 2);
        }
    }
}

//  营地半边：Cook（删 2 张卡＋上限 +5）选项置灰
[HarmonyPatch(typeof(CookRestSiteOption), "get_IsEnabled")]
internal static class GuAscA23NoCookRemovalPatch
{
    private static void Postfix(CookRestSiteOption __instance, ref bool __result)
    {
        try
        {
            if (!__result) return;   // 本来就不满足（可删卡不足 2 张）⇒ 无需介入
            IRunState? runState = RunManager.Instance?.DebugOnlyGetState();
            if (!GuDifficulty.Has(runState, GuDifficulty.LvEternalCurse)) return;
            if (!GuModSettings.AscExtraEternalCurse) return;   // ★R1086 附加层开关
            if (!GuAscA23CurseGate.IsSealed(runState, out int floor)) return;
            __result = false;
            Log.Info($"[蛊界难度] A23 永生诅咒命中: 营地删卡选项禁用（第 {floor} 层 ＜ {GuAscA23CurseGate.NeedFloors} 层，等级 {GuDifficulty.Current()}）");
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A23 营地半边异常，放行原逻辑: " + ex.Message, 2);
        }
    }
}
