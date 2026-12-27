// ★2026-12-17 第275轮：怪物动画保留（赛尔号 SeerMonsterAnimationPatch 的功能等价复刻）
//
// ── 学谁 ──
// seer.dll 的 `seer.Patches.SeerMonsterAnimationPatch`：`NCreature.SetAnimationTrigger` 的 Postfix。
//   开关**关闭**时不去播 Hit/Attack/Cast/Dead，而是把帧动画钉在 Idle 的第 0 帧（FreezeAtIdleFrame0）——
//   观感就是「怪物不动、只挨打不掉帧」。开关打开时按 trigger→动画名映射播一次性动画、播完回 Idle。
//
// ── 我们这儿的真实情况（必须说清）──
//   我们的怪（GuZunzheMonsterBase / Gu*Monster）**没有 SpriteFrames 帧动画**：立绘走 NCreatureVisuals
//   的静态贴图（Spine 之外的分支），所以 `FindAnimatedSprite2D` 找不到 AnimatedSprite2D 时本 patch 直接放行，
//   不会误伤。等以后哪只怪接了 SpriteFrames/SkinSwitcher 的 Frames 通路，这个开关立刻对它生效。
//   ⇒ 设置页/配置台的文案因此写成「帧动画保留」，不吹成「我们的怪现在会动」。
//
// ── 与赛尔的差异 ──
//   · 赛尔分「角色动画 / 怪物动画」两键（SeerRanteMonster 是它的特殊皮肤怪）；我们只保留**怪物**一键，
//     角色动画归 SkinSwitcher 那边管，避免两处抢同一套 SkinDef。
//   · 不加 `AnimationFinished` 一次性回调链（我们没有 Idle 可回），关闭时只做 Freeze。
#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>「蛊界怪物帧动画保留」。</summary>
public static class GuAnimKeepPatch
{
    private const string Tag = "[蛊界动画] ";

    internal static void PatchConcrete(Harmony harmony)
    {
        try
        {
            var m = AccessTools.Method(typeof(NCreature), "SetAnimationTrigger");
            if (m is null) { GD.PrintErr(Tag + "找不到 NCreature.SetAnimationTrigger，动画保留不生效"); return; }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuAnimKeepPatch), nameof(Postfix)));
            GD.Print(Tag + "已挂 NCreature.SetAnimationTrigger（怪物帧动画保留）");
        }
        catch (Exception e) { GD.PrintErr(Tag + "装配失败: " + e.Message); }
    }

    private static void Postfix(NCreature __instance, string trigger)
    {
        try
        {
            if (GuModSettings.GuMonsterAnimEnabled) return;           // 开 = 放行本体动画
            if (__instance is null) return;

            Creature? entity = __instance.Entity;
            MonsterModel? monster = entity?.Monster;
            if (monster is null || !IsOursMonster(monster.GetType().Name)) return;

            // 只保留「站桩/死亡」两类；其余一律钉回 Idle 第 0 帧
            if (string.Equals(trigger, "Idle", StringComparison.Ordinal)) return;

            NCreatureVisuals? visuals = __instance.Visuals;
            if (visuals is null) return;
            var anim = FindAnimatedSprite2D(visuals);
            if (anim is null || anim.SpriteFrames is null) return;    // 静态立绘：无事可做，直接放行

            if (trigger is "Dead" or "Die") return;                   // 死亡帧保留，不然尸体会站着
            FreezeAtIdleFrame0(anim);
        }
        catch (Exception e) { GD.PrintErr(Tag + "冻结失败（本次按本体）: " + e.Message); }
    }

    private static void FreezeAtIdleFrame0(AnimatedSprite2D anim)
    {
        if (anim.SpriteFrames is not null && anim.SpriteFrames.HasAnimation("Idle"))
        {
            anim.Frame = 0;
            anim.Play("Idle", 1f, false);
            anim.Stop();
        }
    }

    /// <summary>赛尔同款三层查找：Visuals 自身 → Visuals/Visuals → Visuals 的任意直接子节点。</summary>
    private static AnimatedSprite2D? FindAnimatedSprite2D(NCreatureVisuals visuals)
    {
        Node2D? node = (visuals as Node)?.GetNodeOrNull<Node2D>("Visuals");
        if (node is null) return null;
        if (node is AnimatedSprite2D direct) return direct;

        var inner = node.GetNodeOrNull<AnimatedSprite2D>("Visuals");
        if (inner is not null) return inner;

        foreach (Node child in node.GetChildren(false))
            if (child is AnimatedSprite2D found) return found;
        return null;
    }

    private static bool IsOursMonster(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.StartsWith("Gu", StringComparison.Ordinal)) return true;
        foreach (string t in new[] { "Zunzhe", "Wujimozun", "YouHun", "Gujie", "GuJie" })
            if (name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }
}