// ★R1116（2026-12-27）：皮肤包 · 角色换肤 = SkinSwitcher 面板的全功能镜像。
//
// ── 用户口径 ──
//   「我们的mod配置设置里要有选人界面的皮肤切换器的所有功能，皮肤包·角色换肤的功能包括注册的
//     所有角色还有其他模组的角色，皮肤切换器有的功能我们mod设置配置里皮肤包·角色换肤都要有完整的。」
//
// ── 对照表（SkinSwitcher 面板 → 本页分区）──
//   角色外观（按角色分组 / 勾选启用 / ↑↓ 优先级 / 还原原始 / 身体·卡面分离）
//        → skins（全角色分页选择） + skin_detail（精调：逐皮肤启用、上移下移、身体/卡面）
//   卡牌卡面（上者优先）
//        → skin_cards（总开关 + 当前包 + 逐包启用 + 上移下移）
//   怪物/先古/商人/生物/事件/战斗背景/遗物/选人背景·立绘
//        → skin_entities（9 个类别各一条选择）
//   预设（整套外观快照）
//        → skin_presets（选择 / 套用 / 删除 / 保存当前）
//   跨角色套用（角色 ← 皮肤，强制）
//        → skin_presets 里的「跨角色套用」段
//   加载顺序（pck 套装，越靠后越压住前面的）
//        → skin_order
//   逐帧微调（位移 / Z 轴 / 帧率 / 更新率，全局 + 按皮肤专属）
//        → skin_tuning
//   语言 / 诊断
//        → skin_presets 里的语言档 + skin_faq 的体检按钮
//
// ── 生效时机（诚实说明）──
//   所有写入都是直接改 SkinSwitcher 的 skin_choices.json。它只在启动期 Load ⇒ 换皮要重启游戏。
//   本文件不引用 SkinSwitcher.dll，也不假装"即时生效"。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using STS2RitsuLib;
using STS2RitsuLib.Data;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;
using STS2RitsuLib.Utils.Persistence.Migration;

namespace GuZhenRenWujiGuzhenrenChar;

internal static partial class GuSettingsPage
{
    private const int SkinPageSize = 60;

    // ── 绑定工厂（全部转发到 GuSkinBridge → skin_choices.json）────────
    private static ModSettingsCallbackValueBinding<string> SkinBinding(string target) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<string>)(() => GuSkinBridge.GetSelected(target)),
            (Action<string>)(v => GuSkinBridge.SetSelected(target, v)),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<string> SkinMetaBinding(string metaKey) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<string>)(() => GuSkinBridge.GetMeta(metaKey)),
            (Action<string>)(v => GuSkinBridge.SetMeta(metaKey, v)),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<bool> SkinFlagBinding(string metaKey, bool def) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)(() => GuSkinBridge.GetFlag(metaKey, def)),
            (Action<bool>)(v => GuSkinBridge.SetFlag(metaKey, v)),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<double> SkinDoubleBinding(string metaKey, double def, double lo, double hi) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<double>)(() =>
            {
                string raw = GuSkinBridge.GetMeta(metaKey);
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return Math.Clamp(v, lo, hi);
                return def;
            }),
            (Action<double>)(v => GuSkinBridge.SetMeta(metaKey,
                Math.Clamp(v, lo, hi).ToString("0.###", CultureInfo.InvariantCulture))),
            new Action(Save));

    /// <summary>皮肤库里有皮肤的角色（能真正换肤的那些）。</summary>
    private static List<KeyValuePair<string, string>> SkinCharacters()
    {
        var rows = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> c in GuSkinBridge.AllCharacters())
            if (GuSkinBridge.SkinsOf(c.Key).Count > 0) rows.Add(c);
        return rows;
    }

    private static int SkinPage()
    {
        string raw = GuSkinBridge.GetMeta("_uiPage");
        return int.TryParse(raw, out int p) && p >= 0 ? p : 0;
    }

    /// <summary>精调角色：默认第一套皮肤最多的那个，玩家可在 skin_detail 里改。</summary>
    private static string SkinDetailChar()
    {
        string sel = GuSkinBridge.GetMeta("_uiDetail");
        if (sel.Length > 0 && GuSkinBridge.SkinsOf(sel).Count > 0) return sel;
        string best = "";
        int bestN = -1;
        foreach (KeyValuePair<string, string> c in SkinCharacters())
        {
            int n = GuSkinBridge.SkinsOf(c.Key).Count;
            if (n > bestN) { bestN = n; best = c.Key; }
        }
        return best;
    }

    private static string SkinCharName(string key)
    {
        string label = SkinTargetLabel(key, GuSkinBridge.SkinsOf(key));
        return label;
    }

    private static string SkinKindTag(GuSkinInfo s) => s.Kind switch
    {
        "pck" => Pick("·pck", "·pck"),
        "spine" => Pick("·骨架", "·bone"),
        "frames" => Pick("·帧", "·frames"),
        "cards" => Pick("·卡面", "·cards"),
        "overlay" => Pick("·贴图", "·overlay"),
        "selectbg" => Pick("·选人背景", "·select-bg"),
        "selectportrait" => Pick("·选人立绘", "·select-portrait"),
        _ => "",
    };

    private static List<ModSettingsChoiceOption<string>> SkinOptions(string target, bool includeDefault = true)
    {
        var opts = new List<ModSettingsChoiceOption<string>>();
        if (includeDefault) opts.Add(new ModSettingsChoiceOption<string>("", Txt(() => Pick("（默认外观）", "(default)"))));
        foreach (GuSkinInfo s in GuSkinBridge.SkinsOf(target))
            opts.Add(new ModSettingsChoiceOption<string>(s.Id, ModSettingsText.Literal(s.Name + "  [" + s.Id + "]" + SkinKindTag(s))));
        return opts;
    }

    // ══ 分区一：skins（全角色分页选择）══════════════════════════
    private static void BuildSkinSection(ModSettingsSectionBuilder section)
    {
        var chars = SkinCharacters();
        int pages = Math.Max(1, (chars.Count + SkinPageSize - 1) / SkinPageSize);
        int page = Math.Min(SkinPage(), pages - 1);
        int from = page * SkinPageSize;
        int to = Math.Min(chars.Count, from + SkinPageSize);
        int allChars = GuSkinBridge.AllCharacters().Count;

        section.WithTitle(Txt(() => Pick("皮肤包 · 角色换肤", "Skins · characters")))
            .WithDescription(Txt(() => Pick(
                "这是 SkinSwitcher 面板的全功能镜像：改的是它同一份 skin_choices.json，两边互通。\n" +
                "本页列出**全部角色**（游戏本体 + 所有已注册模组角色），每 60 个一页，用下面两个按钮翻页。\n" +
                "★ 写入立刻落盘，但 SkinSwitcher 只在启动期加载 ⇒ **重启游戏后生效**；" +
                "逐皮肤启用、优先级顺序、身体/卡面分离、卡面包、实体贴图、预设、pck 顺序、逐帧微调都在后面几个分区。",
                "Full mirror of SkinSwitcher's panel; edits its skin_choices.json, so both stay in sync.\n" +
                "Lists every character (base game + all registered mods), 60 per page.\n" +
                "★ Written immediately; SkinSwitcher loads at startup ⇒ restart the game.")))
            .AddParagraph("sk2_stat", ModSettingsText.Dynamic((Func<string>)(() =>
                GuSkinBridge.ByTarget.Count == 0
                    ? (Pick("没找到皮肤库：", "Skin library not found: ") + GuSkinBridge.DataDir)
                    : Pick(
                        $"皮肤库：{GuSkinBridge.ByTarget.Values.Sum(v => v.Count)} 套 / {GuSkinBridge.ByTarget.Count} 个 target；"
                        + $"角色清单 {allChars} 个，其中 {chars.Count} 个有皮肤包，本页显示第 {page + 1}/{pages} 页（{from + 1}-{to}）。",
                        $"Library: {GuSkinBridge.ByTarget.Values.Sum(v => v.Count)} skins / {GuSkinBridge.ByTarget.Count} targets; "
                        + $"{allChars} characters, {chars.Count} with packs; page {page + 1}/{pages} ({from + 1}-{to}).")
            ), (IModSettingsBinding[])(object)new IModSettingsBinding[0]))
            .AddButton("sk2_panel_open",
                Txt(() => Pick("打开皮肤切换器（选人界面那个真面板）", "Open the real skin panel")),
                Txt(() => Pick("⧉ 打开真面板", "⧉ Open panel")),
                (Action)(() => GD.Print("[蛊界设置页] " + GuSkinPanelMount.Open())),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("挂的就是选人界面上那个 SkinSwitcher 面板本体（不是我们复刻的列表）：拖动标题条可移动、点标题折叠。它和本页读写同一份配置。",
                               "Mounts SkinSwitcher's own panel (the one on the character-select screen), reading the same config as this page.")))
            .AddButton("sk2_panel_close",
                Txt(() => Pick("关闭该面板", "Close panel")),
                Txt(() => Pick("✕ 关闭", "✕ Close")),
                (Action)(() => GD.Print("[蛊界设置页] " + GuSkinPanelMount.Close())),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("只撤我们挂的那一层，不动 SkinSwitcher 自己的任何节点。", "Removes only our layer.")))
            .AddParagraph("sk2_panel_state", ModSettingsText.Dynamic((Func<string>)(() =>
                GuSkinPanelMount.Available()
                    ? (GuSkinPanelMount.Opened()
                        ? Pick("皮肤切换器真面板：已打开（屏幕上方那条可拖动的标题条）。", "Real panel: open (drag its title bar).")
                        : Pick("皮肤切换器真面板：未打开。点上面的「打开真面板」即可。", "Real panel: closed."))
                    : Pick("没检测到 SkinSwitcher.dll —— 皮肤切换器模组没装或没加载，真面板开不了（下面这些行仍然能直接改配置）。",
                           "SkinSwitcher.dll not loaded — the real panel is unavailable; the rows below still edit the config.")),
            (IModSettingsBinding[])(object)new IModSettingsBinding[0]))
            .AddButton("sk2_prev",
                Txt(() => Pick("上一页", "Previous page")),
                Txt(() => Pick("◀ 翻页", "◀ Page")),
                (Action)(() => GuSkinBridge.SetMeta("_uiPage", Math.Max(0, page - 1).ToString(CultureInfo.InvariantCulture))),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("改完重开这个设置页就能看到上一批角色。", "Reopen this settings page to see the previous batch.")))
            .AddButton("sk2_next",
                Txt(() => Pick("下一页", "Next page")),
                Txt(() => Pick("翻页 ▶", "Page ▶")),
                (Action)(() => GuSkinBridge.SetMeta("_uiPage", Math.Min(pages - 1, page + 1).ToString(CultureInfo.InvariantCulture))),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("改完重开这个设置页就能看到下一批角色。", "Reopen this settings page to see the next batch.")));

        if (chars.Count == 0)
        {
            section.AddParagraph("sk2_empty", Txt(() => Pick(
                "皮肤库里一个带 target 的皮肤包都没有。把皮肤包放进 mods\\SkinSwitcher\\data\\skins\\<包名>\\，里面写 skin.json（target 写角色键，或 \"*\" 表示通用）。",
                "No skin packs with a target found. Put packs into mods/SkinSwitcher/data/skins/<name>/ with a skin.json (target = character key, or \"*\" for all).")));
            return;
        }

        for (int i = from; i < to; i++)
        {
            KeyValuePair<string, string> c = chars[i];
            List<GuSkinInfo> skins = GuSkinBridge.SkinsOf(c.Key);
            section.AddChoice("sk2_ch_" + c.Key,
                ModSettingsText.Literal(SkinCharName(c.Key) + "（" + skins.Count + " 套）"),
                (IModSettingsValueBinding<string>)(object)SkinBinding(c.Key),
                SkinOptions(c.Key),
                Txt(() => Pick("选完重启游戏生效；想逐套启用/调顺序请到「皮肤包 · 逐角色精调」。",
                               "Restart to apply; per-skin enable and ordering live in the detail section.")),
                ModSettingsChoicePresentation.Stepper);
        }
    }

    // ══ 分区二：skin_detail（逐皮肤启用 + 优先级顺序 + 身体/卡面）══
    private static void BuildSkinDetailSection(ModSettingsSectionBuilder section)
    {
        string ch = SkinDetailChar();
        List<GuSkinInfo> skins = ch.Length == 0 ? new List<GuSkinInfo>() : GuSkinBridge.SkinsOf(ch);

        var charOpts = new List<ModSettingsChoiceOption<string>>();
        foreach (KeyValuePair<string, string> c in SkinCharacters())
            charOpts.Add(new(c.Key, ModSettingsText.Literal(SkinCharName(c.Key) + "（" + GuSkinBridge.SkinsOf(c.Key).Count + " 套）")));

        section.WithTitle(Txt(() => Pick("皮肤包 · 逐角色精调", "Skins · per-character detail")))
            .WithDescription(Txt(() => Pick(
                "先选一个角色，再对它的每一套皮肤做「启用 / 停用」和「上移 / 下移」——和 SkinSwitcher 面板里的勾选与 ↑↓ 完全同一份数据（_off_ 与 _order_ 槽）。\n" +
                "面板取「顺序里第一个仍启用的」那套；全停用 = 还原原始外观。",
                "Pick a character, then enable/disable each of its skins and move them up/down — same data as SkinSwitcher's checks and ↑↓ (_off_ / _order_).\n" +
                "The panel takes the first still-enabled skin in the list; disabling all restores the original look.")))
            .AddChoice("sk2_detail_char",
                Txt(() => Pick("当前精调角色", "Character")),
                (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_uiDetail"),
                charOpts,
                Txt(() => Pick("改完重开设置页，下面的皮肤行会换成这个角色的。", "Reopen the settings page to load this character's skins.")),
                ModSettingsChoicePresentation.Stepper);

        if (ch.Length == 0 || skins.Count == 0)
        {
            section.AddParagraph("sk2_detail_none", Txt(() => Pick("当前角色没有皮肤包，先在 skins 分区选一个带皮肤的角色。",
                                                                  "This character has no packs; pick one with skins first.")));
            return;
        }

        section.AddChoice("sk2_detail_choice",
            ModSettingsText.Literal(SkinCharName(ch)),
            (IModSettingsValueBinding<string>)(object)SkinBinding(ch),
            SkinOptions(ch),
            Txt(() => Pick("这就是面板里「点一下切到这套」的那一步。", "Same as clicking a skin in the panel.")),
            ModSettingsChoicePresentation.Stepper)
            .AddToggle("sk2_detail_body",
                Txt(() => Pick("套用身体（关掉＝保留本体战斗立绘）", "Apply body (off = keep vanilla combat art)")),
                (IModSettingsValueBinding<bool>)(object)SkinFlagBinding("_body_" + ch, true),
                Txt(() => Pick("对应面板每行的「套用身体」勾。关＝只换卡面/图标等其它部分。",
                               "The panel's per-row 'Apply body' check.")),
                (Func<bool>?)null)
            .AddToggle("sk2_detail_cards",
                Txt(() => Pick("套用卡面（关掉＝保留原版卡面）", "Apply cards (off = vanilla card art)")),
                (IModSettingsValueBinding<bool>)(object)SkinFlagBinding("_cards_" + ch, true),
                Txt(() => Pick("对应面板每行的「套用卡面」勾。", "The panel's per-row 'Apply cards' check.")),
                (Func<bool>?)null)
            .AddButton("sk2_detail_restore",
                Txt(() => Pick("还原该角色原始外观", "Restore original look")),
                Txt(() => Pick("还原", "Restore")),
                (Action)(() => GuSkinBridge.SetSelected(ch, "")),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("删掉 skin_choices.json 里这个角色的选择档（面板的「还原原始外观」按钮同义）。重启生效。",
                               "Removes this character's entry (same as the panel's Restore button). Restart to apply.")));

        for (int i = 0; i < skins.Count; i++)
        {
            GuSkinInfo s = skins[i];
            string key = "sk2_en_" + ch + "_" + s.Id.Replace(' ', '_');
            section.AddToggle(key,
                ModSettingsText.Literal(Pick($"启用：{s.Name}", $"Enable: {s.Name}") + SkinKindTag(s)),
                (IModSettingsValueBinding<bool>)(object)SkinEnableBinding(ch, s.Id),
                Txt(() => Pick("停用＝写 _off_ 槽，面板会跳过这套。", "Off = writes the _off_ slot; the panel skips this skin.")),
                (Func<bool>?)null);

            section.AddButton("sk2_up_" + ch + "_" + s.Id,
                ModSettingsText.Literal(Pick($"上移：{s.Name}", $"Move up: {s.Name}")),
                Txt(() => Pick("↑ 上移一位", "↑ Up one")),
                (Action)(() => GuSkinBridge.MoveOrder(ch, s.Id, -1)),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("优先级顺序，越靠前越先被面板选中。", "Priority order; earlier wins.")));

            section.AddButton("sk2_dn_" + ch + "_" + s.Id,
                ModSettingsText.Literal(Pick($"下移：{s.Name}", $"Move down: {s.Name}")),
                Txt(() => Pick("↓ 下移一位", "↓ Down one")),
                (Action)(() => GuSkinBridge.MoveOrder(ch, s.Id, 1)),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("优先级顺序，越靠后越晚被选中。", "Priority order; later loses.")));
        }
    }

    /// <summary>逐皮肤启用绑定的工厂（默认 true＝启用）。</summary>
    private static ModSettingsCallbackValueBinding<bool> SkinEnableBinding(string ch, string skinId) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)(() => GuSkinBridge.IsSkinEnabled(ch, skinId)),
            (Action<bool>)(v => GuSkinBridge.SetSkinEnabled(ch, skinId, v)),
            new Action(Save));

    // ══ 分区三：skin_cards（卡面包）════════════════════════════
    private static void BuildSkinCardsSection(ModSettingsSectionBuilder section)
    {
        List<GuSkinInfo> packs = GuSkinBridge.CardPacks();
        var opts = new List<ModSettingsChoiceOption<string>> { new("", Txt(() => Pick("（不使用卡面包）", "(none)"))) };
        foreach (GuSkinInfo p in packs)
            opts.Add(new(p.Id, ModSettingsText.Literal(p.Name + "  [" + p.Id + "]")));

        section.WithTitle(Txt(() => Pick("皮肤包 · 卡牌卡面", "Skins · card art")))
            .WithDescription(Txt(() => Pick(
                "与 SkinSwitcher 面板「卡牌卡面（上者优先）」同一份数据：总开关、当前包、逐包启用、上下移顺序。\n" +
                "卡面按卡名匹配（不含卡池）；改完要**重新进一次战斗**才刷新。",
                "Same data as the panel's card-art section: master switch, active pack, per-pack enable, ordering.\n" +
                "Cards match by name; re-enter combat to refresh.")))
            .AddToggle("sk2_card_on",
                Txt(() => Pick("启用卡面包", "Enable card packs")),
                (IModSettingsValueBinding<bool>)(object)SkinFlagBinding("_cardSkinEnabled", false),
                Txt(() => Pick("对应面板的卡面总开关（_cardSkinEnabled）。", "The panel's card master switch.")),
                (Func<bool>?)null)
            .AddChoice("sk2_card_active",
                Txt(() => Pick("当前卡面包", "Active pack")),
                (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_cardSkin"),
                opts,
                Txt(() => Pick("对应面板里点选的那一个卡面包（_cardSkin）。", "The pack selected in the panel (_cardSkin).")),
                ModSettingsChoicePresentation.Stepper);

        if (packs.Count == 0)
        {
            section.AddParagraph("sk2_card_none", Txt(() => Pick(
                "没有卡面包。卡面包＝皮肤目录里带 cards.json 的包（{ \"cards\": { \"strike\": \"strike.png\" } }）。",
                "No card packs. A card pack = a skin folder containing cards.json.")));
            return;
        }

        foreach (GuSkinInfo p in packs)
        {
            section.AddToggle("sk2_card_en_" + p.Id,
                ModSettingsText.Literal(Pick($"启用：{p.Name}", $"Enable: {p.Name}")),
                (IModSettingsValueBinding<bool>)(object)SkinCardPackBinding(p.Id),
                Txt(() => Pick("停用＝写 _offCard_ 槽。", "Off = writes the _offCard_ slot.")),
                (Func<bool>?)null)
                .AddButton("sk2_card_up_" + p.Id,
                    ModSettingsText.Literal(Pick($"上移：{p.Name}", $"Move up: {p.Name}")),
                    Txt(() => Pick("↑ 上移一位", "↑ Up one")),
                    (Action)(() => GuSkinBridge.MoveCardPack(p.Id, -1)),
                    ModSettingsButtonTone.Normal,
                    Txt(() => Pick("上面的包压住下面的包。", "Upper pack wins over lower.")))
                .AddButton("sk2_card_dn_" + p.Id,
                    ModSettingsText.Literal(Pick($"下移：{p.Name}", $"Move down: {p.Name}")),
                    Txt(() => Pick("↓ 下移一位", "↓ Down one")),
                    (Action)(() => GuSkinBridge.MoveCardPack(p.Id, 1)),
                    ModSettingsButtonTone.Normal,
                    Txt(() => Pick("顺序存 _orderCard。", "Order is stored in _orderCard.")));
        }
    }

    private static ModSettingsCallbackValueBinding<bool> SkinCardPackBinding(string packId) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)(() => GuSkinBridge.IsCardPackEnabled(packId)),
            (Action<bool>)(v => GuSkinBridge.SetCardPackEnabled(packId, v)),
            new Action(Save));

    // ══ 分区四：skin_entities（怪物/先古/商人/生物/事件/背景/遗物/选人背景·立绘）══
    private static void BuildSkinEntitiesSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("皮肤包 · 实体贴图（怪物 / 事件 / 背景 / 选人）",
                                         "Skins · entity art (monsters / events / backgrounds / select)")))
            .WithDescription(Txt(() => Pick(
                "对应 SkinSwitcher 面板「怪物 / 先古 / 商人 / 生物 / 事件 / 战斗背景 / 选人界面」那一段：每个类别选一套，选中即替换贴图。\n" +
                "选人界面·背景大图与选人界面·立绘这两类，和本模组自己的选人美术抢同一个位置：两边都开时以本模组为准，想交还就关掉本模组的角色美术项。",
                "Mirrors the panel's entity section: one pick per category.\n" +
                "The two select-screen categories share the same slot as this mod's own select art; ours wins when both are on.")));

        int shown = 0;
        foreach ((string key, string zh, string en) in GuSkinBridge.EntityCats)
        {
            List<GuSkinInfo> skins = GuSkinBridge.EntitySkins(key);
            if (skins.Count == 0) continue;
            var opts = new List<ModSettingsChoiceOption<string>> { new("", Txt(() => Pick("（原版贴图）", "(vanilla)"))) };
            foreach (GuSkinInfo s in skins)
                opts.Add(new(s.Id, ModSettingsText.Literal(s.Name + "  [" + s.Id + "]")));

            section.AddChoice("sk2_ent_" + key,
                ModSettingsText.Literal(Pick(zh, en) + "（" + skins.Count + "）"),
                (IModSettingsValueBinding<string>)(object)SkinMetaBinding("#" + key),
                opts,
                Txt(() => Pick("存 #" + key + " 槽，与面板同一键。重启生效。", "Stored in #" + key + ", same key as the panel. Restart to apply.")),
                ModSettingsChoicePresentation.Stepper);
            shown++;
        }

        if (shown == 0)
            section.AddParagraph("sk2_ent_none", Txt(() => Pick(
                "还没有怪物 / 事件 / 背景类皮肤包。skin.json 里写 \"kind\":\"overlay\"、\"category\":\"event\"，再写 overrides 贴图规则即可。",
                "No entity packs yet: use \"kind\":\"overlay\" plus \"category\":\"event\" and overrides rules.")));
    }

    // ══ 分区五：skin_presets（预设 + 跨角色套用 + 语言）════════════
    private static void BuildSkinPresetsSection(ModSettingsSectionBuilder section)
    {
        List<string> names = GuSkinBridge.PresetNames();
        List<KeyValuePair<string, string>> chars = SkinCharacters();

        string crossChar = GuSkinBridge.GetMeta("_crossChar");

        section.WithTitle(Txt(() => Pick("皮肤包 · 预设与跨角色套用", "Skins · presets & cross-apply")));
        section.WithDescription(Txt(() => Pick(
            "预设＝整套外观快照（所有角色的选择 + 当前卡面包），存在 skin_choices.json 的 _preset_<名字> 槽里，和面板的「存为预设 / 套用 / 删除」同一份数据。\n" +
            "跨角色套用＝把某套皮肤强制套到另一个角色（面板的「角色 ← 皮肤，强制」），例如静默猎手 ← 修罗铠甲·猎影逐渊。",
            "A preset snapshots every character choice plus the active card pack (stored in _preset_<name>).\n" +
            "Cross-apply forces a skin onto another character.")));

        var presetOpts = new List<ModSettingsChoiceOption<string>>();
        presetOpts.Add(new ModSettingsChoiceOption<string>("", Txt(() => Pick("（未选择）", "(none)"))));
        foreach (string n in names)
            presetOpts.Add(new ModSettingsChoiceOption<string>(n, ModSettingsText.Literal(n)));

        section.AddChoice("sk2_preset_pick",
            Txt(() => Pick("预设", "Preset")),
            (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_presetPick"),
            presetOpts,
            Txt(() => Pick("只是选中，点下面「套用」才生效。", "Selecting only; press Apply to take effect.")),
            ModSettingsChoicePresentation.Stepper);

        section.AddButton("sk2_preset_apply",
            Txt(() => Pick("套用选中预设", "Apply preset")),
            Txt(() => Pick("✔ 套用", "✔ Apply")),
            (Action)(() =>
            {
                string n = GuSkinBridge.GetMeta("_presetPick");
                if (n.Length == 0) { GD.Print("[蛊界设置页] 没有选中预设"); return; }
                GuSkinBridge.ApplyPreset(n);
            }),
            ModSettingsButtonTone.Normal,
            Txt(() => Pick("会先清空现有全部角色选择，再写入快照，并套用快照里的卡面包。重启生效。",
                           "Clears all current choices, writes the snapshot, applies its card pack. Restart to apply.")));

        section.AddButton("sk2_preset_save",
            Txt(() => Pick("把当前整套外观存为预设", "Save current look as preset")),
            Txt(() => Pick("💾 保存", "💾 Save")),
            (Action)(() =>
            {
                string n = GuSkinBridge.NextPresetName();
                if (n.Length == 0) { GD.Print("[蛊界设置页] 预设名已满，先删几个"); return; }
                GuSkinBridge.SavePreset(n);
                GD.Print("[蛊界设置页] 已存为预设「" + n + "」");
            }),
            ModSettingsButtonTone.Normal,
            Txt(() => Pick("自动命名「预设N」（重名自动跳过）。", "Auto-named 预设N, duplicates skipped.")));

        section.AddButton("sk2_preset_del",
            Txt(() => Pick("删除选中预设", "Delete preset")),
            Txt(() => Pick("🗑 删除", "🗑 Delete")),
            (Action)(() =>
            {
                string n = GuSkinBridge.GetMeta("_presetPick");
                if (n.Length > 0) GuSkinBridge.DeletePreset(n);
            }),
            ModSettingsButtonTone.Normal,
            Txt(() => Pick("只删 _preset_<名字> 这一槽，不动当前选择。", "Removes only the _preset_ slot.")));

        section.AddHeader("sk2_cross_h", Txt(() => Pick("跨角色套用（角色 ← 皮肤，强制）", "Cross-apply (character ← skin)")));

        var charOpts = new List<ModSettingsChoiceOption<string>>();
        foreach (KeyValuePair<string, string> c in chars)
            charOpts.Add(new ModSettingsChoiceOption<string>(c.Key,
                ModSettingsText.Literal(SkinCharName(c.Key) + "（" + GuSkinBridge.SkinsOf(c.Key).Count + " 套）")));

        section.AddChoice("sk2_cross_char",
            Txt(() => Pick("角色", "Character")),
            (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_crossChar"),
            charOpts,
            Txt(() => Pick("改完重开设置页，下面的皮肤列表会换成这个角色的。", "Reopen to load this character's skins.")),
            ModSettingsChoicePresentation.Stepper);

        var crossSkinOpts = new List<ModSettingsChoiceOption<string>>();
        crossSkinOpts.Add(new ModSettingsChoiceOption<string>("", Txt(() => Pick("（未选择）", "(none)"))));
        if (crossChar.Length > 0)
            foreach (GuSkinInfo s in GuSkinBridge.SkinsOf(crossChar))
                crossSkinOpts.Add(new ModSettingsChoiceOption<string>(s.Id, ModSettingsText.Literal(s.Name + "  [" + s.Id + "]")));

        section.AddChoice("sk2_cross_skin",
            Txt(() => Pick("皮肤", "Skin")),
            (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_crossSkin"),
            crossSkinOpts,
            Txt(() => Pick("只列「角色」那一栏所选角色的皮肤。", "Only the skins of the chosen character.")),
            ModSettingsChoicePresentation.Stepper);

        section.AddButton("sk2_cross_apply",
            Txt(() => Pick("套用到该角色", "Apply to character")),
            Txt(() => Pick("✔ 套用", "✔ Apply")),
            (Action)(() =>
            {
                string c = GuSkinBridge.GetMeta("_crossChar");
                string s = GuSkinBridge.GetMeta("_crossSkin");
                if (c.Length == 0 || s.Length == 0) { GD.Print("[蛊界设置页] 跨角色套用：角色或皮肤没选"); return; }
                GuSkinBridge.SetSelected(c, s);
                GD.Print("[蛊界设置页] 跨角色套用 " + c + " ← " + s + "（重启生效）");
            }),
            ModSettingsButtonTone.Normal,
            Txt(() => Pick("写进该角色的选择档，进战斗即按这套皮肤走。重启生效。", "Writes that character's entry; applies on restart.")));

        section.AddHeader("sk2_lang_h", Txt(() => Pick("SkinSwitcher 面板语言", "SkinSwitcher panel language")));

        var langOpts = new List<ModSettingsChoiceOption<string>>();
        langOpts.Add(new ModSettingsChoiceOption<string>("", Txt(() => Pick("跟随系统", "System"))));
        langOpts.Add(new ModSettingsChoiceOption<string>("zh", ModSettingsText.Literal("中文")));
        langOpts.Add(new ModSettingsChoiceOption<string>("en", ModSettingsText.Literal("English")));

        section.AddChoice("sk2_lang",
            Txt(() => Pick("语言档", "Language")),
            (IModSettingsValueBinding<string>)(object)SkinMetaBinding("_uiLang"),
            langOpts,
            Txt(() => Pick("对应面板右上角的语言按钮（_uiLang 槽）。", "Same as the panel's language button.")),
            ModSettingsChoicePresentation.Stepper);
    }

    // ══ 分区六：skin_order（pck 整套皮肤挂载顺序）══════════════════
    private static void BuildSkinOrderSection(ModSettingsSectionBuilder section)
    {
        List<string> packs = GuSkinBridge.PckPacks();
        section.WithTitle(Txt(() => Pick("皮肤包 · 加载顺序（pck 套装）", "Skins · load order (pck packs)")))
            .WithDescription(Txt(() => Pick(
                "只有 kind=pck 的整套皮肤看这个顺序：越靠后挂载越晚、越能压住别人（面板「越靠后越压住前面的」原话）。\n" +
                "overlay / 帧皮 / 骨架都是即时生效，不看这个顺序。改完需重启。",
                "Only kind=pck packs follow this order: later mounts win.\nOverlay / frames / bone skins ignore it. Restart to apply.")))
            .AddParagraph("sk2_order_list", ModSettingsText.Dynamic((Func<string>)(() =>
            {
                if (packs.Count == 0) return Pick("还没有 kind=pck 的整套皮肤包。", "No kind=pck packs yet.");
                var order = GuSkinBridge.GetMeta("_mountOrder");
                return Pick("当前顺序（_mountOrder）：", "Current order (_mountOrder): ") + (order.Length == 0 ? "（未设置，按皮肤库默认）" : order);
            }), (IModSettingsBinding[])(object)new IModSettingsBinding[0]));

        foreach (string id in packs)
        {
            section.AddButton("sk2_ord_up_" + id,
                ModSettingsText.Literal(Pick($"上移：{id}", $"Move up: {id}")),
                Txt(() => Pick("↑ 上移一位", "↑ Up one")),
                (Action)(() => GuSkinBridge.MoveMountOrder(id, -1)),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("顺序存 _mountOrder。", "Stored in _mountOrder.")))
                .AddButton("sk2_ord_dn_" + id,
                    ModSettingsText.Literal(Pick($"下移：{id}", $"Move down: {id}")),
                    Txt(() => Pick("↓ 下移一位", "↓ Down one")),
                    (Action)(() => GuSkinBridge.MoveMountOrder(id, 1)),
                    ModSettingsButtonTone.Normal,
                    Txt(() => Pick("越靠后越晚挂载。", "Later = mounted later.")));
        }
    }

    // ══ 分区七：skin_tuning（逐帧微调：位移 / Z 轴 / 帧率 / 更新率）══
    private static void BuildSkinTuningSection(ModSettingsSectionBuilder section)
    {
        string ch = SkinDetailChar();
        List<GuSkinInfo> skins = ch.Length == 0 ? new List<GuSkinInfo>() : GuSkinBridge.SkinsOf(ch);
        string cur = ch.Length == 0 ? "" : GuSkinBridge.GetSelected(ch);

        section.WithTitle(Txt(() => Pick("皮肤包 · 逐帧微调（位移 / 大小 / 帧率）", "Skins · frame tuning")))
            .WithDescription(Txt(() => Pick(
                "对应 SkinSwitcher 面板那组「落位 / Z 轴 / 帧率 / 立绘更新率」旋钮，存的是同一批槽（_framesNudge / _framesZoom / _framesFps / _framesFpsAbs / _fx_<皮肤id>）。\n" +
                "全局值对所有帧皮生效；「按皮肤专属」只影响你在上一个分区里选中的那个角色的当前皮肤 —— 专属优先于全局。\n" +
                "★ 764 套帧皮里 705 套把 frames.height 写得偏大、309 套脚下留白 >5%，所以给了这几个全局旋钮自己压。",
                "The same dials as SkinSwitcher's panel: nudge / zoom / fps / update-rate.\n" +
                "Global values hit every frame skin; per-skin tuning wins over global for the character/skin selected above.")))
            .AddSlider("sk2_tn_x",
                Txt(() => Pick("水平位移（像素，右为正）", "Horizontal nudge (px)")),
                (IModSettingsValueBinding<double>)(object)SkinDoubleBinding("_framesNudge_x", 0, -400, 400),
                -400.0, 400.0, 4.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "px"),
                Txt(() => Pick("写 _framesNudge 的 x 分量。", "Writes the x part of _framesNudge.")))
            .AddSlider("sk2_tn_y",
                Txt(() => Pick("垂直位移（像素，下为正）", "Vertical nudge (px)")),
                (IModSettingsValueBinding<double>)(object)SkinDoubleBinding("_framesNudge_y", 0, -400, 400),
                -400.0, 400.0, 4.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "px"),
                Txt(() => Pick("写 _framesNudge 的 y 分量；脚下留白多就往下压。", "Writes the y part; push down if the feet float.")))
            .AddSlider("sk2_tn_zoom",
                Txt(() => Pick("Z 轴缩放（远近/大小）", "Zoom (depth/size)")),
                (IModSettingsValueBinding<double>)(object)SkinDoubleBinding("_framesZoom", 1.0, 0.3, 3.0),
                0.3, 3.0, 0.05,
                (Func<double, string>)(v => v.ToString("0.###", CultureInfo.InvariantCulture) + "×"),
                Txt(() => Pick("1＝按 skin.json 声明高度落地。写 _framesZoom。", "1 = per skin.json height.")))
            .AddSlider("sk2_tn_fps",
                Txt(() => Pick("帧率倍率", "Frame-rate scale")),
                (IModSettingsValueBinding<double>)(object)SkinDoubleBinding("_framesFps", 1.0, 0.25, 3.0),
                0.25, 3.0, 0.05,
                (Func<double, string>)(v => v.ToString("0.##", CultureInfo.InvariantCulture) + "×"),
                Txt(() => Pick("1＝按 skin.json 的 fps 原速。写 _framesFps。", "1 = skin.json fps.")))
            .AddSlider("sk2_tn_abs",
                Txt(() => Pick("立绘更新率上限", "Update-rate cap")),
                (IModSettingsValueBinding<double>)(object)SkinDoubleBinding("_framesFpsAbs", 0.0, 0.0, 120.0),
                0.0, 120.0, 15.0,
                (Func<double, string>)(v => v < 1 ? Pick("不限", "unlimited") : v.ToString("0", CultureInfo.InvariantCulture) + Pick(" 帧/秒", " fps")),
                Txt(() => Pick("0＝不限；30/60/90＝固定更新率。写 _framesFpsAbs。掉帧发烫时往下压。",
                               "0 = unlimited; 30/60/90 = fixed. Writes _framesFpsAbs.")))
            .AddParagraph("sk2_tn_cur", ModSettingsText.Dynamic((Func<string>)(() =>
                ch.Length == 0
                    ? Pick("当前没有精调对象。", "No character selected.")
                    : Pick("精调对象：" + SkinCharName(ch) + " · 当前皮肤：" +
                           (cur.Length == 0 ? "（默认外观）" : cur) +
                           (GuSkinBridge.HasTuning(cur) ? "（已有专属微调）" : "（无专属微调，走全局）"),
                           "Tuning target: " + SkinCharName(ch) + " · skin: " + (cur.Length == 0 ? "(default)" : cur))
            ), (IModSettingsBinding[])(object)new IModSettingsBinding[0]))
            .AddButton("sk2_tn_save",
                Txt(() => Pick("把上面四个值存为该皮肤专属微调", "Save these values for this skin")),
                Txt(() => Pick("💾 存专属", "💾 Save per-skin")),
                (Action)(() =>
                {
                    if (cur.Length == 0) { GD.Print("[蛊界设置页] 当前皮肤是默认外观，专属微调无意义"); return; }
                    GuSkinBridge.SaveTuning(cur,
                        (float)ReadMetaDouble("_framesNudge_x", 0),
                        (float)ReadMetaDouble("_framesNudge_y", 0),
                        (float)ReadMetaDouble("_framesZoom", 1),
                        (float)ReadMetaDouble("_framesFps", 1),
                        (float)ReadMetaDouble("_framesFpsAbs", 0));
                    GD.Print("[蛊界设置页] 已存专属微调：" + cur);
                }),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("写 _fx_<皮肤id> 槽（x,y,zoom,fps,abs）。专属值优先于全局。",
                               "Writes the _fx_<skinId> slot; per-skin wins over global.")))
            .AddButton("sk2_tn_clear",
                Txt(() => Pick("清除该皮肤的专属微调", "Clear per-skin tuning")),
                Txt(() => Pick("↺ 清专属", "↺ Clear")),
                (Action)(() => { if (cur.Length > 0) GuSkinBridge.ClearTuning(cur); }),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("删掉 _fx_ 槽，回到全局值。", "Removes the _fx_ slot, back to global.")));
    }

    private static double ReadMetaDouble(string key, double def)
    {
        string raw = GuSkinBridge.GetMeta(key);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;
    }
}
