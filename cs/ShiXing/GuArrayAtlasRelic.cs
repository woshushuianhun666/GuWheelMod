#nullable enable
// 阵道玉简（2026-12-21 R627，用户需求原话）：
//   「这个里面的所有功能还有相关的所有全部的阵法特效都做进我们模组可以随时使用的美术资源资产，
//     并把这个做成一个遗物有这个网页的所有功能」
//
// ── 这件遗物是什么 ──
// 入口遗物。玩家持有之后，左键或右键点击它就打开《阵道玉简》星图面板
// （GuArrayAtlasPanel）——面板里是用户给的「阵道结构」网页的全部功能：
//   阵道源流 / 阵道总览统计 / 四象方位图例 / 推演开关（自转·名标·连线）/ 缩放 / 点星看释义。
// 面板的每一次绘制都调 GuArrayArt（阵道美术资产库），所以同一套特效在 HUD、面板、
// 以后的卡面/事件里是**一份资产**，不是各画各的。
//
// ── 文案怎么落（这里有个坑，别再踩）──
// RelicModel.Title 是 public virtual 可覆写，但 Description / Flavor 是 private/非虚
// ⇒ 描述只能来自本地化表 relics 的键。常规做法是改 pck 里的 localization/zhs/relics.json
//   （要重打 783MB 包）。本件遗物**不走重打包**：反编译件 LocTable 暴露了 public MergeWith(),
//   于是启动期把三个键直接并进已有的 relics 表（见 EnsureLoc），零包体改动、零重打包风险。
//   ⚠ 键名必须与基类推导口径一致：GU_ARRAY_ATLAS_RELIC.title / .description / .flavor。
//
// ── 图标 ──
// 复用已随包发布的 gu_config_relic 图标（与配置台同一枚玉简形制），避免为一件遗物
// 新导 .ctex 再重打包。
#nullable disable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>阵道玉简：开《周天星斗大阵》全屏星图的入口遗物（左右键都开）。</summary>
public sealed class GuArrayAtlasRelic : RelicModel
{
    /// <summary>文案键前缀。⚠ 实际取 <c>Id.Entry</c>（由类名推导），这里只作日志与兜底常量。</summary>
    public const string KeyBase = "GU_ARRAY_ATLAS_RELIC";

    // 静态构造：类被第一次碰到（注册表摘类型、池子列举）就把文案并进表，早于任何一次渲染。
    /// <summary>本进程已经注入过的文案前缀（避免重复 MergeWith）。</summary>
    private static readonly HashSet<string> _injected = new();

    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>复用配置台那枚玉简图（images/relics/gu_config_relic.png）。</summary>
    protected override string IconBaseName => "gu_config_relic";

    public override bool ShowCounter => true;

    /// <summary>计数器 = 已收录星官总数（218），一眼看出这是一张全表星图。</summary>
    public override int DisplayAmount => GuArrayAtlasData.MansionStarTotal();

    public override LocString Title
    {
        get { EnsureLoc(); return new LocString("relics", Id.Entry + ".title"); }
    }

    // ── 运行时本地化注入 ──
    private static bool _locWarned;

    /// <summary>
    /// 把本遗物的 title/description/flavor 并进运行中的 relics 表。
    ///
    /// 为什么能这么干：LocTable.MergeWith(Dictionary&lt;string,string&gt;) 是 public
    /// （见反编译件 MegaCrit.Sts2.Core.Localization/LocTable.cs:26），LocManager.Instance.GetTable("relics")
    /// 也是 public。两条都公开 ⇒ 不需要改 pck、不需要重打包。
    /// 失败时只打一条警告：Title 覆写仍会兜底，最坏情况是悬停描述显示键名而不是中文。
    /// </summary>
    public void EnsureLoc()
    {
        string key;
        try { key = Id.Entry; } catch { key = KeyBase; }
        if (string.IsNullOrEmpty(key)) key = KeyBase;
        if (_injected.Contains(key)) return;
        try
        {
            var mgr = LocManager.Instance;
            if (mgr is null) return;                      // 本地化还没初始化，下次再试
            LocTable table = mgr.GetTable("relics");
            table.MergeWith(new Dictionary<string, string>
            {
                [key + ".title"] = "阵道玉简",
                [key + ".description"] =
                    "左键或右键点击本遗物，展开《灵阵推演 · 嵌套轨道工坊》："
                  + "阵图工坊（图层/轨道/子轨/阵心，可调半径·倾角·转速·珠数·配色并看自转）、"
                  + "经典模板 270 条（洪荒十大阵法、上古战阵、超级蛊阵、实用蛊阵、八阵图、修仙家族 6.4、阵法名库、仙蛊屋）、"
                  + "步阵台（阵心蛊转数定环数，每环四方位嵌五行石与步阵蛊，实时结算伤害/控制/防护/辅助/侵蚀并校验十道杀招配方）、"
                  + "周天星斗星图（日月五曜三垣二十八宿共 " + GuArrayAtlasData.All.Count + " 节点 / " + GuArrayAtlasData.MansionStarTotal() + " 星官）、"
                  + "炼蛊台（" + GuCards.All.Count + " 枚蛊虫按道属/转数筛选，最多 12 枚自炼阵图·仙蛊屋·凡道/仙道杀招，可叠阵基成阵即招）、"
                  + "阵评（威力·成功率·品阶·协同冲突提示，算法与网页一致）、代码互通（与网页同构 JSON 双向导入导出）、我的阵图存档与使用帮助。",
                [key + ".flavor"] = "举头三尺，皆是阵眼。",
            });
            _injected.Add(key);
            GD.Print("[阵道玉简] 文案已注入 relics 表（" + key + "）");
        }
        catch (Exception e)
        {
            if (_locWarned) return;
            _locWarned = true;
            GD.PrintErr("[阵道玉简] 文案注入失败（不影响开面板）: " + e.Message);
        }
    }

    /// <summary>悬停补充：把面板能做什么直接说清楚（代码直出富文本，不占 loc 键）。</summary>
    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            EnsureLoc();
            var list = new List<IHoverTip>();
            foreach (var t in base.ExtraHoverTips) list.Add(t);
            list.Add(Tip("[b][color=#e8c98a]阵 道 总 览[/color][/b]"
                + "\n日月双主星　2 曜（太阳·太阴）"
                + "\n五曜　　　　5 星（金木水火土）"
                + "\n三垣　　　　" + GuArrayAtlasData.EnclosureTotal + " 主星（紫微·太微·天市）"
                + "\n二十八宿　　" + GuArrayAtlasData.MansionStarTotal() + " 星官（四象各七宿）"));
            list.Add(Tip("[b][color=#5fd8c8]推 演 台[/color][/b]"
                + "\n点击任意星位 → 右侧列出所属与星官名录"
                + "\n开关：星曜自转 / 星官名标 / 星周连线"
                + "\n缩放：－／＋／居中（0.6× ~ 1.6×）"
                + "\n起阵：一次点亮周天星斗，看满阵爆发"
                + "\n[color=#8a8f9a]Esc 或右键空白处退出[/color]"));
            return list;
        }
    }

    /// <summary>
    /// 富文本悬停条目。
    /// ⚠ 沿用本模组既有口径（GuRelics.GridTip）：NHoverTipSet.Init 用 `is HoverTip` 硬过滤，
    ///   自实现 IHoverTip 会被静默丢弃；HoverTip 只吃 (LocString title, string body)，
    ///   故 title 复用本遗物自己的 title 键（此时已 EnsureLoc 过，必然存在）。
    /// </summary>
    private IHoverTip Tip(string body)
    {
        string key;
        try { key = Id.Entry; } catch { key = KeyBase; }
        var loc = new LocString("relics", key + ".title");
        return new HoverTip(loc, body) { ShouldOverrideTextOverflow = true };
    }
}

