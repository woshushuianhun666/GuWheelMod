// 「仙道杀招 冲师逆徒」+「仙道杀招 八八八十八」+「仙道杀招 八八六十六」（2026-12-01 用户需求）。
//
// ══════════════════════════════════════════════════════════════════
//  用户原话（本轮，逐条对应）
// ══════════════════════════════════════════════════════════════════
//  0费「冲师逆徒」：将「仙道杀招 八八八十八」「仙道杀招 八八六十六」加入手牌。
//  0费「八八八十八」：**每场战斗只能打出一次**。使怪物意图替换为「仙道杀招 八八八十八」：
//      消耗自己八分之一的体力上限，给怪物施加体力上限八分之一的灾厄和消亡，并使玩家获得 8 点能量。
//  0费「八八六十六」：**每场战斗只能打出一次**。使怪物下回合意图替换为「仙道杀招 八八六十六」：
//      消耗自己六分之一的体力上限，给怪物施加体力上限八分之一的灾厄和消亡，并使玩家获得 6 点能量。
//    「并给所有怪物注册这两个意图和招式，只有当玩家打出『八八八十八 / 八八六十六』时怪物才会获得这两个意图」
//  用户追加澄清（本轮，覆盖"消耗自己"的字面歧义）：
//    「**是消耗怪物的体力上限**」——扣的是**怪物自己**的体力上限，不是玩家的。
//
// ══════════════════════════════════════════════════════════════════
//  ★★ 硬规则：仙道杀招一律无色牌（用户 2026-12-01 长期记忆）
// ══════════════════════════════════════════════════════════════════
//  三张卡的卡名全部带「仙道杀招 」前缀，并且**必须**在 GuColorlessInjectPatch.Postfix 里
//  追加进本体无色卡池。少注册一张都不行：CardModel.Pool（CardModel.cs:359-378）解析不到池会
//  `throw InvalidProgramException("Card ... is not in any card pool!")`，而卡面配色
//  FrameMaterial（:346）必读 Pool ⇒ 一进牌组界面就崩。
//
// ══════════════════════════════════════════════════════════════════
//  参考对象（只借思路，代码自研）
// ══════════════════════════════════════════════════════════════════
//  ① 星宿仙尊「牛来蛊」（reference\xingxiu\decompiled\XingsuMod\OxComeGu.cs:16-26）：
//     单体指定敌人 → 直接改它的状态（好感置 100）→ 下个己方回合开始归零（ForcedResetOwner/Round）。
//     借的是**"改敌人身上的状态并让它在下个回合生效"这个时序**，不是代码。
//  ② 星宿「人道好感度」（笔记-人道好感度与情绪.md）：AffectionPower 挂真实敌人、按回合推进。
//  ③ 我们自己的「八卦洛书奇门」满盘收益（GuQiMen.cs:292-304 + GuQiMenData.cs:230-235）：
//     **体力上限 ÷ 8 的消亡（DemisePower）与灾厄（DoomPower）**——本轮的灾厄消亡数值口径直接沿用，
//     连 Stack 算法（Math.Max(1, MaxHp/8)，小怪至少 1 层）都照抄，避免两处口径漂移。
//
// ══════════════════════════════════════════════════════════════════
//  ★ 本轮核实过的本体事实（重查代价高，直接引用）
// ══════════════════════════════════════════════════════════════════
//  1. **怪物招式抽取时机**：CombatManager.cs:763-767，**玩家回合开始时**
//     `foreach (Creature enemy in state.Enemies) enemy.PrepareForNextTurn(...)` → `Monster.RollMove`。
//     ⇒ 玩家在自己回合内改 NextMove，不会被覆盖；怪物本回合结束时执行的就是我们塞的招。
//  2. **替换招式的正确入口** = `MonsterModel.SetMoveImmediate(MoveState, forceTransition)`
//     （MonsterModel.cs:425-437）：同时写 `NextMove` + `MoveStateMachine.ForceCurrentState(state)`
//     + `NCreature.RefreshIntents()` 刷头顶 UI。本体眩晕（Creature.StunInternal:524-544）走的就是它。
//  3. **⚠ MoveState 必须带后续状态**：`MoveState.GetNextState`（MoveState.cs:67-70）返回
//     `FollowUpState?.Id ?? FollowUpStateId`，两者都空会 `throw "No valid followup state."`；
//     而 `MonsterMoveStateMachine.FindNextMoveState`（:67-71）会拿这个 id 去 `States[...]` 查表，
//     查不到抛 `"no valid state found"`。⇒ 注入的招必须把 FollowUp 指回**原状态机里真实存在的 id**，
//     拿不到时兜底取 States 里第一个 MoveState，绝不能留空。
//  4. **⚠ 自定义意图必须覆写 GetAnimation**：`AbstractIntent.GetAnimation`（AbstractIntent.cs:62-65）
//     默认返回 `IntentPrefix.ToLowerInvariant()`，而 `IntentAnimData.GetAnimationFrameCount` 用
//     `_data[animation]` 字典直查，未注册的动画名直接 KeyNotFoundException。
//     合法名只有 attack_1..attack_5 / buff / card_debuff / death_blow / debuff / defend / escape /
//     heal / hidden / sleep / status / stun / summon / unknown —— 这里复用 "buff"。
//  5. **能量要给"下回合"**：玩家能量在**玩家回合开始**重置（CombatManager.cs:914 `ResetEnergy()`），
//     敌回合发的能量会被立刻抹掉。本体自己的做法是 `EnergyNextTurnPower`
//     （EnergyNextTurnPower.cs:15-21：`AfterEnergyReset` 里 GainEnergy 然后 Remove 自己）
//     ⇒ 这里直接用它，才是真正的"下回合获得 8/6 点能量"。
//  6. **消耗体力上限**：`CreatureCmd.LoseMaxHp(ctx, creature, amount, cardSource)`（CreatureCmd.cs:939）。
//     传 `cardSource = null` 时它内部用 `Unblockable|Unpowered`（不带 Move 位），
//     与 GuQiMen 自伤同口径，不会被"受到的招式伤害加成"二次放大。对非玩家单位不写地图统计，可放心用在怪物。
//  7. **衍生卡必须照样入池**：见文件头的硬规则，`CombatState.CreateCard<T>(player)` 生成的实例
//     也要能被 `CardModel.Pool` 解析到，否则卡面一渲染就崩。
//
// ══════════════════════════════════════════════════════════════════
//  ⚠ 已知风险（如实告知，不是已完成）
// ══════════════════════════════════════════════════════════════════
//  · 用户明确要求"给**所有**怪物注册这两个意图和招式"。Boss 的阶段机（多状态 StateMachine）
//    被 ForceCurrentState 顶掉一次，原则上执行完会按 FollowUpStateId 回到原招，但**未实机验证**
//    万血 Boss 阶段切换是否会错位。
//  · 招式是挂在怪物身上的，玩家打出卡后立刻在头顶显示；实际结算发生在**怪物回合**。
//    "每场战斗只能打出一次"限定的是**卡**，不是招式。
//  · 全部为静态实现，未实机验证：意图显示、招式执行、能量到账、灾厄消亡是否按 1/8 生效。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

// ══════════════════════════════════════════════════════════════════
//  一、两个自定义意图（纯展示，不做结算 —— 与赛尔号/蛊化兽同一分工）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 「仙道杀招 八八八十八 / 八八六十六」意图：告诉玩家这只怪下回合会自己损耗体力上限、
/// 给自己挂灾厄与消亡，并送你能量。
/// 继承 <see cref="BuffIntent"/>（与已验证可跑的 GuAllAttributeIntent 同路线），只覆写
/// IntentPrefix（文案键）、SpritePath（图标）、GetAnimation（必须！见文件头第 4 条）、
/// GetIntentDescription（塞数值占位）。
/// </summary>
public sealed class GuXianDaoShaZhaoIntent : BuffIntent
{
    private readonly bool _big;

    /// <param name="big">true = 八八八十八（1/8 上限 · 8 能量）；false = 八八六十六（1/6 上限 · 6 能量）。</param>
    public GuXianDaoShaZhaoIntent(bool big) => _big = big;

    /// <summary>文案键前缀 → intents.json 的 GU_XIANDAO_888888.title / .description。</summary>
    protected override string IntentPrefix => _big ? "GU_XIANDAO_888888" : "GU_XIANDAO_886666";

    /// <summary>
    /// 图标用本体**已确认存在**的两张意图图（DebuffIntent / BuffIntent 用的就是这两条路径），
    /// 不自造素材。八八八十八用重debuff图、八八六十六用普通debuff图，便于一眼区分。
    /// </summary>
    protected override string? SpritePath => _big
        ? "atlases/intent_atlas.sprites/intent_debuff.tres"
        : "atlases/intent_atlas.sprites/intent_card_debuff.tres";

    /// <summary>
    /// ★必须覆写：基类默认拿 IntentPrefix 当动画名（AbstractIntent.cs:62-65），
    /// 本体动画字典没有 GU_XIANDAO_* 这个键，会直接抛 KeyNotFoundException。
    /// </summary>
    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "buff";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Div", _big ? GuXianDaoShaZhao.UpDivBig : GuXianDaoShaZhao.UpDivSmall);
        loc.Add("Energy", _big ? GuXianDaoShaZhao.EnergyBig : GuXianDaoShaZhao.EnergySmall);
        return loc;
    }
}

// ══════════════════════════════════════════════════════════════════
//  二、招式注入与结算
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 「仙道杀招 八八八十八 / 八八六十六」的招式注入与结算。
/// 全部是静态方法，不给任何怪物加插件式状态：招式只在玩家打出对应卡时临时注入，
/// 执行完自动按 FollowUpStateId 回到怪物原本的招式循环（本体眩晕同款做法）。
/// </summary>
internal static class GuXianDaoShaZhao
{
    // ==== 数值（改平衡只动这里，改完同步 intents.json 的占位说明）====

    /// <summary>八八八十八：消耗自身 1/8 体力上限。</summary>
    internal const int UpDivBig = 8;

    /// <summary>八八六十六：消耗自身 1/6 体力上限。</summary>
    internal const int UpDivSmall = 6;

    /// <summary>两招都施加「体力上限 ÷ 8」的灾厄与消亡（与 GuQiMenData.FullBoardMaxHpDivisor 同口径）。</summary>
    internal const int DoomDivisor = 8;

    /// <summary>八八八十八：玩家获得 8 点能量。</summary>
    internal const int EnergyBig = 8;

    /// <summary>八八六十六：玩家获得 6 点能量。</summary>
    internal const int EnergySmall = 6;

    /// <summary>招式的状态 id（同时用于日志与"二次施加"识别）。</summary>
    internal const string MoveIdBig = "GU_XIANDAO_888888_MOVE";
    internal const string MoveIdSmall = "GU_XIANDAO_886666_MOVE";

    /// <summary>
    /// 给**所有在场怪物**挂上这个招式，让它们下回合执行。
    /// 用户原话：「并给所有怪物注册这两个意图和招式，只有当玩家打出…时怪物才会获得这两个意图」。
    /// </summary>
    internal static void ArmAllEnemies(Player? player, bool big)
    {
        try
        {
            Creature? me = player?.Creature;
            if (me is null || me.IsDead) return;
            var state = me.CombatState;
            if (state is null) return;

            int armed = 0;
            foreach (Creature foe in AllFoes(state, me))
            {
                if (foe is null || foe.IsDead) continue;
                if (ArmOne(foe, player!, big)) armed++;
            }
            GD.Print("[仙道杀招] " + (big ? "八八八十八" : "八八六十六")
                     + " 已挂到 " + armed + " 个怪物身上");
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 挂招式失败: " + e.Message); }
    }

    /// <summary>取全部存活敌方（含后排）：优先 HittableEnemies，取不到再退到 Enemies。</summary>
    private static List<Creature> AllFoes(MegaCrit.Sts2.Core.Combat.ICombatState state, Creature me)
    {
        try
        {
            var list = state.HittableEnemies?.Where(c => c is not null && !c.IsDead).ToList();
            if (list is not null && list.Count > 0) return list;
        }
        catch { }
        try
        {
            var list = state.GetOpponentsOf(me)?.Where(c => c is not null && !c.IsDead).ToList();
            if (list is not null) return list;
        }
        catch { }
        return new List<Creature>();
    }

    /// <summary>
    /// 给单只怪物注入招式。
    /// ⚠ 三处门闸缺一不可：
    ///   ① 没有状态机（player 单位/宠物）直接跳过，硬 set 会抛；
    ///   ② FollowUp 必须指回 States 里真实存在的 id，否则下一轮 RollMove 抛 "no valid state found"；
    ///   ③ 已经挂过同一个招就不重复挂（同一回合连打两张会互相覆盖，只留最后一张的效果）。
    /// </summary>
    private static bool ArmOne(Creature foe, Player player, bool big)
    {
        MonsterModel? mon = foe.Monster;
        if (mon is null) return false;
        MonsterMoveStateMachine? machine = mon.MoveStateMachine;
        if (machine is null) return false;

        string wantId = big ? MoveIdBig : MoveIdSmall;

        // 同招已在头顶，不重复注入（避免把 FollowUp 指到自己形成自环）
        MoveState? current = mon.NextMove;
        if (current is not null && current.Id == wantId) return true;

        string? followId = ResolveFollowId(machine, current);
        if (followId is null)
        {
            GD.PrintErr("[仙道杀招] 怪物 " + foe.Name + " 的状态机里找不到可回退的招式，跳过");
            return false;
        }

        // ⚠ 闭包捕获 foe（Creature）而不是 mon（MonsterModel）：
        //   结算需要 Creature 才能走 CreatureCmd.LoseMaxHp / PowerCmd.Apply。
        var move = new MoveState(wantId, _ => ResolveAsync(foe, player, big), new GuXianDaoShaZhaoIntent(big))
        {
            FollowUpStateId = followId,
            // 保证这招一定执行一次再过渡（本体眩晕同款），否则会被 RollMove 提前换掉。
            MustPerformOnceBeforeTransitioning = true,
        };

        // forceTransition: true —— 当前招若正卡在 MustPerformOnceBeforeTransitioning 也照样顶掉。
        mon.SetMoveImmediate(move, forceTransition: true);
        return true;
    }

    /// <summary>
    /// 找"执行完这招之后回到哪个状态"。
    /// 优先回到被顶掉的当前招（怪物原本的循环节点）；若当前招不在 States 里（例如还是初始 UNSET_MOVE），
    /// 兜底取状态机里第一个 MoveState。两者都拿不到就返回 null，由调用方跳过。
    /// </summary>
    private static string? ResolveFollowId(MonsterMoveStateMachine machine, MoveState? current)
    {
        try
        {
            if (current is not null
                && !string.IsNullOrEmpty(current.Id)
                && machine.States.ContainsKey(current.Id)
                && current.Id != MoveIdBig && current.Id != MoveIdSmall)
            {
                return current.Id;
            }
            // 无排序依赖，取第一个 MoveState 即可：只要它是合法 id，RollMove 就不会抛。
            MoveState? first = machine.States.Values.OfType<MoveState>().FirstOrDefault();
            return first?.Id;
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙道杀招] 解析回退招式失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 怪物回合真正执行这招时的结算（时序：玩家回合打牌 → 玩家结束回合 → 敌方回合 → 本方法）。
    /// 顺序按用户描述：① 消耗怪物自己 1/8(或 1/6) 体力上限 → ② 给它 1/8 上限的消亡与灾厄
    /// → ③ 玩家下回合获得 8(或 6) 点能量。
    /// </summary>
    private static async Task ResolveAsync(Creature self, Player player, bool big)
    {
        try
        {
            if (self is null || !self.IsAlive) return;
            if (player is null) return;

            var ctx = new HookPlayerChoiceContext(player, LocalContext.NetId ?? 0UL, GameActionType.Combat);

            // ① 消耗**怪物自己**的体力上限（用户本轮澄清：不是玩家的）
            int div = big ? UpDivBig : UpDivSmall;
            int maxHp = self.MaxHp;
            int upCost = Math.Max(1, maxHp / div);
            await CreatureCmd.LoseMaxHp(ctx, self, upCost, null);

            // ② 施加「体力上限 ÷ 8」的消亡与灾厄（口径照 GuQiMen 满盘：至少 1 层，避免小怪白吃）
            if (self.IsAlive)
            {
                int doom = Math.Max(1, maxHp / DoomDivisor);
                await PowerCmd.Apply<DemisePower>(ctx, self, doom, player.Creature, null, true);
                await PowerCmd.Apply<DoomPower>(ctx, self, doom, player.Creature, null, true);
            }

            // ③ 玩家能量：★★ 第 201 轮移出本方法（用户：「八八八十八没有给能量在我的下回合」）。
            //    旧实现把它押在「怪物真的执行了这招」上 —— 只要某只怪没跑到这步
            //    （状态机没兜住 / 怪先死了 / 招式被顶掉），能量就整份丢掉，属于把奖励绑在最脆的一环。
            //    现在改由卡牌 OnPlay 直接预约（GuXianDaoEnergy.Arm），下回合开始由我方钩子兑现，
            //    招式本体只负责「怪自己掉上限 + 吃灾厄消亡」。
            int energy = big ? EnergyBig : EnergySmall;

            GD.Print("[仙道杀招] " + (big ? "八八八十八" : "八八六十六")
                     + " 结算：" + self.Name + " 体力上限 -" + upCost
                     + "，消亡/灾厄各 " + Math.Max(1, maxHp / DoomDivisor)
                     + "（能量 " + energy + " 点已在出牌时预约，见 [仙道杀招] 已预约）");
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 招式结算失败: " + e.Message); }
    }
}

// ══════════════════════════════════════════════════════════════════
//  二·五、「下回合 +N 能量」的预约与兑现（2026-12-17 第201轮新增）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 八八八十八 / 八八六十六 的能量结算。
/// <para/>
/// ── 用户报的现象 ──「我的仙道杀招 八八八十八 没有给能量在我的下回合」。
/// <para/>
/// ── 为什么不再用本体 <c>EnergyNextTurnPower</c> ──
/// 那个 Power 本身是对的（EnergyNextTurnPower.cs：<c>AfterEnergyReset</c> 里 GainEnergy 再自删，
/// 时序上 CombatManager.cs:920-929 确实在 ResetEnergy 之后立刻调 <c>Hook.AfterEnergyReset</c>），
/// 问题在**它被挂上来的前提**：旧代码只在怪物回合、怪物真执行了这招时才 Apply。
/// 只要那一环断掉（怪先死 / 招式被顶掉 / 状态机没兜住 / 招式结算中途抛异常），
/// 玩家就一分能量都拿不到 —— 奖励被绑在最脆的一环上，实机必然偶发"没给"。
/// <para/>
/// ── 现在的口径 ──
/// 出牌当刻就**预约**（<see cref="Arm"/>），下个玩家回合开始由我方钩子
/// <see cref="GuXianDaoEnergyPatch"/> 直接 <c>PlayerCmd.GainEnergy</c> 兑现并清账。
/// 这条链路不依赖任何怪物行为，且与 <c>GuEconomyRules.GainZhenYuan</c>（每回合+1 真元）同款写法，
/// 已被实机验证可行（GuEconomyPatch.cs:70-112）。
/// </summary>
internal static class GuXianDaoEnergy
{
    private static readonly Dictionary<ulong, int> Pending = new();

    /// <summary>预约"该玩家下回合开始 +amount 能量"。多次预约会累加。</summary>
    internal static void Arm(Player p, int amount)
    {
        if (p is null || amount <= 0) return;
        try
        {
            Pending.TryGetValue(p.NetId, out int old);
            Pending[p.NetId] = old + amount;
            GD.Print("[仙道杀招] 已预约：玩家 " + p.NetId + " 下回合 +" + amount
                     + " 能量（累计待发 " + Pending[p.NetId] + "）");
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 能量预约失败: " + e.Message); }
    }

    /// <summary>取走该玩家的待发能量（返回 0 表示没有）。</summary>
    internal static int Take(Player p)
    {
        if (p is null) return 0;
        try
        {
            if (!Pending.TryGetValue(p.NetId, out int n) || n <= 0) return 0;
            Pending.Remove(p.NetId);
            return n;
        }
        catch { return 0; }
    }

    /// <summary>新一场战斗清账（由 <see cref="GuXianDaoOnce"/> 同一处作用域变化时顺带调用）。</summary>
    internal static void Clear() => Pending.Clear();
}

/// <summary>
/// 玩家回合开始 → 兑现「仙道杀招」预约的能量。
/// ⚠ 必须是 <c>Hook.AfterPlayerTurnStart</c>：本体在这里之前已经 <c>ResetEnergy()</c>
/// （CombatManager.cs:920-929），此刻加的能量才留得住（与 GuEconomyPatch 的真元同款时机）。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
internal static class GuXianDaoEnergyPatch
{
    [HarmonyPostfix]
    private static void After(Player player)
    {
        try
        {
            if (player is null || !LocalContext.IsMe(player)) return;
            int n = GuXianDaoEnergy.Take(player);
            if (n <= 0) return;
            _ = PlayerCmd.GainEnergy(n, player);
            GD.Print("[仙道杀招] 下回合能量到账 +" + n + "（玩家 " + player.NetId + "）");
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 能量兑现失败: " + e.Message); }
    }
}

// ══════════════════════════════════════════════════════════════════
//  三、"每场战斗只能打出一次"的场次门闸
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 单场战斗内的"已发动"登记。
/// 不用 [SavedProperty]：这是**单场**语义，战斗结束就该清；存档属性是跨场的，用它反而要额外写清理逻辑。
/// 也不用纯静态布尔：静态值在换局/读档后不会自动清，会出现"新一局这张卡一上来就不可打"。
/// 这里用"当前 CombatState 引用"当作用域钥匙：只要换了一场（引用变了）就整表清空，
/// 零 hook、零存档污染、天然不会跨场残留。
/// </summary>
internal static class GuXianDaoOnce
{
    private static MegaCrit.Sts2.Core.Combat.ICombatState? _scope;
    private static readonly HashSet<string> Used = new();

    /// <summary>作用域变了就清空（线程不安全无所谓：这是主线程战斗逻辑）。</summary>
    private static void Sync(MegaCrit.Sts2.Core.Combat.ICombatState? scope)
    {
        if (ReferenceEquals(_scope, scope)) return;
        _scope = scope;
        Used.Clear();
        GuXianDaoEnergy.Clear();   // 换场把"待发能量"一起清掉，别把上一场的预约带到新战斗
    }

    /// <summary>本场是否已经用过这个键。</summary>
    internal static bool IsUsed(MegaCrit.Sts2.Core.Combat.ICombatState? scope, string key)
    {
        if (scope is null) return false;
        Sync(scope);
        return Used.Contains(key);
    }

    /// <summary>登记"本场用过了"，返回 false 表示本场已经用过（调用方应中止）。</summary>
    internal static bool Mark(MegaCrit.Sts2.Core.Combat.ICombatState? scope, string key)
    {
        if (scope is null) return true;   // 拿不到作用域就不拦，宁可打出也不要把牌变砖
        Sync(scope);
        return Used.Add(key);
    }
}

// ══════════════════════════════════════════════════════════════════
//  四、三张卡
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 「仙道杀招 冲师逆徒」（无色 · 0 费 · 法术）。
/// 将「仙道杀招 八八八十八」与「仙道杀招 八八六十六」各一张加入手牌。
/// 本卡不限制次数（用户只给后两张加了"每场一次"）。
/// 卡名 → 本地化键：Slugify(GuChongShiNiTu) = GU_CHONG_SHI_NI_TU。
/// </summary>
public sealed class GuChongShiNiTu : CardModel
{
    public GuChongShiNiTu() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    internal const string Key = "GU_CHONG_SHI_NI_TU";

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Player? p = Owner;
        if (p is null) return;
        var state = p.Creature?.CombatState;
        if (state is null) return;

        // 两张衍生卡各一张进手牌顶端。
        // ⚠ 必须用 AddGeneratedCardToCombat：普通 Add 不会登记到战斗历史，
        //   而且它会拦"已经在某个牌堆里的卡"（CardPileCmd.cs:291）。
        await GiveAsync(state, p, addBigFirst: true);
    }

    /// <summary>把两张杀招塞进手牌。抽成静态方法，方便日后别的卡复用（避免两份实现漂移）。</summary>
    internal static async Task GiveAsync(MegaCrit.Sts2.Core.Combat.ICombatState state, Player p, bool addBigFirst)
    {
        try
        {
            void Add(bool big)
            {
                try
                {
                    CardModel card = big ? state.CreateCard<GuBaBaBaShiBa>(p)
                                         : state.CreateCard<GuBaBaLiuShiLiu>(p);
                    // 位置用 Top：玩家打出本卡的瞬间就能看到新卡出现在手牌最左/最上，反馈最直接。
                    // 不等待（_ = ），两张卡几乎同时飞入，避免串行等待拖慢手感。
                    _ = CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, p, CardPilePosition.Top);
                }
                catch (Exception e) { GD.PrintErr("[仙道杀招] 生成杀招卡失败: " + e.Message); }
            }
            if (addBigFirst) { Add(true); Add(false); }
            else { Add(false); Add(true); }
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 加入手牌失败: " + e.Message); }
        await Task.CompletedTask;
    }
}

/// <summary>
/// 「仙道杀招 八八八十八」（无色 · 0 费 · 法术 · 每场战斗只能打出一次）。
/// 使所有怪物下回合意图替换为「仙道杀招 八八八十八」：怪物自己消耗 1/8 体力上限，
/// 获得 1/8 上限的消亡与灾厄，玩家下回合获得 8 点能量。
/// 卡名 → 本地化键：Slugify(GuBaBaBaShiBa) = GU_BA_BA_BA_SHI_BA。
/// </summary>
public sealed class GuBaBaBaShiBa : CardModel
{
    public GuBaBaBaShiBa() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    internal const string Key = "GU_BA_BA_BA_SHI_BA";

    /// <summary>
    /// 每场战斗只能打出一次。
    /// ⚠ 用 IsPlayable（CardModel.cs:904 protected virtual）而不是把卡变成 Unplayable 关键词：
    ///   关键词会写进卡面且需要清理，而 IsPlayable 是"当场算"的，换场自动恢复，零残留。
    /// </summary>
    protected override bool IsPlayable
    {
        get
        {
            try
            {
                var state = CombatState;
                if (state is null) return true;
                return !GuXianDaoOnce.IsUsed(state, Key);
            }
            catch { return true; }   // 任何异常都放行，宁可让玩家多打一次也不要卡成砖
        }
    }

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Player? p = Owner;
        var state = p?.Creature?.CombatState;
        if (p is null || state is null) return Task.CompletedTask;

        // 登记"本场已用"；登记失败说明已经用过（并发/重放），直接不发动。
        if (!GuXianDaoOnce.Mark(state, Key))
        {
            GD.Print("[仙道杀招] 八八八十八 本场已用过，本次不重复发动");
            return Task.CompletedTask;
        }

        GuXianDaoShaZhao.ArmAllEnemies(p, big: true);
        // ★第201轮：能量改为出牌当刻预约（下回合开始由 GuXianDaoEnergyPatch 兑现），
        //   不再押在"怪物真执行了这招"上 —— 见 GuXianDaoEnergy 类注释。
        GuXianDaoEnergy.Arm(p, GuXianDaoShaZhao.EnergyBig);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 「仙道杀招 八八六十六」（无色 · 0 费 · 法术 · 每场战斗只能打出一次）。
/// 同上，但消耗自身 1/6 体力上限、玩家下回合获得 6 点能量；灾厄消亡仍是 1/8。
/// 卡名 → 本地化键：Slugify(GuBaBaLiuShiLiu) = GU_BA_BA_LIU_SHI_LIU。
/// </summary>
public sealed class GuBaBaLiuShiLiu : CardModel
{
    public GuBaBaLiuShiLiu() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    internal const string Key = "GU_BA_BA_LIU_SHI_LIU";

    protected override bool IsPlayable
    {
        get
        {
            try
            {
                var state = CombatState;
                if (state is null) return true;
                return !GuXianDaoOnce.IsUsed(state, Key);
            }
            catch { return true; }
        }
    }

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Player? p = Owner;
        var state = p?.Creature?.CombatState;
        if (p is null || state is null) return Task.CompletedTask;

        if (!GuXianDaoOnce.Mark(state, Key))
        {
            GD.Print("[仙道杀招] 八八六十六 本场已用过，本次不重复发动");
            return Task.CompletedTask;
        }

        GuXianDaoShaZhao.ArmAllEnemies(p, big: false);
        GuXianDaoEnergy.Arm(p, GuXianDaoShaZhao.EnergySmall);   // 同八八八十八：出牌即预约
        return Task.CompletedTask;
    }
}