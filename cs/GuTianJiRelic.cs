// ─────────────────────────────────────────────────────────────────────────────
//  天机·本命系统 遗物（R1059 · 2026-12-26）
//
// 【用户口径（原话）】
//   「这个系统做成通用初始遗物吧」「F6也可以唤出」
//   ⇒ 一件 Rarity=Starter 的遗物，所有角色开局自带；左右键点它 = 按 F6，开同一块系统面板。
//
// 【为什么做成遗物】
//   系统是「每局换名字、有编号／代次／脾气」的东西，可它此前只活在热键里——
//   玩家不按 F6 就不知道有它。做成初始遗物之后：遗物栏里就摆着它，
//   卡面标题直接写**这一局的名字**，悬停即见编号／代次／脾气。
//
// 【一条通路（不许另写开关）】
//   点击 → GuTianJiWiring.Hotkey(5)，与 F6 完全同一条开合逻辑（已开再点即关）。
//   绝不在本类里另写一份开关，否则必然与 F6 行为分叉（一个事实一个算法）。
//
// 【文案为什么要在运行期注入】
//   本体 RelicModel：Title 是 public virtual（可覆写），Description / Flavor 不可覆写
//   ⇒ 描述只能来自本地化表 relics 的键。本件**不重打 930MB 的 pck**：
//   用反编译件里 public 的 LocTable.MergeWith()，运行期把三个键并进 relics 表（见 RefreshLoc）。
//   ⚠ 键名必须与基类推导口径一致：GU_TIAN_JI_RELIC.title / .description / .flavor。
//   ⚠ 与「纪事」那件不同：本件文案**每局都要覆盖**（名字每局换），故 _injected 只用于抑制日志刷屏，
//     不是「注入过就跳过」。
//
// 【图标】
//   复用已随包发布的 gu_zhen_ren_relic_xian_tai_gu（仙胎蛊——一缕外来的魂附在身上，
//   正对「系统寄生」那味），不新增贴图、不重导 .ctex、不重打包、不调生图。
//
// 【全员发放走哪条路】
//   GuRelicStartingPatch 的**两份清单**都要加（StarterRelicTypes + CachedStarterTypes，
//   后者才是真正发放的那条；这是本模组犯过的「双清单陷阱」）；
//   另必须在 GuRelicPoolPatch 的 Add 列表里进池，否则悬停即抛 RelicModel.Pool 的 First() 异常
//   （第 22/37 轮同坑）。老存档走 EnsureGranted 幂等补发。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>天机·本命系统：所有角色通用的初始遗物，左右键点开系统面板（与 F6 同一条路）。</summary>
public sealed class GuTianJiRelic : RelicModel
{
    /// <summary>文案键兜底常量。⚠ 实际取 <c>Id.Entry</c>（由类名推导）。</summary>
    public const string KeyBase = "GU_TIAN_JI_RELIC";

    private static bool _locWarned;

    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>仙胎蛊：外来的一缕魂附在身上——系统流的本体意象。</summary>
    protected override string IconBaseName => "gu_zhen_ren_relic_xian_tai_gu";

    public override bool ShowCounter => false;

    public override LocString Title
    {
        get { RefreshLoc(); return new LocString("relics", Id.Entry + ".title"); }
    }

    /// <summary>
    /// 把**这一局**的名字／编号／代次／脾气写进 relics 表的三个键（幂等，每局覆盖）。
    ///
    /// 时机：①池里建原型时 ②补发时 ③点击时 ④标题被读取时（选角界面／遗物栏悬停）。
    /// 身份还没生成时写兜底名「万象系统」——不要用 FromSeed(0) 造一个玩家没见过的假名。
    /// </summary>
    public static void RefreshLoc()
    {
        string key;
        try { key = ModelDb.GetId(typeof(GuTianJiRelic)).Entry; }
        catch { key = KeyBase; }
        if (string.IsNullOrEmpty(key)) key = KeyBase;

        string name;
        string line;
        string flavor;
        try
        {
            var id = GuWheelMod.GuSystem.GuSysIdentity.Current;
            if (id is null)
            {
                name = GuWheelMod.GuSystem.GuSysIdentity.FallbackName;
                line = "它还在寻你。开局那声「叮」之后，这张卡上就是它真正的名字。";
                flavor = "名字会换，编号会换，脾气也会换——唯独自称「本座」，从不改口。";
            }
            else
            {
                name = id.Name;
                line = "「" + id.Name + "」" + id.Code + "　" + id.GenZh + "　性" + id.TemperZh + "。"
                     + "左键或右键点本遗物，翻开系统面板；按 F6 同样唤出，R 换一句、Esc 收起。";
                flavor = id.Tagline(0);
            }
        }
        catch
        {
            name = GuWheelMod.GuSystem.GuSysIdentity.FallbackName;
            line = "左键或右键点本遗物，翻开系统面板；按 F6 同样唤出。";
            flavor = "它就在你身上。你每走一步，它都记着。";
        }

        try
        {
            var mgr = LocManager.Instance;
            if (mgr is null) return;                 // 本地化未就绪，下次再试
            LocTable table = mgr.GetTable("relics");
            table.MergeWith(new Dictionary<string, string>
            {
                [key + ".title"] = name,
                [key + ".description"] = line,
                [key + ".flavor"] = flavor,
            });
        }
        catch (Exception e)
        {
            if (_locWarned) return;
            _locWarned = true;
            GD.PrintErr("[天机遗物] 文案注入失败（不影响开面板）: " + e.Message);
        }
    }

    /// <summary>悬停补充：把面板能看什么直接说清楚（代码直出富文本，不占 loc 键）。</summary>
    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            var list = new List<IHoverTip>();
            try
            {
                foreach (var t in base.ExtraHoverTips) list.Add(t);
            }
            catch { }
            try
            {
                RefreshLoc();
                string name = "万象系统";
                string code = "";
                try
                {
                    var id = GuWheelMod.GuSystem.GuSysIdentity.Current;
                    if (id is not null) { name = id.Name; code = id.Code; }
                }
                catch { }
                list.Add(Tip("[b][color=#e8c98a]" + name + "　" + code + "[/color][/b]"
                    + "\n身份　　　名字／编号／代次／脾气，每局重新抽一次"
                    + "\n在岗　　　这是第几局、陪你走到第几层"
                    + "\n最近　　　它替你记的最近几笔"
                    + "\n纪事　　　蛊界纪事那本账（点遗物栏那枚春秋蝉翻全文）"
                    + "\n[color=#8a8f9a]左键或右键翻开　·　F6 同样唤出　·　R 换一句　·　Esc 收起[/color]"));
            }
            catch { }
            return list;
        }
    }

    /// <summary>
    /// 幂等补发：StarterRelicTypes 只在**开局组建初始遗物**时生效，老存档/已进行中的局面拿不到。
    /// 进房间与走岔各调一次，谁先到谁发（照 GuAdventureLogRelic / GuWanxiangConsoleRelic 的已验证写法）。
    /// </summary>
    internal static void EnsureGranted(IRunState? runState)
    {
        try
        {
            Player? me = runState is null ? null : LocalContext.GetMe(runState);
            if (me is null) return;

            RefreshLoc();                                  // 补发时顺手把本局名字写进卡面

            var id = ModelDb.GetId(typeof(GuTianJiRelic));
            if (me.GetRelicById(id) is not null) return;   // 已有，不重复发

            var proto = ModelDb.Relic<GuTianJiRelic>();
            if (proto is null) { GD.PrintErr("[天机遗物] 取不到遗物原型，未发放。"); return; }

            _ = RelicCmd.Obtain(proto.ToMutable(), me);
            GD.Print("[天机遗物] 已发放「本命系统」到遗物栏。");
        }
        catch (Exception e)
        {
            GD.PrintErr("[天机遗物] 补发遗物失败（不影响存档）: " + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>
    /// 富文本悬停条目。
    /// ⚠ 沿用本模组既有口径（GuArrayAtlasRelic.Tip）：NHoverTipSet.Init 用 `is HoverTip` 硬过滤，
    ///   自实现 IHoverTip 会被静默丢弃；HoverTip 只吃 (LocString title, string body)，
    ///   故 title 复用本遗物自己的 title 键（此时已 RefreshLoc 过，必然存在）。
    /// </summary>
    private IHoverTip Tip(string body)
    {
        string key;
        try { key = ModelDb.GetId(typeof(GuTianJiRelic)).Entry; } catch { key = KeyBase; }
        if (string.IsNullOrEmpty(key)) key = KeyBase;
        var loc = new LocString("relics", key + ".title");
        return new HoverTip(loc, body) { ShouldOverrideTextOverflow = true };
    }

    /// <summary>
    /// 遗物被点击：开合系统面板。
    /// 走 F6 的同一条路（<c>GuTianJiWiring.Hotkey(5)</c>）——开／关、已开再点即关，全与 F6 一致。
    /// 热键入口被异常吃掉时才退一步直开，不让玩家点了没反应。
    /// </summary>
    internal static void TogglePanel(Node? holder)
    {
        try
        {
            RefreshLoc();
            bool handled = GuWheelMod.TianJi.GuTianJiWiring.Hotkey(5);
            if (!handled) GuWheelMod.TianJi.GuTianJiWiring.OpenSysPanel();
        }
        catch (Exception e)
        {
            GD.PrintErr("[天机遗物] 打开系统面板失败: " + e.GetType().Name + " " + e.Message);
        }
    }
}
