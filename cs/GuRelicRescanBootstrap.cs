// 初始遗物补丁的「延迟补扫」引导（2026-11-29 第29轮）。
//
// ── 为什么必须补扫 ──
// 实测日志（godot.log）：本模组 Initialize 在第 185 行执行，而幽魂魔尊的 DLL 到第 202 行才
// `Loading assembly DLL …YouHunMoZun.dll`。也就是说我们扫描角色时它**还没进 AppDomain**：
//   ① 幽魂魔尊没被接管初始遗物 ⇒ 没仙窍 ⇒ 修为结算前置条件不满足 ⇒ 「一直没有修为」；
//   ② 「一转杀道杀蛊」那套初始牌按角色识别发放，同一原因也没了。
// 无极魔尊所在的 ExampleMod 恰好排在前面加载，所以只有它正常。
//
// ── 做法 ──
// 挂一根轻量 Node 到场景树，逐帧尝试 `PatchConcrete`（它已改为幂等：`_patched` 集合去重），
// 直到「连续若干帧没有新增接管」或达到上限帧数才自拆。
// 这样既不依赖模组加载顺序，也不会重复打补丁。
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>把延迟补扫挂到场景树根节点。</summary>
internal static class GuRelicRescanBootstrap
{
    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null)
            {
                GD.PrintErr("[蛊界遗物] 无场景树，延迟补扫跳过（后加载模组角色可能没初始遗物）");
                return;
            }
            var probe = new GuRelicRescanProbe { Name = "GuRelicRescanProbe" };
            probe.Bind(harmony);
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print("[蛊界遗物] 延迟补扫钩子已挂载（等待后续模组加载完再扫一遍）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 延迟补扫挂载失败: " + e.Message); }
    }
}

/// <summary>逐帧重扫；连续多帧无新增即自拆。Godot 派生类必须 partial 且不能嵌套。</summary>
public sealed partial class GuRelicRescanProbe : Node
{
    private HarmonyLib.Harmony? _harmony;
    private int _frames;
    private int _lastCount = -1;
    private int _stillFrames;

    /// <summary>最多等这么多帧（约 10 秒 @60fps）。</summary>
    private const int MaxFrames = 600;

    /// <summary>连续这么多帧没有新增接管就认为扫全了。</summary>
    private const int StillLimit = 90;

    internal void Bind(HarmonyLib.Harmony harmony) => _harmony = harmony;

    public override void _Process(double delta)
    {
        try
        {
            if (_harmony is null) { QueueFree(); return; }

            // 前几帧先不扫：给后续模组 DLL 加载留时间
            if (++_frames < 5) return;

            GuRelicStartingPatch.PatchConcrete(_harmony);
            int now = GuRelicStartingPatch.PatchedCount;

            if (now == _lastCount)
            {
                if (++_stillFrames >= StillLimit)
                {
                    GD.Print("[蛊界遗物] 延迟补扫完成，共接管 " + now + " 个角色");
                    QueueFree();
                }
            }
            else
            {
                _lastCount = now;
                _stillFrames = 0;
            }

            if (_frames > MaxFrames)
            {
                GD.Print("[蛊界遗物] 延迟补扫达上限，共接管 " + now + " 个角色");
                QueueFree();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界遗物] 延迟补扫异常: " + e.Message);
            QueueFree();
        }
    }
}