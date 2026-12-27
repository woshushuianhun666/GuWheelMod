// 赛尔 54 只 · 怪物注册（R321 自动生成，勿手改；改请重跑 04_工具\生成_赛尔54注册.py）
//
// 契约（已实证，勿凭记忆改）：
//   · AbstractModel 的 Id 由 ModelDb.GetId(GetType()) 推得，Entry = StringHelper.Slugify(type.Name)
//     = 类名转大写、驼峰处插下划线；所以类名写成 `Tian_3914` 才能得到 Entry `TIAN_3914`。
//   · 换肤绑定不看 Id.Entry，看视觉节点上的 meta `gu_hd_role`（GuZunzheHandDrawn.BuildCore 写入，
//     SkinSwitcher 在 SpriteFramesSkinSwap.RoleMeta 上读取）。故 54 条 slug 同时登记进
//     GuZunzheHandDrawn.RoleByMonster，帧皮到了就自动接管，没到就回退借来的本体骨骼。
//   · 进图靠 ActModel.AllEncounters 追加：★R677 起**默认开**，且只进蛊界专属幕第 2 幕起
//     （act is GuTemplateAct && act is not GuAct1Wangu）；原版幕不注入；关掉＝放 user://guwheel_seer54_off.txt。
//   · R530：54 只是「六~八转修士」，不是尊者（IsZunzhe=false），机制走 GuSeer54MovePool 随机抽 + 固定召唤。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>赛尔 54 只公共基类：非尊者「六~八转修士」，每回合 = 转数个尊者招式 + 1 个固定召唤。</summary>
public abstract class GuSeer54MonsterBase : GuZunzheMonsterBase
{
    /// <summary>★54 只是修士不是尊者：摘掉四重锁血 / 秒杀 / 生死轮回 / 先手九动 / 道痕·劲大 / 尊者被动全量。</summary>
    public override bool IsZunzhe => false;

    /// <summary>
    /// 固定转数（R669）：-1 = 按类名+时间随机 6~8（54 只原行为）；
    /// 0~9 = 死值（荒兽池用：野兽0 / 百兽王2 / 千兽王3 / 万兽王4 / 兽皇5 / 荒兽6 / 上古7 / 太古8 / 太古传奇9）。
    /// </summary>
    protected virtual int FixedRank => -1;

    /// <summary>是否在回合末召唤同门（荒兽池关掉，避免召出修士）。</summary>
    protected virtual bool SummonAllies => true;

    /// <summary>★R676（用户 2026-12-22 拍板）：54 只修士的常驻也接入常驻池。
    /// 旧值是 null ⇒ 走"按类名查 GuSeerData.PassivePacks"，而 54 只的类名是 Tian_3914 这类，
    /// 表里键全是 XxxMonster ⇒ 一条都查不到，进场全程无被动（荒兽 R670 之前的同源 bug）。
    /// 现在与荒兽池 / 人物池完全同源：GuBeastPassive.PackFor(类名, 修为)，修为≥7 抽 2 条、否则 1 条，
    /// 同局同怪稳定、换局换种子即变。</summary>
    protected virtual IReadOnlyList<string>? PassiveOverride
        => GuBeastPassive.PackFor(GetType().Name, Rank);

    private int? _rank;
    /// <summary>修为；FixedRank 有效（>=0）时取死值，否则 6~8 随机。</summary>
    protected int Rank => _rank ??= (FixedRank >= 0 ? FixedRank : GuSeer54Rank.Roll(GetType()));

    /// <summary>
    /// ★R671：给「怪物侧道痕体系」读修为用。
    /// 原先 GuMonsterRank.Of(Creature) 只认「玩家转数 ±1」，导致荒兽池里写着「太古荒兽 8 转」
    /// 的怪，进战斗后实际按玩家当时的 3~4 转挂道痕 ⇒ 道痕·血气（道痕/2）也跟着错。
    /// 现在由 GuMonsterRank 反过来问模型要它自己的转数。
    /// </summary>
    internal int RankValue => Rank;

    /// <summary>★R671：常驻包对外只读（供入场即挂用，无需等第一次出手）。</summary>
    internal IReadOnlyList<string>? PassivePackValue => PassiveOverride;

    private int? _hp;
    private int HpRef => _hp ??= GuSeer54Rank.HpFor(Rank);

    public override int MinInitialHp => Math.Max(1, HpRef - 10);
    public override int MaxInitialHp => HpRef;

    private GuSeer54Turn? _turn;

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        _turn = GuSeer54Turn.Build(Rank, GetType().Name, SummonAllies);
        var st = new MoveState("SEER_54_TURN", CastTurn, _turn.Intents);
        st.FollowUpState = st;
        return new MonsterMoveStateMachine(new MonsterState[] { st }, st);
    }

    private async Task CastTurn(IReadOnlyList<Creature> targets)
    {
        await GuSeerPassiveInject.EnsureAsync(this, PassiveOverride);
        GuSeerPowerLoc.EnsureInjected();
        var turn = _turn;
        if (turn is null) return;
        GD.Print("[蛊界召唤·54] " + GetType().Name + " " + GuSeer54Rank.WeightName(Rank) + " 出手（" + turn.Moves.Length + " 招 + 召唤）：" + string.Join(" + ", turn.Moves.Select(m => m.Id)));
        foreach (var mv in turn.Moves)
        {
            // ★R628：先试"直接跑原作者那段招式代码"（连招/召唤/条件判断原样）；
            //   成功就整条招式跳过下面的数值重放。
            bool original = false;
            try { original = await GuSeerMoveBridge.TryPerformAsync(mv.Id, base.Creature, targets); }
            catch (Exception oe) { GD.PrintErr("[蛊界召唤·54] 原招式通路异常 " + mv.Id + ": " + oe.Message); }
            if (original) continue;

            foreach (var act in mv.ActionList)
            {
                if (base.Creature is null || !base.Creature.IsAlive) return;
                var p = act.Split(':');
                try
                {
                    switch (p[0])
                    {
                        case "hit": await HitOnce(int.Parse(p[1])); break;
                        case "multi": await HitMulti(int.Parse(p[1]), int.Parse(p[2])); break;
                        case "guard": await GuardSelf(int.Parse(p[1])); break;
                        case "heal": await HealSelf(int.Parse(p[1])); break;
                        case "buff": await BuffByName(p[1], int.Parse(p[2])); break;
                        case "debuff": await DebuffByName(p[1], targets, int.Parse(p[2])); break;
                    }
                }
                catch (Exception e)
                {
                    GD.PrintErr("[蛊界召唤·54] " + GetType().Name + " 招式 " + mv.Id + " 执行失败: " + e.Message);
                }
            }
        }
        if (SummonAllies) await GuSeer54Summon.TrySummon(this);
    }

    private Task BuffByName(string name, int n)
    {
        switch (name)
        {
            case "StrengthPower": return BuffSelf<StrengthPower>(n);
            case "GuAccuracyPower": return BuffSelf<GuAccuracyPower>(n);
            case "GuDefensePower": return BuffSelf<GuDefensePower>(n);
            case "GuSpeedPower": return BuffSelf<GuSpeedPower>(n);
            case "GuEatMoonPower": return BuffSelf<GuEatMoonPower>(n);
            case "GuFixedDamagePower": return BuffSelf<GuFixedDamagePower>(n);
            case "GuDebuffImmunePower": return BuffSelf<GuDebuffImmunePower>(n);
            case "ThornsPower": return BuffSelf<ThornsPower>(n);
            case "RegenPower": return BuffSelf<RegenPower>(n);
            case "IntangiblePower": return BuffSelf<IntangiblePower>(n);
            case "DexterityPower": return BuffSelf<DexterityPower>(n);
            default: return GuSeerPoolAdapter.BuffSelfAsync(name, base.Creature, n);
        }
    }

    private Task DebuffByName(string name, IReadOnlyList<Creature> targets, int n)
    {
        switch (name)
        {
            case "WeakPower": return DebuffPlayers<WeakPower>(targets, n);
            case "VulnerablePower": return DebuffPlayers<VulnerablePower>(targets, n);
            case "FrailPower": return DebuffPlayers<FrailPower>(targets, n);
            case "NoDrawPower": return DebuffPlayers<NoDrawPower>(targets, n);
            // ★「先手代价」是尊者先手九动的配套件，修士不用它，统一折成虚弱。
            case "GuFirstStrikeCostPower": return DebuffPlayers<WeakPower>(targets, n);
            default: return GuSeerPoolAdapter.DebuffPlayersAsync(name, targets, n);
        }
    }
}

/// <summary>天道·朝颜（赛尔体号 3914，slug <c>tian_3914</c>，Entry 自动为 <c>TIAN_3914</c>）</summary>
public sealed class Tian_3914 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>人道·霞冠·星礼（赛尔体号 4840，slug <c>ren_4840</c>，Entry 自动为 <c>REN_4840</c>）</summary>
public sealed class Ren_4840 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>宇道·镜瑶（赛尔体号 3808，slug <c>yu_3808</c>，Entry 自动为 <c>YU_3808</c>）</summary>
public sealed class Yu_3808 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>宙道·红莲之誓·安卡（赛尔体号 4219，slug <c>zhou_4219</c>，Entry 自动为 <c>ZHOU_4219</c>）</summary>
public sealed class Zhou_4219 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>律道·莉姿（赛尔体号 4209，slug <c>lv_4209</c>，Entry 自动为 <c>LV_4209</c>）</summary>
public sealed class Lv_4209 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>禁道·蓓丽安特（赛尔体号 4643，slug <c>jin_4643</c>，Entry 自动为 <c>JIN_4643</c>）</summary>
public sealed class Jin_4643 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>幻道·锢灵·舞（赛尔体号 4208，slug <c>huan_4208</c>，Entry 自动为 <c>HUAN_4208</c>）</summary>
public sealed class Huan_4208 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>梦道·眠降·玛缇娜（赛尔体号 4442，slug <c>meng_4442</c>，Entry 自动为 <c>MENG_4442</c>）</summary>
public sealed class Meng_4442 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>智道·圣瞳缪斯（赛尔体号 3465，slug <c>zhi_3465</c>，Entry 自动为 <c>ZHI_3465</c>）</summary>
public sealed class Zhi_3465 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>星道·星辰万象·天启星魂（赛尔体号 4677，slug <c>xing_4677</c>，Entry 自动为 <c>XING_4677</c>）</summary>
public sealed class Xing_4677 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>月道·月之子·奇拉美（赛尔体号 3227，slug <c>yue_3227</c>，Entry 自动为 <c>YUE_3227</c>）</summary>
public sealed class Yue_3227 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>魅道·幻魅灵狐·苏璃（赛尔体号 4372，slug <c>mei_4372</c>，Entry 自动为 <c>MEI_4372</c>）</summary>
public sealed class Mei_4372 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>情道·噬梦魔灵（赛尔体号 3816，slug <c>qing_3816</c>，Entry 自动为 <c>QING_3816</c>）</summary>
public sealed class Qing_3816 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>信道·元瑶（赛尔体号 4221，slug <c>xin_4221</c>，Entry 自动为 <c>XIN_4221</c>）</summary>
public sealed class Xin_4221 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>阵道·恩菲（赛尔体号 3459，slug <c>zhen_3459</c>，Entry 自动为 <c>ZHEN_3459</c>）</summary>
public sealed class Zhen_3459 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>沙道·沙娅（赛尔体号 4412，slug <c>sha_4412</c>，Entry 自动为 <c>SHA_4412</c>）</summary>
public sealed class Sha_4412 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>炼道·卡莎（赛尔体号 4484，slug <c>lian_4484</c>，Entry 自动为 <c>LIAN_4484</c>）</summary>
public sealed class Lian_4484 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>金道·黛西（赛尔体号 3858，slug <c>jin_3858</c>，Entry 自动为 <c>JIN_3858</c>）</summary>
public sealed class Jin_3858 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>木道·枫落殇·西叶（赛尔体号 4635，slug <c>mu_4635</c>，Entry 自动为 <c>MU_4635</c>）</summary>
public sealed class Mu_4635 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>水道·丽娜菲（赛尔体号 3942，slug <c>shui_3942</c>，Entry 自动为 <c>SHUI_3942</c>）</summary>
public sealed class Shui_3942 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>土道·圣心女皇·卡托娜（赛尔体号 4345，slug <c>tu_4345</c>，Entry 自动为 <c>TU_4345</c>）</summary>
public sealed class Tu_4345 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>炎道·蕊沃尔（赛尔体号 4908，slug <c>yan_4908</c>，Entry 自动为 <c>YAN_4908</c>）</summary>
public sealed class Yan_4908 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>云道·月照星魂（赛尔体号 3866，slug <c>yun_3866</c>，Entry 自动为 <c>YUN_3866</c>）</summary>
public sealed class Yun_3866 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>冰道·艾欧丽娅（赛尔体号 3437，slug <c>bing_3437</c>，Entry 自动为 <c>BING_3437</c>）</summary>
public sealed class Bing_3437 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>雪道·雪璞（赛尔体号 4823，slug <c>xue_4823</c>，Entry 自动为 <c>XUE_4823</c>）</summary>
public sealed class Xue_4823 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>雷道·奥菲利娅（赛尔体号 4706，slug <c>lei_4706</c>，Entry 自动为 <c>LEI_4706</c>）</summary>
public sealed class Lei_4706 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>风道·米铃娜（赛尔体号 4969，slug <c>feng_4969</c>，Entry 自动为 <c>FENG_4969</c>）</summary>
public sealed class Feng_4969 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>音道·月华（赛尔体号 4462，slug <c>yin_4462</c>，Entry 自动为 <c>YIN_4462</c>）</summary>
public sealed class Yin_4462 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>画道·贾斯（赛尔体号 4603，slug <c>hua_4603</c>，Entry 自动为 <c>HUA_4603</c>）</summary>
public sealed class Hua_4603 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>偷道·幻影蝶（赛尔体号 2724，slug <c>tou_2724</c>，Entry 自动为 <c>TOU_2724</c>）</summary>
public sealed class Tou_2724 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>运道·灵巢之主·索杰德尔（赛尔体号 4599，slug <c>yunshu_4599</c>，Entry 自动为 <c>YUNSHU_4599</c>）</summary>
public sealed class Yunshu_4599 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>气道·法莉（赛尔体号 4061，slug <c>qi_4061</c>，Entry 自动为 <c>QI_4061</c>）</summary>
public sealed class Qi_4061 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>奴道·谧娜（赛尔体号 4433，slug <c>nu_4433</c>，Entry 自动为 <c>NU_4433</c>）</summary>
public sealed class Nu_4433 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>血道·血刎剑姬（赛尔体号 4593，slug <c>xueye_4593</c>，Entry 自动为 <c>XUEYE_4593</c>）</summary>
public sealed class Xueye_4593 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>骨道·阴冥妖姬（赛尔体号 3343，slug <c>gu_3343</c>，Entry 自动为 <c>GU_3343</c>）</summary>
public sealed class Gu_3343 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>魂道·阴灵魂姬（赛尔体号 3488，slug <c>hun_3488</c>，Entry 自动为 <c>HUN_3488</c>）</summary>
public sealed class Hun_3488 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>力道·克劳蒂雅（赛尔体号 3267，slug <c>li_3267</c>，Entry 自动为 <c>LI_3267</c>）</summary>
public sealed class Li_3267 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>变化道·森娅（赛尔体号 4247，slug <c>bianhua_4247</c>，Entry 自动为 <c>BIANHUA_4247</c>）</summary>
public sealed class Bianhua_4247 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>杀道·墨影星魂（赛尔体号 3932，slug <c>sha_3932</c>，Entry 自动为 <c>SHA_3932</c>）</summary>
public sealed class Sha_3932 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>剑道·阿琳（赛尔体号 4388，slug <c>jian_4388</c>，Entry 自动为 <c>JIAN_4388</c>）</summary>
public sealed class Jian_4388 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>刀道·卡娜（赛尔体号 4081，slug <c>dao9_4081</c>，Entry 自动为 <c>DAO9_4081</c>）</summary>
public sealed class Dao9_4081 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>枪道·希娅（赛尔体号 3487，slug <c>qiang_3487</c>，Entry 自动为 <c>QIANG_3487</c>）</summary>
public sealed class Qiang_3487 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>兵道·纱娜（赛尔体号 3247，slug <c>bing_3247</c>，Entry 自动为 <c>BING_3247</c>）</summary>
public sealed class Bing_3247 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>丹道·虹雨·茜尔（赛尔体号 4173，slug <c>dan_4173</c>，Entry 自动为 <c>DAN_4173</c>）</summary>
public sealed class Dan_4173 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>食道·艾莉安娜（赛尔体号 4863，slug <c>shi_4863</c>，Entry 自动为 <c>SHI_4863</c>）</summary>
public sealed class Shi_4863 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>毒道·蒂娜（赛尔体号 4053，slug <c>du_4053</c>，Entry 自动为 <c>DU_4053</c>）</summary>
public sealed class Du_4053 : GuSeer54MonsterBase
{
    protected override string SpineScene => "aeonglass";
}

/// <summary>光道·圣光斯嘉丽（赛尔体号 3456，slug <c>guang_3456</c>，Entry 自动为 <c>GUANG_3456</c>）</summary>
public sealed class Guang_3456 : GuSeer54MonsterBase
{
    protected override string SpineScene => "the_kin";
}

/// <summary>暗道·影黛（赛尔体号 3591，slug <c>an_3591</c>，Entry 自动为 <c>AN_3591</c>）</summary>
public sealed class An_3591 : GuSeer54MonsterBase
{
    protected override string SpineScene => "vantom";
}

/// <summary>影道·鬼面幽蝶（赛尔体号 3623，slug <c>ying_3623</c>，Entry 自动为 <c>YING_3623</c>）</summary>
public sealed class Ying_3623 : GuSeer54MonsterBase
{
    protected override string SpineScene => "lagavulin_matriarch";
}

/// <summary>虚道·希瓦（赛尔体号 3865，slug <c>xu_3865</c>，Entry 自动为 <c>XU_3865</c>）</summary>
public sealed class Xu_3865 : GuSeer54MonsterBase
{
    protected override string SpineScene => "kaiser_crab";
}

/// <summary>飞行道·莉尔（赛尔体号 3380，slug <c>feixing_3380</c>，Entry 自动为 <c>FEIXING_3380</c>）</summary>
public sealed class Feixing_3380 : GuSeer54MonsterBase
{
    protected override string SpineScene => "soul_fysh";
}

/// <summary>阴阳道·妙时天女（赛尔体号 4872，slug <c>yinyang_4872</c>，Entry 自动为 <c>YINYANG_4872</c>）</summary>
public sealed class Yinyang_4872 : GuSeer54MonsterBase
{
    protected override string SpineScene => "knowledge_demon";
}

/// <summary>生死道·冥霞（赛尔体号 4482，slug <c>shengsi_4482</c>，Entry 自动为 <c>SHENGSI_4482</c>）</summary>
public sealed class Shengsi_4482 : GuSeer54MonsterBase
{
    protected override string SpineScene => "test_subject";
}

/// <summary>成败道·西曼德妮（赛尔体号 4915，slug <c>chengbai_4915</c>，Entry 自动为 <c>CHENGBAI_4915</c>）</summary>
public sealed class Chengbai_4915 : GuSeer54MonsterBase
{
    protected override string SpineScene => "waterfall_giant";
}

/// <summary>赛尔 54 只遭遇战基类：普通怪物房（RoomType.Monster），不占 BOSS 池。</summary>
public abstract class GuSeer54Encounter : EncounterModel
{
    public override RoomType RoomType => RoomType.Monster;
    protected abstract MonsterModel Proto { get; }
    public override IEnumerable<MonsterModel> AllPossibleMonsters => new[] { Proto };

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
        => new (MonsterModel, string?)[] { (Proto.ToMutable(), null) };
}

public sealed class Tian_3914_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Tian_3914>();
}

public sealed class Ren_4840_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Ren_4840>();
}

public sealed class Yu_3808_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yu_3808>();
}

public sealed class Zhou_4219_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Zhou_4219>();
}

public sealed class Lv_4209_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Lv_4209>();
}

public sealed class Jin_4643_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Jin_4643>();
}

public sealed class Huan_4208_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Huan_4208>();
}

public sealed class Meng_4442_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Meng_4442>();
}

public sealed class Zhi_3465_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Zhi_3465>();
}

public sealed class Xing_4677_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Xing_4677>();
}

public sealed class Yue_3227_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yue_3227>();
}

public sealed class Mei_4372_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Mei_4372>();
}

public sealed class Qing_3816_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Qing_3816>();
}

public sealed class Xin_4221_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Xin_4221>();
}

public sealed class Zhen_3459_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Zhen_3459>();
}

public sealed class Sha_4412_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Sha_4412>();
}

public sealed class Lian_4484_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Lian_4484>();
}

public sealed class Jin_3858_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Jin_3858>();
}

public sealed class Mu_4635_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Mu_4635>();
}

public sealed class Shui_3942_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Shui_3942>();
}

public sealed class Tu_4345_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Tu_4345>();
}

public sealed class Yan_4908_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yan_4908>();
}

public sealed class Yun_3866_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yun_3866>();
}

public sealed class Bing_3437_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Bing_3437>();
}

public sealed class Xue_4823_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Xue_4823>();
}

public sealed class Lei_4706_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Lei_4706>();
}

public sealed class Feng_4969_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Feng_4969>();
}

public sealed class Yin_4462_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yin_4462>();
}

public sealed class Hua_4603_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Hua_4603>();
}

public sealed class Tou_2724_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Tou_2724>();
}

public sealed class Yunshu_4599_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yunshu_4599>();
}

public sealed class Qi_4061_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Qi_4061>();
}

public sealed class Nu_4433_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Nu_4433>();
}

public sealed class Xueye_4593_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Xueye_4593>();
}

public sealed class Gu_3343_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Gu_3343>();
}

public sealed class Hun_3488_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Hun_3488>();
}

public sealed class Li_3267_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Li_3267>();
}

public sealed class Bianhua_4247_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Bianhua_4247>();
}

public sealed class Sha_3932_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Sha_3932>();
}

public sealed class Jian_4388_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Jian_4388>();
}

public sealed class Dao9_4081_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Dao9_4081>();
}

public sealed class Qiang_3487_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Qiang_3487>();
}

public sealed class Bing_3247_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Bing_3247>();
}

public sealed class Dan_4173_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Dan_4173>();
}

public sealed class Shi_4863_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Shi_4863>();
}

public sealed class Du_4053_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Du_4053>();
}

public sealed class Guang_3456_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Guang_3456>();
}

public sealed class An_3591_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<An_3591>();
}

public sealed class Ying_3623_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Ying_3623>();
}

public sealed class Xu_3865_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Xu_3865>();
}

public sealed class Feixing_3380_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Feixing_3380>();
}

public sealed class Yinyang_4872_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Yinyang_4872>();
}

public sealed class Shengsi_4482_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Shengsi_4482>();
}

public sealed class Chengbai_4915_Enc : GuSeer54Encounter
{
    protected override MonsterModel Proto => ModelDb.Monster<Chengbai_4915>();
}

/// <summary>54 条怪物类型表（顺序与 slugs_54.json 一致）。</summary>
internal static class GuSeer54Registry
{
    internal static readonly string[] Slugs = new[]
    {
        "tian_3914",
        "ren_4840",
        "yu_3808",
        "zhou_4219",
        "lv_4209",
        "jin_4643",
        "huan_4208",
        "meng_4442",
        "zhi_3465",
        "xing_4677",
        "yue_3227",
        "mei_4372",
        "qing_3816",
        "xin_4221",
        "zhen_3459",
        "sha_4412",
        "lian_4484",
        "jin_3858",
        "mu_4635",
        "shui_3942",
        "tu_4345",
        "yan_4908",
        "yun_3866",
        "bing_3437",
        "xue_4823",
        "lei_4706",
        "feng_4969",
        "yin_4462",
        "hua_4603",
        "tou_2724",
        "yunshu_4599",
        "qi_4061",
        "nu_4433",
        "xueye_4593",
        "gu_3343",
        "hun_3488",
        "li_3267",
        "bianhua_4247",
        "sha_3932",
        "jian_4388",
        "dao9_4081",
        "qiang_3487",
        "bing_3247",
        "dan_4173",
        "shi_4863",
        "du_4053",
        "guang_3456",
        "an_3591",
        "ying_3623",
        "xu_3865",
        "feixing_3380",
        "yinyang_4872",
        "shengsi_4482",
        "chengbai_4915",
    };

    internal static readonly Type[] MonsterTypes = new Type[]
    {
        typeof(Tian_3914),
        typeof(Ren_4840),
        typeof(Yu_3808),
        typeof(Zhou_4219),
        typeof(Lv_4209),
        typeof(Jin_4643),
        typeof(Huan_4208),
        typeof(Meng_4442),
        typeof(Zhi_3465),
        typeof(Xing_4677),
        typeof(Yue_3227),
        typeof(Mei_4372),
        typeof(Qing_3816),
        typeof(Xin_4221),
        typeof(Zhen_3459),
        typeof(Sha_4412),
        typeof(Lian_4484),
        typeof(Jin_3858),
        typeof(Mu_4635),
        typeof(Shui_3942),
        typeof(Tu_4345),
        typeof(Yan_4908),
        typeof(Yun_3866),
        typeof(Bing_3437),
        typeof(Xue_4823),
        typeof(Lei_4706),
        typeof(Feng_4969),
        typeof(Yin_4462),
        typeof(Hua_4603),
        typeof(Tou_2724),
        typeof(Yunshu_4599),
        typeof(Qi_4061),
        typeof(Nu_4433),
        typeof(Xueye_4593),
        typeof(Gu_3343),
        typeof(Hun_3488),
        typeof(Li_3267),
        typeof(Bianhua_4247),
        typeof(Sha_3932),
        typeof(Jian_4388),
        typeof(Dao9_4081),
        typeof(Qiang_3487),
        typeof(Bing_3247),
        typeof(Dan_4173),
        typeof(Shi_4863),
        typeof(Du_4053),
        typeof(Guang_3456),
        typeof(An_3591),
        typeof(Ying_3623),
        typeof(Xu_3865),
        typeof(Feixing_3380),
        typeof(Yinyang_4872),
        typeof(Shengsi_4482),
        typeof(Chengbai_4915),
    };

    internal static readonly Type[] EncounterTypes = new Type[]
    {
        typeof(Tian_3914_Enc),
        typeof(Ren_4840_Enc),
        typeof(Yu_3808_Enc),
        typeof(Zhou_4219_Enc),
        typeof(Lv_4209_Enc),
        typeof(Jin_4643_Enc),
        typeof(Huan_4208_Enc),
        typeof(Meng_4442_Enc),
        typeof(Zhi_3465_Enc),
        typeof(Xing_4677_Enc),
        typeof(Yue_3227_Enc),
        typeof(Mei_4372_Enc),
        typeof(Qing_3816_Enc),
        typeof(Xin_4221_Enc),
        typeof(Zhen_3459_Enc),
        typeof(Sha_4412_Enc),
        typeof(Lian_4484_Enc),
        typeof(Jin_3858_Enc),
        typeof(Mu_4635_Enc),
        typeof(Shui_3942_Enc),
        typeof(Tu_4345_Enc),
        typeof(Yan_4908_Enc),
        typeof(Yun_3866_Enc),
        typeof(Bing_3437_Enc),
        typeof(Xue_4823_Enc),
        typeof(Lei_4706_Enc),
        typeof(Feng_4969_Enc),
        typeof(Yin_4462_Enc),
        typeof(Hua_4603_Enc),
        typeof(Tou_2724_Enc),
        typeof(Yunshu_4599_Enc),
        typeof(Qi_4061_Enc),
        typeof(Nu_4433_Enc),
        typeof(Xueye_4593_Enc),
        typeof(Gu_3343_Enc),
        typeof(Hun_3488_Enc),
        typeof(Li_3267_Enc),
        typeof(Bianhua_4247_Enc),
        typeof(Sha_3932_Enc),
        typeof(Jian_4388_Enc),
        typeof(Dao9_4081_Enc),
        typeof(Qiang_3487_Enc),
        typeof(Bing_3247_Enc),
        typeof(Dan_4173_Enc),
        typeof(Shi_4863_Enc),
        typeof(Du_4053_Enc),
        typeof(Guang_3456_Enc),
        typeof(An_3591_Enc),
        typeof(Ying_3623_Enc),
        typeof(Xu_3865_Enc),
        typeof(Feixing_3380_Enc),
        typeof(Yinyang_4872_Enc),
        typeof(Shengsi_4482_Enc),
        typeof(Chengbai_4915_Enc),
    };
}

/// <summary>
/// R677：修士 54 只的遭遇注入 —— **默认开**，且只进「蛊界专属幕」。
///   · 幕闸门与人物池/荒兽池逐字一致：`act is GuTemplateAct && act is not GuAct1Wangu`
///     （用户口径：「每二幕包括以后的我们专属蛊界地图的幕数都会出现，原版本杀戮尖塔的幕数是不会出现这些怪物的」）
///   · 关掉的办法：放一个空的 `user://guwheel_seer54_off.txt`（旧的开关键 guwheel_seer54_on.txt 从此不再需要）。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuSeer54EncounterPatch
{
    private static bool _running;
    private static bool? _on;
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    private static bool On
    {
        get
        {
            // ★R763：设置页/配置台开关优先（`gu_seer54_pool`），与人物池/荒兽池同口径。
            try
            {
                if (!GuModSettings.GuSeer54PoolEnabled) return false;
            }
            catch { }
            if (_on.HasValue) return _on.Value;
            bool on = true;                       // ★R677：默认开（原来是"文件存在才开"）
            try { on = !Godot.FileAccess.FileExists("user://guwheel_seer54_off.txt"); }
            catch { on = true; }
            _on = on;
            return on;
        }
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
    {
        if (_running) return;
        // ★R677 幕闸门：原版幕（Overgrowth/Hive/Glory/Underdocks 本体实例）不是 GuTemplateAct ⇒ 一律不进；
        //   第 1 幕·蛊界（GuAct1Wangu）按用户口径也不进。
        if (__instance is not GuWheelMod.GuTemplateAct || __instance is GuWheelMod.GuAct1Wangu) return;
        _running = true;
        try
        {
            if (!On) return;
            var list = __result?.ToList() ?? new List<EncounterModel>();
            int added = 0;
            int resolved = 0;
            foreach (Type t in GuSeer54Registry.EncounterTypes)
            {
                try
                {
                    var e = ModelDb.GetByIdOrNull<EncounterModel>(ModelDb.GetId(t));
                    if (e == null) continue;
                    resolved++;
                    if (!list.Any(x => x is not null && x.Id == e.Id)) { list.Add(e); added++; }
                }
                catch (Exception ex) { Log.Warn("[蛊界召唤·54] 遭遇战注入跳过 " + t.Name + ": " + ex.Message); }
            }
            __result = list;
            string key = __instance.GetType().Name;
            // ★R745：与荒兽池/人物池同一口径 —— 先报「可取到几种」，取到 0 就是真故障，不能只报「注入 N 种」。
            if (resolved == 0)
            {
                GD.PrintErr("[蛊界召唤·54] " + key + " 修士遭遇在 ModelDb 中 0/" + GuSeer54Registry.EncounterTypes.Length
                            + " 可取 ⇒ 本幕抽不到修士遭遇（按 E-656 处置段查注册）");
                return;
            }
            if (_logged.Add(key))
                GD.Print("[蛊界召唤·54] " + key + " 幕内可取 " + resolved + "/" + GuSeer54Registry.EncounterTypes.Length
                         + " 种修士遭遇（本次新增 " + added + "）；原版幕不注入");
        }
        catch (Exception ex) { Log.Error("[蛊界召唤·54] 遭遇战注入失败: " + ex.Message); }
        finally { _running = false; }
    }
}
