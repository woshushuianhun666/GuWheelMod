// 本命蛊 · 选卡界面（2026-12-27 第二版）
//
// 用户口径（2026-12-27）：
//   「这个挑选按钮还有 ui 设计，你就参考复刻三国杀一将成名模组的荀勖和爻袁术这两个
//     先古遗物对应的代码和钩子还有 ui，查询卡牌界面实现。」
//
// ── 复刻来源（工坊 3782162360 三国杀：一将成名mod，dll Yjcm.0.115.0.dll）──
//   · Yjcm\XunXuCanHun.cs / YaoYuanShuCanHun.cs：遗物右键 → CardSelectCmd.FromSimpleGrid(...,prefs(1,1))
//     → 选出 1 张；选之前把 SearchableCardSelectPatch.SearchEnabled = true。
//   · Yjcm\SearchableCardSelectPatch.cs：Harmony Postfix 挂 NSimpleCardSelectScreen._Ready，
//     往选牌网格里注入「搜索 LineEdit + 类型下拉 + 角色(卡池)下拉」，过滤走
//     grid.SetCards(...) + grid.SetScrollPosition(0) + grid.OffsetTop = 184。
//   我方照同一套：挂在同一个方法上，用同一个 NCardGrid 重排通路；区别只有两点——
//     1) 下拉的第三维不按「卡池」分，按**道属**分（本命蛊是按道挑的）；
//     2) 顶部提示文字由 GuBenMingGu 指定（直接改写屏内 _infoLabel，不新增本地化键
//        —— 缺键 LocTable 会抛 LocException，见 LocTable.GetRawText）。
//
// ★必须登记进 ModEntry.Group2 白名单，否则 allow.Contains(t.Name) 判 false = 补丁一次都不装。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>给 NSimpleCardSelectScreen 注入搜索框 / 类型筛选 / 道属筛选。只在本命蛊选择期生效。</summary>
[HarmonyPatch(typeof(NSimpleCardSelectScreen), "_Ready")]
internal static class GuBenMingGuSearchPatch
{
    /// <summary>开闸：只有本命蛊选择屏才注入（其余原版选牌屏一律不动）。</summary>
    internal static bool Enabled;

    /// <summary>顶部提示文字；空串 = 不改（沿用原版 prompt）。</summary>
    internal static string PromptText = "";

    /// <summary>道属下拉的选项（本局该尊者的正 + 奇两道）。</summary>
    internal static readonly List<string> DaoOptions = new();

    private static readonly HashSet<NSimpleCardSelectScreen> Injected = new();

    private static readonly StringName Normal = "normal";
    private static readonly StringName Focus = "focus";
    private static readonly StringName Hover = "hover";
    private static readonly StringName Pressed = "pressed";

    private const float GridTop = 184f;

    // ===== 每个屏实例自己的筛选状态 =====
    private static string _query = "";
    private static CardType? _typeFilter;
    private static string? _daoFilter;

    private static void Postfix(NSimpleCardSelectScreen __instance)
    {
        try
        {
            if (!Enabled || __instance is null) return;
            if (!Injected.Add(__instance)) return;   // 同一屏只注一次

            var gridField = AccessTools.Field(typeof(NCardGridSelectionScreen), "_grid");
            var cardsField = AccessTools.Field(typeof(NCardGridSelectionScreen), "_cards");
            var grid = gridField?.GetValue(__instance) as NCardGrid;
            var cards = cardsField?.GetValue(__instance) as IReadOnlyList<CardModel>;
            if (grid is null || cards is null || cards.Count == 0) return;

            _query = "";
            _typeFilter = null;
            _daoFilter = null;

            // ① 顶部提示文字（不改本地化键，直接改写屏内标签）
            if (!string.IsNullOrEmpty(PromptText))
            {
                try
                {
                    var infoField = AccessTools.Field(typeof(NSimpleCardSelectScreen), "_infoLabel");
                    if (infoField?.GetValue(__instance) is GodotObject lbl && lbl is Control ctl)
                    {
                        // MegaRichTextLabel.Text 是 string 属性
                        var p = lbl.GetType().GetProperty("Text");
                        if (p is not null && p.CanWrite) p.SetValue(lbl, PromptText);
                        _ = ctl;
                    }
                }
                catch { }
            }

            // ② 搜索框
            var search = new LineEdit
            {
                Name = "GuBenMingGuSearch",
                PlaceholderText = "搜索卡名 / 关键词",
                ClearButtonEnabled = true,
            };
            search.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            search.AnchorLeft = 0.5f;
            search.AnchorRight = 0.5f;
            search.AnchorTop = 0f;
            search.AnchorBottom = 0f;
            search.OffsetLeft = -220f;
            search.OffsetRight = 220f;
            search.OffsetTop = 84f;
            search.OffsetBottom = 132f;
            search.AddThemeStyleboxOverride(Normal, MakeStyleBox());
            search.AddThemeStyleboxOverride(Focus, MakeStyleBox());
            search.TextChanged += q =>
            {
                _query = q ?? "";
                ApplyFilter(grid, cards);
            };
            __instance.AddChild(search, false, Node.InternalMode.Back);

            // ③ 类型下拉
            var typeLabels = new List<string> { "全部类型", "攻击", "技能", "能力" };
            var typeBtn = CreateDropdown("GuBenMingGuTypeFilter", typeLabels, -212f, -72f, 140f);
            typeBtn.ItemSelected += idx =>
            {
                _typeFilter = idx switch
                {
                    1 => CardType.Attack,
                    2 => CardType.Skill,
                    3 => CardType.Power,
                    _ => null,
                };
                ApplyFilter(grid, cards);
            };
            __instance.AddChild(typeBtn, false, Node.InternalMode.Back);

            // ④ 道属下拉（本尊者的正 + 奇）
            var daoLabels = new List<string> { "全部道属" };
            var daoValues = new List<string?> { null };
            foreach (var d in DaoOptions)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                daoLabels.Add(d);
                daoValues.Add(d);
            }
            var daoBtn = CreateDropdown("GuBenMingGuDaoFilter", daoLabels, 72f, 212f, 140f);
            daoBtn.ItemSelected += idx =>
            {
                _daoFilter = (idx >= 0 && idx < daoValues.Count) ? daoValues[(int)idx] : null;
                ApplyFilter(grid, cards);
            };
            __instance.AddChild(daoBtn, false, Node.InternalMode.Back);

            // ⑤ 网格下移，给上面三件让位（同参考实现：184）
            if (grid is Control gc) gc.OffsetTop = GridTop;
        }
        catch (Exception e)
        {
            GD.Print("[本命蛊] 选卡屏注入失败（不影响选牌）: " + e.Message);
        }
    }

    private static StyleBoxFlat MakeStyleBox()
    {
        var box = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.85f) };
        box.SetBorderWidthAll(2);
        box.BorderColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        return box;
    }

    private static OptionButton CreateDropdown(string name, List<string> labels, float left, float right, float top)
    {
        var btn = new OptionButton { Name = name };
        btn.AnchorLeft = 0.5f;
        btn.AnchorRight = 0.5f;
        btn.AnchorTop = 0f;
        btn.AnchorBottom = 0f;
        btn.OffsetLeft = left;
        btn.OffsetRight = right;
        btn.OffsetTop = top;
        btn.OffsetBottom = top + 40f;
        foreach (var l in labels) btn.AddItem(l, -1);
        btn.Select(0);
        btn.AddThemeStyleboxOverride(Normal, MakeStyleBox());
        btn.AddThemeStyleboxOverride(Hover, MakeStyleBox());
        btn.AddThemeStyleboxOverride(Pressed, MakeStyleBox());
        btn.AddThemeStyleboxOverride(Focus, MakeStyleBox());
        btn.AddThemeColorOverride("font_color", Colors.White);
        return btn;
    }

    private static void ApplyFilter(NCardGrid grid, IReadOnlyList<CardModel> cards)
    {
        try
        {
            IEnumerable<CardModel> q = cards;

            if (_typeFilter.HasValue)
            {
                var t = _typeFilter.Value;
                q = q.Where(c => SafeType(c) == t);
            }

            if (!string.IsNullOrEmpty(_daoFilter))
            {
                string dao = _daoFilter!;
                q = q.Where(c => string.Equals(SafeSchool(c), dao, StringComparison.Ordinal));
            }

            string norm = Normalize(_query);
            if (norm.Length > 0)
            {
                q = q.Where(c => Normalize(SafeTitle(c)).Contains(norm, StringComparison.Ordinal)
                              || Normalize(SafeEntry(c)).Contains(norm, StringComparison.Ordinal));
            }

            var list = q.ToList();
            grid.SetCards(list, PileType.None, new List<SortingOrders> { SortingOrders.Ascending }, null);
            grid.SetScrollPosition(0f);
            if (grid is Control c) c.OffsetTop = GridTop;

            GD.Print("[本命蛊] 筛选: 候选=" + cards.Count + " 命中=" + list.Count
                     + " 词='" + _query + "' 类型=" + (_typeFilter?.ToString() ?? "全部")
                     + " 道=" + (_daoFilter ?? "全部"));
        }
        catch (Exception e)
        {
            GD.Print("[本命蛊] 过滤失败: " + e.Message);
        }
    }

    // ===== 小工具 =====
    private static CardType SafeType(CardModel? c)
    {
        try { return c is null ? CardType.None : c.Type; } catch { return CardType.None; }
    }

    private static string SafeSchool(CardModel? c)
    {
        try { return GuDaoHen.SchoolOf(c) ?? ""; } catch { return ""; }
    }

    private static string SafeTitle(CardModel? c) => GuBenMingGu.SafeTitle(c);

    private static string SafeEntry(CardModel? c) => GuBenMingGu.SafeEntry(c);

    /// <summary>小写、去空白、去富文本标签；不依赖原版 NSearchBar.Normalize（避免版本差异）。</summary>
    private static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s!.Length);
        bool inTag = false;
        foreach (char ch in s)
        {
            if (ch == '[') { inTag = true; continue; }
            if (ch == ']' && inTag) { inTag = false; continue; }
            if (inTag) continue;
            if (char.IsWhiteSpace(ch)) continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }
}
