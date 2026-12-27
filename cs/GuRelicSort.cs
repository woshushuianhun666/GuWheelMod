// 蛊界·遗物栏排序（2026-11-30 第 47 轮，与 GuRelicFold.cs 同属「遗物栏整理」功能）
//
// ── 排序的唯低成本正解（学自 DixieRelicSort，也是我们实测唯一不打架的做法）──
//   挂 `NRelicInventory.Add` 的 Postfix，对 `RelicNodes` 按 (rank, 原index) **稳定排序**，
//   然后只对 `GetIndex() != i` 的条目调 `MoveChild`，最后 `QueueRedraw`。
//   全程**不碰模型层**：本体 `_relicNodes` 列表顺序不变，任何数值/掉落/存档零影响。
//   代价（参考模组也认了）：遗物详情屏的左右翻页顺序、手柄焦点邻居顺序仍按「获得顺序」。
//
// ── 为什么挂在 Add 的 Postfix 而不是别处 ──
//   `Add` 是遗物进入栏里的唯一通道（开局 Initialize 里逐个 Add、`OnRelicObtained` 里 Add），
//   每次加完立刻重排 ⇒ 天然幂等，不需要额外监听信号。
//
// ── 与既有补丁的共存（★重要，别改乱）──
//   同一个 `NRelicInventory.Add` 上现在有三个 Postfix，执行顺序：
//     ① GuXianYuanShiAnchorPatch —— 把仙元石 holder Reparent 去金币容器、从遗物栏摘出；
//     ② GuRelicSortPatch（本文件） —— 重排剩下还在栏里的 holder；
//     ③ 本体自己的信号连接（Run 里 Add 内部完成）。
//   ① 先把仙元石挪走，所以本文件重排时它已不在 `_relicNodes` 的可见子节点里，
//   不会出现"MoveChild 把已 reparent 的节点拽回遗物栏"这种破坏。**若将来调整优先级，
//   必须保证 reparent 在重排之前**，否则仙元石会被拽回来。
#nullable enable
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Relics;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 遗物栏排序。★`[HarmonyPriority(Priority.Low)]` 是为了和 <see cref="GuRelicSortPatch"/> 之外的
/// 同落点补丁**固定顺序**：`GuXianYuanShiAnchorPatch`（无优先级，默认 Normal）必须**先**把仙元石
/// Reparent 去金币容器，本补丁（Low，靠后执行）再重排剩余条目。
/// 若两者都按默认 Normal，Harmony 的跨类顺序不保证，极端情况下会出现
/// 「先重排、后 reparent」——虽然结果也能自愈（下一次 Add 会再修），但会闪一下，直接钉死更稳。
/// </summary>
[HarmonyPatch(typeof(NRelicInventory), "Add")]
[HarmonyPriority(Priority.Low)]
public static class GuRelicSortPatch
{
    /// <summary>本体程序集。用来区分「本体遗物」与「模组遗物」。</summary>
    private static readonly Assembly GameAssembly = typeof(RelicModel).Assembly;

    /// <summary>稀有度由高到低（Ancient 最前）。本体 RelicRarity 只有这 8 档，没有「史诗/传说」。</summary>
    private static readonly RelicRarity[] RarityHighFirst =
    [
        RelicRarity.Ancient, RelicRarity.Rare, RelicRarity.Uncommon, RelicRarity.Common,
        RelicRarity.Shop, RelicRarity.Event, RelicRarity.Starter, RelicRarity.None,
    ];

    /// <summary>稀有度由低到高（Starter/None 最前，方便一眼看清哪些是初始白板）。</summary>
    private static readonly RelicRarity[] RarityLowFirst =
    [
        RelicRarity.None, RelicRarity.Starter, RelicRarity.Event, RelicRarity.Shop,
        RelicRarity.Common, RelicRarity.Uncommon, RelicRarity.Rare, RelicRarity.Ancient,
    ];

    /// <summary>卡池优先级：蛊界自己的流派池最前，其后本体各角色池，公共/事件池垫底。</summary>
    private static readonly string[] PoolOrder =
    [
        "IroncladRelicPool", "SilentRelicPool", "DefectRelicPool",
        "NecrobinderRelicPool", "RegentRelicPool", "SharedRelicPool",
        "EventRelicPool", "DeprecatedRelicPool",
    ];

    /// <summary>排序缓存：key = 模式 + 遗物类全名。道痕判定要读文案，缓存避免每次 Add 都重算。</summary>
    private static readonly Dictionary<string, int> RankCache = new(StringComparer.Ordinal);

    public static void Postfix(NRelicInventory __instance, RelicModel relic, bool startsShown)
    {
        try
        {
            if (__instance is null || !GodotObject.IsInstanceValid(__instance)) return;

            // 折叠期间不重排：本体正在藏/展开栏，此时 MoveChild 容易和 FlowContainer 的
            // 布局重算撞在一起（参考模组也在这里直接 return）。
            if (!GuRelicFoldPatch.IsFolded) Reorder(__instance);

            if (startsShown || relic is null) return;

            if (GuRelicUiSettings.FlashNewRelics) Flash(__instance, relic);
            if (GuRelicUiSettings.TempShowWhileFolded) GuRelicFoldPatch.TemporarilyShow(__instance);

            // 数量摘要要跟着涨
            GuRelicFoldPatch.UpdateCaption();
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物排序] 排序失败（不影响游戏）: " + e.Message); }
    }

    /// <summary>Ctrl+T：循环切换排序方式，立刻重排并提示。</summary>
    internal static void CycleSortMode()
    {
        try
        {
            string next = GuRelicSortModes.Next(GuRelicUiSettings.SortMode);
            GuRelicUiSettings.SortMode = next;
            RankCache.Clear();

            var inv = GuRelicFoldPatch.Inventory();
            if (inv is not null) Reorder(inv);
            GuRelicToast.Show("遗物排序：" + GuRelicSortModes.Name(next));
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物排序] 切换排序失败: " + e.Message); }
    }

    private static void Reorder(NRelicInventory inv)
    {
        string mode = GuRelicUiSettings.SortMode;
        if (mode == GuRelicSortModes.Acquired) return;   // 获得顺序＝保持原样，不重排

        var nodes = inv.RelicNodes;
        if (nodes.Count < 2) return;

        // 只处理"真挂在本栏子树里"的 holder：仙元石被 reparent 去金币容器后
        // 仍在 _relicNodes 里，但已不是本栏子节点，MoveChild 会把它拽回遗物栏。
        var live = new List<(NRelicInventoryHolder node, int idx)>();
        for (int i = 0; i < nodes.Count; i++)
        {
            var h = nodes[i];
            if (h is null || !GodotObject.IsInstanceValid(h)) continue;
            if (h.GetParent() != inv) continue;          // 已被重挂去别处（仙元石）→ 跳过
            live.Add((h, i));
        }
        if (live.Count < 2) return;

        // 稳定排序：同 rank 时按原索引，避免每次 Add 都抖动
        var ordered = live
            .OrderBy(t => Rank(t.node, mode))
            .ThenBy(t => t.idx)
            .Select(t => t.node)
            .ToList();

        bool moved = false;
        for (int i = 0; i < ordered.Count; i++)
        {
            var n = ordered[i];
            if (n is null || !GodotObject.IsInstanceValid(n)) continue;
            if (n.GetIndex() != i) { inv.MoveChild(n, i); moved = true; }
        }
        if (moved) inv.QueueRedraw();
    }

    private static int Rank(NRelicInventoryHolder holder, string mode)
    {
        RelicModel? model = null;
        try { model = holder.Relic?.Model; } catch { }
        if (model is null) return 9999;

        string typeName = model.GetType().FullName ?? model.GetType().Name;
        string key = mode + "|" + typeName;
        if (RankCache.TryGetValue(key, out var hit)) return hit;

        int r;
        try
        {
            r = mode switch
            {
                GuRelicSortModes.Rarity => RarityRank(model, RarityHighFirst),
                GuRelicSortModes.RarityDesc => RarityRank(model, RarityLowFirst),
                GuRelicSortModes.Pool => PoolRank(model),
                GuRelicSortModes.Effect => EffectRank(model),
                GuRelicSortModes.Dao => DaoRank(model),
                _ => 0,
            };
        }
        catch { r = 9999; }

        RankCache[key] = r;
        return r;
    }

    private static int RarityRank(RelicModel m, RelicRarity[] order)
    {
        try
        {
            int i = Array.IndexOf(order, m.Rarity);
            return i < 0 ? order.Length : i;
        }
        catch { return order.Length; }
    }

    /// <summary>按卡池：蛊界自己的池排前，其次其他模组的池，最后本体各池按固定顺序。</summary>
    private static int PoolRank(RelicModel m)
    {
        try
        {
            string name = m.Pool?.GetType().Name ?? "";

            // 蛊界自己的流派池 / 角色池：名字带 Dao 前缀或属于本程序集
            if (name.StartsWith("Dao", StringComparison.Ordinal)) return 0;
            if (m.GetType().Assembly != GameAssembly) return 1;

            int i = Array.IndexOf(PoolOrder, name);
            return i < 0 ? 2 + PoolOrder.Length : 2 + i;
        }
        catch { return 9999; }
    }

    /// <summary>按效果类型：一次性用掉的在前，其次召唤物/可叠加/拾取即生效/常驻。</summary>
    private static int EffectRank(RelicModel m)
    {
        try
        {
            if (m.IsUsedUp) return 0;
            if (IsOneShot(m)) return 0;
            if (m.SpawnsPets) return 1;
            if (m.IsStackable) return 2;
            if (m.HasUponPickupEffect) return 3;
            return 4;
        }
        catch { return 4; }
    }

    /// <summary>
    /// 一次性遗物判定（学自 DixieRelicSort 的巧法）：
    /// 本体 `RelicModel.IsUsedUp` 是 `virtual => false`，真正一次性的遗物会在自己类里重写它，
    /// 所以「属性的声明类型不是 RelicModel」＝该遗物重写过 ⇒ 是一次性的。
    /// </summary>
    private static bool IsOneShot(RelicModel m)
    {
        try
        {
            var p = m.GetType().GetProperty("IsUsedUp",
                BindingFlags.Instance | BindingFlags.Public);
            return p is not null && p.DeclaringType != typeof(RelicModel);
        }
        catch { return false; }
    }

    /// <summary>
    /// 按道痕流派排序（蛊界独有，两个参考模组都没有这一档）。
    /// 判定口径：遗物 Id.Entry / 类名 / 中文标题里命中了哪个道名；命中不到排最后。
    /// 前缀匹配按「分词后等值比较」，避免 LI / DU 这类短前缀误命中普通单词。
    /// </summary>
    private static int DaoRank(RelicModel m)
    {
        try
        {
            string text = Text(m);
            var schools = GuDaoHen.Schools;
            for (int i = 0; i < schools.Length; i++)
            {
                string core = GuDaoHen.Core(schools[i]);
                // 先按完整道名（含「道」字）匹配，再按核心字匹配，避免「金道」匹配到「万金油」这类误伤时
                // 至少还有一次更宽松的机会。顺序固定，保证同一遗物每次 rank 相同。
                if (text.Contains(schools[i], StringComparison.Ordinal)) return i;
                if (core.Length > 0 && text.Contains(core, StringComparison.Ordinal)) return 100 + i;
            }

            // 英文前缀：按分词等值比较
            string raw = SafeEntry(m) + "_" + m.GetType().Name;
            foreach (var token in SplitTokens(raw))
            {
                foreach (var kv in GuDaoHen.Prefix)
                {
                    if (!string.Equals(kv.Value, token, StringComparison.OrdinalIgnoreCase)) continue;
                    int idx = Array.IndexOf(schools, kv.Key);
                    if (idx >= 0) return 200 + idx;
                }
            }
            return 9999;
        }
        catch { return 9999; }
    }

    private static string SafeEntry(RelicModel m)
    {
        try { return m.Id.Entry ?? ""; } catch { return ""; }
    }

    private static string Text(RelicModel m)
    {
        string entry = SafeEntry(m);
        string title = "";
        try { title = m.Title?.GetFormattedText() ?? ""; } catch { }
        return entry + "|" + title + "|" + m.GetType().Name;
    }

    private static IEnumerable<string> SplitTokens(string s)
        => s.Split(['_', '-', ' ', '.', '|'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.ToUpperInvariant());

    /// <summary>新遗物图标呼吸闪烁约 5 秒：排序后位置会变，靠闪烁辨认新来的那个。</summary>
    private static void Flash(NRelicInventory inv, RelicModel relic)
    {
        try
        {
            TextureRect? icon = null;
            var nodes = inv.RelicNodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var h = nodes[i];
                if (h is null || !GodotObject.IsInstanceValid(h)) continue;
                if (h.Relic is not null && h.Relic.Model == relic)
                {
                    try { icon = h.Relic.Icon; } catch { }
                    break;
                }
            }
            if (icon is null || !GodotObject.IsInstanceValid(icon)) return;

            var tree = inv.GetTree();
            if (tree is null) return;

            tree.CreateTimer(0.5).Timeout += delegate
            {
                try
                {
                    if (!GodotObject.IsInstanceValid(icon)) return;
                    icon.Modulate = Colors.White;
                    var tw = inv.CreateTween();
                    tw.SetLoops(7);
                    tw.TweenProperty(icon, "modulate:a", 0.15f, 0.35f)
                        .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
                    tw.TweenProperty(icon, "modulate:a", 1f, 0.35f)
                        .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
                    tw.Finished += delegate
                    {
                        try { if (GodotObject.IsInstanceValid(icon)) icon.Modulate = Colors.White; }
                        catch { }
                    };
                }
                catch (Exception e) { GD.PrintErr("[蛊界·遗物排序] 闪烁失败: " + e.Message); }
            };
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物排序] 闪烁失败: " + e.Message); }
    }
}

/// <summary>
/// 第三方 `DixieRelicSort` 的连带伤：它的 `RelicSortPatch.Reorder` 直接对 `RelicNodes` 里每一项
/// 调 `inv.MoveChild`，**没有**「还在不在本栏」的判定；我们的仙元石被 `GuXianYuanShiAnchorPatch`
/// Reparent 去金币容器后仍留在 `_relicNodes` 里 ⇒ 它每 Add 一次就抛一条
/// `ERROR: Child is not a child of this node.`（实测整局 128 条，且有可能把仙元石拽回遗物栏）。
/// 这里给它的 Reorder 挂个 Prefix：只要有任何一个 holder 已经不是本栏子节点，就跳过它这一轮
/// （排序由我们自己的 GuRelicSortPatch 负责，它本来就带同样的判定）。对方模组不在时该补丁不生效。
/// </summary>
[HarmonyPatch]
internal static class GuDixieRelicSortGuardPatch
{
    private static bool _noted;

    private static MethodBase? TargetMethod()
    {
        try
        {
            return AccessTools.Method("DixieRelicSort.RelicSortPatch:Reorder", new[] { typeof(NRelicInventory) });
        }
        catch (Exception e)
        {
            GD.Print("[蛊界·遗物排序] 定位 DixieRelicSort.Reorder 失败（不强求）: " + e.GetType().Name);
            return null;
        }
    }

    /// <summary>没装 DixieRelicSort 就整类跳过（Harmony 会把返回 false 的补丁类静默略过，不报错）。</summary>
    private static bool Prepare() => AccessTools.Method("DixieRelicSort.RelicSortPatch:Reorder") != null;

    private static bool Prefix(NRelicInventory __0)
    {
        try
        {
            if (__0 is null || !GodotObject.IsInstanceValid(__0)) return true;
            var nodes = __0.RelicNodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var h = nodes[i];
                if (h is null || !GodotObject.IsInstanceValid(h)) continue;
                if (h.GetParent() != __0)
                {
                    if (!_noted)
                    {
                        _noted = true;
                        GD.Print("[蛊界·遗物排序] DixieRelicSort 重排已让位：遗物栏里存在被挪走的节点（仙元石），"
                               + "由本模组自己的排序接管，避免 MoveChild 报错把它拽回来");
                    }
                    return false;
                }
            }
        }
        catch { }
        return true;
    }
}