// 十大尊者「仙道杀招」统一意图模板 + 「召唤 XX」意图（2026-12-13 用户第34轮第4条需求）。
//
// 需求（用户原话）：
//   「尊者的招式对应意图 就设置为统一模板 仙道杀招·一  仙道杀招·2，
//     召唤其他尊者 招式就为 召唤 XX十大尊者的名字」
//
// 设计要点（照 GuMonsterEnhance.cs 的同门写法，只借思路）：
//   · 不继承 AbstractIntent 而是**继承各本体意图类**（SingleAttackIntent / MultiAttackIntent /
//     BuffIntent / DefendIntent / DebuffIntent / HealIntent / UnknownIntent）。
//     原因：NIntent.cs:135 只对 `intent is AttackIntent` 显示伤害数字，
//     若统一改成一个 BuffIntent 子类，攻击意图就**丢掉伤害数字**，属于严重退步。
//     继承后类型语义不变 → 伤害数字、灰/红图标分级、受击表现全部照旧，只改文案键。
//
//   ★★ 必须覆写 GetAnimation（本体硬约束，见 IntentAnimData.cs）：
//      AbstractIntent.GetAnimation 默认返回 IntentPrefix.ToLowerInvariant()，
//      而 IntentAnimData 用 `_data[animation]` **字典直查**，未注册的名字直接 KeyNotFoundException。
//      合法动画名只有 attack_1..attack_5 / buff / card_debuff / death_blow / debuff / defend /
//      escape / heal / hidden / sleep / status / stun / summon / unknown。
//      所以这里的 GetAnimation 一律**转回本体动画名**，绝不下发自定义前缀。
//
//   · 序号 idx = 该尊者的第几招（按 MoveState 声明顺序 1 起算）。
//     文案键 `GU_XIANDAO_<idx>.title` / `.description` 由 intents.json 提供。
//     1~10 用中文数字（一~十），11 起用阿拉伯数字 —— 完全按用户给的模板。
#nullable enable
using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>序号 → 显示用数字（1~10 中文数字，11 起阿拉伯数字）。</summary>
internal static class GuXianDaoNum
{
    private static readonly string[] _cn =
    {
        "", "一", "二", "三", "四", "五", "六", "七", "八", "九", "十"
    };

    internal static string Of(int n)
    {
        if (n >= 1 && n <= 10) return _cn[n];
        return n.ToString();
    }

    /// <summary>文案键前缀，例如 idx=3 → "GU_XIANDAO_3"。</summary>
    internal static string Key(int n) => "GU_XIANDAO_" + n;
}

/// <summary>
/// 「仙道杀招·N」单段攻击意图。
/// 继承 SingleAttackIntent ⇒ 伤害数字照常显示，图标按其总伤害自动分级，动画走 attack_1..5。
/// </summary>
public sealed class GuXianDaoSingleAttackIntent : SingleAttackIntent
{
    private readonly int _idx;

    public GuXianDaoSingleAttackIntent(int damage, int idx) : base(damage)
    {
        _idx = idx;
    }

    public GuXianDaoSingleAttackIntent(Func<decimal> damageCalc, int idx) : base(damageCalc)
    {
        _idx = idx;
    }

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_attack.tres";

    /// <summary>★必须覆写：转回本体动画名，按总伤害分级（与 AttackIntent 原分级一致）。</summary>
    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        int d = GetTotalDamage(targets, owner);
        if (d < 5) return "attack_1";
        if (d < 10) return "attack_2";
        if (d < 20) return "attack_3";
        if (d < 40) return "attack_4";
        return "attack_5";
    }

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」多段攻击意图（保留 段数×伤害 的显示）。</summary>
public sealed class GuXianDaoMultiAttackIntent : MultiAttackIntent
{
    private readonly int _idx;

    public GuXianDaoMultiAttackIntent(int damage, int repeat, int idx) : base(damage, repeat)
    {
        _idx = idx;
    }

    public GuXianDaoMultiAttackIntent(int damage, Func<int> repeatCalc, int idx) : base(damage, repeatCalc)
    {
        _idx = idx;
    }

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_attack.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        int d = GetTotalDamage(targets, owner);
        if (d < 5) return "attack_1";
        if (d < 10) return "attack_2";
        if (d < 20) return "attack_3";
        if (d < 40) return "attack_4";
        return "attack_5";
    }

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」增益意图。</summary>
public sealed class GuXianDaoBuffIntent : BuffIntent
{
    private readonly int _idx;

    public GuXianDaoBuffIntent(int idx) => _idx = idx;

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_buff.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "buff";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」防御意图。</summary>
public sealed class GuXianDaoDefendIntent : DefendIntent
{
    private readonly int _idx;

    public GuXianDaoDefendIntent(int idx) => _idx = idx;

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_defend.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "defend";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」减益意图（保留 strong 语义）。</summary>
public sealed class GuXianDaoDebuffIntent : DebuffIntent
{
    private readonly int _idx;

    public GuXianDaoDebuffIntent(int idx, bool strong = false) : base(strong) => _idx = idx;

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_debuff.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "debuff";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」治疗意图。</summary>
public sealed class GuXianDaoHealIntent : HealIntent
{
    private readonly int _idx;

    public GuXianDaoHealIntent(int idx) => _idx = idx;

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_heal.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "heal";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>「仙道杀招·N」未知意图。</summary>
public sealed class GuXianDaoUnknownIntent : UnknownIntent
{
    private readonly int _idx;

    public GuXianDaoUnknownIntent(int idx) => _idx = idx;

    protected override string IntentPrefix => GuXianDaoNum.Key(_idx);

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_unknown.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "unknown";

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        LocString loc = base.GetIntentDescription(targets, owner);
        loc.Add("Idx", GuXianDaoNum.Of(_idx));
        return loc;
    }
}

/// <summary>
/// 「召唤 XX」意图（召唤其他尊者助战时显示）。
/// 继承本体 SummonIntent ⇒ IntentType.Summon、召唤图标、summon 动画，只改文案键。
/// </summary>
public sealed class GuZunzheSummonIntent : SummonIntent
{
    private readonly string _zunKey;

    /// <param name="zunKey">尊者文案键后缀，例如 "YUAN_LIAN" → GU_ZUNZHE_SUMMON_YUAN_LIAN。</param>
    public GuZunzheSummonIntent(string zunKey)
    {
        _zunKey = zunKey;
    }

    protected override string IntentPrefix => "GU_ZUNZHE_SUMMON_" + _zunKey;

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_summon.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "summon";
}
