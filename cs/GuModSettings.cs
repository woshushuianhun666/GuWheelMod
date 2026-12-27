// 模组设置层（2026-11-29 第10轮，用户需求：把两处"刻意没放开"的内容做成 MOD 设置页开关）。
//
// ── 为什么要有这一层 ──
// 有两处内容上一轮**故意没跟着"全员"放开**：
//   ① 蛊界遗物的**掉落池归属**（GuRelicPoolPatch）——放开＝把蛊界遗物混进赛尔号/影之诗等
//      上百个模组的奖励池，属于污染，故固定只认蛊界自己的两个角色。
//   ② 幽魂魔尊专属的「十张一转杀道杀蛊」**初始卡组**（GuStartingDeckPatch）——它会**清空**
//      目标角色自带初始牌，放开到全角色＝把所有角色的开局卡组清空，属于灾难。
// 用户要求把这两项做成"模组管理页里的开关选项"，参考三国杀·一将成名与赛尔号的 RitsuLib 设置。
//
// ── 落点分两条（缺一不可）──
//   · 真值存在**本地 JSON**（user://gu_settings.json），不依赖任何框架：
//     这是唯一的真值来源，玩家不装框架、手改这个文件也照样生效。
//   · 设置页 UI 由 **GuSettingsPage**（第41轮起）以 RitsuLib 强类型方式注册，
//     其 Binding 的读/写全部转发回本类，不在框架里另存副本。
//     本体自己的模组管理页**没有每模组设置插槽**（NModMenuRow 只有"启用/停用"整模组的勾选框），
//     所以"图形界面开关"必须借框架渲染；框架不在时改 JSON 文件同样生效，两条路同一个真值。
//   ⚠ 历史：第10~39轮曾用 GuRitsuBridge 纯反射注册设置页，在主菜单构造期卡死整局，
//     已停用。第41轮确认 RitsuLib 本体装在本机（v0.6.18 / compat 0.113.0），改为强类型重写。
//
// ── 档位语义（照一将成名 WuZhugeliangSettings 的四档 scope，一字对齐便于用户理解）──
//   own_mod_characters = 仅蛊界自己的角色（默认＝保持上一轮行为，不变）
//   mod_characters     = 所有模组角色（不含本体角色）
//   all_characters     = 全部角色（含本体，⚠污染面最大）
//   no_characters      = 关闭
// 初始卡组多一档 default_list（＝只认内置幽魂魔尊名单），默认就是它。
//
// ⚠ 改完 JSON 要重启游戏才生效（补丁在加载期就按归属装好了，池子归属没法中途改）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuModSettings
{
    // ── 四档范围值（字符串直接写进 JSON，也和设置页的选项 value 一致）──
    internal const string ScopeOwn  = "own_mod_characters";
    internal const string ScopeMod  = "mod_characters";
    internal const string ScopeAll  = "all_characters";
    internal const string ScopeNone = "no_characters";

    /// <summary>初始卡组专用：只认内置幽魂魔尊名单（默认，等于上一轮行为）。</summary>
    internal const string DeckDefaultList = "default_list";

    /// <summary>配置文件（游戏存档目录，和 guwheel_chars.json 同级）。</summary>
    internal const string ConfigPath = "user://gu_settings.json";

    /// <summary>开关①：蛊界遗物掉落池归属范围。默认保持上一轮＝只认蛊界自己的角色。</summary>
    internal static string RelicPoolScope => Get(RelicPoolKey, ScopeOwn);

    /// <summary>开关②：「十张一转杀道杀蛊」初始卡组生效范围。默认＝只认内置幽魂魔尊名单。</summary>
    internal static string StartingDeckScope => Get(StartingDeckKey, DeckDefaultList);

    /// <summary>
    /// 开关③：卡面是否显示「道属 · X道」行（2026-11-29 用户需求）。
    /// ★第20轮改为**默认关闭**：用户要求"稳定优先"，且该功能在本机实测配合设置页出现过卡死
    ///   （见 GuRitsuBridge 里移除设置板块的说明）。要开就手改 user://gu_settings.json：
    ///   {"card_dao_label":"true"}，然后重启游戏。
    /// 走 true/false 字符串，与另两个开关同一份 JSON、同一套读写。
    /// </summary>
    internal static bool CardDaoLabel =>
        string.Equals(Get(CardDaoLabelKey, "false"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 开关④：十大尊者 BOSS 是否进入最后一幕的 BOSS 池（2026-11-29 第25轮用户需求）。
    /// **默认开**：用户要求「做出我们模组的专属怪物」，那就得能真遇到。
    /// 关掉改 user://gu_settings.json：{"zunzhe_boss":"false"}，重启游戏生效。
    /// </summary>
    internal static bool ZunzheBossEnabled
    {
        get => !string.Equals(Get(ZunzheBossKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(ZunzheBossKey, value ? "true" : "false");
    }

    internal const string RelicPoolKey = "relic_pool_scope";
    internal const string StartingDeckKey = "starting_deck_scope";
    internal const string CardDaoLabelKey = "card_dao_label";
    internal const string ZunzheBossKey = "zunzhe_boss";
    internal const string AssistSelectPanelKey = "assist_select_panel";

    // ── ★R1071（2026-12-27）道包（流派卡包）总闸 ──────────────────────────
    //   用户口径：「把模组 50 多个道/流派拆成卡包，玩家自由勾选哪些加入本局，没加入的不出现」。
    //   具体哪些包被关，记在 card_packs_off（逗号串，见 GuCardPack）；这里是**总闸**：
    //   关掉＝52 包一律放行，等价于没这个功能 —— 三处入口（配置台 / 模组设置页 / 勾选面板）
    //   读写的都是这一对键，双端同源。
    internal const string CardPackGuardKey = "card_packs_on";

    /// <summary>道包过滤总闸是否生效（默认开）。</summary>
    internal static bool CardPackGuard => GetBool(CardPackGuardKey, true);

    // ── 角色包过滤总闸（★R1071-B，2026-12-27 用户追加）────────────────────
    //   用户口径：「角色包的牌可以被关闭也可以不被关闭，加个对应的界面按钮，还有 mod 设置配置」。
    //   与流派包总闸**分开管**：关掉它＝本体角色维度一律放行（角色包形同没有），
    //   但流派包过滤照常生效。三处入口（配置台 / 模组设置页 / 勾选面板按钮）同键同默认。
    internal const string RolePackGuardKey = "role_packs_on";

    /// <summary>角色包过滤是否生效（默认开）。</summary>
    internal static bool RolePackGuard => GetBool(RolePackGuardKey, true);

    // ── 角色卡判定模式（★R1071-C，2026-12-27 用户追加）────────────────────
    //   用户口径：「本体角色卡可以不同时满足两个条件，也可以同时满足两个条件」——
    //   即由玩家自己选角色卡怎么判：
    //     false（默认，与流派联动）：角色卡要「角色包开着」且「流派包开着」两个条件同时满足；
    //     true （只看角色包）    ：角色卡只看自己角色包的开关，不参与流派/道属划分。
    //   三处入口同键同默认。
    internal const string RolePackSoloKey = "role_packs_solo";

    /// <summary>角色卡是否只看角色包（默认 false＝与流派联动）。</summary>
    internal static bool RolePackSolo => GetBool(RolePackSoloKey, false);

    // ── 是否已完成流派卡包选择（★R1081，2026-12-27 用户令）──────────────────
    //   用户口径：「流派卡包也做成一个面板展开点进去让玩家选，玩家不选流派包就进入不了游戏」。
    //   为什么要单独一个键：card_packs_off 缺省空串＝「全部包都开着」，这个状态跟
    //   「玩家认真选过、决定全都要」在数据上完全一样，分不出来 —— 所以要一个显式确认位。
    //   行为：false（默认）＝ 选人界面点「开始」会被拦下并弹出勾选面板；
    //         玩家在面板里按「✔ 确认选择」写 true 之后才放行。写成 true 后可随时再进面板改。
    //   [内部状态位] 本键不是可调配置：双端设置页（RitsuLib 设置页 / 蛊界配置台）刻意不给入口，
    //   玩家唯一的写入路径是 Ctrl+P 卡包面板的「✔ 确认选择」。审计_配置双端同源.ps1 认这个标记，不判缺口。
    internal const string CardPackConfirmedKey = "card_packs_confirmed";

    /// <summary>流派卡包是否已由玩家确认过（默认 false＝必须先选）。</summary>
    internal static bool CardPackConfirmed => GetBool(CardPackConfirmedKey, false);

    // ── ★R1109（2026-12-27）本命蛊受众四开关 ─────────────────────────────
    //   用户口径：「本命蛊可以给所有角色包括原版或者其他模组角色，他们的话就是从自己的牌库
    //   和勾选的流派卡包挑选一张，和我们尊者挑选本命蛊的钩子机制一样。再在 mod 设置配置里加入
    //   是否所有角色加入本命蛊的开关、非尊者角色本命蛊开关、尊者角色本命蛊开关、
    //   模组角色本命蛊开关、杀戮尖塔原版角色本命蛊开关。还有蛊界控制台也加入这个开关配置。」
    //   ⇒ 四个键，全部默认开；三处入口（RitsuLib 设置页 / 蛊界配置台 / 本命蛊自身闸门）同键同默认。
    //     benminggu_any      总闸：非尊者角色也给本命蛊（关＝退回 R1108 行为，只给 11 尊者）
    //     benminggu_zunzhe   11 位尊者角色
    //     benminggu_mod      其他模组角色（含我们自己的修罗/帝皇铠甲这类非尊者角色）
    //     benminggu_vanilla  杀戮尖塔本体六角色（铁甲战士/静默猎手/故障/王庭/死灵缚者/愚者）
    internal const string BenMingGuAnyKey     = "benminggu_any";
    internal const string BenMingGuZunzheKey  = "benminggu_zunzhe";
    internal const string BenMingGuModKey     = "benminggu_mod";
    internal const string BenMingGuVanillaKey = "benminggu_vanilla";

    /// <summary>非尊者角色是否也给本命蛊（默认开）。</summary>
    internal static bool BenMingGuAny => GetBool(BenMingGuAnyKey, true);
    /// <summary>11 位尊者角色是否给本命蛊（默认开）。</summary>
    internal static bool BenMingGuZunzhe => GetBool(BenMingGuZunzheKey, true);
    /// <summary>其他模组角色是否给本命蛊（默认开；总闸关掉时无效）。</summary>
    internal static bool BenMingGuMod => GetBool(BenMingGuModKey, true);
    /// <summary>杀戮尖塔本体角色是否给本命蛊（默认开；总闸关掉时无效）。</summary>
    internal static bool BenMingGuVanilla => GetBool(BenMingGuVanillaKey, true);

    // ── R618 遗物叠加三开关（模组设置页与蛊界配置台同键同默认，双端各一份）──────────
    internal const string OverlayAtomGuKey   = "overlay_atom_gu";    // ① 每件蛊遗物随机分一个词条（原子分配）
    internal const string OverlayBorrowKey   = "overlay_borrow_all"; // ② 对所有遗物叠加一件遗物效果（本体叠加，真发放）
    internal const string OverlayAtomAllKey  = "overlay_atom_all";   // ③ 对所有遗物随机分一个词条
    // R704 路线 B 扩域：卡牌域 / Power·Buff·Debuff·场地域原子化（分开关默认关，便于按域回退）
    internal const string AtomCardKey        = "atom_card";
    internal const string AtomPowerKey       = "atom_power";

    internal static bool OverlayAtomGu  => GetBool(OverlayAtomGuKey, true);
    internal static bool OverlayBorrow  => GetBool(OverlayBorrowKey, true);
    internal static bool OverlayAtomAll => GetBool(OverlayAtomAllKey, false);
    internal static bool AtomCardEnabled => GetBool(AtomCardKey, false);
    internal static bool AtomPowerEnabled => GetBool(AtomPowerKey, false);

    // ── R665 全量遗物进池（R722 并树：从 staging 并回，GuSeerAllRegister.g.cs 依赖）──
    //  893 件全量遗物并进我方角色遗物池后会把原池稀释；默认开＝保持落地现状，关掉即回窄池。
    internal const string FullRelicPoolKey     = "full_relic_pool";
    internal const string FullRelicPoolRateKey = "full_relic_pool_pct";
    internal static bool FullRelicPool     => GetBool(FullRelicPoolKey, true);
    internal static int  FullRelicPoolRate => GetInt(FullRelicPoolRateKey, 100);

    // ── R963 上游复用卡进无色池（与「蛊界配置台 · 遗物」同键同默认，双端各一份）──
    //  30 张复用卡会稀释无色池；默认开＝保持落地现状，关掉后这些卡本局不进池（上游 Power 仍可被其它卡触发）。
    internal const string GzrPowCardsKey = "gzr_pow_cards";
    internal static bool GzrPowCards => GetBool(GzrPowCardsKey, true);

    // ── R1012 AI 队友开关（模组设置页「AI 队友」节 与 蛊界配置台 · 其他 同键同默认，双端各一份）──
    //  用户口径（2026-12-26）：「我们的AI和尖塔搭子是默认关闭的，可以在 mod 配置，和蛊界配置台开关」。
    //  ⇒ 两个第三方 AI 队友模组各一个开关，**默认 false＝关**（装上了但不作为）：
    //    · AiTeammate（智能人机队友）：关＝把它的 ObserverMode.IsObserverOnlyActive() 恒定成 true，
    //      即它自己的「零介入只观察」态 —— 不自动打牌/不自动选牌/不自动走图。
    //    · SpireMate（尖塔搭子）：关＝掐掉 Team.Update(ulong) 这个唯一主循环，
    //      机器人不再做任何决策（联机里若已经加了搭子，它会原地不动，故请在开局前决定）。
    //  落点代码见 AiGate/GuAiModsGate.cs。改默认值必须两边一起改。
    internal const string AiTeammateEnabledKey = "ai_teammate_enabled";
    internal const string SpireMateEnabledKey   = "spiremate_enabled";

    /// <summary>智能人机队友 AiTeammate 是否允许行动（默认关）。</summary>
    internal static bool AiTeammateEnabled => GetBool(AiTeammateEnabledKey, false);

    /// <summary>尖塔搭子 SpireMate 是否允许行动（默认关）。</summary>
    internal static bool SpireMateEnabled => GetBool(SpireMateEnabledKey, false);

    // ── R1086 进阶（Ascension）双端入口（模组设置页「进阶」节 与 蛊界配置台 · 进阶 同键同默认）──
    //  用户口径（2026-12-27）：「进阶挑战系统名称不要和赛尔号模组的名称文本一样，重新起名；
    //    那个模组的进阶相关功能复刻进我们模组，再 MOD 配置界面还有蛊界控制台实现相关功能」。
    //  ⇒ ① 30 级上限总开关（关＝退回本体 10 级上限）；
    //    ② 我方原有的四项「赛尔号原表没有」的机制（货架凋零/永生诅咒/药瓶封量/数值压制）
    //       改为**可选附加层**：总闸 + 四独立开关，默认全开（保持老存档体验不变）。
    //  落点代码：GuAscensionCapPatch.cs（上限）、GuAscHighTier.cs / GuAscA28StatCrush.cs（附加层判定）。
    internal const string AscCap30Key           = "asc_cap30";
    internal const string AscExtraMasterKey     = "asc_extra_master";
    internal const string AscExtraShelfKey      = "asc_extra_shelf_wither";
    internal const string AscExtraCurseKey      = "asc_extra_eternal_curse";
    internal const string AscExtraPotionSealKey = "asc_extra_potion_seal";
    internal const string AscExtraStatCrushKey  = "asc_extra_stat_crush";

    /// <summary>进阶上限放到 30（默认开；关＝本体原生的 10 级上限）。</summary>
    internal static bool AscCap30 => GetBool(AscCap30Key, true);

    /// <summary>四项附加层总闸（默认开）。</summary>
    internal static bool AscExtraMaster => GetBool(AscExtraMasterKey, true);

    /// <summary>附加层：货架凋零（商店遗物格按概率无货，挂第 22 阶）。</summary>
    internal static bool AscExtraShelfWither => AscExtraMaster && GetBool(AscExtraShelfKey, true);

    /// <summary>附加层：永生诅咒（前若干层禁用合法删卡，挂第 23 阶）。</summary>
    internal static bool AscExtraEternalCurse => AscExtraMaster && GetBool(AscExtraCurseKey, true);

    /// <summary>附加层：药瓶封量（药水上限不可再增加，挂第 24 阶）。</summary>
    internal static bool AscExtraPotionSeal => AscExtraMaster && GetBool(AscExtraPotionSealKey, true);

    /// <summary>附加层：数值压制（敌方血/攻随幕倍率放大，挂第 28 阶；尊者豁免不变）。</summary>
    internal static bool AscExtraStatCrush => AscExtraMaster && GetBool(AscExtraStatCrushKey, true);

    // ── 更嚎的体验（复刻，工坊 3748889938）第一批：每幕血量倍率 + 商店删牌门槛 ──────
    //  用户口径（2026-12-27）：「把 3748889938 这个模组的相关功能复刻到我们模组中，
    //    MOD 配置界面还有蛊界控制台实现相关的功能」。
    //  ⇒ 源模组卖点是「每项调整都能单独开关」，所以这里全部是独立开关，默认关（不改变现状）：
    //    ① 每幕血量倍率：第 1~15 幕各一个百分比（100＝原样），只作用于**敌方** creature。
    //       原始工坊模组只做了本体那几幕；用户 2026-12-27 明确要求铺到第 15 幕（无尽/长局也能逐幕调）。
    //    ② 更好的商店删牌：牌组张数不大于 25 时禁用商店删牌服务。
    internal const string HaoActHpOnKey       = "hao_act_hp_on";
    internal const string HaoActHpAct1Key   = "hao_act_hp_act1";
    internal const string HaoActHpAct2Key   = "hao_act_hp_act2";
    internal const string HaoActHpAct3Key   = "hao_act_hp_act3";
    internal const string HaoActHpAct4Key   = "hao_act_hp_act4";
    internal const string HaoActHpAct5Key   = "hao_act_hp_act5";
    internal const string HaoActHpAct6Key   = "hao_act_hp_act6";
    internal const string HaoActHpAct7Key   = "hao_act_hp_act7";
    internal const string HaoActHpAct8Key   = "hao_act_hp_act8";
    internal const string HaoActHpAct9Key   = "hao_act_hp_act9";
    internal const string HaoActHpAct10Key  = "hao_act_hp_act10";
    internal const string HaoActHpAct11Key  = "hao_act_hp_act11";
    internal const string HaoActHpAct12Key  = "hao_act_hp_act12";
    internal const string HaoActHpAct13Key  = "hao_act_hp_act13";
    internal const string HaoActHpAct14Key  = "hao_act_hp_act14";
    internal const string HaoActHpAct15Key  = "hao_act_hp_act15";
    internal const string HaoShopRemovalKey   = "hao_shop_removal_gate";

    /// <summary>每幕血量倍率总开关（默认关）。</summary>
    internal static bool HaoActHpOn => GetBool(HaoActHpOnKey, false);

    /// <summary>15 幕的键位表；下标＝actIndex（0 基）。</summary>
    internal static readonly string[] HaoActHpKeys = { HaoActHpAct1Key, HaoActHpAct2Key, HaoActHpAct3Key, HaoActHpAct4Key, HaoActHpAct5Key, HaoActHpAct6Key, HaoActHpAct7Key, HaoActHpAct8Key, HaoActHpAct9Key, HaoActHpAct10Key, HaoActHpAct11Key, HaoActHpAct12Key, HaoActHpAct13Key, HaoActHpAct14Key, HaoActHpAct15Key };

    /// <summary>某幕（0 基）的敌方血量百分比，默认 100；超出 15 幕一律 100。</summary>
    internal static int HaoActHpPercent(int actIndex)
    {
        if (actIndex < 0 || actIndex >= HaoActHpKeys.Length) return 100;
        int v = GetInt(HaoActHpKeys[actIndex], 100);
        return v < 10 ? 10 : (v > 500 ? 500 : v);
    }

    /// <summary>更好的商店删牌：牌组不大于 25 张时禁止删牌（默认关）。</summary>
    internal static bool HaoShopRemovalGate => GetBool(HaoShopRemovalKey, false);
    // ── R936 人定胜天发放范围（模组设置页与蛊界配置台同键同默认，双端各一份）──────
    // 用户口径（2026-12-25，最终版）：「所有角色默认发放这个人定胜天初始遗物这个开关是默认开启的，
    //   尊者发放这个人定胜天初始遗物也是默认开启的，两个选项都可以单独独立开启和关闭」
    // ⇒ 两个**互相独立**的开关，各自默认 true：
    //   ① rending_all_chars    所有角色都发（默认开）
    //   ② rending_zunzhe_chars 尊者角色都发（默认开）
    //   发放判据 = ① 为真，或（角色是尊者 且 ② 为真）。两个都关 ⇒ 谁都不发。
    internal const string RenDingAllKey = "rending_all_chars";
    internal const string RenDingZunzheKey = "rending_zunzhe_chars";

    /// <summary>① 所有角色都发人定胜天（默认开启）。</summary>
    internal static bool RenDingAllChars
    {
        get => GetBool(RenDingAllKey, true);
        set => SetValue(RenDingAllKey, value ? "true" : "false");
    }

    /// <summary>② 尊者角色发人定胜天（默认开启，与①互相独立）。</summary>
    internal static bool RenDingZunzheChars
    {
        get => GetBool(RenDingZunzheKey, true);
        set => SetValue(RenDingZunzheKey, value ? "true" : "false");
    }

    /// <summary>人定胜天该不该发给这个角色（两个开关独立，任一命中即发）。</summary>
    internal static bool RenDingGrantedTo(string? charTypeName)
        => RenDingAllChars || (RenDingZunzheChars && GuWheelChars.IsZunzheName(charTypeName));

    // ── R957 三元问道·夕式「对 BOSS 的强化」通路（与削弱同一根轴）───────────────
    //  用户口径：「参考赛尔号事件的龙魂匠心的钩子…，还有夕模组的对怪物 BOSS 的强化和削弱」。
    //  实现落点：
    //    · 削弱 = GuZunzheGuard.LayerOverride → 9（人意岔，事件里写死）
    //    · 强化 = 硬化外壳额外层数（本键），默认 0＝不改，所以天意岔「尊者 BOSS 不发生任何变化」
    //      这条用户原话不受影响；想试强化就把这个数往上拉。
    internal const string BossShellExtraKey = "sanyuan_boss_shell_extra";

    /// <summary>尊者 BOSS 硬化外壳额外层数（0＝关，默认；>0 时壳层 = 9 + 本值）。</summary>
    internal static int BossShellExtra
    {
        get => Math.Max(0, Math.Min(999, GetInt(BossShellExtraKey, 0)));
        set => SetValue(BossShellExtraKey, Math.Max(0, Math.Min(999, value)).ToString());
    }

    /// <summary>
    /// 开关⑭：选角色界面的「古人助战名单」面板（2026-12-15 第190轮）。
    ///
    /// ★★第40轮把它的 Harmony 注入用 `const bool EnableAssistSelectPanel = false;`
    ///   硬关过，此后 150 轮里 `GuAssistSelect.cs` 的 400 余行「勾哪些角色／勾哪些怪物」
    ///   面板代码一次都没在实机出现过（godot(5).log 全文 grep `选角色界面` 零命中）。
    ///   ⇒ 用户 R190 提的「设置可以选择角色和怪物池子添加上」缺的从来不是功能，是**入口**。
    ///   本轮起改成读配置、**默认开**；真出问题改 user://gu_settings.json 写
    ///   {"assist_select_panel":"false"} 重启即可退回，不必再编译。
    /// </summary>
    internal static bool AssistSelectPanelEnabled
    {
        get => !string.Equals(Get(AssistSelectPanelKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(AssistSelectPanelKey, value ? "true" : "false");
    }

    /// <summary>
    /// 开关⑮（2026-12-16 第197轮）：火堆／仙窍福地的「炼蛊」六道炼法
    /// （合炼／逆炼／升炼／平炼／残炼／炼己）。**默认开**。
    ///
    /// 用户原话要求这六法直接出现在火堆里，所以默认必须是开；
    /// 真出问题（火堆界面异常等）改 user://gu_settings.json 写
    /// {"gu_lian_enabled":"false"} 重启即可退回原版火堆，不必重编译。
    /// </summary>
    internal const string GuLianKey = "gu_lian_enabled";

    internal static bool GuLianEnabled
    {
        get => !string.Equals(Get(GuLianKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(GuLianKey, value ? "true" : "false");
    }

    // ─────────────────────────────────────────────────────────────────────
    //  ★2026-12-17 第275轮：赛尔号四项**业务机制**的配置键
    //  （用户原话：「可以抄啊，这种设计代码可以抄」＋「固定 4 张、其中一张无色牌，学它怎么实现」）
    //
    //  赛尔号 seer.cfg 四键 → 我们四键（实体换成蛊界，公式一字对齐）：
    //     SeerCardPoolChance   45.0  → gu_card_chance   45    我方卡池卡替换战斗奖励的概率
    //     MonsterRatioPercent  50.0  → gu_monster_ratio  50    蛊界遭遇在原版遭遇池的占比（0~70）
    //     EventRatioPercent    50.0  → gu_event_ratio     0    蛊界事件在原版事件池的占比（0~70，默认关）
    //     MonsterAnimationEnabled true → gu_monster_anim true  蛊界怪物帧动画保留
    //  另一组「战斗奖励张数」：赛尔是 4 + 罪遗物数，我们没有罪遗物 ⇒ 固定 4（1~6 可配）。
    //  ★百分比写 0 就等于关掉该项，不再单独配 Enabled 键（少一个键少一处不一致）。
    // ─────────────────────────────────────────────────────────────────────
    internal const string GuCardChanceKey   = "gu_card_chance";
    internal const string GuMonsterRatioKey = "gu_monster_ratio";
    internal const string GuEventRatioKey   = "gu_event_ratio";
    internal const string GuMonsterAnimKey  = "gu_monster_anim";
    internal const string GuRewardFourKey   = "gu_reward_four";
    internal const string GuRewardCountKey  = "gu_reward_count";
    /// <summary>★R669：荒兽池（荒兽 / 荒植 / 奇植异兽 511 只）是否并进遭遇池。</summary>
    internal const string BeastPoolKey      = "gu_beast_pool";

    /// <summary>★R763：人物池（人物 475 只，含 10 只尊者同名怪双形态）是否并进遭遇池。</summary>
    internal const string PersonPoolKey     = "gu_person_pool";

    /// <summary>★R763：赛尔 54 修士专版遭遇是否注入。用户口径：常驻、默认开、只进第 2~14 幕。</summary>
    internal const string Seer54PoolKey     = "gu_seer54_pool";

    /// <summary>我方卡池卡替换战斗奖励的概率（%）。默认 45，与赛尔 SeerCardPoolChance 同值。</summary>
    internal static double GuCardChancePercent =>
        ClampDouble(GetDouble(GuCardChanceKey, 45.0), 0.0, 100.0);

    /// <summary>蛊界遭遇在原版遭遇池的目标占比（%）。默认 50，钳 0~70（赛尔 ClampRatio 同区间）。</summary>
    internal static double GuMonsterRatioPercent =>
        ClampDouble(GetDouble(GuMonsterRatioKey, 50.0), 0.0, 70.0);

    /// <summary>蛊界事件在原版事件池的目标占比（%）。默认 0＝关（事件条数直接影响节奏，默认不碰）。</summary>
    internal static double GuEventRatioPercent =>
        ClampDouble(GetDouble(GuEventRatioKey, 0.0), 0.0, 70.0);

    /// <summary>蛊界怪物帧动画保留。默认 true（＝本体行为，不干预）。</summary>
    internal static bool GuMonsterAnimEnabled
    {
        get => !string.Equals(Get(GuMonsterAnimKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(GuMonsterAnimKey, value ? "true" : "false");
    }

    /// <summary>战斗奖励固定张数开关。默认开（用户明确要求复刻赛尔的 4 张奖励）。</summary>
    internal static bool GuRewardFourEnabled
    {
        get => !string.Equals(Get(GuRewardFourKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(GuRewardFourKey, value ? "true" : "false");
    }

    /// <summary>战斗奖励固定张数。默认 4（赛尔同值），钳 1~6。</summary>
    internal static int GuRewardCount => Math.Clamp(GetInt(GuRewardCountKey, 4), 1, 6);

    /// <summary>★R669：荒兽池是否并进遭遇池。默认开（关＝退回只有本体遭遇）。</summary>
    internal static bool GuBeastPoolEnabled
    {
        get => !string.Equals(Get(BeastPoolKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(BeastPoolKey, value ? "true" : "false");
    }

    /// <summary>★R763：人物池是否并进遭遇池。默认开（关＝只留荒兽池与原版遭遇）。</summary>
    internal static bool GuPersonPoolEnabled
    {
        get => !string.Equals(Get(PersonPoolKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PersonPoolKey, value ? "true" : "false");
    }

    /// <summary>★R763：赛尔 54 修士遭遇是否注入。默认开（用户 2026-12-22 拍板「常驻接通、默认开」）。</summary>
    internal static bool GuSeer54PoolEnabled
    {
        get => !string.Equals(Get(Seer54PoolKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(Seer54PoolKey, value ? "true" : "false");
    }

    // ─────────────────────────────────────────────────────────────────────
    // ★R842：性能优化四项开关（复刻「更流畅的杀戮尖塔2」）
    //   设置页「性能」区 与 蛊界配置台 同键同默认，双端各写一次。
    //   总开关关＝退回本体行为（等价于 user://gu_perf_off.txt）。
    // ─────────────────────────────────────────────────────────────────────
    internal const string PerfMasterKey    = "gu_perf_master";
    internal const string PerfExclusiveKey = "gu_perf_exclusive_fs";
    internal const string PerfJitWarmKey   = "gu_perf_jit_warmup";
    internal const string PerfSpineIdleKey = "gu_perf_spine_idle";

    /// <summary>性能优化总开关。默认开；关＝全部性能项停止生效（与 gu_perf_off.txt 等价的 UI 入口）。</summary>
    internal static bool PerfMasterEnabled
    {
        get => !string.Equals(Get(PerfMasterKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfMasterKey, value ? "true" : "false");
    }

    /// <summary>独占全屏。默认开；部分多显示器/录屏环境独占会闪黑，可单独关。</summary>
    internal static bool PerfExclusiveFullscreenEnabled
    {
        get => !string.Equals(Get(PerfExclusiveKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfExclusiveKey, value ? "true" : "false");
    }

    /// <summary>后台静态 JIT 预热。默认开；低配机启动期会多吃一点 CPU（低优先级线程，45 秒封顶）。</summary>
    internal static bool PerfJitWarmupEnabled
    {
        get => !string.Equals(Get(PerfJitWarmKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfJitWarmKey, value ? "true" : "false");
    }

    /// <summary>Spine 多动画待机兜底。默认开；关＝交回本体按第一个动画播放。</summary>
    internal static bool PerfSpineIdleEnabled
    {
        get => !string.Equals(Get(PerfSpineIdleKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfSpineIdleKey, value ? "true" : "false");
    }

    /// <summary>
    /// ★R860：JIT 预热是否连本体 sts2 一起热（默认开）。
    /// 关掉就退回 R845 行为（只热本模组自己的类型）——低配机若觉得启动期后台 CPU 偏高可单独关。
    /// </summary>
    internal const string PerfJitWarmBaseKey = "gu_perf_jit_warm_base";

    internal static bool PerfJitWarmBase
    {
        get => !string.Equals(Get(PerfJitWarmBaseKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfJitWarmBaseKey, value ? "true" : "false");
    }

    /// <summary>
    /// ★R866：极简渲染（默认关）。
    /// 开＝战斗里的三套法阵、周天星斗 HUD 等装饰性元素**不再逐帧自转/重绘**，
    /// 位置仍跟随角色、数值仍更新，只是画面上的自转与闪光停下。
    /// 用途：低配机或核显被自己的装饰画拖慢时，一键把它们从"每帧画一遍"变成"画一次"。
    /// </summary>
    internal const string PerfFrugalKey = "gu_perf_frugal";

    internal static bool PerfFrugal
    {
        get => string.Equals(Get(PerfFrugalKey, "false"), "true", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfFrugalKey, value ? "true" : "false");
    }

    /// <summary>
    /// ★R867：解除帧率锁（默认关，诊断/手感用）。
    /// 开＝把窗口 vsync 关掉、并把 Engine.MaxFps 归 0，让游戏按真实 GPU 能力出帧。
    /// 为什么需要它：实测（R866 那版日志）脚本 process 只占 4.0ms/帧，而帧间隔恒定 33.3ms
    /// （2560×1600、显示器 60Hz）——正好是"两个 vsync 周期"，说明真实帧耗时落在 16.7~33.3ms 之间，
    /// 被 vsync 对折到了 30fps。只有把 vsync 关掉做一次对照，才能判断到底是
    /// "渲染真的需要 30ms"（该砍资源/画质）还是"只差一点点就能到 60"（该换呈现方式）。
    /// 关掉后会有画面撕裂，属预期；不想看了把它关回去即可。
    /// </summary>
    internal const string PerfUnlockKey = "gu_perf_unlock";

    internal static bool PerfUnlock
    {
        get => string.Equals(Get(PerfUnlockKey, "false"), "true", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfUnlockKey, value ? "true" : "false");
    }

    /// <summary>
    /// ★R926：自动帧率探针（默认开，每次启动只跑一次、约 3 秒）。
    /// 为什么需要它：帧间隔 33.3ms 既可能是「vsync 对折」也可能是「真算不动」，
    /// 光看间隔分不出来，而让用户自己去设置页点「解除帧率锁」既麻烦、那页又是历史高风险区。
    /// 所以启动约 60 秒后自动做一次对照：关 vsync + MaxFps=0 采 180 帧，再把 vsync 还原，
    /// 把「解锁前平均 / 解锁后平均 / 真实上限 fps」打进 [性能] 日志。只此一次，不影响后续。
    /// 关掉它＝完全不碰显示设置（老机器/录屏环境不想看到那 3 秒撕裂时用）。
    /// </summary>
    internal const string PerfAutoProbeKey = "gu_perf_autoprobe";

    internal static bool PerfAutoProbe
    {
        get => !string.Equals(Get(PerfAutoProbeKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(PerfAutoProbeKey, value ? "true" : "false");
    }


    /// <summary>
    /// ★第286轮：按修为转数给奖励（张数 = 转数+3、±3 转窗口、第 4 张杀招、稀有度概率+保底）。
    /// 默认 true；写 "false" 退回「固定 gu_reward_count 张、不分转数」的旧行为。
    /// </summary>
    internal const string GuRewardTurnRuleKey = "gu_reward_turn_rule";

    internal static bool GuRewardTurnRuleEnabled
    {
        get => !string.Equals(Get(GuRewardTurnRuleKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(GuRewardTurnRuleKey, value ? "true" : "false");
    }

    // ─────────────────────────────────────────────────────────────────────
    //  ★2026-12-14 第41轮：模组配置系统三键（用户要求「学习并构建我们自己的MOD配置系统」）
    //
    //  业务规则（用户原话，改之前先读一遍）：
    //   ① 「可以把给怪物BUFF给关掉就相当于原版的杀戮尖塔怪物」
    //      ⇒ monster_buff_master = false 时，普通怪物**一点我方增益都不许留**
    //   ② 「我们的进阶11就会强制开启怪物的所有增益和BUFF」
    //      ⇒ 进阶 ≥ 11 时无条件当它是 true（MonsterBuffsActive 里写死，不给关）
    //   ③ 「尊者的BUFF和相关机制不会受这些设置的影响」
    //      ⇒ 所有判定处必须显式排除 GuZunzheMonsterBase（用 GuZunzheGuard.IsZunzhe）
    //   ④ 「尊者的怪物只会出现在我们蛊界地图的池子里，也可以给MOD加个设置，
    //        所有地图都会遇到尊者BOSS」
    //      ⇒ zunzhe_all_maps 默认 false（仅蛊界池）；开启后才进所有地图
    //  ─────────────────────────────────────────────────────────────────────

    /// <summary>开关⑫：怪物增益总开关。**默认开**（保持既有手感，不让老存档突然变简单）。</summary>
    internal const string MonsterBuffMasterKey = "monster_buff_master";

    /// <summary>开关⑬：尊者 BOSS 是否进所有地图的池子（默认 false＝只出现在蛊界地图池）。</summary>
    internal const string ZunzheAllMapsKey = "zunzhe_all_maps";

    /// <summary>进阶多少级起强制开启怪物全部增益（用户指定 11）。</summary>
    internal const int AscensionForceMonsterBuffs = 11;

    /// <summary>怪物增益总开关的原始值（不含进阶强制）。设置页绑的是这一项。</summary>
    internal static bool MonsterBuffMasterEnabled
    {
        get => !string.Equals(Get(MonsterBuffMasterKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(MonsterBuffMasterKey, value ? "true" : "false");
    }

    /// <summary>
    /// 业务侧唯一判定入口：**当前这一局**怪物增益到底开不开。
    /// 进阶 ≥ 11 时无视配置强制为 true（用户要求）；配置关闭且未到进阶 11 时为 false。
    /// ⚠ 不得用于尊者判定——尊者由 GuZunzheGuard.IsZunzhe 单独绕过本开关。
    /// </summary>
    internal static bool MonsterBuffsActive()
    {
        try
        {
            if (GuDifficulty.Has(AscensionForceMonsterBuffs)) return true;
            return MonsterBuffMasterEnabled;
        }
        catch { return MonsterBuffMasterEnabled; }
    }

    /// <summary>尊者 BOSS 是否进所有地图池。默认 false（仅蛊界地图池）。</summary>
    internal static bool ZunzheAllMaps
    {
        get => string.Equals(Get(ZunzheAllMapsKey, "false"), "true", StringComparison.OrdinalIgnoreCase);
        set => SetValue(ZunzheAllMapsKey, value ? "true" : "false");
    }

    // ─────────────────────────────────────────────────────────────────────
    //  ★R675（2026-12-22 用户：「BUFF 为什么战斗开始后会慢慢消失…所有怪物都恢复一下那个挂的常驻 BUFF」
    //                    +「再在 mod 配置界面还有蛊界配置台添加相关的功能开关」）
    //
    //  两个键，两个入口同键同默认（RitsuLib 设置页 / 蛊界配置台遗物面板各写一次）：
    //    monster_buff_guard      常驻增益守护：我们给怪挂的四属性 + 常驻包，不许被摘、掉层自动补回
    //    monster_buff_guard_log  守护日志：打印机被谁摘/降（用来定案，默认开，查完可关）
    //  受「怪物增益总开关」与进阶 11 规则约束（关掉增就没东西可守）。
    //  ─────────────────────────────────────────────────────────────────────

    /// <summary>开关⑭：怪物常驻增益守护（默认开）。</summary>
    internal const string MonsterBuffGuardKey = "monster_buff_guard";

    /// <summary>开关⑮：守护日志（默认开）。</summary>
    internal const string MonsterBuffGuardLogKey = "monster_buff_guard_log";

    internal static bool MonsterBuffGuardEnabled
    {
        get => !string.Equals(Get(MonsterBuffGuardKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(MonsterBuffGuardKey, value ? "true" : "false");
    }

    internal static bool MonsterBuffGuardLogEnabled
    {
        get => !string.Equals(Get(MonsterBuffGuardLogKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(MonsterBuffGuardLogKey, value ? "true" : "false");
    }

    /// <summary>开关⑯：守护范围（默认开＝原版怪/别的模组怪身上的增益也一起守）。</summary>
    internal const string MonsterBuffGuardAllKey = "monster_buff_guard_all";

    internal static bool MonsterBuffGuardAllEnabled
    {
        get => !string.Equals(Get(MonsterBuffGuardAllKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        set => SetValue(MonsterBuffGuardAllKey, value ? "true" : "false");
    }

    /// <summary>业务侧唯一入口：这一局到底守不守（叠加怪物增益总开关与进阶强制）。</summary>
    internal static bool MonsterBuffGuardActive()
    {
        try { return MonsterBuffsActive() && MonsterBuffGuardEnabled; }
        catch { return MonsterBuffGuardEnabled; }
    }

    /// <summary>显式落盘（设置页改完立即写，避免框架回调时序差异导致丢值）。</summary>
    internal static void Save()
    {
        try { SetValue(MonsterBuffMasterKey, MonsterBuffMasterEnabled ? "true" : "false"); }
        catch (Exception e) { GD.PrintErr("[蛊界设置] 显式保存失败: " + e.Message); }
    }


    // ── 第 59 轮：无尽轮回五项（写进同一份 user://gu_settings.json 即可生效）──
    internal const string EndlessEnabledKey    = "endless_enabled";      // 开关，默认 true
    internal const string EndlessRelicCountKey = "endless_relic_count";  // 每层几个遗物，默认 10
    internal const string EndlessCardCountKey  = "endless_card_count";   // 每层几张卡，  默认 10
    internal const string EndlessXianYuanKey   = "endless_xian_yuan";    // 每层仙元石，  默认 100
    internal const string EndlessGoldKey       = "endless_gold";         // 每层金币，    默认 1000

    // ── R380：万蛊大乱斗（GuMayhem）七项。与 GuMayhem 的 user://mayhem.json 同名同默认值，
    //    两个入口（RitsuLib 设置页 / 蛊界配置台）读写的都是这份 gu_settings.json；
    //    GuMayhem 侧启动时优先读这里的 mayhem_* 键，没有再回落自己的 mayhem.json。
    internal const string MayhemEnabledKey   = "mayhem_enabled";         // 开关，默认 true
    internal const string MayhemModeKey      = "mayhem_mode";            // Mayhem / Wanxiang / Clone
    internal const string MayhemRunesKey     = "mayhem_runes_per_act";   // 每幕蛊纹数，默认 2
    internal const string MayhemEnergyKey    = "mayhem_extra_energy";    // 能量加成，默认 1
    internal const string MayhemDrawKey      = "mayhem_extra_draw";      // 抽牌加成，默认 1
    internal const string MayhemMaxMultKey   = "mayhem_max_multiplier";  // 乘区上限，默认 3.0
    internal const string MayhemEnemyMultKey = "mayhem_min_enemy_mult";  // 敌方乘区下限，默认 0.30
    internal const string MayhemWanxiangHpKey = "mayhem_wanxiang_hp";    // 万象大赛起始上限，默认 60
    internal const string MayhemSingleLineKey  = "mayhem_single_line";     // 单线地图接管，默认 true（0.8.0）

    internal static bool MayhemEnabled => GetBool(MayhemEnabledKey, true);
    internal static string MayhemMode => GetValue(MayhemModeKey) is { Length: > 0 } v ? v : "Mayhem";
    internal static int MayhemRunesPerAct => GetInt(MayhemRunesKey, 2);
    internal static int MayhemExtraEnergy => GetInt(MayhemEnergyKey, 1);
    internal static int MayhemExtraDraw => GetInt(MayhemDrawKey, 1);
    internal static double MayhemMaxMultiplier => GetDouble(MayhemMaxMultKey, 3.0);
    internal static double MayhemMinEnemyMultiplier => GetDouble(MayhemEnemyMultKey, 0.30);
    internal static int MayhemWanxiangHp => GetInt(MayhemWanxiangHpKey, 60);
    internal static bool MayhemSingleLine => GetBool(MayhemSingleLineKey, true);

    private static Dictionary<string, string>? _map;

    /// <summary>读一次配置并缓存；文件不存在/解析失败一律用默认值，绝不抛给调用方。</summary>
    private static string Get(string key, string fallback)
    {
        var m = Load();
        return m.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;
    }

    private static Dictionary<string, string> Load()
    {
        if (_map is not null) return _map;
        var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (FileAccess.FileExists(ConfigPath))
            {
                using var f = FileAccess.Open(ConfigPath, FileAccess.ModeFlags.Read);
                if (f is not null)
                {
                    var parsed = Json.ParseString(f.GetAsText());
                    if (parsed.VariantType == Variant.Type.Dictionary)
                    {
                        foreach (var kv in parsed.AsGodotDictionary())
                            if (kv.Value.VariantType == Variant.Type.String)
                                m[(string)kv.Key] = ((string)kv.Value).Trim();
                    }
                }
                GD.Print("[蛊界设置] 已读取 " + ConfigPath + "（" + m.Count + " 项）");
            }
            else
            {
                GD.Print("[蛊界设置] 无配置文件，全部用默认值（可在 " + ConfigPath + " 里改）");
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界设置] 读取失败（用默认值）: " + e.Message); }
        _map = m;
        GD.Print("[蛊界设置] 掉落池归属=" + RelicPoolScope + "，初始卡组=" + StartingDeckScope);
        return m;
    }

    /// <summary>
    /// 供 RitsuLib 设置页回调写入（GuRitsuBridge 反射调用，签名必须保持 object 参数）。
    /// 写盘 + 更新缓存，重启后生效；本局不重算已装好的补丁。
    /// </summary>
    internal static void SetValue(string key, string? value)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            var m = Load();
            m[key] = (value ?? "").Trim();
            // ★第20轮：先把内存缓存改成新值，再落盘。
            //   原来只改字典不重建缓存，`_map` 是同一个引用虽能读到新值，
            //   但框架保存后会立刻回调 GetValue 刷新 UI，此时若仍在写盘区间里就会被拖住；
            //   这里保证「回调读到的已是最终值」，不依赖任何二次读取。
            var dict = new Godot.Collections.Dictionary();
            foreach (var kv in m) dict[kv.Key] = kv.Value;
            string text = Json.Stringify(dict, "  ");
            using (var f = FileAccess.Open(ConfigPath, FileAccess.ModeFlags.Write))
            {
                if (f is null) { GD.PrintErr("[蛊界设置] 无法写入配置"); return; }
                f.StoreString(text);
            }   // ★必须显式收掉文件句柄再打日志/返回，避免框架在同一帧内重开同一文件
            GD.Print("[蛊界设置] 已保存 " + key + "=" + m[key] + "（重启游戏后生效）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界设置] 保存失败: " + e.Message); }
    }

    /// <summary>供设置页回调读取（框架渲染时按 key 取值）。</summary>
    internal static string GetValue(string key)
    {
        if (string.Equals(key, RelicPoolKey, StringComparison.OrdinalIgnoreCase)) return RelicPoolScope;
        if (string.Equals(key, StartingDeckKey, StringComparison.OrdinalIgnoreCase)) return StartingDeckScope;
        if (string.Equals(key, CardDaoLabelKey, StringComparison.OrdinalIgnoreCase)) return CardDaoLabel ? "true" : "false";
        if (string.Equals(key, ZunzheBossKey, StringComparison.OrdinalIgnoreCase)) return ZunzheBossEnabled ? "true" : "false";
        // ★2026-12-14 第41轮：怪物增益总开关 / 尊者全地图。
        if (string.Equals(key, MonsterBuffMasterKey, StringComparison.OrdinalIgnoreCase))
            return MonsterBuffMasterEnabled ? "true" : "false";
        if (string.Equals(key, ZunzheAllMapsKey, StringComparison.OrdinalIgnoreCase))
            return ZunzheAllMaps ? "true" : "false";
        // ★2026-11-30 第47轮：遗物栏整理（折叠/排序）的六项也走这份 JSON。
        //   不回落到 ""，否则 GuRelicUiSettings 的分档解析会把已保存的值当成"没配过"。
        if (key.StartsWith("relic_ui_", StringComparison.OrdinalIgnoreCase))
            return Get(key, "");
        // ★第49轮：八卦洛书盘在战斗界面里的摆放位置（top_left / center / under_player）。
        //   默认 top_left（用户要求"可以在左上角显示"）。
        if (string.Equals(key, QimenBoardPosKey, StringComparison.OrdinalIgnoreCase))
            return Get(QimenBoardPosKey, "top_left");
        // ★2026-12-01：角色脚下两仪太极盘开关。
        if (string.Equals(key, TaijiBoardKey, StringComparison.OrdinalIgnoreCase))
            return TaijiBoardEnabled ? "true" : "false";
        // ★2026-12-01：伏鹤卦盘与它的奖励开关。
        if (string.Equals(key, FuheBoardKey, StringComparison.OrdinalIgnoreCase))
            return FuheBoardEnabled ? "true" : "false";
        if (string.Equals(key, FuheRewardKey, StringComparison.OrdinalIgnoreCase))
            return FuheRewardEnabled ? "true" : "false";
        // ★2026-12-01：八卦洛书盘显示开关。
        if (string.Equals(key, QimenBoardKey, StringComparison.OrdinalIgnoreCase))
            return QimenBoardEnabled ? "true" : "false";
        // ★2026-12-11 第53轮：赛尔号「怪物特殊能力」注入开关与概率倍率。
        //   倍率对应赛尔号 MonsterPowerConfig 的全局 0.5 系数，钳 0~3（1＝原样、2＝翻倍）。
        if (string.Equals(key, MonsterAbilityKey, StringComparison.OrdinalIgnoreCase))
            return MonsterAbilityEnabled ? "true" : "false";
        if (string.Equals(key, MonsterAbilityMultKey, StringComparison.OrdinalIgnoreCase))
            return MonsterAbilityMultiplier.ToString("0.###", CultureInfo.InvariantCulture);
        if (string.Equals(key, PowerRelicsKey, StringComparison.OrdinalIgnoreCase))
            return PowerRelicsEnabled ? "true" : "false";
        // R704 路线 B 扩域：卡牌 / Power 域原子化开关（配置台面板读口，双端同源）。
        if (string.Equals(key, AtomCardKey, StringComparison.OrdinalIgnoreCase))
            return AtomCardEnabled ? "true" : "false";
        if (string.Equals(key, AtomPowerKey, StringComparison.OrdinalIgnoreCase))
            return AtomPowerEnabled ? "true" : "false";
        if (string.Equals(key, FxKey, StringComparison.OrdinalIgnoreCase))
            return FxEnabled ? "true" : "false";
        if (string.Equals(key, AllowDuplicateRelicsKey, StringComparison.OrdinalIgnoreCase))
            return AllowDuplicateRelics ? "true" : "false";
        // ★2026-12-17 第270轮：设置页与「蛊界配置台」遗物面板要同源，这里补齐两处共用的键。
        //   原则：GetValue 只做「读取 + 默认值」，绝不写盘；未知键仍返回 ""（面板按默认值显示）。
        if (key.StartsWith("endless_", StringComparison.OrdinalIgnoreCase))
            return Get(key, "");
        // ★R1071（2026-12-27）：道包开关。值是**逗号分隔的「关掉的包」**，必须原样回读 ——
        //   否则 SetValue 写盘了、GetValue 却仍返回 ""（＝全开），玩家关掉的道包下一帧又全回来，
        //   表现为「界面点了没反应」。缺省 "" ＝ 全部启用（老存档零影响）。
        if (string.Equals(GuCardPack.OffKey, key, StringComparison.OrdinalIgnoreCase))
            return Get(GuCardPack.OffKey, "");
        if (string.Equals(CardPackGuardKey, key, StringComparison.OrdinalIgnoreCase))
            return CardPackGuard ? "true" : "false";
        // ★R1071-B：角色包总闸也必须在这里有分支，否则设置页/配置台写入后读到 ""（＝默认开），
        //   玩家把角色包过滤关掉又会被读回「开」，表现为「开关弹回去」。
        if (string.Equals(RolePackGuardKey, key, StringComparison.OrdinalIgnoreCase))
            return RolePackGuard ? "true" : "false";
        if (string.Equals(RolePackSoloKey, key, StringComparison.OrdinalIgnoreCase))
            return RolePackSolo ? "true" : "false";
        if (string.Equals(CardPackConfirmedKey, key, StringComparison.OrdinalIgnoreCase))
            return CardPackConfirmed ? "true" : "false";
        if (string.Equals(key, "tiandao_sz", StringComparison.OrdinalIgnoreCase))
            return GetBool(key, true) ? "true" : "false";
        if (string.Equals(key, "boss_voice_any_monster", StringComparison.OrdinalIgnoreCase))
            return GetBool(key, false) ? "true" : "false";
        if (string.Equals(key, "boss_voice_volume", StringComparison.OrdinalIgnoreCase))
            return GetDouble(key, 100.0).ToString("0.###", CultureInfo.InvariantCulture);
        if (string.Equals(key, GuLianKey, StringComparison.OrdinalIgnoreCase))
            return GuLianEnabled ? "true" : "false";
        if (string.Equals(key, AssistSelectPanelKey, StringComparison.OrdinalIgnoreCase))
            return AssistSelectPanelEnabled ? "true" : "false";
        // ★2026-12-17 第275轮：赛尔号四项业务机制 + 奖励张数（设置页与配置台共用同一读口）
        if (string.Equals(key, GuCardChanceKey, StringComparison.OrdinalIgnoreCase))
            return GuCardChancePercent.ToString("0.###", CultureInfo.InvariantCulture);
        if (string.Equals(key, GuMonsterRatioKey, StringComparison.OrdinalIgnoreCase))
            return GuMonsterRatioPercent.ToString("0.###", CultureInfo.InvariantCulture);
        if (string.Equals(key, GuEventRatioKey, StringComparison.OrdinalIgnoreCase))
            return GuEventRatioPercent.ToString("0.###", CultureInfo.InvariantCulture);
        if (string.Equals(key, GuMonsterAnimKey, StringComparison.OrdinalIgnoreCase))
            return GuMonsterAnimEnabled ? "true" : "false";
        if (string.Equals(key, GuRewardFourKey, StringComparison.OrdinalIgnoreCase))
            return GuRewardFourEnabled ? "true" : "false";
        if (string.Equals(key, GuRewardCountKey, StringComparison.OrdinalIgnoreCase))
            return GuRewardCount.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(key, BeastPoolKey, StringComparison.OrdinalIgnoreCase))
            return GuBeastPoolEnabled ? "true" : "false";
        if (string.Equals(key, PersonPoolKey, StringComparison.OrdinalIgnoreCase))
            return GuPersonPoolEnabled ? "true" : "false";
        if (string.Equals(key, Seer54PoolKey, StringComparison.OrdinalIgnoreCase))
            return GuSeer54PoolEnabled ? "true" : "false";
        // ★R648：场景背景切换器（战斗/商店/宝箱/休息处）的模式键，值域 rotate / fixed / off。
        if (key.StartsWith("bd_", StringComparison.OrdinalIgnoreCase))
            return Get(key, "rotate");
        return "";
    }

    /// <summary>开关⑤：八卦洛书盘在战斗界面里的摆放位置。</summary>
    internal const string QimenBoardPosKey = "qimen_board_pos";

    /// <summary>开关⑨（2026-12-01）：八卦洛书盘是否在战斗界面显示。默认开。</summary>
    internal const string QimenBoardKey = "qimen_board";

    internal static bool QimenBoardEnabled =>
        !string.Equals(Get(QimenBoardKey, "true"), "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 通用布尔读：key 不存在时按 <paramref name="fallback"/>。
    /// 三个动画开关都要"点了立刻读新值"，所以必须绕开那些带默认值的具名属性。
    /// </summary>
    internal static bool GetBool(string key, bool fallback = true)
    {
        string v = Get(key, fallback ? "true" : "false");
        return !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 通用双精度读：key 不存在、空串或解析失败时一律回落到 <paramref name="fallback"/>。
    /// 沿用赛尔号 ClampRatio 的思路，但钳制交给调用方（不同键的合理区间不一样）。
    /// </summary>
    internal static double GetDouble(string key, double fallback = 0.0)
    {
        string v = Get(key, "");
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
            ? d
            : fallback;
    }

    // ── R648（2026-12-22）场景背景切换器 ────────────────────────────────
    //   用户口径：「包括战斗背景切换还有商店背景切换还有事件背景，宝箱等等背景切换。
    //              我们MOD配置设置里也加入这个皮肤切换器的所有功能。」
    //   模式值：rotate＝每次进房换下一张（默认）／fixed＝固定图池第一张／off＝不铺、原版背景
    //   图池＝GuRestBackdrop.SceneNames（仙窍福地 UI 那 20 张场景图，单一真值）
    internal const string BdBattleKey = "bd_battle";
    internal const string BdShopKey = "bd_shop";
    internal const string BdTreasureKey = "bd_treasure";
    internal const string BdRestKey = "bd_rest";
    // ★R756：事件房背景（第 5 类）。之前只有战斗/商店/宝箱/休息处四个键，事件房靠 SkinSwitcher
    //   的 #event overlay 顶着，设置页里摸不到、也没法关。这一键补上。
    internal const string BdEventKey = "bd_event";

    // ★R758：角色美术 8 槽位逐个开关（对标 Sts2CharForge「美术资源」页）。
    //   目前只有「顶部头像」找到了安全挂点（CharacterModel.IconTexture 的 getter），其余槽位先留键位，
    //   开关一旦为 true 而挂点还没接，就等于"配了不生效"，所以没挂点的键默认 false 不暴露在设置页。
    internal const string CharArtTopIconKey = "ca_topicon";
    internal const string CharArtMapMarkerKey = "ca_mapmarker";
    internal const string CharArtSelectPortraitKey = "ca_selectportrait";
    // ★R834：锁定态选人立绘（第 10 槽）。对标 CharForge_11尊者 素材包里的 select_lock.png。
    //   本体 NCharacterSelectButton 有 IsLocked（私有属性，反射可读），锁态显示灰锁图；
    //   这一槽让我们能给"未解锁"换个自定义锁图（不是把锁态伪装成已解锁）。
    //   默认 true：只在实体素材存在时才动手，没素材时原样返回，不会有副作用。
    internal const string CharArtSelectLockKey = "ca_selectlock";
    // ★R786 修：描边图标（第 9 槽）此前借用 ca_topicon 当开关 —— 关顶部头像会连带把图鉴/
    //   远古对话里的描边图标一起停掉。现独立成 ca_outline，双端（设置页 / 配置台）同名同默认 true。
    internal const string CharArtOutlineKey = "ca_outline";
    // ★R758 追加：选人界面整屏背景。挂点 = AssetCache.GetScene 的 Postfix
    //   （本体 NCharacterSelectScreen 用 PreloadManager.Cache.GetScene(CharacterSelectBg) 实例化背景）。
    internal const string CharArtSelectBgKey = "ca_selectbg";

    // ★R758：静态立绘槽（SlotStatic）。CharForge 的注释写的就是「静态立绘（战斗/商店/篝火）」，
    //   而本体这两个场景里的角色是 Spine 骨骼（NRestSiteCharacter / NMerchantCharacter），
    //   Spine 数据换不了，做法只能是「隐藏 SpineSprite 节点 + 叠一张我们自己的 Sprite2D」。
    //   默认关：位置/高度必须按实机画面调，开着没调好会站歪或悬空。
    internal const string CharArtStaticKey = "ca_static";      // 总开关，默认 true（与设置页 BB(true)、配置台 "true" 三处同源，R786 核对）
    internal const string CharArtStaticHKey = "ca_static_h";   // 立绘目标高度（像素），默认 260
    internal const string CharArtStaticXKey = "ca_static_x";   // X 偏移（像素），默认 0
    internal const string CharArtStaticYKey = "ca_static_y";   // Y 偏移（像素），默认 0
    internal const string CharArtAnimFpsKey = "ca_anim_fps";   // 静态立绘的帧动画速度（fps），0 = 不动
    internal const string CharArtAnimActionKey = "ca_anim_action"; // 播哪个动作：0=idle 1=attack1 2=attack2 3=cast 4=ult
    // ★R1049：本体设置界面「皮肤调节」页新增的两个轴向/速度项。
    //   与模组设置页、蛊界配置台三端同源（同一个 ca_* 键），谁改都是改同一份 user://gu_settings.json。
    internal const string CharArtStaticZKey = "ca_static_z";     // Z 缩放（百分比，100=原样），默认 100
    internal const string CharArtRefreshKey = "ca_refresh_rate"; // 立绘更新率上限：0=不限，可 30/60/90

    internal static bool CharArtStaticEnabled => GetBool(CharArtStaticKey, true);

    // ★R758：能量图标槽（SlotEnergyIcon）。本体 NEnergyCounter 没有任何 Texture 字段
    //   （只有 Label / %Layers / %RotationLayers / 两个粒子容器），只能进场景后遍历节点换贴图。
    //   默认关：换的是能量球里面的层，形状不匹配会很难看；第一次开会在日志里打出整棵节点树。
    internal const string CharArtEnergyIconKey = "ca_energyicon";

    internal static float CharArtStaticHeight
    {
        get { int h = GetInt(CharArtStaticHKey, 0); return h is >= 0 and < 4000 ? h : 0; }
    }

    internal static float CharArtStaticX
    {
        get { int v = GetInt(CharArtStaticXKey, 0); return Math.Clamp(v, -2000, 2000); }
    }

    internal static float CharArtStaticY
    {
        get { int v = GetInt(CharArtStaticYKey, 0); return Math.Clamp(v, -2000, 2000); }
    }

    /// <summary>
    /// Z 轴（缩放）百分比：100 = 原样，可用区间 30~300。
    /// 合成在 ApplyGeometry 里的等比缩放上：s = 目标高/图高 × (Z/100)。
    /// </summary>
    internal static float CharArtStaticZ
    {
        get { int v = GetInt(CharArtStaticZKey, 100); return v is >= 30 and <= 300 ? v : 100; }
    }

    /// <summary>立绘更新率上限（fps）：0 = 不限；只接受 30/60/90，其它值按 0 处理。</summary>
    internal static int CharArtRefreshLimit
    {
        get { int v = GetInt(CharArtRefreshKey, 0); return v is 0 or 30 or 60 or 90 ? v : 0; }
    }

    /// <summary>
    /// 实际播片帧率 = min(动画帧率, 更新率上限)。上限 0 表示不限，就用动画帧率本身。
    /// 玩家在本体设置界面「皮肤调节」页拖「更新率上限」就是走这里生效。
    /// </summary>
    internal static int CharArtAnimFpsEffective
    {
        get
        {
            int fps = CharArtAnimFps;
            if (fps <= 0) return 0;
            int limit = CharArtRefreshLimit;
            return limit <= 0 ? fps : Math.Min(fps, limit);
        }
    }

    /// <summary>
    /// 静态立绘的帧动画速度。0 = 只显示一张静止图（默认，最省内存）；
    /// 1~30 = 把帧目录里同名动作的所有帧按这个帧率循环播（ZunzheFrames 里 idle 有 6~28 帧）。
    /// </summary>
    internal static int CharArtAnimFps
    {
        get { int v = GetInt(CharArtAnimFpsKey, 0); return v is >= 0 and <= 30 ? v : 0; }
    }

    /// <summary>
    /// 帧动画播哪个动作。帧库实测能用的有 5 套：
    /// 0=idle（人人都有）、1=attack1、2=attack2、3=cast（只有尊者）、4=ult（只有尊者）。
    /// 选到的动作在这个角色目录里没有帧，会自动回落 idle。
    /// </summary>
    internal static string CharArtAnimAction
    {
        get
        {
            int v = GetInt(CharArtAnimActionKey, 0);
            return v switch
            {
                1 => "attack1",
                2 => "attack2",
                3 => "cast",
                4 => "ult",
                5 => "hurt",   // 受击：帧库里叫 hurt_*，12 位尊者都有
                _ => "idle",
            };
        }
    }

    /// <summary>某类场景背景的模式：rotate / fixed / off（非法值一律按 rotate）。</summary>
    internal static string BdMode(string kind) => kind switch
    {
        "battle" => Get(BdBattleKey, "rotate"),
        "shop" => Get(BdShopKey, "rotate"),
        "treasure" => Get(BdTreasureKey, "rotate"),
        "rest" => Get(BdRestKey, "rotate"),
        "event" => Get(BdEventKey, "rotate"),
        _ => "off",
    };

    // ── 技能特效总开关（R649）─────────────────────────────────────────
    //   GuZunzheFx 在每次触发动作前看一眼：关掉就完全不挂精灵，连目录都不扫。
    //   默认开（有 fx 目录才有效果，没有目录本来就没开销）。
    internal const string FxKey = "fx_on";

    internal static bool FxEnabled => GetBool(FxKey, true);

    /// <summary>
    /// ★R673：休息处立绘微动（入场淡入 + 呼吸起伏）。纯演出，默认开。
    /// 关掉＝立绘完全静止，适合低配机或截图。
    /// </summary>
    internal const string RestAnimKey = "bd_rest_anim";

    internal static bool RestAnimEnabled => GetBool(RestAnimKey, true);

    /// <summary>
    /// ★R785：休息处轮换里「场景类」占比（0–100，默认 50 = 场景与人物 1:1 交替）。
    /// 池子 1077 格里 917 格是人物（皮肤 793 + 立绘 124）、160 格是场景类
    /// （场景 38 / 居中 14 / 挂轴 22 与皮肤库里的非人物图），混在一个洗牌序里
    /// 85% 的休息处会出人物图，仙窍场景几乎见不到。
    /// 取值按 Bresenham 均匀铺开（ratio=70 → 每 10 次里 7 次场景、3 次人物，
    /// 不是「前 70 次全场景」那种成片节奏）。0 = 全人物、100 = 全场景。
    /// </summary>
    internal const string RestSceneRatioKey = "bd_rest_scene_ratio";

    internal static int RestSceneRatio => Math.Clamp(GetInt(RestSceneRatioKey, 50), 0, 100);

    /// <summary>
    /// 通用整数读（第 59 轮新增，供无尽轮回的「10 遗物 / 10 卡 / 100 仙元石 / 1000 金币」使用）：
    /// key 不存在、空串或解析失败时一律回落到 <paramref name="fallback"/>。钳制交给调用方。
    /// </summary>
    internal static int GetInt(string key, int fallback = 0)
    {
        string v = Get(key, "");
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
            ? i
            : fallback;
    }

    /// <summary>把倍率/百分比类配置集中钳到 [lo, hi]，避免手改 JSON 写出离谱值把战斗打崩。</summary>
    internal static double ClampDouble(double v, double lo, double hi)
        => double.IsNaN(v) || double.IsInfinity(v) ? lo : (v < lo ? lo : (v > hi ? hi : v));

    // ─────────────────────────────────────────────────────────────────────
    //  第53轮（2026-12-11）：赛尔号「怪物特殊能力」注入开关
    //
    //  赛尔号原实现靠 SeerAscensionManager.HasAscension(11) 解锁（＝必须先开 11 号天罚），
    //  这套「天罚等级」我们本模组没有，硬接会让用户永远打不开 ⇒ 改为纯配置键，
    //  默认 **false**（不影响任何既有存档的手感，想玩再去 JSON 里打开）。
    //
    //  手改方式：user://gu_settings.json
    //      {"monster_ability_enabled":"true","monster_ability_multiplier":"0.5"}
    //  改完重启游戏生效（概率表在战斗开始时读，不读存档）。
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>开关⑩：敌人是否随机获得赛尔号复刻过来的特殊能力。默认关。</summary>
    internal const string MonsterAbilityKey = "monster_ability_enabled";

    /// <summary>开关⑪：怪物能力概率倍率键。</summary>
    internal const string MonsterAbilityMultKey = "monster_ability_multiplier";

    internal static bool MonsterAbilityEnabled => GetBool(MonsterAbilityKey, false);

    /// <summary>概率倍率，默认 0.5（＝赛尔号 MonsterPowerConfig 的全局系数），钳 0~3。</summary>
    internal static double MonsterAbilityMultiplier =>
        ClampDouble(GetDouble(MonsterAbilityMultKey, 0.5), 0.0, 3.0);

    // ─────────────────────────────────────────────────────────────────────
    //  2026-12-21 R626：PowerRelics「能力牌遗物」复刻体系（参考工坊模组「能力牌遗物」）
    //  把原版 CardType.Power 能力牌改造成独立遗物；总开关 **默认关**（保守，不改既有存档手感）。
    //  关闭时不注册、不发放这批能力遗物；想玩在设置页/配置台面板打开，重启生效。
    // ─────────────────────────────────────────────────────────────────────
    /// <summary>总开关：能力牌遗物体系是否启用。默认 false。</summary>
    internal const string PowerRelicsKey = "power_relics_enabled";

    internal static bool PowerRelicsEnabled => GetBool(PowerRelicsKey, false);

    /// <summary>
    /// 总开关（2026-12-21）：是否允许**重复获得**遗物（含本体/第三方/我方遗物）。
    /// 本体默认拿到一件非可叠遗物后就把它从候选袋摘除 ⇒ 一局只能见一次；本开关开启后
    /// 商店、战斗奖励、宝箱等通路都可再次抽到同一件遗物。**默认关**（保持本体去重手感）。
    /// </summary>
    internal const string AllowDuplicateRelicsKey = "allow_duplicate_relics";

    internal static bool AllowDuplicateRelics => GetBool(AllowDuplicateRelicsKey, false);

    /// <summary>
    /// 开关⑥：角色脚下的「两仪太极盘」（2026-12-01 用户需求，参考王者荣耀赵怀真被动）。
    /// **默认开**：纯视觉装饰，不带任何数值；不想要就改 user://gu_settings.json：
    /// {"taiji_board":"false"}，重启游戏生效。
    /// </summary>
    internal static bool TaijiBoardEnabled =>
        !string.Equals(Get(TaijiBoardKey, "true"), "false", StringComparison.OrdinalIgnoreCase);

    internal const string TaijiBoardKey = "taiji_board";

    /// <summary>
    /// 开关⑦：角色脚下的「伏鹤八卦卦盘」（2026-12-01 用户需求，参考王者荣耀伏鹤大招「八卦洞真」）。
    /// **默认开**。关掉改 user://gu_settings.json：{"fuhe_board":"false"}，重启生效。
    /// </summary>
    internal static bool FuheBoardEnabled =>
        !string.Equals(Get(FuheBoardKey, "true"), "false", StringComparison.OrdinalIgnoreCase);

    internal const string FuheBoardKey = "fuhe_board";

    /// <summary>
    /// 开关⑧：八象齐时是否给抽牌奖励（默认开）。
    /// 关掉＝卦盘退化成**纯视觉**，不再影响战斗数值。
    /// 改 user://gu_settings.json：{"fuhe_reward":"false"}。
    /// </summary>
    internal static bool FuheRewardEnabled =>
        !string.Equals(Get(FuheRewardKey, "true"), "false", StringComparison.OrdinalIgnoreCase);

    internal const string FuheRewardKey = "fuhe_reward";

    /// <summary>
    /// 按档位判断"某个角色/角色池类型要不要纳入"。
    /// isOwn 由调用方给出（蛊界自己的角色：类名命中蛊界名单，或角色模组自带的池）。
    /// </summary>
    internal static bool MatchScope(string scope, Type? t, bool isOwn)
    {
        if (t is null) return false;
        switch (scope)
        {
            case ScopeNone: return false;
            case ScopeAll:  return true;
            case ScopeMod:
                // 非本体程序集＝模组角色（本体 CharacterModel 所在 assembly 是 sts2）
                return t.Assembly != typeof(MegaCrit.Sts2.Core.Models.CharacterModel).Assembly;
            case ScopeOwn:
            default:
                return isOwn;
        }
    }

    /// <summary>
    /// 蛊界自己的角色判定。⚠ 刻意只留这两个词，与 GuRelicPoolPatch 改开关前那份写死清单
    /// <c>{ "wujimozun", "youhunmozun" }</c> **完全等价**，这样"默认档"的行为一字不变。
    /// 掉落池类名形如 WujimozunRelicPool / YouHunMoZunRelicPool，故用"包含"匹配。
    /// 不要往这里加 "guzhenren" 之类宽泛词——参考的那个 GPL 模组类名就含它，会误命中。
    /// </summary>
    private static readonly string[] OwnMarkers = { "wujimozun", "youhunmozun" };

    internal static bool IsOwnGujie(Type? t)
    {
        string? n = t?.Name;
        if (string.IsNullOrEmpty(n)) return false;
        foreach (string s in OwnMarkers)
            if (n!.StartsWith(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>初始卡组：是否走"内置幽魂魔尊名单"这一档（默认）。</summary>
    internal static bool StartingDeckUseDefaultList =>
        string.Equals(StartingDeckScope, DeckDefaultList, StringComparison.OrdinalIgnoreCase);
}

