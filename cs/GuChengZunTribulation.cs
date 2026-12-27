// 成尊劫（2026-11-29 第36轮，用户需求）：八转升九转的专属大劫。
//
// ── 用户原话要点 ──
// 「为八转升九转加一个成尊劫，这个成尊劫和三气平衡差不多，不过这次是5个不同区域，
//   每次都要大变，要有难度。加入一个成尊劫遗物，右键可以开启渡劫。
//   混沌小难、混沌归墟、法则崩解、寿蛊消失、混沌大难。类似三气平衡小游戏。
//   只要渡过其中三个就可以，混沌小难、混沌大难渡不过直接死亡，渡过其中一个不死亡，
//   渡过少于3个直接死亡。
//   每秒受到你渡劫开始时体力值最大五分之一的伤害，并永久减少你渡劫开始时最大体力值的五分之一。
//   成尊劫超过5s没有渡过直接判定游戏失败，死亡。无视任何复活机制。可以中途退出，延迟渡劫。」
//
// ── 已向用户确认的口径 ──
//   ① 5 个区域 = 混沌小难 / 混沌归墟 / 法则崩解 / 寿蛊消失 / 混沌大难
//   ② 通过判据 = **任意 3 个，且必须包含「混沌小难」与「混沌大难」**
//   ③ 5 秒 = **整场总限时**（超时直接死）
//   ④ 扣血 = 每秒扣「渡劫开始时最大体力」的 1/5，**并同时永久减同量最大体力**
//   ⑤ 可以中途退出（ESC）＝延迟渡劫，不致死
//
// ── 与「三气平衡」的关系 ──
//   完全复用其交互范式（横向进度条 + 自动来回游标 + 点击落定 + 平衡区判定），
//   但改为：① 5 个独立区域各一条；② **平衡区每次随机大变**（位置/宽度都随机，附难度递增）；
//   ③ 整场总限时 5 秒；④ 致死与永久扣血规则见上。
//
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>成尊劫：状态、区域定义、判定与结算。</summary>
internal static class GuChengZunTribulation
{
    /// <summary>渡劫总限时（秒）。用户明确 5s，超时直接死。</summary>
    internal const float TotalSeconds = 5f;

    /// <summary>需要通过的区域数。</summary>
    internal const int NeedPass = 3;

    /// <summary>禁区（必须通过）：混沌小难、混沌大难。</summary>
    internal const string MustPassA = "混沌小难";
    internal const string MustPassB = "混沌大难";

    /// <summary>五个区域（按用户顺序）。</summary>
    internal static readonly string[] Zones =
    {
        "混沌小难", "混沌归墟", "法则崩解", "寿蛊消失", "混沌大难",
    };

    /// <summary>
    /// 是否处于渡劫中（用于屏蔽复活兜底 / 防止重复开启）。
    /// </summary>
    internal static bool InTribulation;

    /// <summary>本次是否已判定过（防重复结算）。</summary>
    private static bool _settled;

    /// <summary>渡劫开始时的最大体力（扣血与永久扣上限的基数）。</summary>
    private static decimal _baseMaxHp;

    private static CanvasLayer? _layer;
    private static GuChengZunPanel? _panel;

    /// <summary>
    /// 是否满足开启条件：转数已达八转（升仙后方可能八转），且持有成尊劫遗物。
    /// ⚠ 不用 GuAscension.Ascended：那是内存标记，读档后恒为 false（历史踩坑）。
    /// </summary>
    internal static bool CanStart(Player? p)
    {
        try
        {
            if (p is null) return false;
            if (GuEconomy.Rank < 8) return false;      // 八转及以上才可渡成尊劫
            return GuRelicGate.HasChengZun(p);
        }
        catch { return false; }
    }

    /// <summary>打开渡劫小游戏（右键成尊劫遗物）。</summary>
    internal static void Open(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            if (_panel is not null && GodotObject.IsInstanceValid(_panel)) return;

            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var me = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (!CanStart(me))
            {
                GD.Print("[成尊劫] 条件不足（需已升仙 + 八转以上 + 持有成尊劫遗物）");
                return;
            }

            InTribulation = true;
            _settled = false;
            _baseMaxHp = Math.Max(1, me!.Creature?.MaxHp ?? 1);
            GD.Print("[成尊劫] 劫起！基准最大体力 " + _baseMaxHp
                     + "，每秒扣 " + PerSecondDamage() + " 且永久减同量上限，总限时 " + TotalSeconds + "s");

            _layer = new CanvasLayer { Layer = 102 };
            _panel = new GuChengZunPanel(_baseMaxHp);
            _layer.AddChild(_panel);
            tree.Root.AddChild(_layer);

            _panel.Closed = ok =>
            {
                bool cancelled = _panel?.Cancelled ?? false;
                if (_layer is not null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
                _panel = null; _layer = null;
                if (_settled) return;
                _settled = true;
                InTribulation = false;
                if (cancelled) { GD.Print("[成尊劫] 已退出，可再次右键遗物重新渡劫"); return; }
                if (ok) OnPassed();
                else OnFailed("渡劫未成");
            };
        }
        catch (Exception e)
        {
            GD.PrintErr("[成尊劫] 开启失败: " + e.Message);
            InTribulation = false;
        }
    }

    /// <summary>每秒伤害 = 基准最大体力的 1/5。</summary>
    internal static decimal PerSecondDamage() => Math.Max(1m, Math.Floor(_baseMaxHp / 5m));

    /// <summary>玩家 Creature（渡劫期间的扣血/扣上限目标）。</summary>
    internal static Creature? Me()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            return rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())?.Creature : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 渡劫成功：把玩家身上的「仙窍·八转」直接换成「仙窍·九转」，并回写经济侧转数。
    /// 用反射做，因为九转遗物在角色工程的 assembly 里（GuKongQiaoChain.GuXianQiao9），
    /// 本工程编译期没有它的类型引用。链不在（找不到八转遗物）时只回写转数，不崩。
    /// </summary>
    private static void OnPassed()
    {
        GD.Print("[成尊劫] 三关已破（含混沌小难与混沌大难），成尊劫渡过！");
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p is null) return;

            // ① 找八转仙窍遗物
            MegaCrit.Sts2.Core.Models.RelicModel? old = null;
            if (p.Relics is not null)
                foreach (var r in p.Relics)
                    if (r is not null && r.GetType().Name == "GuXianQiao8") { old = r; break; }

            bool promoted = false;
            if (old is not null)
            {
                // ② 反射取 GuXianQiao9 模型：ModelDb.Relic<T>() 是泛型方法，MakeGenericMethod 调
                var asm = old.GetType().Assembly;
                var t9 = asm.GetType("GuKongQiaoChain.GuXianQiao9");
                if (t9 is not null)
                {
                    var gen = typeof(MegaCrit.Sts2.Core.Models.ModelDb).GetMethods()
                        .FirstOrDefault(m => m.Name == "Relic" && m.IsGenericMethodDefinition
                                          && m.GetParameters().Length == 0);
                    var next = gen?.MakeGenericMethod(t9).Invoke(null, null) as MegaCrit.Sts2.Core.Models.RelicModel;
                    if (next is not null)
                    {
                        _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Replace(old, next);
                        promoted = true;
                        GD.Print("[成尊劫] 仙窍·八转 → 仙窍·九转（成尊劫强行破境）");
                    }
                }
            }

            // ③ 回写经济侧转数 + 通知链（链的 OnPromoted 会连带刷生命上限/福地/升仙标记）
            GuEconomy.Rank = Math.Max(GuEconomy.Rank, 9);
            if (promoted)
            {
                try
                {
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var br = a.GetType("GuKongQiaoChain.GuChainBridge");
                        var m = br?.GetMethod("OnPromoted",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        if (m is null) continue;
                        m.Invoke(null, new object?[] { "GuXianQiao9", p });
                        break;
                    }
                }
                catch (Exception e) { GD.PrintErr("[成尊劫] 通知链失败: " + e.Message); }
            }
            else GD.Print("[成尊劫] 未找到八转仙窍遗物，仅回写转数为九转");

            GuProgress.Check(p);
            GuEconomy.Save(); GuEconomy.Notify();
        }
        catch (Exception e) { GD.PrintErr("[成尊劫] 晋升结算失败: " + e.Message); }
    }

    /// <summary>
    /// 渡劫失败：**无视任何复活机制**直接死亡。
    /// 做法：置 `GuAscension.ForceDeath = true`，让 `GuEcoDeathBlockPatch` 放行死亡
    /// （该补丁见到 ForceDeath 会复位并直接 return，跳过「被天意做局了」的复活兜底），
    /// 再用 `CreatureCmd.Kill(c, null, true)` 的 force 参数绕过一切防死效应。
    /// </summary>
    private static void OnFailed(string why)
    {
        try
        {
            var c = Me();
            if (c is null) { GD.PrintErr("[成尊劫] 失败但找不到玩家生物，未处决"); return; }
            GuAscension.ForceDeath = true;
            GD.Print("[成尊劫] " + why + " → 身死道消（无视任何复活机制）");
            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Kill(c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[成尊劫] 处决异常: " + e.Message); }
    }

    /// <summary>供面板每秒调用：扣血 + 永久减上限。</summary>
    internal static async Task DrainOnce()
    {
        try
        {
            var c = Me();
            if (c is null || c.IsDead) return;
            decimal dmg = PerSecondDamage();

            // ① 每秒伤害（不带 Move 位：不被格挡吸收、不被招式增伤二次放大，与三气平衡同口径）
            await MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext(),
                c, dmg, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unblockable, null, null);

            // ② 永久减少最大体力同量
            try
            {
                await MegaCrit.Sts2.Core.Commands.CreatureCmd.LoseMaxHp(
                    new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext(),
                    c, dmg, null);
            }
            catch (Exception e) { GD.PrintErr("[成尊劫] 扣上限失败: " + e.Message); }

            GD.Print("[成尊劫] 每秒结算：-" + dmg + " 生命，- " + dmg + " 最大体力（现 "
                     + c.CurrentHp + "/" + c.MaxHp + "）");
        }
        catch (Exception e) { GD.PrintErr("[成尊劫] 每秒结算失败: " + e.Message); }
    }
}