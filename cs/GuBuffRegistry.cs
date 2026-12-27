// 蛊界 BUFF 注册表（2026-11-26）。
// 为十绝体等体质提供**本体没有的机制**：魂魄上限、念头上限、道痕、修为倍率、
// 元石翻倍、威力翻倍、覆甲、免疫灼烧/寒冷、每回合额外抽牌、能量上限加成。
//
// 注册方式：本体 ModelDb.AllAbstractModelSubtypes 会自动扫描模组程序集里的
// AbstractModel 子类（含 PowerModel），**不需要手动 Inject**（手动会 DuplicateModelException）。
// 每个类需覆写 Type / StackType；文案走 powers 本地化表，图标走 images/powers/<id小写>.png。
//
// ⚠ 命名统一 Gu 前缀 + Power 后缀，避免与本体/其他模组撞名（本体按类名算模型 ID）。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ============ 1. 魂魄上限（北冥冰魄体 +400）============
/// <summary>魂魄上限加成。层数=额外上限点数（本体无魂魄系统，由模组账本消费）。</summary>
public sealed class GuHunPoCapPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

// ============ 2. 念头上限（逍遥智心体 2w）============
/// <summary>念头上限加成。层数=额外上限点数。</summary>
public sealed class GuNianTouCapPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

// ============ 3. 道痕（35 道，每道一个独立 buff）============
/// <summary>
/// 道痕同步器：把账本里每个道的点数，分别写进该道自己的 Power（GuJinDaoHenPower 等 35 个）。
/// 用户 2026-11-27 明确：游戏里要看到**每个道各一条 buff**，不是一条汇总。
/// Power 类由 gen-daohne-powers.ps1 生成，加成逻辑在 GuDaoHenPowerBase。
/// </summary>
internal static class GuDaoHenPower
{
    /// <summary>把单个道的层数同步为目标值。</summary>
    private static void SyncOne(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, Type powerType, int target)
    {
        try
        {
            // Creature.GetPower 收 ModelId，不收 Type；这里用模型 ID 取现有实例
            var id = MegaCrit.Sts2.Core.Models.ModelDb.GetId(powerType);
            var existing = c.GetPower(id);
            int have = existing?.Amount ?? 0;
            int delta = target - have;
            if (delta == 0) return;

            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();

            // ⚠ 必须精确选中「单个目标」那个重载：
            //   Apply<T>(ctx, Creature target, decimal amount, Creature? applier, CardModel? cardSource, bool silent=false)
            // 之前按「参数数 >= 3」随便取了一个，命中 IEnumerable<Creature> 版本，
            // 传 5 个参数对不上 6 个形参 → 每次同步都抛 Parameter count mismatch（实测日志 28156~28180 行）。
            var m = typeof(MegaCrit.Sts2.Core.Commands.PowerCmd)
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .FirstOrDefault(x => x.Name == "Apply"
                                     && x.IsGenericMethodDefinition
                                     && x.GetParameters().Length == 6
                                     && x.GetParameters()[1].ParameterType
                                         == typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature));
            if (m is null) { GD.PrintErr("[道痕] 找不到 PowerCmd.Apply 单体重载"); return; }

            m.MakeGenericMethod(powerType)
             .Invoke(null, new object?[] { ctx, c, (decimal)delta, c, null, true });
        }
        catch (Exception e)
        {
            // 反射内部异常需要剥 InnerException 才看得到真实原因
            var inner = e.InnerException ?? e;
            GD.PrintErr("[道痕] 同步 " + powerType.Name + " 失败: " + inner.Message);
        }
    }

    /// <summary>
    /// 把账本里所有道的点数同步到各自的 Power。
    /// 原来传总和的调用点保持兼容：忽略入参，直接全量对账（各道独立，不能只同步一个数）。
    /// </summary>
    internal static void Sync(int _ignoredTotal = 0)
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is null || !rm.IsInProgress) return;
            var p = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState());
            if (p?.Creature is null || !GuWheelChars.IsWuji(p)) return;

            foreach (var kv in GuDaoHenPowerIndex.ByDao)
            {
                int n = GuDaoHen.Of(kv.Key);
                if (n > 0) SyncOne(p.Creature, kv.Value, n);
            }
        }
        catch (Exception e) { GD.PrintErr("[道痕] 全量同步失败: " + e.Message); }
    }
}

// ============ 4. 修为倍率（古月阴荒体 3 倍）============
/// <summary>修为获取倍率。层数=倍数（3 = 三倍修为）。</summary>
public sealed class GuXiuWeiRatePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

// ============ 5. 元石翻倍几率（万金妙华体 50%）============
/// <summary>元石获取翻倍几率。层数=百分比（50 = 50% 概率翻倍）。</summary>
public sealed class GuYuanShiDoublePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

// ============ 6. 威力翻倍（宇宙大衍体，随转数变化）============
/// <summary>威力（伤害）倍率。层数=倍数，由施加方按转数给。</summary>
public sealed class GuWeiLiPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => (dealer == Owner && amount > 0m && Amount > 1) ? Amount : 1m;
}

// ============ 7. 覆甲（厚土元央体 开战 20）============
/// <summary>覆甲：每回合开始把层数转成格挡（近似本体 Metallicize 的效果，自实现）。</summary>
public sealed class GuFuJiaPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner || Amount <= 0) return;
            var atomBlock = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, GetType().Name, "ModifyBlock", "格挡");
            await CreatureCmd.GainBlock(Owner, Amount + atomBlock, ValueProp.Move, null);
        }
        catch { }
    }
}

// ============ 8. 免疫灼烧（炎煌雷泽体）============
/// <summary>免疫灼烧：持有此状态时，往牌堆塞的灼伤牌被拦下（见 GuBodyEffects 的塞牌拦截）。</summary>
public sealed class GuBurnImmunePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

// ============ 9. 免疫寒冷/魂魄攻击（北冥冰魄体）============
/// <summary>免疫低级寒冷与魂魄攻击：减免来自这两类的伤害（按 props/来源判定，见伤害钩子）。</summary>
public sealed class GuColdImmunePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

// ============ 10. 每回合额外抽牌（逍遥智心体 +2）============
/// <summary>每回合开始额外抽牌。层数=额外抽牌数。</summary>
public sealed class GuExtraDrawPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner || Amount <= 0) return;
            var atomDraw = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, GetType().Name, "ModifyHandDraw", "抽牌数");
            await CardPileCmd.Draw(choiceContext, Amount + atomDraw, player);
        }
        catch { }
    }
}

// ============ 11. 能量上限加成（古月阴荒体 每升一转 +1）============
/// <summary>能量上限加成。层数=额外能量上限。</summary>
public sealed class GuMaxEnergyPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyMaxEnergy(Player player, decimal amount)
        => player?.Creature == Owner ? amount + Amount : amount;
}

// ============ 12. 急迫（万金妙华体 6 级）============
/// <summary>急迫：每回合开始获得等量能量（近似「急迫」的加速语义，层数=等级）。</summary>
public sealed class GuJiPoPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

// ============ 13. 念 / 意 / 情（星宿仙尊·念意情遗物的三级流转 BUFF）============
// 参照方源模组 NianPower / YiPower / QingPower：
//   · 念：智道/星道攻击牌积累；每满 3 念 → 消 3 念、抽 1 牌、转 1 意。
//   · 意：智道/星道技能牌积累；每满 3 意 → 消 3 意、得 1 能量、转 1 情。
//   · 情：回合开始按 ⌊情/3⌋ 全额给六项增益（手牌上限 / 永久最大能量 / 力量 / 敏捷 / 荆棘 / 抽牌），
//     用户拍板不封顶；能量按永久最大能量上限口径（GuMaxEnergyPower），不走回合内即时能量。
// 流转在 Power 层数变化回调内自洽，带 IsConverting 重入闸门防递归。战斗内状态，跨战斗随本体清除。

/// <summary>念：智道/星道攻击牌积累的念。每 3 念 → 1 意 + 抽 1 牌。</summary>
public sealed class GuNianPower : PowerModel
{
    private sealed class ConvertState { public bool IsConverting; }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    protected override object InitInternalData() => new ConvertState();

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            if (power != this || Owner?.Player is null) return;
            var data = GetInternalData<ConvertState>();
            if (data.IsConverting) return;
            data.IsConverting = true;
            try
            {
                while (Amount >= 3m)
                {
                    SetAmount((int)(Amount - 3m), false);
                    await CardPileCmd.Draw(choiceContext, 1m, Owner.Player);
                    await PowerCmd.Apply<GuYiPower>(choiceContext, Owner, 1m, applier ?? Owner, cardSource, false);
                }
            }
            finally { data.IsConverting = false; }
        }
        catch (Exception e) { GD.PrintErr("[念] 流转失败: " + e.Message); }
    }
}

/// <summary>意：智道/星道技能牌积累的意。每 3 意 → 1 情 + 1 能量。</summary>
public sealed class GuYiPower : PowerModel
{
    private sealed class ConvertState { public bool IsConverting; }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    protected override object InitInternalData() => new ConvertState();

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            if (power != this || Owner?.Player is null) return;
            var data = GetInternalData<ConvertState>();
            if (data.IsConverting) return;
            data.IsConverting = true;
            try
            {
                while (Amount >= 3m)
                {
                    SetAmount((int)(Amount - 3m), false);
                    await PlayerCmd.GainEnergy(1m, Owner.Player);
                    await PowerCmd.Apply<GuQingPower>(choiceContext, Owner, 1m, applier ?? Owner, cardSource, false);
                }
            }
            finally { data.IsConverting = false; }
        }
        catch (Exception e) { GD.PrintErr("[意] 流转失败: " + e.Message); }
    }
}

/// <summary>情：念意情第三级。回合开始按 ⌊情/3⌋ 全额给手牌上限/永久最大能量/力量/敏捷/荆棘/抽牌（不封顶）。</summary>
public sealed class GuQingPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner) return;
            int n = (int)(Amount / 3m);
            if (n <= 0) return;

            // 手牌上限：上限是绝对值口径，回合开始全额重算（覆盖上一场回填值，不累加）。
            GuHandLimit.Qing = n;

            // 永久最大能量上限 / 力量 / 敏捷 / 荆棘：本体属性 Power，战斗内叠层（战斗结束随清）。
            await PowerCmd.Apply<GuMaxEnergyPower>(choiceContext, Owner, n, Owner, null, true);
            await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, n, Owner, null, true);
            await PowerCmd.Apply<DexterityPower>(choiceContext, Owner, n, Owner, null, true);
            await PowerCmd.Apply<ThornsPower>(choiceContext, Owner, n, Owner, null, true);

            // 抽 n 张。
            await CardPileCmd.Draw(choiceContext, n, player);
        }
        catch (Exception e) { GD.PrintErr("[情] 回合结算失败: " + e.Message); }
    }
}
