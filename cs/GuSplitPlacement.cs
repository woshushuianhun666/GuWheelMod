// 战斗中新 spawn 的怪物（天道分裂子体等）的避让摆位（2026-12-13 第68轮）。
//
// ── 为什么必须自己摆 ──
// 本体 NCombatRoom.AddCreature（gameproj\src\Core\Nodes\Rooms\NCombatRoom.cs:543-561）里：
//     if (creature.SlotName != null) { ... nCreature.GlobalPosition = EncounterSlots.GetNode<Marker2D>(slot).GlobalPosition; }
// ⇒ **SlotName 为 null 时本体完全不给它落点**，节点就停在 _enemyContainer 的原点上。
// 而普通遭遇战没有声明 SlotNames，EncounterModel.GetNextSlot（EncounterModel.cs:241）
// 无空槽时返回 **string.Empty** ⇒ 我方原来 `if (!string.IsNullOrEmpty(s)) slot = s;` 过滤成 null
// ⇒ 两只（乃至三只）子体全部叠在同一点 ＝ 用户实测「复活位置都重叠了」。
// ⇒ 也不能为了让它摆位而硬塞假槽位名：EncounterSlots == null 时本体直接 throw（:559）。
//
// ── 银狼的同源做法（逐行读过，已核实） ──
// SwarmDisasterPositionPatch.cs:7  `[HarmonyPatch(typeof(NCombatRoom), "AddCreature")]` + Postfix
//   → SwarmDisaster.PositionChild(creature)（SwarmDisaster.cs:462-500）：
//     1) 先把节点放到母体 GlobalPosition（快照 Capture 时存的，:433）
//     2) 取自己 Hitbox.GetGlobalRect()
//     3) occupied = 其它所有存活单位的 Hitbox.GetGlobalRect()
//     4) arena = SwarmSpawnPlacement.EnemyArena(viewport.GetVisibleRect(), 玩家方矩形)
//     5) Position = Origin + SwarmSpawnPlacement.FindOffset(body, occupied, arena, side)
//     6) Positioned 标记 ⇒ 只算一次
// 子体在 CreateCreature 时就登记进字典，所以 AddCreature 的 Postfix 认得它。
// 本文件是同一骨架的自有实现（不抄银狼 dll，只借思路）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 待摆位登记表 ＋ 避让算法。
/// 用法：先 <see cref="Register"/>（在 CreatureCmd.Add 之前），
/// 本体建好节点后 <see cref="GuSplitAddCreaturePatch"/> 的 Postfix 自动调 <see cref="Place"/>。
/// </summary>
internal static class GuSplitPlacement
{
    private sealed class Entry
    {
        internal Vector2 Origin;      // 期望的落点基准（＝母体当时的 GlobalPosition）
        internal bool HasOrigin;      // 母体节点当时取不到位置时，退回节点当前位置
        internal int Side;            // -1 先往左试探，+1 先往右（银狼 index0/1 分别一个方向）
        internal bool Done;           // 只摆一次（银狼 Positioned 同义）
    }

    // ★用 Creature 作 key：本体 Creature 是引用类型，默认引用相等，正是我们要的。
    private static readonly Dictionary<Creature, Entry> Pending = new();

    /// <summary>登记一只即将加入战斗的怪物，要求按避让算法摆位。</summary>
    internal static void Register(Creature c, Vector2 origin, bool hasOrigin, int side)
    {
        try
        {
            if (c is null) return;
            // 防泄漏：正常都会被消费掉，异常路径可能残留，超量就整体清一次
            if (Pending.Count > 64) Pending.Clear();
            Pending[c] = new Entry { Origin = origin, HasOrigin = hasOrigin, Side = side };
        }
        catch (Exception e) { GD.PrintErr("[天道摆位] 登记失败: " + e.Message); }
    }

    /// <summary>清空登记（战斗结束时调用，避免跨场残留）。</summary>
    internal static void Clear()
    {
        try { Pending.Clear(); } catch { }
    }

    /// <summary>
    /// 由 NCombatRoom.AddCreature 的 Postfix 调用：把登记过的怪物挪到不与其他单位重叠的位置。
    /// 任何一步失败都只是"这次没挪开"，绝不影响战斗流程。
    /// </summary>
    internal static void Place(Creature creature)
    {
        try
        {
            if (creature is null) return;
            if (!Pending.TryGetValue(creature, out Entry? e)) return;   // 不是我们生成的怪，不管
            if (e is null) return;
            if (e.Done) { Pending.Remove(creature); return; }

            NCreature? node = creature.GetCreatureNode();
            if (node is null) return;   // 节点还没建好（TestMode 等），留给下一次

            // ① 先落到期望基准点（母体原位）
            Vector2 origin = e.HasOrigin ? e.Origin : node.GlobalPosition;
            node.GlobalPosition = origin;

            // ② 自身矩形（优先 Hitbox，退化到 Visuals.Bounds，再退化到自身矩形）
            Rect2 body = BodyRectOf(node);

            // ③ 已占据矩形：其它所有存活单位（含玩家方，玩家方另外还用来算 arena）
            var occupied = new List<Rect2>();
            try
            {
                var cs = creature.CombatState;
                if (cs is not null)
                {
                    foreach (var other in cs.Creatures)
                    {
                        if (other is null || ReferenceEquals(other, creature)) continue;
                        if (!other.IsAlive) continue;
                        var n = other.GetCreatureNode();
                        if (n is null) continue;
                        occupied.Add(BodyRectOf(n));
                    }
                }
            }
            catch { /* 取不到 occupied 就按空集处理，退化为"照偏移量摆" */ }

            // ④ 可用战场矩形（视口右半，并扣掉玩家方占到的最右边界）
            Rect2 arena = EnemyArena(node, creature);

            // ④b 身体比活动区还大 ⇒ 先等比缩小再重算矩形（否则 clamp 也塞不进去，只能出屏）
            try
            {
                float fitX = arena.Size.X / Max(1f, body.Size.X);
                float fitY = arena.Size.Y / Max(1f, body.Size.Y);
                float fit = Min(1f, Min(fitX, fitY) * 0.92f);
                if (fit < 0.98f && fit > 0.05f)
                {
                    float cur = node.Scale.X <= 0.01f ? 1f : node.Scale.X;
                    float target = Max(0.10f, cur * fit);
                    node.SetScaleAndHue(target, 0f);
                    body = BodyRectOf(node);
                    GD.Print("[天道摆位] 召唤体超区，缩放 " + cur.ToString("0.00") + " → " + target.ToString("0.00"));
                }
            }
            catch { }

            // ⑤ 求避让偏移并落位
            Vector2 off = FindOffset(body, occupied, arena, e.Side);
            node.GlobalPosition = origin + off;
            e.Done = true;
            Pending.Remove(creature);

            GD.Print("[天道摆位] " + creature.Name + " 原位 ("
                     + Math.Round(origin.X) + "," + Math.Round(origin.Y) + ") → 偏移 ("
                     + Math.Round(off.X) + "," + Math.Round(off.Y) + ")，已占位 "
                     + occupied.Count + " 个");

            // ★2026-12-20 R579（用户：「尊者召唤的尊者怪物也会出在屏幕外面」）：
            //   Postfix 当刻节点刚 AddChild，父容器布局与入场 tween 都还没跑完，
            //   此刻算出的落点会被后续 tween/布局覆盖 ⇒ 等 3 帧再校正一次，只做「夹进视口」。
            ScheduleClamp(creature, 3);
        }
        catch (Exception ex) { GD.PrintErr("[天道摆位] 失败: " + ex.Message); }
    }

    // ───────────────────────── 以下算法与银狼 SwarmSpawnPlacement 同构 ─────────────────────────

    /// <summary>
    /// 敌方活动区（银狼 EnemyArena 同源常量）：
    /// x0 = max(视口 X + 宽×0.52, 玩家方矩形最右 + 60)，
    /// y0 = 视口 Y + 高×0.08，w = 视口右端 − 宽×0.025 − x0，h = 高×0.72。
    /// </summary>
    private static Rect2 EnemyArena(NCreature node, Creature creature)
    {
        Rect2 vp = default;
        try { vp = ((Node)node).GetViewport().GetVisibleRect(); } catch { }
        if (vp.Size.X < 2f || vp.Size.Y < 2f)
            vp = new Rect2(0f, 0f, 1920f, 1080f);   // 兜底：拿不到视口时按全屏算

        float minX = vp.Position.X + vp.Size.X * 0.52f;
        try
        {
            var cs = creature.CombatState;
            if (cs is not null)
            {
                foreach (var p in cs.Creatures)
                {
                    if (p is null || !p.IsAlive) continue;
                    if (!p.IsPlayer) continue;
                    var n = p.GetCreatureNode();
                    if (n is null) continue;
                    float right = BodyRectOf(n).End.X + 60f;
                    if (right > minX) minX = right;
                }
            }
        }
        catch { }

        float x = minX;
        float y = vp.Position.Y + vp.Size.Y * 0.08f;
        float w = Max(1f, vp.End.X - vp.Size.X * 0.025f - x);
        float h = vp.Size.Y * 0.72f;
        return new Rect2(x, y, w, h);
    }

    /// <summary>
    /// 在候选偏移里挑第一个「完全落在活动区内 ＆ 与已占位重叠度 ≤ 2/3」的；
    /// 全都不合格则退化为打分最小者（重叠 ＋ 出界惩罚 ＋ 距离微权重）。
    /// 返回**偏移量**（相对 body.Position），所以可以直接加到 GlobalPosition 上。
    /// </summary>
    private static Vector2 FindOffset(Rect2 body, List<Rect2> occupied, Rect2 arena, int side)
    {
        float sx = Max(60f, body.Size.X);
        float sy = Max(60f, body.Size.Y);
        if (side == 0) side = -1;

        var cand = new List<Vector2>();
        for (int i = 1; i <= 2; i++)
        {
            cand.Add(new Vector2(side * sx * 0.34f * i, 0f));
            cand.Add(new Vector2(-side * sx * 0.34f * i, 0f));
        }
        int[] dirs = { 0, side, -side, 2 * side, -2 * side, 3 * side, -3 * side };
        for (int j = 1; j <= 6; j++)
            foreach (int k in dirs)
                cand.Add(new Vector2(k * sx * 0.34f, j * sy * 0.34f));

        // 第一轮：合格即用（只允许"完全在区内"且重叠度 ≤ 2/3）
        foreach (var c in cand)
        {
            Rect2 test = new Rect2(body.Position + c, body.Size);
            if (arena.Encloses(test) && Overlap(test, occupied) <= 2f / 3f) return c;
        }

        // 第二轮：夹进区内打分取最优
        Vector2 best = new Vector2(0f, 0f);
        float bestScore = float.MaxValue;
        float arenaRight = Max(arena.Position.X, arena.End.X - body.Size.X);
        float arenaBottom = Max(arena.Position.Y, arena.End.Y - body.Size.Y);
        foreach (var c in cand)
        {
            Vector2 pos = body.Position + c;
            pos.X = Clamp(pos.X, arena.Position.X, arenaRight);
            pos.Y = Clamp(pos.Y, arena.Position.Y, arenaBottom);
            Rect2 test = new Rect2(pos, body.Size);
            Rect2 inter = test.Intersection(arena);
            float inside = inter.Area / Max(1f, test.Area);
            float score = Overlap(test, occupied) + (1f - inside) * 3f + c.Length() * 1e-5f;
            if (score < bestScore) { bestScore = score; best = pos - body.Position; }
        }
        return best;
    }

    /// <summary>与已占位矩形的最大重叠度（0＝完全不碰，1＝完全被盖住）。</summary>
    private static float Overlap(Rect2 rect, List<Rect2> occupied)
    {
        if (occupied is null || occupied.Count == 0) return 0f;
        float max = 0f;
        foreach (var o in occupied)
        {
            Rect2 inter = rect.Intersection(o);
            float den = Max(1f, Min(rect.Area, o.Area));
            float v = inter.Area / den;
            if (v > max) max = v;
        }
        return max;
    }

    /// <summary>取一个怪物节点的"身体"矩形：优先 Hitbox，退化 Visuals.Bounds，再退化自身矩形。</summary>
    private static Rect2 BodyRectOf(NCreature node)
    {
        try
        {
            var hb = node.Hitbox;
            if (hb is not null)
            {
                Rect2 r = hb.GetGlobalRect();
                if (r.Size.X > 1f && r.Size.Y > 1f) return r;
            }
        }
        catch { }
        try
        {
            var b = node.Visuals?.Bounds;
            if (b is not null)
            {
                Rect2 r2 = b.GetGlobalRect();
                if (r2.Size.X > 1f && r2.Size.Y > 1f) return r2;
            }
        }
        catch { }
        try { return node.GetGlobalRect(); } catch { return default; }
    }

    // 自己写 clamp/min/max：不依赖 Math 的重载差异，避免编译期踩 API 面
    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    private static float Min(float a, float b) => a < b ? a : b;
    private static float Max(float a, float b) => a > b ? a : b;

    /// <summary>
    /// 等若干帧再把怪物「夹」进视口（R579）。目的只有一个：入场 tween / 布局跑完后，
    /// 若这个怪的身体矩形还有一部分在视口外，就整体平移回来 —— 不重叠、不改缩放。
    /// 任何异常静默忽略，绝不影响战斗。
    /// </summary>
    private static void ScheduleClamp(Creature creature, int frames)
    {
        try
        {
            NCreature? node = creature?.GetCreatureNode();
            if (node is null) return;
            var tree = ((Node)node).GetTree();
            if (tree is null) return;

            int left = frames;
            void OnFrame()
            {
                try
                {
                    tree.ProcessFrame -= OnFrame;
                    if (--left > 0) { tree.ProcessFrame += OnFrame; return; }
                    ClampIntoViewport(creature);
                }
                catch { }
            }
            tree.ProcessFrame += OnFrame;
        }
        catch { }
    }

    /// <summary>把一只怪的全局身体矩形平移进视口安全区（边距 1.5%）。返回是否真的动过。</summary>
    internal static bool ClampIntoViewport(Creature? creature)
    {
        try
        {
            if (creature is null || !creature.IsAlive) return false;
            NCreature? node = creature.GetCreatureNode();
            if (node is null) return false;

            Rect2 vp;
            try { vp = ((Node)node).GetViewport()?.GetVisibleRect() ?? default; }
            catch { vp = default; }
            if (vp.Size.X < 64f || vp.Size.Y < 64f) return false;   // 拿不到视口就放弃（不猜）

            Rect2 body = BodyRectOf(node);
            if (body.Size.X <= 1f || body.Size.Y <= 1f) return false;

            float padX = vp.Size.X * 0.015f;
            float padY = vp.Size.Y * 0.015f;
            float loX = vp.Position.X + padX;
            float hiX = vp.End.X - padX - body.Size.X;
            float loY = vp.Position.Y + padY;
            float hiY = vp.End.Y - padY - body.Size.Y;

            float tx = body.Position.X;
            float ty = body.Position.Y;
            if (hiX >= loX) tx = Clamp(tx, loX, hiX);
            if (hiY >= loY) ty = Clamp(ty, loY, hiY);

            float dx = tx - body.Position.X;
            float dy = ty - body.Position.Y;
            if (Math.Abs(dx) < 1f && Math.Abs(dy) < 1f) return false;

            node.GlobalPosition += new Vector2(dx, dy);
            GD.Print("[天道摆位] " + creature.Name + " 复查：出界 ("
                     + Math.Round(dx) + "," + Math.Round(dy) + ") 已夹回视口");

            // ★R581：夹回来可能正压在别人身上（多只召唤物同帧入场），再走一轮轻量避让。
            NudgeAwayFromOverlap(creature, node, vp);
            return true;
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[天道摆位] 复查失败: " + e.Message); } catch { }
            return false;
        }
    }

    /// <summary>
    /// 轻量避让：当前位置与任一存活单位重叠度 &gt; 60% 时，沿 x 左右交替按 0.35 身宽试探（最多 12 步），
    /// 取第一个「重叠 ≤ 60% 且仍完整落在视口内」的位置。找不到就保持原位（宁可重叠，绝不再出屏）。
    /// </summary>
    private static void NudgeAwayFromOverlap(Creature creature, NCreature node, Rect2 vp)
    {
        try
        {
            var cs = creature.CombatState;
            if (cs is null) return;

            Rect2 body = BodyRectOf(node);
            if (body.Size.X <= 1f || body.Size.Y <= 1f) return;

            var occupied = new List<Rect2>();
            foreach (var other in cs.Creatures)
            {
                if (other is null || ReferenceEquals(other, creature) || !other.IsAlive) continue;
                var n = other.GetCreatureNode();
                if (n is null) continue;
                Rect2 r = BodyRectOf(n);
                if (r.Size.X > 1f && r.Size.Y > 1f) occupied.Add(r);
            }
            if (occupied.Count == 0) return;
            if (Overlap(body, occupied) <= 0.6f) return;

            float step = Max(24f, body.Size.X * 0.35f);
            Rect2 view = new Rect2(vp.Position + vp.Size * 0.01f, vp.Size * 0.98f);
            for (int i = 1; i <= 12; i++)
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    Vector2 cand = new Vector2(sign * step * i, 0f);
                    Rect2 test = new Rect2(body.Position + cand, body.Size);
                    if (!view.Encloses(test)) continue;
                    if (Overlap(test, occupied) > 0.6f) continue;
                    node.GlobalPosition += cand;
                    GD.Print("[天道摆位] " + creature.Name + " 复查：避让 (" + Math.Round(cand.X) + ",0)");
                    return;
                }
            }
        }
        catch { }
    }
}

/// <summary>
/// ★必须进 ModEntry 白名单：GuSplitAddCreaturePatch。
/// 本体在 AddCreature 内部已经把节点加进 _creatureNodes 并按 SlotName 摆过一次位，
/// Postfix 在它之后执行 ⇒ 我们的落点不会被本体覆盖（本体没有二次重排）。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), "AddCreature")]
internal static class GuSplitAddCreaturePatch
{
    [HarmonyPostfix]
    private static void AfterAdd(Creature creature) => GuSplitPlacement.Place(creature);
}

/// <summary>
/// ★2026-12-14 第38轮补充：战斗结束时清空摆位登记表。
/// 之前 Pending 只靠「超过 64 条自动清空」兜底，跨场会留下已失效的 Creature 键
/// （死怪/卸载节点不会走到 Place 的 Remove 分支）。抄 Loadout 2 的
/// OnCombatEnded → ClearCombatState 做法，在本体战斗结束钩子上清一次。
/// 只清我们自己的字典，不碰任何本体状态；失败静默。
/// 必须进 ModEntry 白名单：GuSplitCombatEndClearPatch。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), "_ExitTree")]
internal static class GuSplitCombatEndClearPatch
{
    [HarmonyPostfix]
    private static void AfterExit() => GuSplitPlacement.Clear();
}
