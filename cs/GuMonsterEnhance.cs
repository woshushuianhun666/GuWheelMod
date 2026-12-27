// 怪物「全属性强化」意图 + 示范妖兽 + 遭遇战（2026-11-28 用户需求）。
//
// 需求（用户原话）：学习参考赛尔号模组的「怪物全属性强化意图」，实装到我的模组里。
//
// 参考手法（只借思路，不复制代码/美术；源码见 reference\seer\decompiled\Seer\Intents\ 与 Monsters\）：
//   · 赛尔号意图 = 本体 BuffIntent 的子类，只覆写三件事：IntentPrefix（决定文案键与图标）、
//     GetAnimation（决定怪物播放哪个动画）、GetIntentDescription（往文案里塞层数）。
//     数值**硬编码在 Move 方法里**，意图只负责显示，不参与结算 —— 我们照这个分工做。
//   · 赛尔号 SeerSteelJawSharkMonster 的 ApplyAllAttributeBuffs 就是四连 PowerCmd.Apply，
//     我们抽成 GuAttributeBoost.ApplyAllAsync 复用（见 GuAttributePowers.cs）。
//   · 赛尔号靠 RitsuLib 的 [RegisterPower(Inherit=true)] 特性注册；**本模组没有 RitsuLib 依赖**，
//     走本体 ModelDb.AllAbstractModelSubtypes 程序集自动扫描（GuBuffRegistry.cs 已验证此路），
//     手动 Inject 会 DuplicateModelException，禁止照抄特性写法。
//
// ★★ 两个必须遵守的本体约束（否则运行时崩）：
//   1. **自定义意图必须覆写 GetAnimation**。AbstractIntent 基类默认返回 IntentPrefix.ToLowerInvariant()，
//      而 IntentAnimData.GetAnimationFrameCount 用 `_data[animation]` 字典**直查**，
//      未注册的动画名直接 KeyNotFoundException。合法动画名只有：attack_1..attack_5 / buff /
//      card_debuff / death_blow / debuff / defend / escape / heal / hidden / sleep / status /
//      stun / summon / unknown。我们复用 "buff"。
//   2. 怪物 visuals 必须复用本体场景（MonsterModel.cs:281-291 找不到自建 .tscn 会回退错误场景刷报错），
//      这里沿用 GuGurenPet 已验证的 osty 通道。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 「全属性强化」意图：告诉玩家这只怪接下来要给自己叠四项属性。
/// 纯展示，不做任何结算 —— 真正加属性的是怪物的 Move 方法（同赛尔号分工）。
/// </summary>
public sealed class GuAllAttributeIntent : BuffIntent
{
    private readonly decimal _amount;

    /// <param name="amount">本次强化的层数（四项属性各加这么多）。</param>
    public GuAllAttributeIntent(decimal amount = 2m)
    {
        _amount = amount;
    }

    /// <summary>文案键前缀 → intents.json 里的 GU_ALL_ATTRIBUTE.title / .description。</summary>
    protected override string IntentPrefix => "GU_ALL_ATTRIBUTE";

    /// <summary>图标沿用本体强化图标（不复制赛尔号美术，直接用官方素材）。</summary>
    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_buff.tres";

    /// <summary>
    /// ★必须覆写：基类默认拿 IntentPrefix 当动画名（AbstractIntent.cs:62-65），
    /// 本体动画字典没有这个键会直接抛 KeyNotFoundException。
    /// </summary>
    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "buff";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        // 先取基类结果（它已注入 IsMultiplayer），再补我们自己的层数占位
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Amount", _amount);
        return loc;
    }
}

/// <summary>
/// 妖兽「蛊化兽」（示范怪）：验证全属性强化意图 + 四连属性加成的最小可跑闭环。
/// 招式循环：强化（四项各 +2）→ 撕咬 → 强化 → 撕咬……
/// 外观复用本体 Osty visuals，避免自建场景缺失导致本体回退报错。
/// </summary>
public sealed class GuYaoShouMonster : MonsterModel
{
    /// <summary>每次强化给四项属性各加的层数（与意图显示的数值必须一致）。</summary>
    public const decimal EnhanceAmount = 2m;

    /// <summary>撕咬基础伤害。</summary>
    public const int BiteDamage = 9;

    public override int MinInitialHp => 44;

    public override int MaxInitialHp => 48;

    protected override string VisualsPath => SceneHelper.GetScenePath("creature_visuals/osty");

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var buff = new MoveState("YAOSHOU_BUFF_MOVE", BuffMove, new GuAllAttributeIntent(EnhanceAmount));
        var bite = new MoveState("YAOSHOU_BITE_MOVE", BiteMove, new SingleAttackIntent(BiteDamage));
        buff.FollowUpState = bite;
        bite.FollowUpState = buff;
        return new MonsterMoveStateMachine(new MonsterState[] { buff, bite }, buff);
    }

    /// <summary>强化回合：四项属性一次性叠满，动画走本体 buff 通道。</summary>
    private async Task BuffMove(IReadOnlyList<Creature> targets)
    {
        // ⚠ MonsterModel 取自身单位是 base.Creature，不是 Owner（Owner 只在 PowerModel/RelicModel 上）
        Creature self = base.Creature;
        if (!self.IsAlive) return;
        await CreatureCmd.TriggerAnim(self, "Cast", 0.5f);
        await GuAttributeBoost.ApplyAllAsync(self, EnhanceAmount, self, null);
        GD.Print($"[蛊界] 蛊化兽全属性强化 +{EnhanceAmount}（{string.Join("/", GuAttributeBoost.Names)}）");
    }

    /// <summary>撕咬回合：普通单体攻击，伤害会被自己叠出来的力量/增伤放大。</summary>
    private async Task BiteMove(IReadOnlyList<Creature> targets)
    {
        Creature? target = targets.FirstOrDefault(t => t.IsAlive);
        if (target is null) return;
        await DamageCmd.Attack(BiteDamage)
            .FromMonster(this)
            .WithAttackerAnim("Attack", 0.2f)
            .WithHitFx("vfx/vfx_attack_slash")
            .Execute(null);
    }

    public override CreatureAnimator GenerateAnimator(MegaSprite controller)
    {
        var idle = new AnimState("idle_loop", isLooping: true);
        var hurt = new AnimState("hurt");
        var die = new AnimState("die");
        var dead = new AnimState("dead_loop", isLooping: true);
        hurt.NextState = idle;
        die.NextState = dead;
        idle.AddBranch("Hit", hurt);
        var anim = new CreatureAnimator(idle, controller);
        anim.AddAnyState("Attack", new AnimState("attack"));
        anim.AddAnyState("Cast", new AnimState("buff"));
        anim.AddAnyState("Dead", die);
        anim.AddAnyState("Hit", hurt);
        return anim;
    }
}

/// <summary>
/// 蛊化兽遭遇战：让上面这只怪能真正进战斗（本体的战斗触发会遍历 AllEncounters，自动纳入）。
/// 刻意做成单怪弱遭遇，方便验证强化意图与四项属性是否按预期叠加。
/// </summary>
public sealed class GuYaoShouEncounter : EncounterModel
{
    public override RoomType RoomType => RoomType.Monster;

    public override IEnumerable<MonsterModel> AllPossibleMonsters
        => new MonsterModel[] { ModelDb.Monster<GuYaoShouMonster>() };

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        // 单怪遭遇不需要前后排：IsFront 是本体个别多怪物种（Toadpole/Nibbit）自己声明的属性，
        // MonsterModel 基类没有它，给自定义怪硬加会编译不过。
        MonsterModel beast = ModelDb.Monster<GuYaoShouMonster>().ToMutable();
        return new (MonsterModel, string?)[] { (beast, null) };
    }
}