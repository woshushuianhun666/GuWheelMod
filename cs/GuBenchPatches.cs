// 备置系统的本体补丁（2026-11-28）。三处落点，缺一不可：
//
// ① CardPile.AddInternal        Prefix  夹取插入下标 → 新拿的牌不会插进备置段中间
// ② Player.PopulateCombatState  Transpiler 换掉 ToList → 备置牌不进战斗抽牌堆（唯一入口）
// ③ Hook.AfterRoomEntered       Postfix 修一次尾部顺序 + 老档补发遗物
//
// ⚠ 不用 PatchAll（见 ModEntry：任一失败会回滚全部补丁）。入口逐类打，本文件失败只丢备置功能。
// ⚠ Transpiler 必须做命中计数校验：本体一改 IL 就抛异常，让补丁**显式失败**而不是静默失效
//   （静默失效的后果是备置牌照样进战斗，玩家以为生效了，极难排查）。
#nullable enable
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>① 牌库插入位置夹取：维持「备置在尾部」不变量。</summary>
[HarmonyPatch(typeof(CardPile), "AddInternal")]
internal static class GuBenchInsertIndexPatch
{
    [HarmonyPrefix]
    private static void ClampIndex(CardPile __instance, CardModel card, ref int index)
    {
        try
        {
            if (__instance is null || card is null) return;
            if (__instance.Type != PileType.Deck) return;
            index = GuBench.ResolveInsertIndex(__instance, card, index);
        }
        catch (Exception e) { GD.PrintErr("[备置] 插入夹取失败（用原下标）: " + e.Message); }
    }
}

/// <summary>
/// ② 战斗初始化排除备置牌。
/// 本体 Player.PopulateCombatState 只有 8 行：Deck.Cards.ToList() → 逐张 CloneCard → DrawPile.AddInternal → 洗牌。
/// 这里只把那条 Enumerable.ToList&lt;CardModel&gt; 的 call 换成 GuBench.SelectCombatCards（同签名），
/// 洗牌与 clone 逻辑完全不动，对本体未来的改动最不敏感。
/// </summary>
[HarmonyPatch(typeof(Player), "PopulateCombatState")]
internal static class GuBenchCombatEntryPatch
{
    private static MethodInfo? ToListCard;
    private static MethodInfo? SelectCombat;

    private static MethodInfo ResolveToList()
    {
        if (ToListCard is not null) return ToListCard;
        // 运行时拼出 Enumerable.ToList<CardModel>：本体若新增重载导致不唯一，这里就抛 → 早期失败。
        var m = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(x => x.Name == "ToList" && x.IsGenericMethodDefinition && x.GetParameters().Length == 1)
            .MakeGenericMethod(typeof(CardModel));
        ToListCard = m;
        return m;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> ExcludeBenched(IEnumerable<CodeInstruction> instructions)
    {
        var toList = ResolveToList();
        SelectCombat ??= AccessTools.Method(typeof(GuBench), nameof(GuBench.SelectCombatCards));
        if (SelectCombat is null)
            throw new InvalidOperationException("[备置] 找不到 SelectCombatCards，战斗排除补丁未安装");

        var list = instructions.ToList();
        int hits = 0;
        foreach (var ci in list)
        {
            if (ci.opcode == System.Reflection.Emit.OpCodes.Call && Equals(ci.operand, toList))
            {
                ci.operand = SelectCombat;
                hits++;
            }
        }
        if (hits != 1)
            throw new InvalidOperationException($"[备置] PopulateCombatState 里应恰好有 1 处 ToList，实际 {hits} 处；补丁拒绝安装");
        return list;
    }
}

/// <summary>③ 进房间校正顺序 + 老档补发「养蛊囊」。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterRoomEntered))]
internal static class GuBenchRoomPatch
{
    [HarmonyPostfix]
    private static void AfterRoom(MegaCrit.Sts2.Core.Runs.IRunState runState)
    {
        try
        {
            if (runState is null) return;
            var p = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(runState);
            if (p is null) return;
            Ensure(p);
            GuBench.Normalize(p);
        }
        catch { }
    }

    /// <summary>老档补发：已在局中但没有养蛊囊的补上（新档走初始遗物补丁）。</summary>
    internal static void Ensure(Player? p)
    {
        try
        {
            if (p?.Relics is null) return;
            if (!GuWheelChars.IsWuji(p)) return;
            foreach (var r in p.Relics) if (r is GuBenchRelic) return;
            _ = RelicCmd.Obtain(ModelDb.Relic<GuBenchRelic>().ToMutable(), p);
        }
        catch (Exception e) { GD.PrintErr("[备置] 养蛊囊补发失败: " + e.Message); }
    }
}

/// <summary>④ 卡组界面挂载备置交互层（拖拽 + 备置条）。</summary>
[HarmonyPatch(typeof(NDeckViewScreen), "_Ready")]
internal static class GuBenchDeckScreenPatch
{
    [HarmonyPostfix]
    private static void Attach(NDeckViewScreen __instance)
    {
        try
        {
            if (__instance is null) return;
            const string name = "GuBenchLayer";
            if (__instance.GetNodeOrNull(name) is not null) return;
            var player = AccessTools.Field(typeof(NDeckViewScreen), "_player")?.GetValue(__instance) as Player;
            if (player is null) return;
            // ⚠ 这里用 Book 而不是 Enabled：**总开关关闭时也要挂**，
            // 否则界面上没有开关按钮，玩家关了就再也开不回来。
            // 关闭态由层内部只画一个开关按钮、不画备置条、不动网格。
            if (GuBench.Book(player) is null) return;   // 没遗物才完全不碰本体界面
            var layer = new GuBenchDeckLayer(__instance, player) { Name = name };
            __instance.AddChild(layer);
        }
        catch (Exception e) { GD.PrintErr("[备置] 卡组界面挂载失败: " + e.Message); }
    }
}