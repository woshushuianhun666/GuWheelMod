// 王者荣耀装备系统 · 状态（Power）移植版
//
// ── 为什么改写 ──
//   原版 hok_equip 走的是 STS2 0.107 的 `PowerModel(string id)` 构造 + 手写 id 字符串；
//   本机 0.115 的 PowerModel 没有那个构造，改为「类名即 id + 必须声明 Type / StackType」。
//   所以这里换成 0.115 写法，id 字符串只在 HokApi 的类型映射表里出现（兼容旧代码的字符串查表）。
#nullable enable
namespace GuZhenRenWujiGuzhenrenChar.Hok.Powers;

/// <summary>连环：本回合下一张攻击牌多打一段，每层消耗 1 层。</summary>
public sealed class HokChainPower : PowerModel
{
    public const string PowerId = "hok_chain";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>迟缓：每层使携带者造成的伤害 -1。</summary>
public sealed class HokSlowPower : PowerModel
{
    public const string PowerId = "hok_slow";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>破甲：每层使携带者格挡 -3（结算时扣除）。</summary>
public sealed class HokArmorBreakPower : PowerModel
{
    public const string PowerId = "hok_armor_break";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>流血：携带者回合开始受到层数点伤害（无视格挡）。</summary>
public sealed class HokBleedPower : PowerModel
{
    public const string PowerId = "hok_bleed";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>名刀·司命 / 贤者的庇护：一次性免死，触发后移除。</summary>
public sealed class HokDeathImmunePower : PowerModel
{
    public const string PowerId = "hok_death_immune";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public static class HokPowerIds
{
    public const string Chain = HokChainPower.PowerId;
    public const string Slow = HokSlowPower.PowerId;
    public const string ArmorBreak = HokArmorBreakPower.PowerId;
    public const string Bleed = HokBleedPower.PowerId;
    public const string DeathImmune = HokDeathImmunePower.PowerId;
}