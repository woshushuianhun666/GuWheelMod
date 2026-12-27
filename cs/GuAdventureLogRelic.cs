// ─────────────────────────────────────────────────────────────────────────────
//  蛊界纪事·冒险日志 遗物（R1037 · 2026-12-26）
//
// 【用户口径（原话）】
//   「蛊界万象里的冒险日志，冒险日记，战斗日志和日记，独立出来单独做成一个
//     所有角色通用初始遗物。」「你独立出来就可以别管了」。
//   ⇒ 一件 Rarity=Starter 的遗物，左右键点开**纯日志面板**，
//     不经过蛊界万象控制台那层外壳（原来是 F1 开面板再点「冒险日志」页签）。
//
// 【数据从哪来】
//   ① 首选：蛊界万象的日志后端 GuWanxiang.Systems.Journal（public static）。
//      它是**跨程序集 public**，但我方刻意不引用 GuWanxiang.dll（模组没装也要能加载），
//      故一律走反射，取不到就静默退化——绝不抛异常（遗物点击链一抛就整栏失误）。
//   ② 兜底：我方自己的 GuJournal（同程序集 internal，直接调），
//      记录出牌/金币/药水/商店/战斗胜利/休息/事件选项，落盘 user://gu_journal.jsonl。
//
// 【文案怎么落（本模组的老坑，写死在这里）】
//   本体 RelicModel：Title 是 public virtual（可覆写），Description / Flavor 不可覆写
//   ⇒ 描述只能来自本地化表 relics 的键。本件**不重打 930MB 的 pck**：
//   用反编译件里 public 的 LocTable.MergeWith()，运行期把三个键并进 relics 表（见 EnsureLoc）。
//   ⚠ 键名必须与基类推导口径一致：GU_ADVENTURE_LOG_RELIC.title / .description / .flavor。
//
// 【图标】
//   复用已随包发布的 gu_zhen_ren_relic_chun_qiu_chan（春秋蝉——记春秋、载过往，
//   与「纪事」同义），不新增贴图、不重导 .ctex、不重打包。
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

/// <summary>蛊界纪事·冒险日志：所有角色通用的初始遗物，左右键点开日志面板。</summary>
public sealed class GuAdventureLogRelic : RelicModel
{
    /// <summary>文案键兜底常量。⚠ 实际取 <c>Id.Entry</c>（由类名推导）。</summary>
    public const string KeyBase = "GU_ADVENTURE_LOG_RELIC";

    private static readonly HashSet<string> _injected = new();
    private static bool _locWarned;

    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>春秋蝉：记春秋、载过往——「纪事」的意象。</summary>
    protected override string IconBaseName => "gu_zhen_ren_relic_chun_qiu_chan";

    public override bool ShowCounter => false;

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
                [key + ".title"] = "蛊界纪事·冒险日志",
                [key + ".description"] =
                    "左键或右键点击本遗物，翻开蛊界纪事："
                  + "逐幕逐节点记着金币收支、体力涨落、获得与移除的卡、买到的遗物与药水、"
                  + "事件与篝火的选择；每场战斗按「第几回合、谁打了哪张牌、体力怎么变」逐步留痕。"
                  + "全文可一键复制、导出成 txt。",
                [key + ".flavor"] = "春秋一蝉，载尽来路。走过的每一步，都有人替你记着。",
            });
            _injected.Add(key);
            GD.Print("[纪事] 文案已注入 relics 表（" + key + "）");
        }
        catch (Exception e)
        {
            if (_locWarned) return;
            _locWarned = true;
            GD.PrintErr("[纪事] 文案注入失败（不影响开面板）: " + e.Message);
        }
    }

    /// <summary>悬停补充：把面板能干什么直接说清楚（代码直出富文本，不占 loc 键）。</summary>
    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            EnsureLoc();
            var list = new List<IHoverTip>();
            try
            {
                foreach (var t in base.ExtraHoverTips) list.Add(t);
            }
            catch { }
            list.Add(Tip("[b][color=#e8c98a]蛊 界 纪 事[/color][/b]"
                + "\n路线　　　逐幕逐节点的金币／体力／往返"
                + "\n得失　　　拿到与移除的卡、遗物、药水"
                + "\n抉择　　　事件选项、篝火选择"
                + "\n战斗　　　按回合记：谁打了哪张牌、体力怎么变"
                + "\n[color=#8a8f9a]左键或右键翻开　·　Esc 合上　·　可复制／导出全文[/color]"));
            return list;
        }
    }

    /// <summary>
    /// 幂等补发：StarterRelicTypes 只在**开局组建初始遗物**时生效，老存档/已进行中的局面拿不到。
    /// 进房间与走岔各调一次，谁先到谁发（照 GuBookOfAgesRelic / GuWanxiangConsoleRelic 的已验证写法）。
    /// </summary>
    internal static void EnsureGranted(IRunState? runState)
    {
        try
        {
            Player? me = runState is null ? null : LocalContext.GetMe(runState);
            if (me is null) return;

            var id = ModelDb.GetId(typeof(GuAdventureLogRelic));
            if (me.GetRelicById(id) is not null) return;   // 已有，不重复发

            var proto = ModelDb.Relic<GuAdventureLogRelic>();
            if (proto is null) { GD.PrintErr("[纪事] 取不到遗物原型，未发放。"); return; }

            _ = RelicCmd.Obtain(proto.ToMutable(), me);
            GD.Print("[纪事] 已发放「蛊界纪事·冒险日志」到遗物栏。");
        }
        catch (Exception e)
        {
            GD.PrintErr("[纪事] 补发遗物失败（不影响存档）: " + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>
    /// 富文本悬停条目。
    /// ⚠ 沿用本模组既有口径（GuArrayAtlasRelic.Tip）：NHoverTipSet.Init 用 `is HoverTip` 硬过滤，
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

    /// <summary>遗物被点击：开合日志面板。</summary>
    internal static void TogglePanel(Node? holder)
    {
        try { GuAdventureLogPanel.Toggle(holder); }
        catch (Exception e) { GD.PrintErr("[纪事] 打开面板失败: " + e.GetType().Name + " " + e.Message); }
    }
}