// 蛊界十四幕（2026-12-22 用户需求）：
//   「我们蛊界地图是专属的五域九天看我们的地图HTML，总共14幕数，地图可以一直复用地图。
//     每一幕玩家结束进入下一幕之时可以选择是否进入我们专属的蛊界地图。」
//
// 落地口径（2026-12-22 第二次修正，用户原话）：
//   · 一局共 14 幕；每一幕都是**同一张五域九天舆图**（蛊界幕借壳原版幕，图/音乐/怪物复用，
//     舆图本身不换，只按幕轮换「当前所在域」）。
//   · **每一次换幕都要弹岔路**（不再只问一次）：原定之路 / 入蛊界舆图 / 直面建筑师。
//   · 「直面建筑师」**第 3 幕之后每一幕**才出现（对齐参考模组 Act Like It 2 的 actIndex>=3）。
//   · 幕位与域名照《蛊界·交互地图》的节点层级核正：青茅山在南疆（十万大山），不是北原。
//
// ⚠ 本文件只做「把幕数扩到 14 + 提供每幕对应的蛊界幕」，
//   岔路事件与进幕劫持仍在 GuForkPatches.cs，未改其流程。
#nullable enable
namespace GuWheelMod;

using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Runs;

/// <summary>
/// 十四幕战役：幕数、每幕借壳模板、每幕对应的五域九天方位、幕数扩容。
/// 所有反射都 try/catch，任何一步失败都退回原版幕数，绝不把整局带崩。
/// </summary>
internal static class GuCampaign
{
    /// <summary>一局总幕数（用户拍板 14）。</summary>
    public const int TotalActs = 14;

    /// <summary>总开关：关掉即回到原版 3~4 幕、只在原版幕数内开岔路。</summary>
    public static bool Enabled = true;

    /// <summary>
    /// 本次运行里是否选过蛊界幕（仅用于日志/统计与「本局已入蛊界」类文案）。
    /// 2026-12-22 起**不再**用它做静默换幕：每换一幕都会重新弹岔路。
    /// </summary>
    public static bool EnteredGu;

    /// <summary>
    /// 第 N 幕的名字（0 基）。口径（用户 2026-12-22 第三次修正，最简也最正）：
    /// **五域 + 九天 正好 14 幕** —— 前 5 幕是五域，后 9 幕是九天，一幕一域一天，不另起地名。
    /// 五域：中洲（中央·灵气充裕·门派制度·人族核心）/ 南疆（山丘丛林沼泽·万蛊发源地）/ 北原（草原冰雪·家族部落）/
    ///       西漠（沙漠戈壁·绿洲稀少·贸易发达）/ 东海（海洋岛屿·水道蛊修多）。
    /// 九天：白天、赤天、橙天、黄天、绿天、青天、蓝天、紫天、黑天（太古九重相连轮转；
    ///       后除白天黑天外七重被人族先祖等打碎散落五域；最终白天黑天被幽魂魔尊并为「幽天」）。
    /// 括号里只是给日志/文案用的代表地点，不参与命名。
    /// </summary>
    private static readonly string[] DomainBySlot =
    {
        "中洲（五德山·十大古派）", "南疆（青茅山·十万大山）", "北原（葛家营地·王庭福地）", "西漠（沙井绿洲·狼漠）", "东海（海市福地·登天野）",
        "白天", "赤天", "橙天", "黄天", "绿天", "青天", "蓝天", "紫天", "黑天（镇运天宫·幽天）"
    };

    /// <summary>该幕的幕名（只取前面的域名/天名，去掉括号里的地点提示）。</summary>
    public static string ActNameOfSlot(int slot)
    {
        var full = DomainOfSlot(slot);
        int cut = full.IndexOf('（');
        return cut > 0 ? full.Substring(0, cut) : full;
    }

    /// <summary>该幕的方位名（给日志 / 面板用）。</summary>
    public static string DomainOfSlot(int slot)
    {
        if (slot < 0) return "—";
        return slot < DomainBySlot.Length ? DomainBySlot[slot] : "蛊界·轮回第 " + (slot + 1) + " 幕";
    }

    /// <summary>该幕借壳的原版幕 canonical 实例（0..3 之外按 4 循环）。</summary>
    public static ActModel TemplateForSlot(int slot)
    {
        switch (slot)
        {
            case 0: return ModelDb.Act<Overgrowth>();
            case 1: return ModelDb.Act<Hive>();
            case 2: return ModelDb.Act<Glory>();
            case 3: return ModelDb.Act<Underdocks>();
        }
        switch ((slot - 4) % 4)
        {
            case 0: return ModelDb.Act<Overgrowth>();
            case 1: return ModelDb.Act<Hive>();
            case 2: return ModelDb.Act<Glory>();
            default: return ModelDb.Act<Underdocks>();
        }
    }

    /// <summary>该幕槽位的蛊界幕 canonical 实例；0 幕不参与（开局流程固定），返回 null。</summary>
    public static ActModel? GuActForSlot(int slot)
    {
        try
        {
            return slot switch
            {
                1 => ModelDb.Act<GuAct2Wangu>(),
                2 => ModelDb.Act<GuAct3Wangu>(),
                3 => ModelDb.Act<GuAct4Wangu>(),
                4 => ModelDb.Act<GuAct5Wangu>(),
                5 => ModelDb.Act<GuAct6Wangu>(),
                6 => ModelDb.Act<GuAct7Wangu>(),
                7 => ModelDb.Act<GuAct8Wangu>(),
                8 => ModelDb.Act<GuAct9Wangu>(),
                9 => ModelDb.Act<GuAct10Wangu>(),
                10 => ModelDb.Act<GuAct11Wangu>(),
                11 => ModelDb.Act<GuAct12Wangu>(),
                12 => ModelDb.Act<GuAct13Wangu>(),
                13 => ModelDb.Act<GuAct14Wangu>(),
                _ => null
            };
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界十四幕] 取第 " + (slot + 1) + " 幕的蛊界幕失败：" + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 把本局的幕表扩到 14 幕（幂等）。新槽位用原版幕填，并立刻生成房间，
    /// 避免玩家选了「原版」时进到一间没有房间的幕。
    /// </summary>
    public static void EnsureActCount(RunState? state)
    {
        if (!Enabled || state == null) return;

        try
        {
            var acts = state.Acts;
            if (acts == null || acts.Count == 0) return;
            if (acts.Count >= TotalActs) return;

            int from = acts.Count;
            var list = acts.ToList();

            // 共享先贤子集：照本体 GenerateRooms 的做法，各幕随机取一段，避免全空。
            List<AncientEventModel> shared;
            try { shared = state.UnlockState.SharedAncients.ToList(); }
            catch { shared = new List<AncientEventModel>(); }

            int built = 0;
            for (int slot = from; slot < TotalActs; slot++)
            {
                try
                {
                    var tpl = TemplateForSlot(slot);
                    var next = tpl.ToMutable();

                    try
                    {
                        int count = shared.Count == 0 ? 0 : state.Rng.UpFront.NextInt(shared.Count + 1);
                        next.SetSharedAncientSubset(shared.Take(count).ToList());
                    }
                    catch (Exception e) { GD.PrintErr("[蛊界十四幕] 第 " + (slot + 1) + " 幕先贤子集设置失败（忽略）：" + e.Message); }

                    next.GenerateRooms(state);
                    list.Add(next);
                    built++;
                }
                catch (Exception e)
                {
                    GD.PrintErr("[蛊界十四幕] 第 " + (slot + 1) + " 幕扩建失败，停止扩建（本局按已建成幕数走）：" + e.Message);
                    break;
                }
            }

            if (built == 0) return;
            SetActs(state, list);
            GD.Print("[蛊界十四幕] 幕表已扩到 " + list.Count + " 幕（新建 " + built + " 幕，每幕共用一张五域九天舆图）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界十四幕] 幕数扩容失败（不影响原版流程）：" + e.Message);
        }
    }

    private static void SetActs(RunState state, List<ActModel> list)
    {
        var prop = typeof(RunState).GetProperty("Acts",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var setter = prop?.GetSetMethod(true);
        if (setter == null)
        {
            GD.PrintErr("[蛊界十四幕] 找不到 RunState.Acts 的 setter，幕数未扩容");
            return;
        }
        setter.Invoke(state, new object[] { list });
    }
}

// ═══════════════════════════════════════════════════════════════════════
//  第 4~14 幕的蛊界幕（借壳原版幕循环：蔓生 / 蜂巢 / 荣耀 / 下坞）
//  每个类都必须独立存在：ModelDb 按类型注册，同一类型不能占两个槽位的 Id。
// ═══════════════════════════════════════════════════════════════════════

/// <summary>第 4 幕·蛊界（借壳「蔓生」Overgrowth）。</summary>
public sealed class GuAct4Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Overgrowth>();
}

/// <summary>第 5 幕·蛊界（借壳「蜂巢」Hive）。</summary>
public sealed class GuAct5Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Hive>();
}

/// <summary>第 6 幕·蛊界（借壳「荣耀」Glory）。</summary>
public sealed class GuAct6Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Glory>();
}

/// <summary>第 7 幕·蛊界（借壳「下坞」Underdocks）。</summary>
public sealed class GuAct7Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Underdocks>();
}

/// <summary>第 8 幕·蛊界（借壳「蔓生」Overgrowth）。</summary>
public sealed class GuAct8Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Overgrowth>();
}

/// <summary>第 9 幕·蛊界（借壳「蜂巢」Hive）。</summary>
public sealed class GuAct9Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Hive>();
}

/// <summary>第 10 幕·蛊界（借壳「荣耀」Glory）。</summary>
public sealed class GuAct10Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Glory>();
}

/// <summary>第 11 幕·蛊界（借壳「下坞」Underdocks）。</summary>
public sealed class GuAct11Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Underdocks>();
}

/// <summary>第 12 幕·蛊界（借壳「蔓生」Overgrowth）。</summary>
public sealed class GuAct12Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Overgrowth>();
}

/// <summary>第 13 幕·蛊界（借壳「蜂巢」Hive）。</summary>
public sealed class GuAct13Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Hive>();
}

/// <summary>第 14 幕·蛊界·终幕（借壳「荣耀」Glory）。</summary>
public sealed class GuAct14Wangu : GuTemplateAct
{
    protected override ActModel TemplateAct => ModelDb.Act<Glory>();
}
