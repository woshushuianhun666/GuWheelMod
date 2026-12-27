// 蛊界岔路·自定义幕：借壳原版幕（美术/音乐/怪物/事件池全部复用模板幕），
// 让「蛊界幕」在进幕岔路里成为一个可选项。只借参考模组思路，代码自写。
//
// 为什么必须借壳：ActModel.FilePathIdentifier => Id.Entry.ToLowerInvariant() 不可覆写，
// 且 5 个资源路径属性都不是 virtual，自造全新幕会缺地图图/背景场景/音乐直接崩。
// 借壳 + 路径补丁（见 GuForkPatches.cs）即可零美术上线。
#nullable enable
namespace GuWheelMod;

using System.Reflection;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Rooms;

/// <summary>
/// 借壳幕基类：所有成员转发给同槽位的原版幕。
/// 抽象类不会被本体收录（ReflectionHelper 过滤 IsAbstract），故不会污染 ModelDb。
/// </summary>
public abstract class GuTemplateAct : ActModel
{
    private const BindingFlags ProtNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>被借壳的原版幕（canonical 实例）。</summary>
    protected abstract ActModel TemplateAct { get; }

    /// <summary>给换幕工具用：拿回同槽位的原版 canonical 幕。</summary>
    public ActModel TemplateCanonical => TemplateAct;

    /// <summary>本模组蛊界幕的中文名（走 acts 表，键 = 类名 slugify）。</summary>
    public LocString GuTitle => new LocString("acts", Id.Entry + ".title");

    // ---- 直接转发的抽象成员 ----
    public override int Index => TemplateAct.Index;

    /// <summary>必须 false：否则本体 GetDefaultList 会抓到两个默认幕抛异常。</summary>
    public override bool IsDefault => false;

    public override Color MapTraveledColor => TemplateAct.MapTraveledColor;
    public override Color MapUntraveledColor => TemplateAct.MapUntraveledColor;
    public override Color MapBgColor => TemplateAct.MapBgColor;

    public override string[] BgMusicOptions => TemplateAct.BgMusicOptions;
    public override string[] MusicBankPaths => TemplateAct.MusicBankPaths;
    public override string AmbientSfx => TemplateAct.AmbientSfx;

    public override string ChestSpineSkinNameNormal => TemplateAct.ChestSpineSkinNameNormal;
    public override string ChestSpineSkinNameStroke => TemplateAct.ChestSpineSkinNameStroke;
    public override string ChestOpenSfx => TemplateAct.ChestOpenSfx;

    /// <summary>宝箱骨骼资源路径：基类按 Id 拼路径会指向不存在的文件，必须转给模板幕。</summary>
    public override string ChestSpineResourcePath => TemplateAct.ChestSpineResourcePath;

    public override IEnumerable<EncounterModel> BossDiscoveryOrder => TemplateAct.BossDiscoveryOrder;
    public override IEnumerable<AncientEventModel> AllAncients => TemplateAct.AllAncients;
    public override IEnumerable<EventModel> AllEvents => TemplateAct.AllEvents;

    public override IEnumerable<EncounterModel> GenerateAllEncounters() => TemplateAct.GenerateAllEncounters();

    /// <summary>
    /// ⚠ 必须返回 false，不要「顺手」改成转发模板幕。
    /// 本体 ActModel.GetRandomList 对每个幕槽位的取值顺序是：
    ///   先抓第一个「IsUnlocked && !IsDefault && 未在 Progress.DiscoveredActs 里」的幕（当作新发现幕优先塞进随机局），
    ///   否则才从已解锁的池子里随机。我们的蛊界幕 IsDefault=false 且 Id 永远不在 DiscoveredActs 里，
    ///   一旦 IsUnlocked 为 true，所有随机局（标准随机/每日/联机随机）的第 2、3 幕会被强制换成蛊界幕。
    /// 蛊界幕只由岔路事件手动放进 RunState.Acts，不需要走本体解锁通道。
    /// </summary>
    public override bool IsUnlocked(UnlockState unlockState) => false;
    public override IEnumerable<AncientEventModel> GetUnlockedAncients(UnlockState state) => TemplateAct.GetUnlockedAncients(state);

    // protected 成员只能反射读（本体无反射工具，取不到就退回原版常用值，不抛）
    protected override int NumberOfWeakEncounters => ReadIntFromTemplate("NumberOfWeakEncounters", 3);
    protected override int BaseNumberOfRooms => ReadIntFromTemplate("BaseNumberOfRooms", 12);

    /// <summary>不做「Boss 发现顺序」引导（原版靠通关进度解锁指引，蛊界幕不参与）。</summary>
    protected override void ApplyActDiscoveryOrderModifications(UnlockState unlockState)
    {
    }

    public override MapPointTypeCounts GetMapPointTypes(Rng mapRng) => TemplateAct.GetMapPointTypes(mapRng);

    private int ReadIntFromTemplate(string propName, int fallback)
    {
        try
        {
            PropertyInfo? p = typeof(ActModel).GetProperty(propName, ProtNonPublic);
            object? v = p?.GetValue(TemplateAct);
            return v is int i ? i : fallback;
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 岔路幕读取 " + propName + " 失败，用默认 " + fallback + "：" + e.Message);
            return fallback;
        }
    }
}

/// <summary>第 1 幕·蛊界（借壳「蔓生」Overgrowth，仅开发者控制台可用，见交接单说明）。</summary>
public sealed class GuAct1Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Overgrowth>();
}

/// <summary>第 2 幕·蛊界（借壳「蜂巢」Hive）。</summary>
public sealed class GuAct2Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Hive>();
}

/// <summary>第 3 幕·蛊界（借壳「荣耀」Glory）。</summary>
public sealed class GuAct3Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Glory>();
}

/// <summary>
/// 岔路可用的蛊界幕查询。
/// 只在第 2、3 幕开口：第 1 幕由开局流程（NGame 用 doTransition:false 调 EnterAct(0)）
/// 直接进入，在那里插事件会打乱涅沃/教程流程，故第 1 幕不参与岔路。
/// </summary>
internal static class GuForkActs
{
    /// <summary>
    /// 该幕槽位有没有对应的蛊界幕；返回 null 表示岔路不开。
    /// 2026-12-22 起覆盖第 2~14 幕（十四幕共用同一张五域九天舆图，
    /// 幕数扩容见 GuCampaign14.cs 的 <see cref="GuCampaign.EnsureActCount"/>）。
    /// </summary>
    public static ActModel? CanonicalForSlot(int actIndex)
    {
        if (actIndex <= 0 || actIndex >= GuCampaign.TotalActs) return null;
        try
        {
            return GuCampaign.GuActForSlot(actIndex);
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 岔路取蛊界幕失败（第 " + (actIndex + 1) + " 幕不弹岔路）：" + e.Message);
            return null;
        }
    }

    /// <summary>某个幕实例（可变副本）的借壳模板；不是我们的幕返回 null。</summary>
    public static ActModel? TemplateOf(ActModel act) => (act as GuTemplateAct)?.TemplateCanonical;

    /// <summary>该实例是不是本模组的蛊界幕。</summary>
    public static bool IsGuAct(ActModel act) => act is GuTemplateAct;
}
