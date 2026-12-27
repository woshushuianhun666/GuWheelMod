// 仙元石遗物图标挪到金币旁边（用户 2026-11-27：「把仙元石的遗物位置图标设置在金币旁边，其他不需要改」）。
// 做法：挂 NRelicInventory.Add 的 Postfix（与用户自写的 GuShijueRelicZoomPatch 同落点），
// 发现加入的是仙元石遗物时，把它的 holder 从遗物栏 Reparent 到顶栏金币容器
// （TopBarGold 本身是 HBoxContainer，AddChild 后自动排在金币右侧，天然「在旁边」）。
// 每局重进遗物栏会重新 Add → 每次都会被挪过去，天然幂等；老档补发路径同样生效。
// ⚠ 绝不能 patch NRelicInventoryHolder._Ready（NButton._Ready 对非 NButton 会抛异常，同放大补丁注释）。
#nullable enable
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Relics;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(NRelicInventory), "Add")]
public static class GuXianYuanShiAnchorPatch
{
    public static void Postfix(NRelicInventory __instance, RelicModel relic)
    {
        try
        {
            if (relic is not GuXianYuanShiRelic) return;

            // 找到刚加入的那只遗物节点（照 GuShijueRelicZoomPatch 的写法遍历 RelicNodes）
            NRelicInventoryHolder? holder = null;
            var nodes = __instance.RelicNodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var h = nodes[i];
                if (h is not null && GodotObject.IsInstanceValid(h)
                    && h.Relic is not null && h.Relic.Model == relic)
                { holder = h; break; }
            }
            if (holder is null) return;

            var gold = MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi?.TopBar?.Gold;
            if (gold is null || !GodotObject.IsInstanceValid(gold)) return;
            if (holder.GetParent() == gold) return;   // 已在金币旁

            // 顶栏图标较小：把 68 槽压到 48，内部图标锚满铺随容器缩放（KeepAspectCentered 不变形）
            holder.CustomMinimumSize = new Vector2(48, 48);
            holder.Size = new Vector2(48, 48);
            holder.Reparent(gold, keepGlobalTransform: false);

            // 2026-11-28 用户反馈「鼠标点到仙元石上还是显示金币：你所拥有的金币数，他是高塔中的货币」。
            // 根因：holder 被 Reparent 进金币容器后成了 NTopBarGold 的子节点，两者都是 NClickableControl。
            // 悬停子节点时父容器的 MouseEntered 也成立 → 金币的 MONEY_POUCH 提示与仙元石提示同时抢位。
            // 处理：把 holder 自身的鼠标过滤强制设为 Stop —— 只有 Stop 才会真正截获悬停，
            // 使父级金币容器收到 MouseExited 并撤掉自己的提示；Pass/Ignore 会让悬停穿透到金币。
            // 这样鼠标停在仙元石上弹出的就是仙元石遗物自己的标题与描述，金币本身的提示不受影响。
            holder.MouseFilter = Control.MouseFilterEnum.Stop;
            MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.Remove(gold);

            GD.Print("[蛊界货币] 仙元石遗物图标已挪到金币旁边（悬停已独占）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界货币] 挪仙元石图标失败（不影响游戏）: " + e.Message);
        }
    }
}
