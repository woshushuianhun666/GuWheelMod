// 蛊界·法阵挂载定位的共享实现（2026-12-01 新增）。
//
// ── 为什么要有这个文件（两次「看不见」换来的）──
// 三套盘原本都是「挂到 NCreature 节点下 + MoveChild(this, 0) + ZIndex = -1」，
// 想做成"画在角色贴图背后"。但用户实测：只要摆位设成 under_player，**三套盘全部看不见**
// （日志三条 `已挂到角色脚下（parent=Creature）` 都在，画面上却没有）。
//
// 根因判断（Godot 绘制模型）：
//   · 子节点的 ZIndex = -1 是"画在**父节点自身**之前"，并不是"画在整个场景里更靠下"，
//     一旦父节点或其祖先有自己的绘制/CanvasGroup，子节点就被压到看不见的地方；
//   · 而且挂在 Creature 下，半径会乘上父节点/祖先的 scale，
//     角色贴图是 480×852 的大图，缩放关系一复杂，半径就完全不可控。
//
// 现在的做法（更稳）：
//   ① 节点挂在 **NCombatRoom**（战斗房间）下，不进角色节点 ⇒ 不吃角色的缩放与裁剪；
//   ② ZIndex 交给房间，取一个**低于 UI、高于战场**的值；
//   ③ 每帧把「角色的全局坐标」换算成房间局部坐标，把盘挪到角色脚底下方一点。
//   ⇒ 盘的尺寸只由自己的半径决定，位置只由换算决定，两个变量彻底解耦。
//
// 这也顺带解释了为什么「左上角 / 战场正中」两种模式一直正常：那两种本来就是挂房间的。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuBoardAnchor
{
    /// <summary>画在战场之上、UI 之下的图层。</summary>
    internal const int BoardZIndex = 2;

    /// <summary>
    /// 把节点挂到战斗房间末尾（画在角色与怪物之上）。
    /// 已在房间下则不重复搬动。
    /// </summary>
    internal static bool AttachToRoom(Node2D node)
    {
        try
        {
            var room = NCombatRoom.Instance;
            if (room is null || !GodotObject.IsInstanceValid(room)) return false;
            if (ReferenceEquals(node.GetParent(), room)) return true;

            var prev = node.GetParent();
            if (prev is not null) { try { prev.RemoveChild(node); } catch { } }
            room.AddChild(node);
            try { room.MoveChild(node, room.GetChildCount() - 1); } catch { }
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[法阵] 挂到战斗房间失败: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 把节点的 Position 设成「角色脚下」对应的房间局部坐标。
    /// <paramref name="downOffset"/> 是相对角色原点往下挪的像素（让盘落在脚底而非腰上）。
    /// </summary>
    internal static bool FollowCreature(Node2D node, Player? player, float downOffset)
    {
        try
        {
            var room = NCombatRoom.Instance;
            if (room is null || !GodotObject.IsInstanceValid(room)) return false;
            if (player?.Creature is null) return false;

            var creature = room.GetCreatureNode(player.Creature);
            if (creature is null || !GodotObject.IsInstanceValid(creature)) return false;

            Vector2 world = creature.GetGlobalTransform().Origin + new Vector2(0f, downOffset);
            Vector2 local = world;
            if (node.GetParent() is CanvasItem ci)
            {
                try { local = ci.GetGlobalTransform().AffineInverse() * world; } catch { }
            }
            node.Position = local;
            return true;
        }
        catch { return false; }
    }
}