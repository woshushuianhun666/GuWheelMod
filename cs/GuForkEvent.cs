// 蛊界岔路·选幕事件：进每一幕前弹一次，让玩家选「原版该幕」还是「蛊界该幕」。
// 只借参考模组（Act Like It 2）的思路，代码全部自写。
//
// 零美术上线说明：事件配图 EventModel.InitialPortraitPath 是 private 不可覆写，
// 缺图会让预加载把路径标为失败、随后取贴图抛 AssetLoadException。
// 故配图由 GuForkPatches.GuForkPortraitPatch 在运行时程序化生成，并把配图路径
// 从 GetAssetPaths 里剔除（见同文件）。
#nullable enable
namespace GuWheelMod;

using System.Threading;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;

/// <summary>
/// 岔路事件。本体 EventRoom 会要求传入 canonical 实例，选项回调跑在可变实例上，
/// 因此回调里只调 Session 与 SetEventFinished，不碰静态状态。
/// </summary>
public sealed class GuForkEvent : EventModel
{
    /// <summary>本模组接管的最后幕位（0 基）＝第 14 幕。</summary>
    public const int MaxForkActIndex = GuCampaign.TotalActs - 1;

    /// <summary>选完后的收尾文案（走 events 表，键名照本体 pages.X.description 结构）。</summary>
    private LocString DoneText => L10NLookup(Id.Entry + ".pages.DONE.description");

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        // 十四幕共用一套选项：不再按幕位分 A/B/C 文案，
        // 标题只用「原定之路 / 入蛊界舆图 / 直面建筑师」三套常量键，
        // 避免每加一幕就要补一次本地化。
        var list = new List<EventOption>(3);
        list.Add(new EventOption(this, MakeChoice(GuForkOutcome.Vanilla),
            GuForkLoc.OrigOptionKey(GuForkSession.TargetActIndex)));
        // ★2026-12-23：幕名就是五域九天，选项要把「第 N 幕 · 域/天」念出来，
        //   键由 GuForkLoc 运行时注入（注入失败自动退回通用键，不影响开局）。
        list.Add(new EventOption(this, MakeChoice(GuForkOutcome.GuAct),
            GuForkLoc.GuOptionKey(GuForkSession.TargetActIndex)));
        if (GuForkSession.CanChooseArchitect)
        {
            list.Add(new EventOption(this, MakeChoice(GuForkOutcome.Architect), "GU_FORK_ANY_ARCH"));
        }
        return list;
    }

    private Func<Task> MakeChoice(GuForkOutcome outcome)
    {
        var self = this;
        return () =>
        {
            GuForkSession.Complete(outcome);
            self.SetEventFinished(self.DoneText);
            return Task.CompletedTask;
        };
    }
}

/// <summary>岔路的选择结果。</summary>
internal enum GuForkOutcome
{
    /// <summary>走本体原版该幕。</summary>
    Vanilla = 0,

    /// <summary>该幕换成蛊界幕。</summary>
    GuAct = 1,

    /// <summary>不进幕，直接闯建筑师（本体正统终局事件 TheArchitect）。</summary>
    Architect = 2
}

/// <summary>
/// 一次选幕的会话：事件回调与 EnterAct 劫持之间的桥。
/// 选项回调在 Godot 主线程执行，但为避免在 UI 点击栈上直接换幕，
/// 统一用 Begin 时捕获的 SynchronizationContext 投递回主线程再放行。
/// </summary>
internal static class GuForkSession
{
    private static TaskCompletionSource<bool>? _tcs;
    private static SynchronizationContext? _ctx;

    /// <summary>本次岔路要决定的是第几幕（0 基）。</summary>
    public static int TargetActIndex { get; private set; }

    /// <summary>本次岔路的选择结果。</summary>
    public static GuForkOutcome Outcome { get; private set; }

    /// <summary>玩家是否选了蛊界幕。</summary>
    public static bool ChoseGuAct => Outcome == GuForkOutcome.GuAct;

    /// <summary>玩家是否选了直面建筑师。</summary>
    public static bool ChoseArchitect => Outcome == GuForkOutcome.Architect;

    /// <summary>
    /// 「直面建筑师」的开放口径（对齐参考模组 Act Like It 2 的 CanChooseVictory）：
    /// 0 基幕位 ≥ 3，也就是**第 3 幕之后**每一幕的岔路才有这一条。
    /// </summary>
    public static bool CanChooseArchitect => TargetActIndex >= 3;

    public static void Begin(int actIndex)
    {
        TargetActIndex = actIndex;
        Outcome = GuForkOutcome.Vanilla;
        _ctx = SynchronizationContext.Current;
        _tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public static void Complete(GuForkOutcome outcome)
    {
        Outcome = outcome;
        var tcs = _tcs;
        if (tcs == null) return;
        void Set() => tcs.TrySetResult(true);
        if (_ctx != null) _ctx.Post(_ => Set(), null);
        else Set();
    }

    public static async Task WaitForChoiceAsync()
    {
        var tcs = _tcs;
        if (tcs == null) return;
        // 故意不写 ConfigureAwait(false)：必须让续接回到 Begin 时捕获的 Godot 主线程上下文，
        // 否则后面 EnterAct 里的淡入淡出/建房会在子线程调 Godot API，直接崩。
        await tcs.Task;
    }

    public static void End()
    {
        _tcs = null;
        _ctx = null;
    }
}
