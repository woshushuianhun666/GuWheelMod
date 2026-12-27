// R758（2026-12-23）角色美术资源槽位：数据层 + 自检。（8 官方槽 + 第 9 槽 outline）
//
// ── 需求来源 ──
//   Sts2CharForge V0.3.112「美术资源」页的槽位清单（用户截图实读）：
//     静态立绘（战斗/商店/篝火）、顶部头像、选人界面立绘、选人界面背景大图、
//     地图标记、能量图标、选人过场贴图、模组预览图
//   用户要求「我们的模组皮肤切换器要实现这个程序里的所有美术资源」——
//   所以这里把 8 个槽位定成一套稳定键，图放哪、缺哪个，一看日志就知道。
//
// ── 这一层只做数据，不接挂点 ──
//   挂点（谁去把 NTopBar 的头像换成我们的图之类）要逐个实机验证，风险高、改动面大，
//   单独排期。本层保证：json 一写、重启就生效，且 `Audit()` 会在设置页注册时打一份覆盖率，
//   缺哪个槽一目了然，不用进游戏瞎试。
//
// ── 文件与查找顺序 ──
//   1) user://guwheel_char_art.json      ← 玩家/调参，改完重启生效
//   2) res://GuWheelMod/char_art.json    ← 随模组发行的默认值
//   格式：
//     { "wuji": { "static": "res://…/a.png", "topicon": "res://…/b.png" },
//       "zunzhe_wuji#zun_sel_wuji": { "static": "…" } }
//   角色级打底、皮肤级逐槽覆盖（与 guwheel_zunzhe_visual.json 完全同一套键约定）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCharArt
{
    // ── 8 个槽位键（键名固定，日志与 json 都用它；中文名只用于提示）──
    internal const string SlotStatic = "static";                 // 静态立绘（战斗/商店/篝火）
    internal const string SlotTopIcon = "topicon";               // 顶部头像
    internal const string SlotSelectPortrait = "selectportrait"; // 选人界面立绘
    internal const string SlotSelectBg = "selectbg";             // 选人界面背景大图
    internal const string SlotMapMarker = "mapmarker";           // 地图标记
    internal const string SlotEnergyIcon = "energyicon";         // 能量图标
    internal const string SlotSelectCine = "selectcinematic";    // 选人过场贴图
    internal const string SlotModPreview = "modpreview";         // 模组预览图
    // ★R758 新增：描边图标。本体 CharacterModel.IconOutlineTexture（return Texture2D，不是 Compressed），
    //   消费点是图鉴 NBestiary、远古对话 NAncientDialogueLine、多人投票 NMultiplayerVoteContainer。
    //   ZunzheIcons 里的 outline_<role>_*_zun_character.png 正好是这个规格。
    internal const string SlotOutline = "outline";
    // ★R834 新增：锁定态选人立绘（第 10 槽）。对标 CharForge_11尊者 素材包里的 select_lock.png。
    //   锁态是独立的一张图（灰锁/剪影），不是把已解锁立绘变灰，所以单开一槽。
    internal const string SlotSelectLock = "selectlock";

    /// <summary>槽位键 → 中文名（顺序即 CharForge 界面里的顺序）。</summary>
    internal static readonly string[] Slots =
    {
        SlotStatic, SlotTopIcon, SlotSelectPortrait, SlotSelectBg,
        SlotMapMarker, SlotEnergyIcon, SlotSelectCine, SlotModPreview,
        SlotOutline, SlotSelectLock,
    };

    internal static string SlotName(string slot) => slot switch
    {
        SlotStatic => "静态立绘",
        SlotTopIcon => "顶部头像",
        SlotSelectPortrait => "选人立绘",
        SlotSelectBg => "选人背景",
        SlotMapMarker => "地图标记",
        SlotEnergyIcon => "能量图标",
        SlotSelectCine => "选人过场",
        SlotModPreview => "模组预览",
        SlotOutline => "描边图标",
        SlotSelectLock => "锁定立绘",
        _ => slot,
    };

    private const string UserPath = "user://guwheel_char_art.json";
    private const string ResPath = "res://GuWheelMod/char_art.json";

    private static Dictionary<string, Dictionary<string, string>>? _map;
    private static bool _loaded;

    private static Dictionary<string, Dictionary<string, string>> Map
    {
        get
        {
            if (_loaded) return _map!;
            _loaded = true;
            _map = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            LoadInto(_map, ResPath);
            LoadInto(_map, UserPath);
            return _map;
        }
    }

    private static void LoadInto(Dictionary<string, Dictionary<string, string>> map, string path)
    {
        try
        {
            if (!Godot.FileAccess.FileExists(path))
            {
                GD.Print("[角色美术] 未找到 " + path + "（实际位置：" + Godot.ProjectSettings.GlobalizePath(path) + "）");
                return;
            }
            string txt = Godot.FileAccess.GetFileAsString(path);
            if (string.IsNullOrWhiteSpace(txt)) return;

            using var doc = JsonDocument.Parse(txt);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            int roles = 0, slots = 0;
            foreach (JsonProperty roleEl in doc.RootElement.EnumerateObject())
            {
                if (roleEl.Value.ValueKind != JsonValueKind.Object) continue;
                if (!map.TryGetValue(roleEl.Name, out var bag))
                    map[roleEl.Name] = bag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                bool any = false;
                foreach (JsonProperty s in roleEl.Value.EnumerateObject())
                {
                    if (s.Value.ValueKind != JsonValueKind.String) continue;
                    string v = (s.Value.GetString() ?? "").Trim();
                    if (v.Length == 0) continue;
                    bag[s.Name] = v;          // 后读的（user）覆盖先读的（res）
                    slots++;
                    any = true;
                }
                if (any) roles++;
            }
            GD.Print("[角色美术] 已载入 " + path + "：角色 " + roles + " 个 / 槽位 " + slots + " 条");
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术] 读 " + path + " 失败：" + e.Message);
        }
    }

    /// <summary>
    /// 取某角色当前在 SkinSwitcher 里选的皮肤 id（用于皮肤级槽位键 <c>"&lt;role&gt;#&lt;skinId&gt;"</c>）。
    /// <para>进程内缓存一次：SkinSwitcher 本身也是启动期加载、改皮肤要重启，跟着它的节奏走就够。</para>
    /// <para>取不到一律返回 null —— <see cref="TryGet"/> 会照旧回落角色级槽位，行为与接线前完全一致。</para>
    /// </summary>
    internal static string? SkinOf(string? role)
    {
        if (string.IsNullOrEmpty(role)) return null;
        string r = NormalizeRoleKey(role);
        if (_skinCache.TryGetValue(r, out string? cached)) return cached.Length == 0 ? null : cached;
        string got = "";
        try { got = GuSkinBridge.GetSelected(r) ?? ""; }
        catch { got = ""; }
        _skinCache[r] = got;
        return got.Length == 0 ? null : got;
    }

    private static readonly Dictionary<string, string> _skinCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ★R834（实机日志驱动）：给一个 <c>Id.Entry</c> 生成**多个候选键**，按优先级依次查。
    /// <para>
    /// 背景（godot.log 实证）：同一批角色在游戏里有两种命名风格 ——
    /// ① <c>WUJI_MO_ZUN_CHARACTER</c> / <c>HONGLIAN_MO_ZUN_CHARACTER</c>（带后缀，<see cref="NormalizeRoleKey"/> 能处理）；
    /// ② <c>WUJIMOZUN</c> / <c>DAO_TIAN_MO_ZUN</c> / <c>YOU_HUN_MO_ZUN</c>（不带 <c>_character</c>，归一后变成
    /// <c>wujimozun</c> / <c>daotianmozun</c> / <c>youhunmozun</c>，跟 json 的 <c>wuji</c> / <c>daotian</c> / <c>youhun</c> 对不上）。
    /// ②类原本全部落进「未换（开关关 / json 无该槽 / 文件缺失）」分支，等于这些形态永远不换皮。
    /// 这里对 ②类补一条后缀剥离：<c>mozun</c> / <c>xianzun</c> / <c>zunzhe</c> / <c>junzhu</c> 结尾就去掉再试。
    /// </para>
    /// </summary>
    internal static IEnumerable<string> CandidateKeys(string? idEntry)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string r = NormalizeRoleKey(idEntry);
        if (r.Length > 0 && seen.Add(r)) yield return r;

        string s = r;
        foreach (string suf in new[] { "mozun", "xianzun", "zunzhe", "junzhu" })
        {
            if (s.EndsWith(suf, StringComparison.Ordinal) && s.Length > suf.Length)
            {
                s = s.Substring(0, s.Length - suf.Length);
                if (seen.Add(s)) yield return s;
            }
        }
        if (s.EndsWith("character", StringComparison.Ordinal) && s.Length > 9)
        {
            s = s.Substring(0, s.Length - 9);
            if (seen.Add(s)) yield return s;
        }
    }

    /// <summary>
    /// 取某角色（slug）某槽位的图。角色级打底，皮肤级（<c>"wuji#皮肤id"</c>）覆盖。
    /// 返回 null 表示"这个角色这个槽没配"，调用方应保留本体原样。
    /// </summary>
    internal static string? TryGet(string? role, string? skinId, string slot)
    {
        if (string.IsNullOrEmpty(role) || string.IsNullOrEmpty(slot)) return null;
        if (Map.Count == 0) return null;

        string r = NormalizeRoleKey(role);
        string? found = null;
        // ★R834：按候选键依次查（含 mozun/xianzun 后缀剥离），命中即停
        foreach (string c in CandidateKeys(role))
        {
            if (Map.TryGetValue(c, out var bc) && bc.TryGetValue(slot, out string? pc)) { found = pc; break; }
        }
        // 归一后没命中，再用原样键试一次（json 里直接写了长名的情况）
        if (string.IsNullOrEmpty(found) && !string.Equals(r, role, StringComparison.Ordinal)
            && Map.TryGetValue(role!, out var b0) && b0.TryGetValue(slot, out string? p0)) found = p0;
        if (!string.IsNullOrEmpty(skinId))
        {
            foreach (string c in CandidateKeys(role))
            {
                if (Map.TryGetValue(c + "#" + skinId, out var s) && s.TryGetValue(slot, out string? p2)) { found = p2; break; }
            }
        }
        return found;
    }

    /// <summary>
    /// ★R758 修正（这是个真 bug）：本体 <c>CharacterModel.Id.Entry</c> 是
    /// <c>wuji_mo_zun_character</c> / <c>yuan_shi_xian_zun_character</c> 这类长名，
    /// **不是** char_art.json 里用的 slug（<c>wuji</c> / <c>yuanshi</c>）。
    /// 不做归一的话，json 里配了什么都是查不到的。
    /// 规则：转小写 → 去掉后缀 <c>_xian_zun_character</c> / <c>_mo_zun_character</c> / <c>_character</c>
    /// → 去掉剩下的下划线。例：<c>yuan_shi_xian_zun_character</c> → <c>yuan_shi</c> → <c>yuanshi</c>。
    /// </summary>
    internal static string NormalizeRoleKey(string? idEntry)
    {
        if (string.IsNullOrEmpty(idEntry)) return "";
        string s = idEntry!.Trim().ToLowerInvariant();
        foreach (string suf in new[] { "_xian_zun_character", "_mo_zun_character", "_character" })
        {
            if (s.EndsWith(suf, StringComparison.Ordinal))
            {
                s = s.Substring(0, s.Length - suf.Length);
                break;
            }
        }
        return s.Replace("_", "");
    }

    /// <summary>
    /// 只去后缀、**保留**下划线的归一。
    /// <para>
    /// 为什么需要两个版本：<c>ZunzheFrames</c> 下的目录名本身有两种风格 ——
    /// 尊者/事件角色是 <c>daotian</c> / <c>honglian</c>（无下划线），
    /// 普通角色是 <c>an_3591</c> / <c>bianhua_4247</c>（保留下划线）。
    /// 而 <see cref="NormalizeRoleKey"/> 为了对齐 json 的 slug 会把下划线全删掉，
    /// 于是 <c>an_3591</c> 变成 <c>an3591</c>，找不到目录 —— 这是个真 bug。
    /// 找盘上的文件（ZunzheFrames 目录 / char_icons 的 png）时用这个版本。
    /// </para>
    /// </summary>
    internal static string NormalizeRoleKeyKeepUnderscore(string? idEntry)
    {
        if (string.IsNullOrEmpty(idEntry)) return "";
        string s = idEntry!.Trim().ToLowerInvariant();
        foreach (string suf in new[] { "_xian_zun_character", "_mo_zun_character", "_character" })
        {
            if (s.EndsWith(suf, StringComparison.Ordinal))
            {
                s = s.Substring(0, s.Length - suf.Length);
                break;
            }
        }
        return s;
    }

    /// <summary>某个角色配了几个槽（用于自检与调试打印）。</summary>
    internal static int CountSlots(string role)
    {
        if (string.IsNullOrEmpty(role) || !Map.TryGetValue(role, out var bag)) return 0;
        int n = 0;
        foreach (string s in Slots) if (bag.ContainsKey(s)) n++;
        return n;
    }

    /// <summary>
    /// 启动自检：把每个角色「配了几个槽、缺哪几个」打进日志，同时写一份
    /// <c>user://gu_char_art_status.txt</c> —— 日志翻起来麻烦，落个文件用户直接能开。
    /// 只在设置页注册时调一次，不碰任何节点，纯读 json。
    /// </summary>
    internal static void Audit()
    {
        var report = new System.Text.StringBuilder();
        try
        {
            report.AppendLine("角色美术槽位自检 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("槽位口径：" + string.Join(" / ", Slots)
                              + "（" + string.Join("、", Array.ConvertAll(Slots, SlotName)) + "）");
            report.AppendLine("配置文件：" + Godot.ProjectSettings.GlobalizePath(UserPath)
                              + "（可选随包默认 " + ResPath + "）");
            report.AppendLine();

            if (Map.Count == 0)
            {
                GD.Print("[角色美术] 自检：没有 char_art.json，" + Slots.Length + " 槽位全部沿用本体原图"
                         + "（放一份到 " + Godot.ProjectSettings.GlobalizePath(UserPath) + " 即可）");
                report.AppendLine("没有 char_art.json —— " + Slots.Length + " 个槽位全部沿用本体原图。");
                WriteReport(report);
                return;
            }

            string head = "[角色美术] 自检：共 " + Map.Count + " 个角色键，槽位口径 " + Slots.Length + " 个 —— " + string.Join(" / ", Slots);
            GD.Print(head);
            report.AppendLine("共 " + Map.Count + " 个角色键");
            report.AppendLine();

            int full = 0;
            foreach (var kv in Map)
            {
                var missing = new List<string>();
                foreach (string s in Slots) if (!kv.Value.ContainsKey(s)) missing.Add(SlotName(s));
                string have = CountSlots(kv.Key) + "/" + Slots.Length;   // ★R954：原来硬编码 "/8"，槽位已扩到 10，分母写成 Slots.Length 才不会再过期
                if (missing.Count == 0)
                {
                    full++;
                    GD.Print("[角色美术]   " + kv.Key + " " + have + " 齐全");
                    report.AppendLine(kv.Key.PadRight(14) + have + "  齐全");
                }
                else
                {
                    GD.Print("[角色美术]   " + kv.Key + " " + have + " 缺：" + string.Join("、", missing));
                    report.AppendLine(kv.Key.PadRight(14) + have + "  缺：" + string.Join("、", missing));
                }
            }

            // 接线状态（R954 逐个 grep 消费点核对过，别再写"只有三个槽"那种过期话）：
            //   有真实挂点 = 填了立刻生效；没挂点 = 填了写进 json 也不会有任何效果。
            report.AppendLine();
            report.AppendLine("已接线（填了立刻生效）：顶部头像 topicon / 选人界面立绘 selectportrait / 锁定立绘 selectlock"
                              + " / 地图标记 mapmarker / 轮廓 outline / 静态立绘 static（篝火+商店，战斗立绘仍走本体）"
                              + " / 选人背景 selectbg / 能量图标 energyicon（开关 ca_energyicon 默认关）");
            report.AppendLine("未接线（填了暂时不生效）：选人过场 selectcinematic（本体是 0.8s 转场材质 res://materials/transitions/<id>_transition_mat.tres，接管要复制 ShaderMaterial，风险大于收益，暂不做）");
            report.AppendLine("  模组预览 modpreview：角色级槽位未接线；mod 级预览图已生效（mods/GuWheelMod/GuWheelMod_ModImage.pck → res://GuWheelMod/mod_image.png，本体 NModInfoContainer 直接读）");
            report.AppendLine("齐全角色数：" + full + " / " + Map.Count);
            WriteReport(report);
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术] 自检失败: " + e.Message);
        }
    }

    private static void WriteReport(System.Text.StringBuilder sb)
    {
        try
        {
            using var f = Godot.FileAccess.Open("user://gu_char_art_status.txt", Godot.FileAccess.ModeFlags.Write);
            f?.StoreString(sb.ToString());
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术] 写自检报告失败: " + e.Message);
        }
    }

    /// <summary>把槽位里写的路径解析成 Godot 资源路径（支持相对官方目录的写法）。</summary>
    internal static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        string p = path.Trim();
        if (p.StartsWith("res://", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("user://", StringComparison.OrdinalIgnoreCase)) return p;
        return p;   // 其余原样返回，由调用方决定如何解释
    }
}
