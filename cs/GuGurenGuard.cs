// #nullable enable
// 「前有古人」召唤体的位置 / 缩放 / 意图 / 攻击敌人 / 替主人格挡与吸收伤害
// （2026-12-17 第201轮新增，第202轮补攻击 + 吸伤）
//
// ── 用户原话 ──
//   第201轮：「前有古人召唤出来的怪物都出屏幕外了，前有古人召唤出来的怪物也要执行怪物的意图啊，
//             也可以替玩家格挡伤害」
//   第202轮：「古人不能像奥提斯一样吸收伤害吗，还不会攻击敌人 —— 召唤出来的怪物执行自己的意图
//             攻击对方的怪物不可以吗，把对方怪物当作玩家」
//
// ── 为什么出屏幕外（本体实证，不是猜）──
//   本体两种宠物都**显式给自己定位**，谁都不靠默认布局：
//     · Osty   ：NCreature.ScaleAndPositionOsty（NCreature.cs:1217-1240）里
//                 `position = 主人节点.Position + GetOstyOffsetFromPlayer(...)`
//     · Wuppy  ：NCreature.PositionWuppy（:1242-1290）
//                 `position = 主人.Position + Right * (主人.Hitbox.Size.X + 50)`
//   我们的古人走的是 `PlayerCmd.AddPet` 的裸通道（GuGurenSummon.cs:61），
//   既不调上面任何一个，也没人给小节点设 Scale ⇒ 节点停在场景默认坐标、
//   立绘还是**被扮演怪物原本的 1.0 缩放**（Boss 立绘动辄一两千像素）
//   ⇒ 观感就是"巨大立绘压在屏幕左边界外"。修复 = 自己补这两步。
//
// ── 为什么是"我们驱动"而不是交给引擎 ──
//   怪物招式抽取只发生在**玩家回合开始、且只遍历 Enemies**
//   （CombatManager.cs:767-773 `foreach (Creature enemy in state.Enemies) enemy.PrepareForNextTurn(...)`），
//   宠物在 `PlayerCombatState.Pets` 里（PlayerCombatState.cs:30），**永远不会被 RollMove、也不会被 PerformMove**。
//   所以它的意图必须由我们自己挂（`MonsterModel.SetMoveImmediate`，MonsterModel.cs:425-437，
//   内部会 `NCreature.RefreshIntents()` 刷头顶 UI），执行也由我们自己做。
//
// ── 时序（为什么在 AfterPlayerTurnStart 发格挡）──
//   玩家格挡在**玩家回合开始**才清（CombatManager 里 AfterBlockCleared 在 SetupPlayerTurn 之前），
//   ⇒ 在 AfterPlayerTurnStart 里发的格挡会完整撑过整个敌方回合，正好用来替主人挡刀。
//   同时这里也是我们唯一稳定拿得到的玩家回合入口（GuEconomyPatch 同款写法）。
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 古人（助战宠物）的站位、缩放、意图与「替主人格挡」。
/// 全部 try/catch：任何一步失败都只是"外观/格挡没生效"，绝不影响召唤与战斗流程。
/// </summary>
internal static class GuGurenGuard
{
    /// <summary>意图/招式 id（只在本类内用，引擎不会去 States 里查它）。</summary>
    internal const string GuardMoveId = "GUREN_GUARD_MOVE";

    /// <summary>格挡口径：主人上限的 1/10，夹 [3, 30]。与「九十」一档的护盾量级接近，不改平衡。</summary>
    internal static int BlockAmount(Creature pet)
    {
        try
        {
            int hp = pet?.MaxHp ?? 0;
            return Math.Clamp(hp / 10, 3, 30);
        }
        catch { return 3; }
    }

    /// <summary>
    /// 攻击口径：同一把尺子（主人上限的 1/10），但上下限抬高到 [4, 32] ——
    /// 因为攻击要穿过敌方格挡，量级太小玩家会觉得"打了等于没打"。
    /// </summary>
    internal static int AttackAmount(Creature pet)
    {
        try
        {
            int hp = pet?.MaxHp ?? 0;
            return Math.Clamp(hp / 10, 4, 32);
        }
        catch { return 4; }
    }

    /// <summary>
    /// 古人这一回合的招式：头顶同时挂「攻击」+「格挡」两个意图。
    /// 两个意图都复用本体现成的 intent 与 loc 键（ATTACK / DEFEND / FORMAT_DAMAGE_SINGLE 都在
    /// 本体的 intents 表里）⇒ 不需要新增本地化、不用重打 317MB 的 pck。
    /// 真正出手在 <see cref="RunTurnStartAsync"/> 里做（引擎不会替宠物调 PerformMove）。
    /// </summary>
    /// <param name="attack">本回合的攻击力；≤0 时只挂防御意图（旧调用点行为不变）。</param>
    internal static MoveState MakeGuardMove(int attack = 0)
    {
        List<AbstractIntent> intents = new();
        if (attack > 0) intents.Add(new SingleAttackIntent(attack));
        intents.Add(new DefendIntent());

        var move = new MoveState(GuardMoveId, _ => Task.CompletedTask, intents.ToArray());
        move.FollowUpState = move;   // ⚠ 必须指回自己：MoveState.GetNextState 拿不到后续会抛
        return move;
    }

    /// <summary>随机挑一个活着的敌人当作攻击目标（"把对方怪物当作玩家"）。</summary>
    internal static Creature? PickEnemy(ICombatState? cs)
    {
        try
        {
            if (cs is null) return null;
            List<Creature> alive = new();
            foreach (Creature e in cs.Enemies)
            {
                try { if (e is { IsAlive: true }) alive.Add(e); } catch { }
            }
            if (alive.Count == 0) return null;
            return alive[Random.Shared.Next(alive.Count)];
        }
        catch { return null; }
    }

    /// <summary>场上还活着的古人（按 Pets 顺序，用于错位摆放）。</summary>
    internal static List<Creature> AliveGuren(Player owner)
    {
        var list = new List<Creature>();
        try
        {
            var pets = owner?.PlayerCombatState?.Pets;
            if (pets is null) return list;
            foreach (Creature c in pets)
            {
                try { if (c is { IsAlive: true } && c.Monster is GuGurenPet) list.Add(c); }
                catch { }
            }
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 取古人列表失败: " + e.Message); }
        return list;
    }

    /// <summary>
    /// 站到主人右侧并缩到屏幕内（照 Wuppy 的 offset 思路 + 按真立绘包围盒算缩放）。
    /// 幂等：每回合都可以重调，新召唤的会自然排到后面。
    /// </summary>
    internal static void PlaceAll(Player owner)
    {
        try
        {
            NCombatRoom? room = NCombatRoom.Instance;
            if (room is null || owner?.Creature is null) return;
            NCreature? ownerNode = room.GetCreatureNode(owner.Creature);
            if (ownerNode is null) return;

            List<Creature> pets = AliveGuren(owner);
            if (pets.Count == 0) return;

            // ★2026-12-19 R512（用户：「前有古人召唤出来的怪物会出屏幕外面」）：
            //   原来固定 95px 步长向右递推，第 6 只以后就压到敌方半场、数量再多直接出屏。
            //   改为：按视口把「玩家侧安全区」算出来，整排在区里均分，并按每人格位宽一起夹缩放。
            float margin = 24f;
            float leftLocal = float.NegativeInfinity, rightLocal = float.PositiveInfinity;
            try
            {
                Vector2 delta = ownerNode.GlobalPosition - ownerNode.Position;   // 父容器 局部→全局 的偏移
                Rect2 vp = ((Node)ownerNode).GetViewport().GetVisibleRect();
                if (vp.Size.X > 64f && vp.Size.Y > 64f)
                {
                    leftLocal = vp.Position.X - delta.X + margin;
                    rightLocal = vp.Position.X + vp.Size.X * 0.46f - delta.X;      // 只吃左半场，绝不越到敌人那边
                }
            }
            catch { leftLocal = float.NegativeInfinity; rightLocal = float.PositiveInfinity; }

            float span = (rightLocal > leftLocal) ? (rightLocal - leftLocal) : 0f;
            float slot = span > 0f ? Math.Clamp(span / Math.Max(1, pets.Count), 48f, 130f) : 95f;

            float baseX = ownerNode.Position.X + ownerNode.Hitbox.Size.X * 0.5f + 20f;
            float baseY = ownerNode.Position.Y;
            float startX = baseX;
            if (span > 0f)
            {
                float total = slot * pets.Count;
                float lo = leftLocal + slot * 0.5f;
                float hi = Math.Max(lo, rightLocal - total + slot * 0.5f);
                startX = Math.Clamp(baseX, lo, hi);
            }

            for (int i = 0; i < pets.Count; i++)
            {
                Creature pet = pets[i];
                NCreature? node = room.GetCreatureNode(pet);
                if (node is null) continue;

                // ① 先定位置（UpdateBounds 会用 base.GlobalPosition 反推 Hitbox，所以顺序不能反）
                node.Position = new Vector2(startX + i * slot, baseY - (i % 2) * 14f);

                // ② 再缩到格位内：宽 ≤ min(320, 格位×0.92)、高 ≤ 300，上限 1.0、下限 0.16
                float k = FitScale(node, slot);
                node.SetScaleAndHue(k, 0f);   // hue=0 表示不动颜色（NCreatureVisuals.cs:333-354）

                // ★2026-12-20 R579（用户复报「前有古人召唤出来的怪物会出屏幕外面」）：
                //   分排只保证「格位中心」在左半场，立绘本身比格位宽时左右仍会溢到屏幕外（尤其怪物立绘 320px）。
                //   这里在摆完之后按视口把整块身体夹回来——只平移，不缩不重叠。
                GuSplitPlacement.ClampIntoViewport(pet);

                GD.Print("[古人][护卫] 站位 " + (i + 1) + "/" + pets.Count
                         + " 坐标=" + node.Position + " 缩放=" + k.ToString("0.00")
                         + " 格位=" + slot.ToString("0")
                         + " 立绘=" + SafeBounds(node));
            }
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 站位失败: " + e.Message); }
    }

    /// <summary>按立绘包围盒与格位宽算缩放，拿不到包围盒就退回 0.5。</summary>
    private static float FitScale(NCreature node, float slot)
    {
        try
        {
            Vector2 b = node.Visuals.Bounds.Size;
            if (b.X < 8f || b.Y < 8f) return 0.5f;
            float maxW = Math.Min(320f, Math.Max(96f, slot * 0.92f));
            float k = MathF.Min(maxW / b.X, 300f / b.Y);
            return Math.Clamp(k, 0.16f, 1f);
        }
        catch { return 0.5f; }
    }

    private static string SafeBounds(NCreature node)
    {
        try { return node.Visuals.Bounds.Size.ToString(); }
        catch { return "?"; }
    }

    /// <summary>等两帧再摆（AddPet 当刻节点可能还没进场景树）。</summary>
    internal static async Task PlaceSoonAsync(Player owner)
    {
        try
        {
            await Cmd.CustomScaledWait(0.05f, 0.1f);
            PlaceAll(owner);
            await Cmd.CustomScaledWait(0.2f, 0.3f);
            PlaceAll(owner);   // 立绘包围盒要等视觉建完才准，二次校正
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 延迟站位失败: " + e.Message); }
    }

    /// <summary>
    /// 玩家回合开始：① 把古人血量上限同步成主人的（用户原口径"上限 = 当前游玩角色上限"）
    /// ② 重摆站位 ③ 挂「格挡」意图 ④ 真的发格挡 ⑤ 播意图执行动画（顺手把意图淡出）。
    /// </summary>
    internal static async Task RunTurnStartAsync(Player owner)
    {
        try
        {
            ICombatState? cs = owner?.Creature?.CombatState;
            if (cs is null || owner is null) return;
            List<Creature> pets = AliveGuren(owner);
            if (pets.Count == 0) return;

            PlaceAll(owner);

            int ownerMaxHp = owner.Creature.MaxHp;

            foreach (Creature pet in pets)
            {
                try
                {
                    // ① 上限跟随主人（读档/主人上限被改过时对齐）
                    if (ownerMaxHp > 0 && pet.MaxHp != ownerMaxHp)
                    {
                        await CreatureCmd.SetMaxHp(pet, ownerMaxHp);
                        GD.Print("[古人][护卫] " + pet.Name + " 上限同步 → " + ownerMaxHp);
                    }

                    // ② 意图：头顶同时挂「攻击 + 格挡」（attack 用本回合实际值，玩家抬头就能读）
                    int attack = AttackAmount(pet);
                    if (pet.Monster is MonsterModel mon && mon.MoveStateMachine is not null)
                    {
                        MoveState guard = MakeGuardMove(attack);
                        mon.SetMoveImmediate(guard, forceTransition: true);
                    }

                    // ③ 出手：随机挑一个活着的敌人打过去（"把对方怪物当作玩家"）
                    Creature? enemy = PickEnemy(cs);
                    if (enemy is not null && attack > 0)
                    {
                        await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), enemy, attack,
                            MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, pet);
                        GD.Print("[古人][护卫] " + pet.Name + " 攻击 " + enemy.Name + " " + attack
                                 + "（对方剩余 " + enemy.CurrentHp + "/" + enemy.MaxHp + "）");
                    }

                    // 打完可能整场结束了：结束就不再发格挡，避免在收尾流程里改血量
                    if (CombatManager.Instance is { IsEnding: true })
                    {
                        GD.Print("[古人][护卫] 战斗已结束，跳过格挡");
                        break;
                    }

                    // ④ 执行防御：主人获得格挡（发在玩家回合开始，整场敌方回合都有效）
                    int block = BlockAmount(pet);
                    await CreatureCmd.GainBlock(owner.Creature, block,
                        MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null, true);
                    GD.Print("[古人][护卫] " + pet.Name + " 替主人格挡 +" + block
                             + "（主人格挡 " + owner.Creature.Block + "）");

                    // ⑤ 播一下意图执行
                    NCreature? node = NCombatRoom.Instance?.GetCreatureNode(pet);
                    if (node is not null) _ = node.PerformIntent();
                }
                catch (Exception e) { GD.PrintErr("[古人][护卫] 单只处理失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 回合开始处理失败: " + e.Message); }
    }
}

/// <summary>
/// 玩家回合开始 → 驱动全部古人。只处理"本地玩家 + 场上有古人"，别的角色一行都不跑。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
internal static class GuGurenGuardTurnPatch
{
    [HarmonyPostfix]
    private static void After(Player player)
    {
        try
        {
            if (player is null || !LocalContext.IsMe(player)) return;
            if (GuGurenGuard.AliveGuren(player).Count == 0) return;
            _ = GuGurenGuard.RunTurnStartAsync(player);
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 回合开始钩子失败: " + e.Message); }
    }
}

/// <summary>
/// 「像奥提斯一样吸收伤害」——本体唯一的合法入口是
/// <c>Hook.ModifyUnblockedDamageTarget</c>（CreatureCmd.cs:526 调用）：
/// 它返回的 Creature 就是"穿透格挡后这一刀落在谁身上"，Osty 的 DieForYou 走的正是这里
/// （GetDamageResults 里 preBlockRedirect / unblockedRedirect 那一套）。
///
/// 我们的做法：**别人没改道时**（__result == 原始目标），如果挨打的是本地玩家、
/// 且这一刀是"攻击"（ValueProp.Move）、场上有一只血量扛得住的古人，
/// 就把目标换成那只古人 —— 玩家这一刀完全不掉血，古人按它的血量实打实地扛。
///
/// 为什么要求"血量扛得住"（pet.CurrentHp &gt; amount）：
/// 不设门槛的话一只 Boss 级重击就能把古人一击打死，玩家观感是"召出来就没了"；
/// 扛不住时让玩家自己吃，和奥提斯"不能替死"的口径一致，也避免凭空打消玩家危机。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnblockedDamageTarget))]
internal static class GuGurenAbsorbPatch
{
    [HarmonyPostfix]
    private static void After(ref Creature __result, Creature originalTarget, decimal amount,
                              MegaCrit.Sts2.Core.ValueProps.ValueProp props, Creature? dealer)
    {
        try
        {
            if (__result is null || originalTarget is null) return;
            if (!ReferenceEquals(__result, originalTarget)) return;   // 已被别人改道（Osty 之类），不抢

            Player? me = originalTarget.Player;
            if (me is null || !LocalContext.IsMe(me)) return;          // 只管本地玩家，宠物（Player=null）不会被二次改道
            if (amount <= 0m) return;
            if (!props.HasFlag(MegaCrit.Sts2.Core.ValueProps.ValueProp.Move)) return;   // 只挡攻击，不挡毒/掉血/反伤

            // 挑血量最厚、且这一刀打不死的那只
            Creature? best = null;
            foreach (Creature pet in GuGurenGuard.AliveGuren(me))
            {
                try
                {
                    if (!pet.IsAlive || pet.CurrentHp <= amount) continue;
                    if (best is null || pet.CurrentHp > best.CurrentHp) best = pet;
                }
                catch { }
            }
            if (best is null) return;

            __result = best;
            GD.Print("[古人][护卫] " + best.Name + " 替主人吸收 " + amount + " 点伤害（本体 "
                     + best.CurrentHp + "/" + best.MaxHp + "，来自 " + (dealer?.Name ?? "未知") + "）");
        }
        catch (Exception e) { GD.PrintErr("[古人][护卫] 吸伤判定失败: " + e.Message); }
    }
}