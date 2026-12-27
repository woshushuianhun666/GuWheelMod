// R197（2026-12-16）火堆「炼蛊」入口（用户需求：火堆要出现这些炼法，且**不消耗火堆行动次数**）。
//
// ★"不消耗次数"是怎么做到的（0.115 本体逐行核实，不是猜的）：
//   RestSiteSynchronizer.ChooseOption(player, optionIndex) 原文关键流：
//       bool flag = await option.OnSelect();
//       if (!flag) return false;          // ← 返回 false ⇒ 不写 RestSiteChoices、不 RemoveAt、不 Clear
//       ...RestSiteChoices.Add(option.OptionId);
//       if (Hook.ShouldDisableRemainingRestSiteOptions(...)) restSite.options.Clear();
//       else restSite.options.RemoveAt(optionIndex);
//       if (restSite.options.Count == 0) completionTaskSource.SetResult();
//   另 NRestSiteRoom.ExtinguishFireIfAble() 首行守卫
//       if (RestSiteSynchronizer.GetLocalOptions().Count > 0 || !_restSiteLighting.Visible) return;
//   ⇒ 选项列表没被清空 ⇒ **火不熄、不播熄灭火堆音效、选项重刷后可继续选**。
//   所以本类 OnSelect() 开完面板一律 return false。
//   本体自己就用这个语义处理"锻造但没有可锻造的牌"，不是我们发明的旁门。
//
// ★只注入**一个**入口（六法在 GuLianPanel 里再选）：
//   NRestSiteRoom.UpdateRestSiteOptions() 会把 Options 逐个做成 NRestSiteButton 塞进
//   _choicesContainer 排版，默认只有 2 项；一口气塞 6 项有挤出屏幕的风险，故走"一个入口＋自绘面板"。
//
// ★OptionId 必须全局唯一：RestSiteOption.Equals 按 (OptionId, Owner) 判等，
//   同一火堆里同 OptionId 只会存在一项 ⇒ 六法绝不能各占一个 OptionId。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;

namespace GuZhenRenWujiGuzhenrenChar;

internal sealed class GuLianRestSiteOption : RestSiteOption
{
    internal GuLianRestSiteOption(Player owner) : base(owner) { }

    public override string OptionId => GuLianLoc.OptionId;

    /// <summary>有卡或有遗物就允许点开（空牌组也能进来看一眼，面板里自己会提示无可炼之物）。</summary>
    public override bool IsEnabled
    {
        get
        {
            try { return GuLianSystem.Enabled; } catch { return false; }
        }
    }

    /// <summary>图标：复用装机包里已有的天道路遗物图，零新素材、不需重导 pck。</summary>
    internal const string IconResPath = "res://images/relics/gu_tian_dao_relic.png";

    public override IEnumerable<string> AssetPaths => new List<string> { IconResPath };

    /// <summary>★返回 false ⇒ 本体不扣火堆行动次数（详见文件头）。</summary>
    public override async Task<bool> OnSelect()
    {
        try
        {
            // 等一帧再开：本体选完会先 HideChoices/重刷选项，同一帧塞 CanvasLayer 容易被转场盖住
            await Task.Yield();
            GuLianPanel.OpenAuto();
            GD.Print("[炼蛊] 火堆入口点开（不消耗火堆行动次数）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 火堆入口打开失败: " + e.Message);
        }
        return false;   // ★核心：不消耗次数
    }

    public override Task DoLocalPostSelectVfx(CancellationToken ct = default(CancellationToken))
    {
        return Task.CompletedTask;
    }
}
