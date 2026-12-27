#nullable enable
// R1051/R1065：全量遗物里「面板写了但没生效」的效果真实现。
//   #375/#376…/#397 塔罗 22 件：战斗中右键把对应塔罗牌加入手牌（每幕一次）
//   #336 佐洛：每幕可无视地图路线移动（自由移动，次数 1）
//   #728 白晶晶：登场时若有敌人为攻击意图，使其游移（重掷意图）1 次
//   #334 招财喵：非战斗时右键随机换掉一件普通/罕见/稀有遗物并按稀有度给金币
//   （#91 储金匣、#284 贪财牛的存款/翻倍逻辑直接写在生成类里，这里只提供置灰工具）
// 依据：本机赛尔模组反编译源码 seer.Relics.{SeerTarotRelicBase,SeerZuoLuo,SeerBaiJingJing}
// 与 RitsuLib 右键框架（STS2RitsuLib.Interactions.RightClick，接口自动分发，无需注册）。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace GuZhenRenWujiGuzhenrenChar
{
    /// <summary>塔罗右键 / 自由移动 / 游移 三条效果的共用实现。</summary>
    internal static class GuSeerRelicUx
    {
        // ── 塔罗：每幕一次 ─────────────────────────────────────────────
        // 记录「已用幕号」。原版用 [SavedProperty] 落存档，这里用运行期表：
        // 存档→读档会重置为可用（玩家可能多拿一次，不破坏局内平衡），已在交接单登记。
        private static readonly Dictionary<RelicModel, int> TarotUsedAct = new Dictionary<RelicModel, int>();

        private static int ActOf(RelicModel r) => r.Owner?.RunState?.CurrentActIndex ?? -1;

        internal static bool TarotUsedUp(RelicModel r)
        {
            if (r.Owner == null) return false;
            return TarotUsedAct.TryGetValue(r, out int used) && used == ActOf(r);
        }

        /// <summary>进入新的一幕后重新可用（只在本条已用、且幕号变了时清）。</summary>
        internal static void TarotActEntered(RelicModel r)
        {
            if (r.Owner == null) return;
            if (TarotUsedAct.TryGetValue(r, out int used) && used != ActOf(r))
            {
                TarotUsedAct.Remove(r);
                SafeSetStatus(r, RelicStatus.Normal);
            }
        }

        private static void SafeSetStatus(RelicModel r, RelicStatus s)
        {
            try { r.Status = s; } catch { /* 非可变实例（模板）忽略 */ }
        }

        /// <summary>把遗物置为「已用」灰态（模板实例或不可变时静默忽略）。</summary>
        internal static void SetStatusDisabled(RelicModel r) => SafeSetStatus(r, RelicStatus.Disabled);

        /// <summary>右键可用判定：本人遗物、本幕未用、战斗中、轮到自己、还活着。</summary>
        internal static bool TarotCanClick(RelicModel r, Player? p)
        {
            if (p == null || r.Owner == null || !ReferenceEquals(p, r.Owner)) return false;
            if (TarotUsedUp(r)) return false;
            CombatManager mgr = CombatManager.Instance;
            if (!mgr.IsInProgress || mgr.IsOverOrEnding) return false;
            Creature? c = r.Owner.Creature;
            if (c == null || !c.IsAlive) return false;
            ICombatState? cs = c.CombatState;
            if (cs == null) return false;
            // 1 == 玩家方（与原版一致的整型口径，避免枚举名差异）
            return (int)cs.CurrentSide == 1;
        }

        /// <summary>右键：生成一张对应塔罗牌放到手牌顶，并标记本幕已用。</summary>
        internal static async Task TarotClick<TCard>(RelicModel r, Player? p) where TCard : CardModel
        {
            if (!TarotCanClick(r, p)) return;
            Player owner = r.Owner!;
            if (owner.Creature?.CombatState is not CombatState cs) return;
            CardModel card = cs.CreateCard(ModelDb.Card<TCard>(), owner);
            TarotUsedAct[r] = ActOf(r);
            SafeSetStatus(r, RelicStatus.Disabled);
            try { r.Flash(); } catch { }
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, owner, CardPilePosition.Top);
        }

        // ── 游移：让有攻击意图的敌人重掷意图 ──────────────────────────
        internal static bool IsAttackIntent(Creature? enemy) => enemy?.Monster?.IntendsToAttack == true;

        /// <summary>对所有「有攻击意图」的敌人各游移 1 次，返回实际被改动的数量。</summary>
        internal static int DriftAttackingFoes(ICombatState? cs)
        {
            if (cs == null) return 0;
            int changed = 0;
            foreach (Creature e in cs.HittableEnemies.ToList())
            {
                if (!e.IsAlive || !IsAttackIntent(e)) continue;
                if (DriftOne(e)) changed++;
            }
            return changed;
        }

        /// <summary>把这只敌人的意图换成另一条可达招式（不换回自己）。</summary>
        internal static bool DriftOne(Creature enemy)
        {
            MonsterModel? m = enemy.Monster;
            if (m == null || m.IsPerformingMove) return false;
            ICombatState? cs = enemy.CombatState;
            if (cs == null || !cs.IsLiveCombat() || (int)cs.CurrentSide != 1) return false;
            MonsterMoveStateMachine? machine = m.MoveStateMachine;
            if (machine == null) return false;

            MoveState? cur = m.NextMove;
            string? curId = cur?.StateId;
            var cands = new List<MoveState>();
            foreach (MonsterState st in machine.States.Values)
            {
                if (st is not MoveState mv) continue;
                if (!ReferenceEquals(mv, cur) && (curId == null || mv.StateId != curId)) cands.Add(mv);
            }
            if (cands.Count == 0) return false;

            MoveState? picked = m.RunRng.MonsterAi.NextItem<MoveState>(cands);
            if (picked == null) return false;
            m.SetMoveImmediate(picked, true);
            return true;
        }

        // ── 招财：局外右键，随机换掉一件普通/罕见/稀有遗物 ──────────────
        // 依据 seer.Relics.SeerZhaoCaiMiao：候选 = 本人 Common/Uncommon/Rare 遗物（不含自己），
        // 随机取一件移除，按稀有度给 120/200/300 金币；战斗进行中不可用。
        internal static bool ZhaoCaiCanClick(RelicModel r, Player? p)
            => p != null && ReferenceEquals(p, r.Owner) && !CombatManager.Instance.IsInProgress;

        internal static async Task ZhaoCaiTrade(RelicModel self)
        {
            Player? owner = self.Owner;
            if (owner == null || CombatManager.Instance.IsInProgress) return;
            List<RelicModel> candidates = owner.Relics
                .Where(x => x != null && !ReferenceEquals(x, self)
                    && (x.Rarity == RelicRarity.Common
                        || x.Rarity == RelicRarity.Uncommon
                        || x.Rarity == RelicRarity.Rare))
                .ToList();
            if (candidates.Count == 0) return;
            RelicModel target = candidates[owner.RunState.Rng.Niche.NextInt(candidates.Count)];
            int gold = target.Rarity switch
            {
                RelicRarity.Common => 120,
                RelicRarity.Uncommon => 200,
                RelicRarity.Rare => 300,
                _ => 0,
            };
            try { self.Flash(); } catch { }
            await RelicCmd.Remove(target);
            if (gold > 0) await PlayerCmd.GainGold(gold, owner);
        }
    }
}
