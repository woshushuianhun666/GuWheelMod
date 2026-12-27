// ─────────────────────────────────────────────────────────────────────────────
//  百世书·天命 遗物（R1031 · 2026-12-26）
//
// 【用户口径（原话）】
//   「百世书做成一个初始遗物，有百世书和天命的所有功能」「所有角色通用初始遗物」。
//   ⇒ 一件 Rarity=Starter 的遗物，左右键点开面板，面板里承载两套 MC 参考模组的玩法：
//     天命（难度/点数/掷命/天赋树/十绝体/机缘/十八烛/五域出身）
//     百世书（功绩结算/里程碑/世代传承/命格书目）。
//
// 【文案怎么落（本模组第 N 次踩同一个坑，写死在这里）】
//   本体 RelicModel：Title = public virtual（可覆写），Description / Flavor = private / 非虚
//   ⇒ 描述只能来自本地化表 relics 的键。本件**不走重打 pck**：
//   反编译件 LocTable 暴露了 public MergeWith()，启动期把 title/description/flavor 三个键
//   直接并进已有 relics 表（见 EnsureLoc）。零包体改动、零重打包。
//   ⚠ 键名必须与基类推导口径一致：GU_BOOK_OF_AGES_RELIC.title / .description / .flavor。
//
// 【图标】
//   复用已随包发布的 gu_config_relic（玉简形制），不新增贴图、不重导 .ctex、不重打包。
//
// 【全员发放走哪条路】
//   GuRelicStartingPatch 的**两份清单**都要加（StarterRelicTypes + CachedStarterTypes，
//   后者才是真正发放的那条；这是本模组犯过的「双清单陷阱」）；
//   另必须在 GuRelicPoolPatch.Postfix 的 Add 列表里进池，否则悬停即抛 RelicModel.Pool 的
//   First() 异常（第 22/37 轮坑）。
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

/// <summary>百世书·天命：所有角色通用的初始遗物，左右键点开命格面板。</summary>
public sealed class GuBookOfAgesRelic : RelicModel
{
    /// <summary>文案键兜底常量。⚠ 实际取 <c>Id.Entry</c>（由类名推导）。</summary>
    public const string KeyBase = "GU_BOOK_OF_AGES_RELIC";

    private static readonly HashSet<string> _injected = new();
    private static bool _locWarned;

    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>复用配置台那枚玉简图（images/relics/gu_config_relic.png）。</summary>
    protected override string IconBaseName => "gu_config_relic";

    public override bool ShowCounter => true;

    /// <summary>角标 = 当前第几世（一世一本，翻书即翻世）。</summary>
    public override int DisplayAmount
    {
        get
        {
            try { BoAState.EnsureGlobalLoaded(); return Math.Max(1, BoAState.Generation); }
            catch { return 1; }
        }
    }

    public override LocString Title
    {
        get { EnsureLoc(); return new LocString("relics", Id.Entry + ".title"); }
    }

    // ── 运行时本地化注入 ──

    /// <summary>把 title / description / flavor 并进运行中的 relics 表（幂等）。</summary>
    public void EnsureLoc()
    {
        string key;
        try { key = Id.Entry; } catch { key = KeyBase; }
        if (string.IsNullOrEmpty(key)) key = KeyBase;
        if (_injected.Contains(key)) return;
        try
        {
            var mgr = LocManager.Instance;
            if (mgr is null) return;                 // 本地化未就绪，下次再试
            LocTable table = mgr.GetTable("relics");
            table.MergeWith(new Dictionary<string, string>
            {
                [key + ".title"] = "百世书·天命",
                [key + ".description"] =
                    "左键或右键点击本遗物，翻开命格书册："
                  + "天命（四档难度·点数·掷命三次·126 条天赋·十绝体·机缘·空窍档）、"
                  + "十八烛（十八道烛火与本命体质）、"
                  + "百世书（功绩结算·里程碑·历代命格书目·转世）。"
                  + "全部进度写入存档目录，退出游戏不丢。",
                [key + ".flavor"] = "一世一页，百世成书。命由天定，书由我写。",
            });
            _injected.Add(key);
            GD.Print("[百世书] 文案已注入 relics 表（" + key + "）");
        }
        catch (Exception e)
        {
            if (_locWarned) return;
            _locWarned = true;
            GD.PrintErr("[百世书] 文案注入失败（不影响开面板）: " + e.Message);
        }
    }

    /// <summary>悬停补充：把面板能干什么直接说清楚（代码直出富文本，不占 loc 键）。</summary>
    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            EnsureLoc();
            var list = new List<IHoverTip>();
            foreach (var t in base.ExtraHoverTips) list.Add(t);
            list.Add(Tip("[b][color=#e8c98a]天 命[/color][/b]"
                + "\n难度四档　顺天应命 8 / 凡尘问道 6 / 逆天争命 4 / 万劫磨道 2"
                + "\n转世加成　每世 +2 点（封顶 +10）"
                + "\n掷命　　　每世 3 次，按剩余点数成套抽出"
                + "\n天赋　　　126 条（含 12 条恶意可返点）"
                + "\n池子　　　体质 20 / 十绝体 11 / 机缘 4"));
            list.Add(Tip("[b][color=#5fd8c8]百 世 书[/color][/b]"
                + "\n功绩　　　每转世 +2，另按已得命格累加"
                + "\n里程碑　　八条（三世 / 十世 / 血染五十 / 三百杀招…）"
                + "\n书目　　　把当前命格存成一册，随时载回"
                + "\n[color=#8a8f9a]Esc 或再点遗物 = 合上书册[/color]"));
            return list;
        }
    }

    /// <summary>
    /// 幂等补发：StarterRelicTypes 只在**开局组建初始遗物**时生效，老存档/已进行中的局面拿不到。
    /// 进房间与走岔各调一次，谁先到谁发（照 GuWanxiangConsoleRelic 的已验证写法）。
    /// </summary>
    internal static void EnsureGranted(IRunState? runState)
    {
        try
        {
            Player? me = runState is null ? null : LocalContext.GetMe(runState);
            if (me is null) return;

            var id = ModelDb.GetId(typeof(GuBookOfAgesRelic));
            if (me.GetRelicById(id) is not null)
            {
                DumpRelicOrder(me);
                EnsureHotkey();
                return;
            }

            var proto = ModelDb.Relic<GuBookOfAgesRelic>();
            if (proto is null) { GD.PrintErr("[百世书] 取不到遗物原型，未发放。"); return; }

            _ = RelicCmd.Obtain(proto.ToMutable(), me);
            GD.Print("[百世书] 已发放「百世书·天命」到遗物栏。");
            DumpRelicOrder(me);
            EnsureHotkey();
        }
        catch (Exception e)
        {
            GD.PrintErr("[百世书] 补发遗物失败（不影响存档）: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static bool _hotkeyWired;

    /// <summary>
    /// 挂 F7 常驻监听（幂等）。遗物栏只有两行，遗物多到 50+ 时「百世书·天命」会被挤出可视区，
    /// 必须有第二个入口，否则小窗口下玩家点不到（R1035 实测）。
    /// </summary>
    internal static void EnsureHotkey()
    {
        if (_hotkeyWired) return;
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            var root = tree?.Root;
            if (root is null) return;
            if (root.GetNodeOrNull("GuBookOfAgesHotkey") is not null) { _hotkeyWired = true; return; }
            root.AddChild(new GuBookOfAgesHotkey { Name = "GuBookOfAgesHotkey" });
            _hotkeyWired = true;
            GD.Print("[百世书] F7 快捷键入口已挂上");
        }
        catch (Exception e) { GD.PrintErr("[百世书] F7 入口挂载失败: " + e.Message); }
    }

    private static bool _orderDumped;

    /// <summary>
    /// 打一次遗物栏顺序（第几位 = 哪件）：实机定位本遗物图标坐标用，一次运行只打一次。
    /// ⚠ 用反射取 Player.Relics，避免绑死某一版实体的属性名（取不到只报一行，不抛）。
    /// </summary>
    private static void DumpRelicOrder(Player me)
    {
        if (_orderDumped) return;
        _orderDumped = true;
        try
        {
            var pi = typeof(Player).GetProperty("Relics");
            if (pi?.GetValue(me) is not System.Collections.IEnumerable seq)
            {
                GD.Print("[百世书] 遗物顺序：取不到 Player.Relics");
                return;
            }
            int i = 0;
            foreach (object? r in seq)
            {
                string e = "?";
                try { e = r is RelicModel rm ? rm.Id.Entry : "?"; } catch { }
                GD.Print("[百世书] 遗物位 " + i + " = " + e);
                i++;
            }
            GD.Print("[百世书] 遗物共 " + i + " 件");
        }
        catch (Exception ex) { GD.PrintErr("[百世书] 打列遗物顺序失败: " + ex.Message); }
    }

    /// <summary>
    /// 富文本悬停条目。⚠ 沿用本模组既有口径（GuArrayAtlasRelic.Tip）：NHoverTipSet.Init
    /// 用 `is HoverTip` 硬过滤，自实现 IHoverTip 会被静默丢弃。
    /// </summary>
    private IHoverTip Tip(string body)
    {
        string key;
        try { key = Id.Entry; } catch { key = KeyBase; }
        var loc = new LocString("relics", key + ".title");
        return new HoverTip(loc, body) { ShouldOverrideTextOverflow = true };
    }
}
