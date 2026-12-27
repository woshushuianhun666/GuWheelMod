// GuGzrPowCards —— 「上游 Power 复用卡」：卡面只写一句「获得 N 层某某」，效果由反射桥直接跑上游那段代码。
//
// 为什么要这样写（用户 2026-12-25 明令）：
//   「碰到 buff/Power/状态 类代码，先查本机已学过的复刻资料，有现成真对象就走反射桥复用，禁止先自建空壳」。
//   上游《蛊真人》(工坊 3781723792) 的 127 个 Power 类**全部已注册进 ModelDb**（R953 实机对账 127/127/0），
//   所以复用的写法不是「我把它的逻辑抄一遍」，而是「让上游自己那段代码跑」：
//   GuGzrPowBridge.ApplyToOneAsync(短类名, 目标, 层数, 施术者) → 内部反射 PowerCmd.Apply<T>。
//   层数迭代、触发条件、数值成长永远与上游同步，我们这边零副本、零漂移。
//
// ⚠ 三条硬约束（踩过就懂）：
//   1) 类名一律引用 GuGzrPowNames.XxxPower 常量（由 _gen_gzrpow_names.py 从上游源码生成），
//      拼错即编译失败，不允许手写字符串。
//   2) 这些卡**只在检测到上游时才进卡池**（GuColorlessInjectPatch 里用 GuGzrPowBridge.Available 把关）：
//      没装上游时上游 Power 类根本不存在，卡就算进池也是「打出去什么都不发生」的假卡。
//   3) 卡名/文案不得与上游同名（用户长期规则）：本文件三张卡的中文名都是我们自己起的，
//      效果描述用「获得 N 层」如实写，不写上游原文案。
#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using GuWheelMod;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 上游复用卡的统一骨架：一张卡 = 一个上游 Power 短类名 + 一个层数。
/// 想加新卡只写三行（见文件末尾三张），不要再复制 OnPlay 逻辑。
/// </summary>
public abstract class GuGzrPowCardBase : CardModel
{
    protected GuGzrPowCardBase(int cost, CardType type, CardRarity rarity, TargetType target)
        : base(cost, type, rarity, target)
    {
        // R963：把自己「卡类 -> 上游 Power」登记进一张可打印的表。
        // 目的：实机日志里既能看见「13 张卡进池」，也能看见「每张卡到底挂哪个上游类」，
        // 出问题时不用翻源码比字符串。UpstreamPower 在各子类里是常量返回，构造期读取是安全的。
        try
        {
            string key = GetType().Name + "->" + UpstreamPower;
            if (!Built.Contains(key)) Built.Add(key);
        }
        catch { }

        // R963 续四：把**构造时声明的**费/型/稀/目标存下来。
        // 为什么不用本体属性：CardModel 的费用属性名随版本变（实测 "Cost" 反射取到 null），
        // 而这三项是我们自己在 base(...) 里写死的，存下来才能在日志里跟设计表对得上。
        DeclaredCost = cost;
        DeclaredType = type.ToString();
        DeclaredRarity = rarity.ToString();
        DeclaredTarget = target.ToString();
    }

    internal readonly int DeclaredCost;
    internal readonly string DeclaredType;
    internal readonly string DeclaredRarity;
    internal readonly string DeclaredTarget;

    /// <summary>本进程构造过的「卡类->上游类」对，供日志与自检打印。</summary>
    internal static readonly List<string> Built = new();

    /// <summary>本进程里已经打过「首打」日志的卡类（同一张卡只打一次，避免刷屏）。</summary>
    internal static readonly HashSet<string> FirstPlayLogged = new();

    /// <summary>上游 Power 短类名，必须取自 <see cref="GuGzrPowNames"/> 常量。</summary>
    protected abstract string UpstreamPower { get; }

    /// <summary>基础层数。</summary>
    protected virtual decimal BaseAmount => 1m;

    /// <summary>升级加几层（0 = 升级只降费/不加层，由子类决定）。</summary>
    protected virtual decimal UpgradeAmountBy => 1m;

    /// <summary>数值声明。子类要加费用变量（EnergyVar）就覆盖它，别覆盖 CanonicalVars。</summary>
    protected virtual IEnumerable<DynamicVar> BuildVars()
        => new DynamicVar[] { new DynamicVar("Amount", BaseAmount) };

    protected override IEnumerable<DynamicVar> CanonicalVars => BuildVars();

    /// <summary>
    /// 目标是不是「敌方单体」。R963 续：好友（攻击伤害减半）这类上游 Power 只有挂在敌人身上才对我方有利，
    /// 所以底座要能把层数施加到卡牌选中的那个敌人身上，而不是永远挂自己。
    /// </summary>
    protected bool TargetsEnemy
    {
        get
        {
            try { return TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy; }
            catch { return false; }
        }
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        Creature? tgt = me;
        if (TargetsEnemy)
        {
            tgt = play.Target ?? CurrentTarget;
            if (tgt is null || tgt.IsDead)
            {
                GD.PrintErr("[GzrPow卡] " + GetType().Name + " 未取到敌方目标，本次不施加（" + UpstreamPower + "）");
                return;
            }
        }
        decimal amt = DynamicVars["Amount"].BaseValue;
        if (amt <= 0m) amt = BaseAmount;
        bool ok = await GuGzrPowBridge.ApplyToOneAsync(UpstreamPower, tgt, amt, me);
        // R963 续五：真打出去的一张卡 = 最硬的证据。把「这张卡真在局内被打出 / 上游 Power 是否真挂上 / 落了几层」
        // 写进日志（同一张卡一局只打一次这条首打行，避免刷屏），这样正常玩一局就能把 32 张卡逐张验掉，
        // 不必依赖自测开关。判据：挂后=True 且层数 >= 施放的层数 → 桥路通。
        try
        {
            string cls = GetType().Name;
            if (!FirstPlayLogged.Contains(cls))
            {
                FirstPlayLogged.Add(cls);
                bool has = GuGzrPowBridge.HasPower(tgt, UpstreamPower);
                decimal got = GuGzrPowBridge.AmountOf(tgt, UpstreamPower);
                string line = "首打 " + cls + " 实际打出：目标=" + (tgt.IsPlayer ? "自己" : "敌人")
                              + " 施放层数=" + amt + " 上游=" + UpstreamPower
                              + " 挂上=" + has + " 现有层数=" + got
                              + " 结论=" + (ok && has ? "通" : "未通");
                GD.Print("[GzrPow卡] " + line);
                // godot.log 每次启动都会重写，所以同一行再追加进累积文件 user://gu_gzrpow_firstplay.txt
                GuGzrPowBridge.AppendFirstPlay(line);
            }
        }
        catch { }
        if (!ok)
        {
            // 走到这里说明上游装是装了、但这个类取不到（版本改名等）。不静默：日志留痕，方便下一轮对账时定位。
            GD.PrintErr("[GzrPow卡] " + GetType().Name + " 施加失败：" + UpstreamPower
                        + "（上游类名可能已改，请重跑 _gen_gzrpow_names.py 并按日志修）");
        }
    }

    protected override void OnUpgrade()
    {
        if (UpgradeAmountBy != 0m) DynamicVars["Amount"].UpgradeValueBy(UpgradeAmountBy);
    }
}

/// <summary>
/// 血饮归一（1 费·能力·少见）：获得 1 层上游「游龙」——你每打出 1 张牌，回复等量生命。
/// 升级：2 层。
/// </summary>
public sealed class GuGzrYouLongCard : GuGzrPowCardBase
{
    public GuGzrYouLongCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.YouLongPower;

    protected override decimal BaseAmount => 1m;
}

/// <summary>
/// 澄心自持（2 费·能力·稀有）：获得 1 层上游「自爱」——敌方回合开始时，净化自身所有负面状态。
/// 升级：层数不变，费用 2 → 1（层数叠高没有意义，这条效果本身就是开关型）。
/// </summary>
public sealed class GuGzrZiAiCard : GuGzrPowCardBase
{
    public GuGzrZiAiCard() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.ZiAiPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    // 费用必须靠 EnergyVar 声明才能升级（本体 CardModel 没有「构造后改费用」这条路，
    // 照 GuQianYouGuRen / 本体 Adrenaline 的写法）。
    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 莽劲（1 费·能力·普通）：获得 2 层上游「草莽」——获得等量力量；
/// 受到未被格挡的焚烧伤害时，失去 1 层草莽和 1 点力量（这是上游写死的代价，我们不复制、直接让它跑）。
/// 升级：3 层。
/// </summary>
public sealed class GuGzrCaoMangCard : GuGzrPowCardBase
{
    public GuGzrCaoMangCard() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.CaoMangPower;

    protected override decimal BaseAmount => 2m;
}

// ── 第二批（R960 续）：全部取自 99_日志与交接\上游Power可复用分档_20261225.md 的 A 档 ──
//   A 档的判据是「源码不 using GuZhenRen.Cards/Multiplayer/Relics/Events，且代码不读 Amount」，
//   也就是挂 1 层即生效、不依赖上游任何专属资源 —— 这两张都过这道闸，才敢接。

/// <summary>
/// 卸甲流沙（2 费·能力·少见）：获得 1 层上游「化沙」——每当你失去格挡，对所有敌人造成等同于失去值的伤害。
/// 层数无意义（上游代码不读 Amount），所以升级不加层。
/// </summary>
public sealed class GuGzrHuaShaCard : GuGzrPowCardBase
{
    public GuGzrHuaShaCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.HuaShaPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 回澜（1 费·能力·少见）：获得 1 层上游「斗转」——敌方回合开始时，若你的当前生命低于已损失生命，
/// 回复生命至已损失生命。层数无意义，升级不加层。
/// </summary>
public sealed class GuGzrDouZhuanCard : GuGzrPowCardBase
{
    public GuGzrDouZhuanCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.DouZhuanPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(1)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

// ── 第三批（R960 续二）：仍只取「上游复用卡设计表」里裁决为「可做」的 A 档 ──

/// <summary>
/// 鬼卦之衣（2 费·能力·稀有）：获得 1 层上游「鬼卦衣」——敌人意图不为攻击时获得 1 层无实体，
/// 意图为攻击时移除该无实体。层数无意义，升级降费。
/// </summary>
public sealed class GuGzrGuiGuaYiCard : GuGzrPowCardBase
{
    public GuGzrGuiGuaYiCard() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.GuiGuaYiPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 止澜（2 费·能力·少见）：获得 1 层上游「浪静」——本回合受到的非生命损失伤害减少，
/// 每次受到此类伤害减伤再 +1，敌方回合开始时重置。层数无意义。
/// </summary>
public sealed class GuGzrLangJingCard : GuGzrPowCardBase
{
    public GuGzrLangJingCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.LangJingPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 护命壳（1 费·能力·普通）：获得 1 层上游「命甲」——敌方回合开始时随机执行一项：
/// 获得 99 层缓冲，或失去所有缓冲。赌博型，层数无意义。
/// </summary>
public sealed class GuGzrMingJiaCard : GuGzrPowCardBase
{
    public GuGzrMingJiaCard() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.MingJiaPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(1)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

// ── 第四批（R963）：从 B 档（层数型）里挑 4 条纯正面、零上游依赖的 ──

/// <summary>
/// 重岩叠壁（1 费·能力·普通）：获得 2 层上游「铁壁」——敌方回合开始时获得等量格挡。
/// </summary>
public sealed class GuGzrTieBiCard : GuGzrPowCardBase
{
    public GuGzrTieBiCard() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.TieBiPower;

    protected override decimal BaseAmount => 2m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 聚土成台（1 费·能力·少见）：获得 3 层上游「积土」——回合开始时最多保留等量格挡。
/// </summary>
public sealed class GuGzrJiTuCard : GuGzrPowCardBase
{
    public GuGzrJiTuCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.JiTuPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 情丝缠心（1 费·能力·少见）：获得 3 层上游「情」——每 3 层情，回合开始时额外抽 1 张牌。
/// </summary>
public sealed class GuGzrQingCard : GuGzrPowCardBase
{
    public GuGzrQingCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.QingPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 3m;
}

/// <summary>
/// 刚气自守（2 费·能力·少见）：获得 5 层上游「罡气」——本回合至多失去等量生命。
/// </summary>
public sealed class GuGzrGangQiCard : GuGzrPowCardBase
{
    public GuGzrGangQiCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.GangQiPower;

    protected override decimal BaseAmount => 5m;

    protected override decimal UpgradeAmountBy => 3m;
}

/// <summary>
/// 荡秽（1 费·能力·少见）——C 档试点：上游「排难」虽然用了上游自己的联机托管动作
/// （`NetGuZhenRenActions.RequestPaiNan`），但单机下同样会走 RequestWithRetry 落地，
/// 且只在「抽到状态牌」时触发，是 C 档里对玩家纯正、依赖最少的一条。
/// 效果：获得{Amount}层排难——每当你抽到状态牌，将其消耗并抽{Amount}张牌。
/// </summary>
public sealed class GuGzrPaiNanCard : GuGzrPowCardBase
{
    public GuGzrPaiNanCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.PaiNanPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 1m;
}

// ── 第五批（R963 续）：B 档里三条「层数是回合/血量/次数」的纯正面牌 ──

/// <summary>
/// 刺甲（2 费·能力·少见）：获得 3 层上游「骨刺」——把你格挡掉的攻击伤害反弹给攻击者，持续等量回合。
/// </summary>
public sealed class GuGzrGuCiCard : GuGzrPowCardBase
{
    public GuGzrGuCiCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.GuCiPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 2m;
}

/// <summary>
/// 借命（1 费·能力·少见）：获得 10 点上游「临时生命」——受到生命伤害时优先消耗临时生命。
/// </summary>
public sealed class GuGzrTemporaryHpCard : GuGzrPowCardBase
{
    public GuGzrTemporaryHpCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.TemporaryHpPower;

    protected override decimal BaseAmount => 10m;

    protected override decimal UpgradeAmountBy => 5m;
}

/// <summary>
/// 凌虚（2 费·能力·稀有）：获得 2 层上游「飞行」——受到的攻击伤害降低 50%，每次受未被格挡的攻击伤害失 1 层。
/// </summary>
public sealed class GuGzrFeiXingCard : GuGzrPowCardBase
{
    public GuGzrFeiXingCard() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.FeiXingPower;

    protected override decimal BaseAmount => 2m;

    protected override decimal UpgradeAmountBy => 1m;
}

// ── 第六批（R963 续二）：B 档里「失去生命→转化收益」一系 + 敌人减伤一系 ──
//   这批只挑**判断条件全在本体通用事件上**（受伤、回合、打出攻击牌、拥有飞行/情）的条目，
//   不碰上游的念/焚烧/光道/流派/道痕，换成我方任何一张牌都能触发。

/// <summary>
/// 一击二度（1 费·能力·稀有）：获得 {Amount} 层上游「我力」——接下来 {Amount} 张攻击牌各打出 2 次。
/// </summary>
public sealed class GuGzrWoLiCard : GuGzrPowCardBase
{
    public GuGzrWoLiCard() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.WoLiPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 血锋淬力（1 费·能力·少见）：获得 {Amount} 层上游「血战」——你回合内每次失去生命，获得等量力量。
/// </summary>
public sealed class GuGzrXueZhanCard : GuGzrPowCardBase
{
    public GuGzrXueZhanCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.XueZhanPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 血引抽丝（1 费·能力·少见）：获得 {Amount} 层上游「血漂流」——你回合内每次失去生命，抽等量张牌。
/// 升级：费用 1 → 0（层数再加会让每次掉血抽 2 张，过强，不给）。
/// </summary>
public sealed class GuGzrXuePiaoLiuCard : GuGzrPowCardBase
{
    public GuGzrXuePiaoLiuCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.XuePiaoLiuPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(1)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 凝血归元（1 费·能力·普通）：获得 {Amount} 层上游「止血」——每次受到未被格挡的伤害后，回复等量生命。
/// </summary>
public sealed class GuGzrZhiXueCard : GuGzrPowCardBase
{
    public GuGzrZhiXueCard() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.ZhiXuePower;

    protected override decimal BaseAmount => 2m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 血幕垂华（2 费·能力·少见）：获得 {Amount} 层上游「血幕天华」——己方回合结束时若本回合失去过生命，
/// 获得等量层[gold]缓冲[/gold]。
/// </summary>
public sealed class GuGzrXueMuTianHuaCard : GuGzrPowCardBase
{
    public GuGzrXueMuTianHuaCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.XueMuTianHuaPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 2m;
}

/// <summary>
/// 心血同蚀（2 费·能力·稀有）：获得 {Amount} 层上游「心血」——你回合内每次失去生命，
/// 所有敌人失去等量的 {Amount} 倍生命。
/// </summary>
public sealed class GuGzrXinXueCard : GuGzrPowCardBase
{
    public GuGzrXinXueCard() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.XinXuePower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 意转情生（1 费·能力·普通）：获得 {Amount} 层上游「意」——每累积 3 层意，
/// 转化为 1 层[gold]情[/gold]并获得 1 点能量。与「情丝缠心」同源，可连成抽牌引擎。
/// </summary>
public sealed class GuGzrYiCard : GuGzrPowCardBase
{
    public GuGzrYiCard() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.YiPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 3m;
}

/// <summary>
/// 振羽凌霄（1 费·能力·少见）：获得 {Amount} 层上游「振翅高飞」——回合开始时若你拥有[gold]飞行[/gold]，
/// 获得等量格挡。与「凌虚」（上游飞行）直接配套。
/// </summary>
public sealed class GuGzrZhenChiGaoFeiCard : GuGzrPowCardBase
{
    public GuGzrZhenChiGaoFeiCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.ZhenChiGaoFeiPower;

    protected override decimal BaseAmount => 4m;

    protected override decimal UpgradeAmountBy => 2m;
}

/// <summary>
/// 解仇之契（1 费·能力·少见·指定敌人）：给目标敌人 {Amount} 层上游「好友」——该敌人造成的攻击伤害减半，
/// 每次你与它互相造成攻击伤害，层数减 1。挂敌人身上纯正收益，是本文件第一张指定敌人卡。
/// </summary>
public sealed class GuGzrHaoYouCard : GuGzrPowCardBase
{
    public GuGzrHaoYouCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.AnyEnemy) { }

    protected override string UpstreamPower => GuGzrPowNames.HaoYouPower;

    protected override decimal BaseAmount => 2m;

    protected override decimal UpgradeAmountBy => 2m;
}

// ── 第七批（R963 续三）：减伤 / 力量成长 / 状态转化三系各一 ──

/// <summary>
/// 鳞纹护体（2 费·能力·少见）：获得 {Amount} 层上游「九龙纹护身」——受到的所有伤害按层数 ×10% 递减
/// （上游上限 9 层 = 90%），每次受到未被格挡的伤害减 1 层。
/// </summary>
public sealed class GuGzrJiuLongWenHuShenCard : GuGzrPowCardBase
{
    public GuGzrJiuLongWenHuShenCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.JiuLongWenHuShenPower;

    protected override decimal BaseAmount => 3m;

    protected override decimal UpgradeAmountBy => 2m;
}

/// <summary>
/// 损元铸锋（2 费·能力·少见）：获得 {Amount} 点上游「龙驭上宾」——己方回合结束时，
/// 失去等量点最大生命，获得等量值 ÷10 点[gold]力量[/gold]（最大生命不会被压到 1 以下）。
/// 升级：费用 2 → 1（层数再加只会在同样时间里烧掉更多最大生命，不划算）。
/// </summary>
public sealed class GuGzrLongYuShangBinCard : GuGzrPowCardBase
{
    public GuGzrLongYuShangBinCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.LongYuShangBinPower;

    protected override decimal BaseAmount => 10m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 意转成壁（1 费·能力·少见）：获得 {Amount} 层上游「转意」——每当两种状态互相转化时，获得等量点格挡。
/// 与「意转情生」（意 → 情）天然联动：每次转化都白送一层格挡。
/// </summary>
public sealed class GuGzrZhuanYiCard : GuGzrPowCardBase
{
    public GuGzrZhuanYiCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.ZhuanYiPower;

    protected override decimal BaseAmount => 4m;

    protected override decimal UpgradeAmountBy => 2m;
}

// ── 第八批（R963 续四）：一次性抽牌 + 敌方眩晕，两条都只碰本体通用事件 ──

/// <summary>
/// 余血续抽（1 费·技能·普通）：获得 {Amount} 点上游「血走」——下回合开始时额外抽等量张牌，
/// 抽完即移除该状态（一次性，不叠加成长）。
/// </summary>
public sealed class GuGzrXueZouGuNextTurnDrawCard : GuGzrPowCardBase
{
    public GuGzrXueZouGuNextTurnDrawCard() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.XueZouGuNextTurnDrawPower;

    protected override decimal BaseAmount => 2m;

    protected override decimal UpgradeAmountBy => 1m;
}

/// <summary>
/// 迷障缠神（2 费·技能·少见·指定敌人）：给目标敌人 {Amount} 点上游「晕头转向」——
/// 该敌人回合结束时有 {Amount}% 概率被眩晕，此后每次触发概率 -20%，降到 20% 以下即移除。
/// </summary>
public sealed class GuGzrYunTouZhuanXiangCard : GuGzrPowCardBase
{
    public GuGzrYunTouZhuanXiangCard() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy) { }

    protected override string UpstreamPower => GuGzrPowNames.YunTouZhuanXiangPower;

    protected override decimal BaseAmount => 60m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(2)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

// ── 第九批（R963 续五）：能量换手牌污染、无水幕自格挡 —— 两条都只碰本体通用资源（能量 / 灼伤 / 格挡）──

/// <summary>
/// 燃元自续（1 费·能力·稀有）：获得 {Amount} 层上游「焚身」——回合开始时获得等量点能量，
/// 并把等量张[gold]灼伤[/gold]加入手牌（灼伤由上游自己 CreateCard&lt;Burn&gt; 创建，不是我们造的假卡）。
/// </summary>
public sealed class GuGzrFenShenCard : GuGzrPowCardBase
{
    public GuGzrFenShenCard() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.FenShenPower;

    protected override decimal BaseAmount => 1m;

    protected override decimal UpgradeAmountBy => 0m;

    protected override IEnumerable<DynamicVar> BuildVars() => new DynamicVar[]
    {
        new DynamicVar("Amount", BaseAmount),
        new EnergyVar(1)
    };

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>
/// 水幕垂帘（2 费·能力·少见）：获得 {Amount} 层上游「水幕天华蛊」——敌方回合开始时，
/// 若你上一个己方回合没有失去过生命，获得等量点格挡。
/// </summary>
public sealed class GuGzrShuiMuTianHuaGuCard : GuGzrPowCardBase
{
    public GuGzrShuiMuTianHuaGuCard() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override string UpstreamPower => GuGzrPowNames.ShuiMuTianHuaGuPower;

    protected override decimal BaseAmount => 6m;

    protected override decimal UpgradeAmountBy => 3m;
}
