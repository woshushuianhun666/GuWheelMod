// 启动钩子：等模型库就绪后为全部卡牌建道属映射。
//
// ModelDb.Init 在模组加载之后才跑，所以不能在 ModInitializer 里直接取 ModelDb.AllCards。
// 这里用一根 Node 挂到场景树，每帧尝试一次 DaoAutoMap.EnsureBuilt()，建成即自拆。
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>挂一个轻量 Node 到根节点，逐帧等待模型库就绪后自动建表。</summary>
internal static class DaoAutoMapBootstrap
{
    internal static void Attach()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null) { GD.PrintErr("[道痕] 无场景树，自动建表延后到首次查询"); return; }
            var probe = new DaoAutoMapProbe();
            probe.Name = "GuDaoAutoMapProbe";
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print("[道痕] 自动建表钩子已挂载（等待模型库就绪）");
        }
        catch (Exception e) { GD.PrintErr("[道痕] 自动建表钩子挂载失败: " + e.Message); }
    }
}

/// <summary>逐帧探测；建成后自我移除。Godot 派生类必须 partial 且不能嵌套。</summary>
public sealed partial class DaoAutoMapProbe : Node
{
    private int _frames;
    private bool _counting;

    // ★2026-11-29 第43轮：确认探针真的进了场景树、真的开始逐帧跑。
    //   第42轮实测：日志停在 `[道痕] 卡→道 映射载入 744 条` 之后 0 行，
    //   连 `开始分帧建表` 都没有 ⇒ 怀疑 CallDeferred(AddChild) 没落地。
    public override void _Ready()
    {
        GD.Print("[道痕] 建表探针已进入场景树（_Ready）");
    }

    public override void _Process(double delta)
    {
        try
        {
            _frames++;
            if (_frames == 1 || _frames == 30 || _frames == 120)
                GD.Print("[道痕] 建表探针第 " + _frames + " 帧：Built=" + DaoAutoMap.Built +
                         " 已处理=" + DaoAutoMap.ProcessedCount);

            if (DaoAutoMap.Built) { QueueFree(); return; }

            if (DaoAutoMap.BuildStarted && !_counting) { _frames = 0; _counting = true; }

            DaoAutoMap.EnsureBuilt();

            if (DaoAutoMap.Built) { QueueFree(); return; }
            if (_frames > 1200)
            {
                GD.PrintErr("[道痕] 自动建表超时（已处理 " + DaoAutoMap.ProcessedCount +
                            " 张），将改用首次查询时建表");
                QueueFree();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[道痕] 自动建表探测异常: " + e.Message);
            QueueFree();
        }
    }
}