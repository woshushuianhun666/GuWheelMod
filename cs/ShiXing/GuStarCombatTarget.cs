#nullable enable
// 星阵结算的真适配器（2026-12-19 R450）
//
// 为什么要有这个文件：R439 的 GuStarFallbackTarget 是降级桩（SingleEnemy 恒 false、TargetBlock 恒 0、
// HasPrismRelic 恒 false），导致月蚀吃格挡、棱镜全体 +2 段 +8 挡、中子星单体单段判定全都不生效，
// 但卡面文案写着它们生效 —— 说得比做得多。本文件用真实战斗状态实现 IArrayTarget。
//
// 只读状态 + 记录待扣格挡（ArcanaResolver 的 LoseTargetBlock 是同步方法，扣格挡要 await，
// 所以先记账，由结算方在打完伤害前用 CreatureCmd.LoseBlock 统一扣）。
#nullable disable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>与真战斗状态绑定的星阵结算目标。</summary>
internal sealed class GuStarCombatTarget : IArrayTarget
{
    private readonly List<Creature> _opponents = new List<Creature>();
    private readonly Creature _target;

    /// <summary>月蚀要扣掉的目标格挡（结算方负责实际扣）。</summary>
    internal int PendingBlockLoss;

    internal GuStarCombatTarget(Creature me, Creature target)
    {
        _target = target;
        if (me == null) return;
        try
        {
            var state = me.CombatState;
            if (state == null) return;
            foreach (var c in state.GetOpponentsOf(me))
            {
                if (c != null && !c.IsDead) _opponents.Add(c);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[星阵] 取敌人列表失败：" + e.Message);
        }
    }

    internal IReadOnlyList<Creature> Opponents => _opponents;

    /// <summary>场上只剩一个敌人时，中子星/棱镜的单体加成生效。</summary>
    public bool SingleEnemy => _opponents.Count <= 1;

    /// <summary>月蚀用：目标当前格挡。</summary>
    public int TargetBlock => _target != null && !_target.IsDead ? (int)_target.Block : 0;

    public void LoseTargetBlock(int amount)
    {
        if (amount > 0) PendingBlockLoss += amount;
    }

    /// <summary>本体没有「星棱镜」遗物，恒 false（留给以后接遗物）。</summary>
    public bool HasPrismRelic => false;
}
