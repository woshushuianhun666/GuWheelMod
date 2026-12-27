// 蛊界配置遗物（2026-12-15 第177轮，用户需求原话）：
//   「把这个功能也做成**所有角色的通用初始遗物**，功能就 MOD 配置的功能一样，要不然又会不生效。
//    可以右键遗物打开这个功能。」
//
// ── 为什么要有这一件遗物 ──
// 第41轮做的 RitsuLib 设置页只有**框架装着**才看得见。而本机实测（godot.log 664 行）装机位那份
// dll 走的是「第39轮 设置页已停用」的旧路径 ⇒ 玩家根本没有入口去开「怪物特殊能力」等开关
// （monster_ability_enabled 默认 false，没有 UI 就永远打不开）。
// ⇒ 所以把同一套配置做成**遗物自带的面板**：不依赖 RitsuLib，读写全走 GuModSettings
//   （真值 = user://gu_settings.json），框架在不在、dll 被换成哪一份，面板照样能开、值照样生效。
//
// ── 全员发放走哪条路 ──
// 初始遗物由 GuRelicStartingPatch 发，**两处清单都要加**（StarterRelicTypes + CachedStarterTypes，
// 后者才是真正发放的那个；这是本模组犯过的「双清单陷阱」）。
// 角色范围由 GuWheelChars.MatchName 决定：**没有 user://guwheel_chars.json 名单＝全员放行**，
// 本机实测该文件不存在 ⇒ 加进清单即所有角色（含本体角色）开局自带。
//
// ⚠ 本体 RelicModel 的成员可见性（照 _rev_vanilla_r172 反编译件，不要凭直觉）：
//   Title = public virtual（可覆写）、Description/Flavor = private/non-virtual（**覆写不了**）
//   ⇒ 文案必须写进 pck 里的 GuWheelMod/localization/zhs/relics.json，散装 json 不生效
//      （ModManager.GetModdedLocTables 要求 ModHelper.IsInGamePacks）。
//   IconBaseName = protected virtual ⇒ 图标取 images/relics/<base>.png。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 蛊界配置遗物：**所有角色**的初始遗物（Rarity=Starter）。右键（也含左键）打开配置面板。
/// 角标 = 当前与默认值不同的设置项数量，玩家一眼看出"我改过几处"。
/// </summary>
public sealed class GuConfigRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>复用已随包发布的洛书盘图标，避免为一件遗物再补新美术与重导导入缓存。</summary>
    protected override string IconBaseName => "gu_config_relic";

    public override bool ShowCounter => true;

    public override int DisplayAmount => GuConfigPanel.CountCustom();
}

/// <summary>
/// 配置面板：把 <see cref="GuModSettings"/> 的全部键列成可点击的行，点一下立刻写盘。
///
/// 三类控件：
///   · 布尔开关   点一下 = 取反（写 "true"/"false"）
///   · 档位选择   点一下 = 在候选值里循环
///   · 数值       点一下 = 按步长递增，越界回绕，并交给 GuModSettings.ClampDouble 钳制
///
/// ⚠ 生效时机分两种，面板底部有提示：纯判定的键（怪物增益/特殊能力/三盘/语音…）在**下一场
///   战斗或下一局**读值时生效；掉落池归属、初始卡组范围这类是**加载期**装补丁的，必须重启游戏。
/// </summary>
public sealed partial class GuConfigPanel : Control
{
    // ── 面板生命周期（与 GuManualPanel / GuDaoHenPanel 同一套写法）──
    private static CanvasLayer? _layer;
    private static GuConfigPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuConfigPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[蛊界配置] 面板已打开（改完即写入 user://gu_settings.json）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 面板打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // ── 站点配色（与手册/道痕谱同一套，避免视觉上像两个模组的产物）──
    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.55f, 0.42f, 0.15f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);
    private static readonly Color COn = new(0.20f, 0.42f, 0.22f);
    private static readonly Color COff = new(0.48f, 0.30f, 0.16f);

    private VBoxContainer _rows = null!;
    private Label _sum = null!;

    /// <summary>一行配置的定义。默认值与 GuModSettings 里的取值口径一字对齐。</summary>
    private sealed class Row
    {
        internal string Key = "";
        internal string Label = "";
        internal string Hint = "";
        /// <summary>null＝布尔开关；非 null＝档位循环（首元素为默认值）。</summary>
        internal string[]? Cycles;
        /// <summary>非 null＝数值项：min/max/step/默认。</summary>
        internal double NumMin, NumMax, NumStep, NumDefault;
        internal bool IsNum;

        internal string CurrentRaw => GuModSettings.GetValue(Key);

        internal string Display()
        {
            if (IsNum)
            {
                double v = ReadNum();
                return NumStep >= 1 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
                                    : v.ToString("0.###", CultureInfo.InvariantCulture);
            }
            if (Cycles is not null)
            {
                string v = GuModSettings.GetValue(Key);
                if (string.IsNullOrEmpty(v)) v = Cycles[0];
                return ScopeText(v);
            }
            return GuModSettings.GetBool(Key, DefaultBool()) ? "开" : "关";
        }

        internal string Raw()
        {
            if (IsNum)
            {
                double v = ReadNum();
                return NumStep >= 1 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
                                    : v.ToString("0.###", CultureInfo.InvariantCulture);
            }
            if (Cycles is not null)
            {
                string v = GuModSettings.GetValue(Key);
                return string.IsNullOrEmpty(v) ? Cycles[0] : v;
            }
            return GuModSettings.GetBool(Key, DefaultBool()) ? "true" : "false";
        }

        private double ReadNum()
        {
            double v = GuModSettings.GetDouble(Key, NumDefault);
            return GuModSettings.ClampDouble(v, NumMin, NumMax);
        }

        /// <summary>布尔项的默认值，逐键对齐 GuModSettings（默认关的五项必须列出来）。</summary>
        private static string DefaultFor(string key) => key switch
        {
            GuModSettings.MonsterAbilityKey => "false",
            GuModSettings.ZunzheAllMapsKey  => "false",
            GuModSettings.CardDaoLabelKey   => "false",
            "boss_voice_any_monster"        => "false",
            "relic_ui_folded"               => "false",
            GuModSettings.OverlayAtomAllKey => "false",   // ★R618 ③ 默认关
            GuModSettings.PowerRelicsKey    => "false",   // ★R626 能力牌遗物体系默认关
            GuModSettings.AtomCardKey       => "false",   // ★R704 卡牌域原子化默认关
            GuModSettings.AtomPowerKey      => "false",   // ★R704 Power/Buff 域原子化默认关
            GuModSettings.AllowDuplicateRelicsKey => "false", // ★允许重复获得遗物默认关
            GuModSettings.CharArtStaticKey         => "true",  // ★R758 静态立绘（篝火/商店）默认开（方形头像已被长宽比闸门挡掉，不会贴糊脸）
            GuModSettings.CharArtEnergyIconKey     => "false", // ★R758 能量图标默认关
            GuModSettings.FullRelicPoolKey     => "true",     // ★R722 全量遗物进池默认开
            GuModSettings.FullRelicPoolRateKey => "100",      // ★R722 进池比例默认 100
            GuModSettings.GzrPowCardsKey       => "true",     // ★R963 上游复用卡进无色池默认开
            GuModSettings.RenDingAllKey     => "true",        // ★R936 人定胜天·所有角色（默认开）
            GuModSettings.RenDingZunzheKey  => "true",        // ★R936 人定胜天·尊者（默认开，与上一条独立）
            GuModSettings.BossShellExtraKey => "0",           // ★R957 三元问道·尊者强化额外外壳层（默认关）
            // ★R842 性能四项：与设置页同默认（全开）；写出来是为了「恢复默认」时口径可见
            GuModSettings.PerfMasterKey    => "true",
            GuModSettings.PerfExclusiveKey => "true",
            GuModSettings.PerfJitWarmKey   => "true",
            GuModSettings.PerfJitWarmBaseKey => "true",   // ★R860 预热包含本体代码，默认开
            GuModSettings.PerfSpineIdleKey => "true",
            GuModSettings.PerfFrugalKey    => "false",  // ★R866 极简渲染，默认关（开了装饰动画就停）
            GuModSettings.PerfUnlockKey    => "false",  // ★R867 解除帧率锁，默认关（诊断用，会撕裂）
            GuModSettings.PerfAutoProbeKey => "true",   // ★R926 自动帧率探针，默认开（每局一次、约 3 秒）
            GuModSettings.AiTeammateEnabledKey => "false",  // ★R1012 AI 队友 AiTeammate 默认关
            GuModSettings.SpireMateEnabledKey  => "false",  // ★R1012 尖塔搭子 SpireMate 默认关

            _ => "true",
        };

        /// <summary>本行的默认值文本（数值/档位/布尔统一口径），供"全部恢复默认"使用。</summary>
        internal string DefaultRaw()
        {
            if (IsNum)
                return NumStep >= 1
                    ? ((long)Math.Round(NumDefault)).ToString(CultureInfo.InvariantCulture)
                    : NumDefault.ToString("0.###", CultureInfo.InvariantCulture);
            if (Cycles is not null) return Cycles[0];
            return DefaultFor(Key);
        }

        private bool DefaultBool()
            => !string.Equals(DefaultFor(Key), "false", StringComparison.OrdinalIgnoreCase);

        /// <summary>点一下：布尔取反 / 档位循环 / 数值步进。返回是否改动。</summary>
        internal bool Cycle()
        {
            try
            {
                if (IsNum)
                {
                    double cur = ReadNum();
                    double next = cur + NumStep;
                    if (next > NumMax + 1e-9) next = NumMin;           // 越界回绕到最小
                    string txt = NumStep >= 1
                        ? ((long)Math.Round(next)).ToString(CultureInfo.InvariantCulture)
                        : GuModSettings.ClampDouble(next, NumMin, NumMax).ToString("0.###", CultureInfo.InvariantCulture);
                    GuModSettings.SetValue(Key, txt);
                    return true;
                }
                if (Cycles is not null)
                {
                    string v = GuModSettings.GetValue(Key);
                    if (string.IsNullOrEmpty(v)) v = Cycles[0];
                    int i = Array.FindIndex(Cycles, x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
                    string nextV = Cycles[(i + 1) % Cycles.Length];
                    GuModSettings.SetValue(Key, nextV);
                    return true;
                }
                bool on = GuModSettings.GetBool(Key, DefaultBool());
                GuModSettings.SetValue(Key, on ? "false" : "true");
                return true;
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界配置] 改 " + Key + " 失败: " + e.Message);
                return false;
            }
        }

        /// <summary>是否偏离默认值（遗物角标统计用）。</summary>
        internal bool IsCustom()
        {
            try
            {
                if (IsNum) return Math.Abs(ReadNum() - NumDefault) > 1e-9;
                if (Cycles is not null) return !string.Equals(Raw(), Cycles[0], StringComparison.OrdinalIgnoreCase);
                return !string.Equals(Raw(), DefaultBool() ? "true" : "false", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static string ScopeText(string v) => v switch
        {
            "own_mod_characters" => "仅蛊界角色",
            "mod_characters"     => "所有模组角色",
            "all_characters"     => "全部角色",
            "no_characters"      => "关闭",
            "default_list"       => "内置名单",
            "top_left"           => "左上角",
            "center"             => "屏幕中央",
            "under_player"       => "角色脚下",
            "rotate"             => "轮换",
            "fixed"              => "固定第一张",
            "off"                => "关闭",
            "true"               => "开",
            "false"              => "关",
            _                    => v,
        };
    }

    /// <summary>全部配置项。默认值逐条对齐 GuModSettings（改那边记得改这里）。</summary>
    private static readonly Row[] AllRows =
    {
        // ── 怪物侧 ──
        new Row { Key = GuModSettings.MonsterBuffMasterKey, Label = "怪物增益总开关",
                  Hint = "关掉＝怪物回到原版杀戮尖塔；进阶 11 起无视本项强制开启。尊者不受影响。" },
        // ★R675：常驻增益守护 + 守护日志（与 RitsuLib 设置页同键同默认）
        new Row { Key = GuModSettings.MonsterBuffGuardKey, Label = "常驻增益守护",
                  Hint = "开（默认）＝我们挂的四属性 + 常驻机制被驱散/降层/整场清 Power 后，下一方回合开始自动补回原层数；只补不削。" },
        new Row { Key = GuModSettings.MonsterBuffGuardLogKey, Label = "守护日志",
                  Hint = "开（默认）＝打印机上增益被谁摘了/降了几层（日志前缀「[守常驻]」）；只写日志不改数值。" },
        // ★R676：守护范围（原版怪 / 别的模组怪的增益一起守），与 RitsuLib 设置页同键同默认
        new Row { Key = GuModSettings.MonsterBuffGuardAllKey, Label = "守护范围＝所有怪物",
                  Hint = "开（默认）＝战斗里每只怪身上的每种正面增益都不许被摘、掉层自动补回；关掉只守我们自己挂的四属性与常驻。" },
        new Row { Key = GuModSettings.MonsterAbilityKey, Label = "怪物特殊能力",
                  Hint = "默认关。开启后怪物按下方倍率随机获得特殊能力。" },
        new Row { Key = GuModSettings.MonsterAbilityMultKey, Label = "怪物能力概率倍率",
                  IsNum = true, NumMin = 0, NumMax = 3, NumStep = 0.5, NumDefault = 0.5,
                  Hint = "0.5＝原样、1＝翻倍、3＝三倍。" },
        new Row { Key = "tiandao_sz", Label = "天道 · 仙道杀招改造",
                  Hint = "右键本遗物也能一键开关；关闭时撤掉敌人身上的天道 BUFF。" },
        new Row { Key = GuModSettings.ZunzheBossKey, Label = "十大尊者进最终幕 BOSS 池",
                  Hint = "默认开。关掉后蛊界地图里不再随机遇到尊者 BOSS。" },
        new Row { Key = GuModSettings.ZunzheAllMapsKey, Label = "十大尊者进所有地图池",
                  Hint = "默认关＝只在蛊界地图池遇到尊者；开启后进所有地图的池子。" },
        new Row { Key = "boss_voice_any_monster", Label = "任何怪物都喊台词",
                  Hint = "默认关＝只有尊者喊。联调试点用。" },
        new Row { Key = "boss_voice_volume", Label = "语音音量",
                  IsNum = true, NumMin = 0, NumMax = 300, NumStep = 10, NumDefault = 100,
                  Hint = "百分比，100＝原音量。" },
        // ── 第270轮：与 RitsuLib 设置页对齐补两行（此前只在设置页有、面板没有）──
        new Row { Key = GuModSettings.AssistSelectPanelKey, Label = "选角色界面助战名单面板",
                  Hint = "默认开。关掉＝隐藏左侧金色「古人助战名单」面板，退回随机助战。" },
        new Row { Key = GuModSettings.GuLianKey, Label = "火堆／福地 炼蛊六道",
                  Hint = "默认开。关掉＝火堆与仙窍福地都不再出现「炼蛊」入口。" },
        // ── R618：遗物词条叠加三开关（与 RitsuLib 设置页「遗物词条叠加」同键）──
        new Row { Key = GuModSettings.OverlayAtomGuKey, Label = "① 蛊遗物随机分一个词条",
                  Hint = "默认开。每件蛊遗物按本局种子抽 1~3 条数值词条。" },
        new Row { Key = GuModSettings.OverlayBorrowKey, Label = "② 对所有遗物叠加一件遗物效果",
                  Hint = "默认开。真发放一件隐藏遗物，使其自身代码完整生效（本体/第三方模组同样适用）。" },
        new Row { Key = GuModSettings.OverlayAtomAllKey, Label = "③ 所有遗物随机分一个词条",
                  Hint = "默认关。本体与第三方模组遗物也各抽 1 条数值词条。" },
        new Row { Key = GuModSettings.AtomCardKey, Label = "④ 卡牌词条原子化",
                  Hint = "默认关。攻击/技能/能力牌按种子抽数值词条；卡牌专属槽位待标定，暂复用现有数值池。" },
        new Row { Key = GuModSettings.AtomPowerKey, Label = "⑤ Buff/状态词条原子化",
                  Hint = "默认关。覆盖玩家增益、负面 Debuff、场地/状态；怪物修为转数、道痕等元数据牌已排除。" },
        new Row { Key = GuModSettings.AllowDuplicateRelicsKey, Label = "允许重复获得遗物",
                  Hint = "默认关。开启后商店、战斗奖励、宝箱等通路可再次抽到同一件遗物（本体/第三方/我方均适用）；关闭时维持本体去重，一件遗物一局只出一次。" },
        // ── R722 全量遗物进池（与设置页同键同默认；GuSeerAllRegister 依赖）──
        new Row { Key = GuModSettings.FullRelicPoolKey, Label = "全量遗物进池",
                  Hint = "默认开。893 件全量遗物并进我方角色遗物池（会稀释原池）；关掉即回窄池。" },
        new Row { Key = GuModSettings.FullRelicPoolRateKey, Label = "全量遗物进池比例(%)",
                  IsNum = true, NumMin = 0, NumMax = 100, NumStep = 5, NumDefault = 100,
                  Hint = "默认 100（全部进池）。数值越小池子越窄、越不容易冲淡原池。" },
        // ── R963 上游复用卡进无色池（与 RitsuLib 设置页同键同默认，默认开）──
        new Row { Key = GuModSettings.GzrPowCardsKey, Label = "上游复用卡进无色池",
                  Hint = "默认开。装了上游《蛊真人》时，30 张「只写层数、效果跑上游 Power」的卡进无色池；"
                       + "关掉后不进池（不会出空壳卡），上游 Power 仍可被其它卡触发。" },
        // ── R936：人定胜天发放范围（与 RitsuLib 设置页同键同默认，两个独立开关，默认都开）──
        new Row { Key = GuModSettings.RenDingAllKey, Label = "人定胜天·发给所有角色",
                  Hint = "默认开。所有走蛊界内容的角色开局都发这件初始遗物；与下一条互相独立。" },
        new Row { Key = GuModSettings.RenDingZunzheKey, Label = "人定胜天·发给尊者角色",
                  Hint = "默认开。蛊界尊者（类名带 Zun／尊）开局发这件初始遗物；两条都关＝谁都不发。" },
        // ── R957：三元问道·夕式「对 BOSS 的强化」通路（与设置页同键同默认）──
        new Row { Key = GuModSettings.BossShellExtraKey, Label = "三元问道·尊者强化(外壳额外层)",
                  IsNum = true, NumMin = 0, NumMax = 99, NumStep = 1, NumDefault = 0,
                  Hint = "默认 0＝关，尊者与原来完全一致。调高＝硬化外壳 9 层变 9+N（对 BOSS 的强化）；削弱那一半在人意岔把四重守护削到 9。" },
        // ── R1012：AI 队友两个总闸（与 RitsuLib 设置页「AI 队友」节同键同默认，默认都关）──
        //  关＝第三方模组照常加载但不作为：AiTeammate 钉在它自己的「只观察」态；SpireMate 主循环不跑。
        new Row { Key = GuModSettings.AiTeammateEnabledKey, Label = "AI 队友 · 智能人机队友（AiTeammate）",
                  Hint = "默认关。开＝允许 AiTeammate 自动打牌、自动选牌/事件/走图、自动商店与火堆；"
                       + "关＝强制它的「只观察不干涉」态（等价于没装这个模组）。细项在 mods/AiTeammate/aiteammate_settings.json。" },
        new Row { Key = GuModSettings.SpireMateEnabledKey, Label = "AI 队友 · 尖塔搭子（SpireMate）",
                  Hint = "默认关。开＝联机里的搭子座位会自动出牌/投票/买货/抢遗物，F8 看它的冒险日志；"
                       + "关＝它的主循环不跑，搭子座位不做任何决策。搭子由房主在大厅「添加搭子」进队，请开局前决定。" },
        // ── R1086 进阶（Ascension 1~30）六项：与 RitsuLib 设置页「进阶」节同键同默认 ──
        new Row { Key = GuModSettings.AscCap30Key, Label = "进阶 · 上限放到 30 阶",
                  Hint = "默认开。关＝退回本体原生 10 阶上限（已超 10 的存档会被本体钳回 10）。" },
        new Row { Key = GuModSettings.AscExtraMasterKey, Label = "进阶 · 附加层总闸",
                  Hint = "默认开。关＝下面四项全不生效，只剩 11~30 阶的基础阶梯机制。" },
        new Row { Key = GuModSettings.AscExtraShelfKey, Label = "进阶 · 附加层 货架凋零（22 起）",
                  Hint = "默认开。商店遗物格每格 35% 无货，保底留 1 格。" },
        new Row { Key = GuModSettings.AscExtraCurseKey, Label = "进阶 · 附加层 永生诅咒（23 起）",
                  Hint = "默认开。前 5 层内商店/营地删卡服务关闭。" },
        new Row { Key = GuModSettings.AscExtraPotionSealKey, Label = "进阶 · 附加层 药瓶封量（24 起）",
                  Hint = "默认开。药剂上限锁死，提升上限的遗物/商店项失效。" },
        new Row { Key = GuModSettings.AscExtraStatCrushKey, Label = "进阶 · 附加层 数值压制（28 起）",
                  Hint = "默认开。敌方生命/攻击按幕倍率放大，尊者豁免不变。" },
        // ── R1086b（2026-12-27）更嚎的体验（工坊 3748889938）复刻第一批：与设置页「更嚎的体验」节同键同默认 ──
        new Row { Key = GuModSettings.HaoActHpOnKey, Label = "难度加码 · 每幕血量倍率（总开关）",
                  Hint = "默认关。开＝下面十五幕百分比生效，只放大敌方生命。" },
        new Row { Key = GuModSettings.HaoActHpAct1Key, Label = "难度加码 · 第 1 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct2Key, Label = "难度加码 · 第 2 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct3Key, Label = "难度加码 · 第 3 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct4Key, Label = "难度加码 · 第 4 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct5Key, Label = "难度加码 · 第 5 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct6Key, Label = "难度加码 · 第 6 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct7Key, Label = "难度加码 · 第 7 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct8Key, Label = "难度加码 · 第 8 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct9Key, Label = "难度加码 · 第 9 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct10Key, Label = "难度加码 · 第 10 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct11Key, Label = "难度加码 · 第 11 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct12Key, Label = "难度加码 · 第 12 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct13Key, Label = "难度加码 · 第 13 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct14Key, Label = "难度加码 · 第 14 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoActHpAct15Key, Label = "难度加码 · 第 15 幕 敌方生命(%)",
                  IsNum = true, NumMin = 10, NumMax = 500, NumStep = 10, NumDefault = 100,
                  Hint = "100＝原样。该幕开战生成敌人时生效。" },
        new Row { Key = GuModSettings.HaoShopRemovalKey, Label = "难度加码 · 商店删牌门槛（牌组 >25 张）",
                  Hint = "默认关。开＝只有牌组超过 25 张时商店才提供删牌。" },
        // ── 第275轮：
        new Row { Key = GuModSettings.GuCardChanceKey, Label = "我方卡牌出现概率(%)",
                  IsNum = true, NumMin = 0, NumMax = 100, NumStep = 5, NumDefault = 45,
                  Hint = "战斗奖励的每一张按此概率换成蛊界卡池的牌（默认 45%）。" },
        new Row { Key = GuModSettings.GuMonsterRatioKey, Label = "蛊界怪物占比(%)",
                  IsNum = true, NumMin = 0, NumMax = 70, NumStep = 5, NumDefault = 50,
                  Hint = "公式 n=round(原版数×r/(1-r))，上限 70%；BOSS 不参与。" },
        new Row { Key = GuModSettings.GuEventRatioKey, Label = "蛊界事件占比(%)",
                  IsNum = true, NumMin = 0, NumMax = 70, NumStep = 5, NumDefault = 0,
                  Hint = "默认 0＝关。事件候选条数会直接影响一局节奏，想要蛊界事件多再往上拉。" },
        new Row { Key = GuModSettings.GuRewardFourKey, Label = "战斗奖励固定张数",
                  Hint = "默认开。开＝每场战斗的卡牌奖励补齐到下方张数，并把末位换成一张无色牌。" },
        new Row { Key = GuModSettings.GuRewardCountKey, Label = "奖励张数",
                  IsNum = true, NumMin = 1, NumMax = 6, NumStep = 1, NumDefault = 4,
                  Hint = "每场战斗的卡牌奖励固定补到该张数。" },
        // ★R758：此前只有代码属性、两端都没有 UI 入口，用户改不到（审计补口）
        new Row { Key = GuModSettings.GuRewardTurnRuleKey, Label = "奖励按修为转数浮动",
                  Hint = "默认开。开＝奖励张数按修为转数浮动（转数+3、±3 转窗口、第 4 张杀招、稀有度概率加保底）；关＝退回上面「奖励张数」的固定张数。" },
        new Row { Key = GuModSettings.GuMonsterAnimKey, Label = "怪物帧动画保留",
                  Hint = "关＝蛊界怪物不播受击/攻击帧、钉在 Idle 第 0 帧；静态立绘的怪看不出差别。" },
        new Row { Key = GuModSettings.BeastPoolKey, Label = "荒兽池（511 只）",
                  Hint = "默认开＝荒兽/荒植/奇植异兽 511 只并进普通与精英遭遇池；关＝只剩本体遭遇。招式与常驻机制从仙道杀招池、尊者意志池、Power 池按修为抽。" },
        new Row { Key = GuModSettings.PersonPoolKey, Label = "人物池（475 只）",
                  Hint = "默认开＝475 只人物（含 10 只尊者同名怪的双形态）并进第 2~14 幕蛊界地图的遭遇池；关＝只留荒兽池与原版遭遇。" },
        // ★R1059 补口（审计_配置双端同源.ps1 报缺口）：R763 的 gu_seer54_pool 只进了 RitsuLib 设置页，
        //   配置台漏了这行 ⇒ 三端同源里配置台那一端既看不到也改不了（E-925）。
        new Row { Key = GuModSettings.Seer54PoolKey, Label = "五十四修士池（只进第 2~14 幕）",
                  Hint = "默认开＝这批专版遭遇并进第 2~14 幕蛊界地图；关＝只留荒兽池与人物池。与模组设置页同一键 gu_seer54_pool。" },
        // ── 视觉 ──
        new Row { Key = GuModSettings.QimenBoardKey, Label = "八卦洛书盘显示",
                  Hint = "纯显示开关，不影响九宫结算。" },
        new Row { Key = GuModSettings.QimenBoardPosKey, Label = "八卦洛书盘位置",
                  Cycles = new[] { "top_left", "center", "under_player" },
                  Hint = "点一下在左上角 / 中央 / 角色脚下之间循环。" },
        new Row { Key = GuModSettings.TaijiBoardKey, Label = "两仪太极盘（脚下）",
                  Hint = "纯视觉装饰，不带数值。" },
        new Row { Key = GuModSettings.FuheBoardKey, Label = "伏鹤八卦卦盘（脚下）",
                  Hint = "关掉后卦盘不再显示。" },
        new Row { Key = GuModSettings.FuheRewardKey, Label = "八象齐的抽牌奖励",
                  Hint = "关掉＝卦盘退化成纯视觉，不影响战斗数值。" },
        new Row { Key = GuModSettings.CardDaoLabelKey, Label = "卡面显示道属行",
                  Hint = "默认关（与设置页出现过卡死的项相关），要开点一下。" },
        // ★R1071：道包（流派卡包）总闸。51 个包的具体勾选在「道包勾选」面板里（道痕谱 → 道包勾选），
        //   这里只放总闸，避免在配置台里堆 52 行把面板撑爆；三处入口读写同一对键 card_packs_on / card_packs_off。
        new Row { Key = GuModSettings.CardPackGuardKey, Label = "道包勾选（流派包 + 本体角色包）",
                  Hint = "默认开。开＝按「道包勾选」面板的选择过滤战斗奖励与商店：关掉的流派本局不出牌，关掉的本体角色其整池也不出牌；关（总闸）＝一律放行，等于没这个功能。勾选面板入口：道痕谱（F9 旁「道痕」）→ 道包勾选。" },
        new Row { Key = GuModSettings.RolePackGuardKey, Label = "本体角色包过滤生效",
                  Hint = "默认开。开＝本体角色卡受角色包开关约束；关＝角色维度整体放行（角色包形同没有），流派包照常生效。" },
        new Row { Key = GuModSettings.RolePackSoloKey, Label = "角色卡只看角色包（不与流派联动）",
                  Hint = "默认关。关＝角色卡要「角色包开着」且「流派包开着」两个条件同时满足；开＝只看角色包，不参与流派/道属划分。上一项关掉时本项无效。" },
        // ★R1109：本命蛊受众四开关（与模组设置页「本命蛊」分区同键同默认，双端同源）
        new Row { Key = GuModSettings.BenMingGuAnyKey, Label = "非尊者角色也发本命蛊（总闸）",
                  Hint = "默认开。开＝非尊者角色（本体六角色 / 其他模组角色 / 我们自己的非尊者角色）开局也弹本命蛊，候选＝它自己的牌库 + 勾开的流派卡包；关＝退回老行为，只给 11 位尊者弹。" },
        new Row { Key = GuModSettings.BenMingGuZunzheKey, Label = "尊者角色发本命蛊（11 位）",
                  Hint = "默认开。关＝11 位尊者角色开局不弹本命蛊；其余角色照上一项判。" },
        new Row { Key = GuModSettings.BenMingGuModKey, Label = "模组角色发本命蛊",
                  Hint = "默认开。管所有「不是 11 位尊者、也不是本体六角色」的角色（含修罗铠甲/帝皇铠甲）。总闸关掉时本项无效。" },
        new Row { Key = GuModSettings.BenMingGuVanillaKey, Label = "本体角色发本命蛊",
                  Hint = "默认开。管铁甲战士/静默猎手/故障/王庭/死灵缚者/愚者六个本体角色。总闸关掉时本项无效。" },
        // ── 范围/掉落（加载期生效，需重启）──
        new Row { Key = GuModSettings.RelicPoolKey, Label = "蛊界遗物掉落池归属",
                  Cycles = new[] { GuModSettings.ScopeOwn, GuModSettings.ScopeMod, GuModSettings.ScopeAll, GuModSettings.ScopeNone },
                  Hint = "★需重启游戏：补丁在加载期就按归属装好了。放开到全部角色＝把蛊界遗物混进其他模组奖励池。" },
        new Row { Key = GuModSettings.StartingDeckKey, Label = "十张一转杀道杀蛊初始卡组",
                  Cycles = new[] { GuModSettings.DeckDefaultList, GuModSettings.ScopeMod, GuModSettings.ScopeAll, GuModSettings.ScopeNone },
                  Hint = "★需重启游戏。除内置名单外的档位会清空目标角色自带初始牌，慎选。" },
        new Row { Key = "relic_ui_folded", Label = "遗物栏默认折叠",
                  Hint = "关掉＝遗物栏全部展开显示。" },
        // ── 无尽模式 ──
        new Row { Key = GuModSettings.EndlessEnabledKey, Label = "无尽模式",
                  Hint = "关掉后不再进入无尽轮回。" },
        new Row { Key = GuModSettings.EndlessRelicCountKey, Label = "无尽每层遗物数",
                  IsNum = true, NumMin = 0, NumMax = 30, NumStep = 1, NumDefault = 10, Hint = "每层奖励几个遗物。" },
        new Row { Key = GuModSettings.EndlessCardCountKey, Label = "无尽每层卡牌数",
                  IsNum = true, NumMin = 0, NumMax = 30, NumStep = 1, NumDefault = 10, Hint = "每层奖励几张卡。" },
        new Row { Key = GuModSettings.EndlessXianYuanKey, Label = "无尽每层仙元石",
                  IsNum = true, NumMin = 0, NumMax = 2000, NumStep = 100, NumDefault = 100, Hint = "每层给多少仙元石。" },
        new Row { Key = GuModSettings.EndlessGoldKey, Label = "无尽每层金币",
                  IsNum = true, NumMin = 0, NumMax = 20000, NumStep = 1000, NumDefault = 1000, Hint = "每层给多少金币。" },
        // ── ★R842 性能优化（复刻「更流畅的杀戮尖塔2」；设置页「性能优化」分区与本面板同键同默认）──
        new Row { Key = GuModSettings.PerfMasterKey, Label = "性能优化总开关",
                  Hint = "关＝独占全屏 / 后台 JIT 预热 / Spine 多动画待机兜底全部不生效（等价于 user://gu_perf_off.txt）。出异常先关这里。" },
        new Row { Key = GuModSettings.PerfExclusiveKey, Label = "独占全屏",
                  Hint = "默认开，减少合成器开销；多显示器切换、录屏串流、输入法悬浮窗异常时关掉。" },
        new Row { Key = GuModSettings.PerfJitWarmKey, Label = "后台 JIT 预热",
                  Hint = "默认开，启动后低优先级线程预编译常用方法（45 秒 / 60000 方法封顶），减少进战斗首次卡顿。" },
        new Row { Key = GuModSettings.PerfJitWarmBaseKey, Label = "预热包含本体代码",
                  Hint = "默认开，除本模组外把本体 sts2 的战斗相关类型一起预编译；低配机想省启动 CPU 可只关这项。" },
        new Row { Key = GuModSettings.PerfSpineIdleKey, Label = "Spine 多动画待机兜底",
                  Hint = "默认开，骨骼动画数 > 1 时优先播 idle，避免换皮立绘定格在攻击/死亡帧。" },
        new Row { Key = GuModSettings.PerfFrugalKey, Label = "极简渲染（关装饰动画）",
                  Hint = "默认关。开＝三套法阵与周天星斗 HUD 不再逐帧自转/重绘，只画静态帧（位置与数值仍更新）。低配机/核显被装饰画拖慢时打开。" },
        new Row { Key = GuModSettings.PerfUnlockKey, Label = "解除帧率锁（诊断用）",
                  Hint = "默认关。开＝关 vsync、帧率上限归 0，按真实 GPU 能力出帧（会撕裂）。用来分辨「渲染真要 30ms」还是「只差一点就能 60fps」，看完关回去。" },
        new Row { Key = GuModSettings.PerfAutoProbeKey, Label = "自动帧率探针",
                  Hint = "默认开。每局启动约 60 秒后自动解锁 vsync 采 3 秒帧时再还原，把「解锁前后平均帧时 / 真实上限 fps」打进日志（[性能] 自动探针）。不想看到那 3 秒撕裂就关掉，关掉＝完全不碰显示设置。" },
        // ── 第298轮：王者装备系统（设置页「王者装备」分区与本面板同源，加配置必须两边一起加）──
        // ── 第313轮：数值改王者原口径，新增总开关与工资 ──
        new Row { Key = "hok_system_enabled", Label = "★装备与经济系统",
                  Hint = "关掉＝整套失效：不开商店、不显示装备栏、不发工资与清场金、装备加成也不算。" },
        new Row { Key = "hok_shop_enabled", Label = "装备商店开关",
                  Hint = "关掉＝B 键与顶部「装备」按钮都不再开店（已买的装备继续生效）。" },
        new Row { Key = "hok_start_gold", Label = "装备经济 · 开局金",
                  IsNum = true, NumMin = 0, NumMax = 500, NumStep = 10, NumDefault = 0,
                  Hint = "开局 0 金，默认 0；靠工资与清场金攒。" },
        new Row { Key = "hok_gold_per_minute", Label = "装备经济 · 工资(金/分)",
                  IsNum = true, NumMin = 0, NumMax = 600, NumStep = 10, NumDefault = 120,
                  Hint = "自然经济，默认 120 金/分（≈2 金/秒），战斗内按真实时间结算。" },
        new Row { Key = "hok_normal_clear_gold", Label = "装备经济 · 小怪清场金",
                  IsNum = true, NumMin = 0, NumMax = 500, NumStep = 5, NumDefault = 225,
                  Hint = "一波兵线全额补刀 225。" },
        new Row { Key = "hok_elite_clear_gold", Label = "装备经济 · 精英清场金",
                  IsNum = true, NumMin = 0, NumMax = 800, NumStep = 10, NumDefault = 150,
                  Hint = "精英头目 150。" },
        new Row { Key = "hok_boss_clear_gold", Label = "装备经济 · BOSS 清场金",
                  IsNum = true, NumMin = 0, NumMax = 2000, NumStep = 20, NumDefault = 180,
                  Hint = "BOSS 头目 180。" },
        new Row { Key = "hok_loot_bonus_pct", Label = "装备经济 · 怪物带装回收加成(%)",
                  IsNum = true, NumMin = 0, NumMax = 200, NumStep = 10, NumDefault = 0,
                  Hint = "本套无此规则，默认 0（不开）。" },
        // ── R380：万蛊大乱斗（GuMayhem）。设置页「万蛊大乱斗」分区与本面板同源，加配置两边一起加 ──
        new Row { Key = GuModSettings.MayhemEnabledKey, Label = "★万蛊大乱斗模式",
                  Hint = "关掉＝不装蛊纹、不加能量抽牌、不缩圈（独立 mod 仍在，只是不生效）。" },
        new Row { Key = GuModSettings.MayhemModeKey, Label = "大乱斗档位",
                  Cycles = new[] { "Mayhem", "Wanxiang", "Clone" },
                  Hint = "Mayhem=标准 / Wanxiang=万象大赛(60血不缩圈) / Clone=克隆档(单道双份)。" },
        new Row { Key = GuModSettings.MayhemRunesKey, Label = "大乱斗 · 每幕蛊纹数",
                  IsNum = true, NumMin = 0, NumMax = 6, NumStep = 1, NumDefault = 2,
                  Hint = "默认 2；万象大赛第 2/4/6 幕另给一次天赋三候选。" },
        new Row { Key = GuModSettings.MayhemEnergyKey, Label = "大乱斗 · 能量加成",
                  IsNum = true, NumMin = -2, NumMax = 4, NumStep = 1, NumDefault = 1,
                  Hint = "默认 +1。" },
        new Row { Key = GuModSettings.MayhemDrawKey, Label = "大乱斗 · 抽牌加成",
                  IsNum = true, NumMin = -2, NumMax = 4, NumStep = 1, NumDefault = 1,
                  Hint = "默认 +1。" },
        new Row { Key = GuModSettings.MayhemMaxMultKey, Label = "大乱斗 · 乘区上限",
                  IsNum = true, NumMin = 1.0, NumMax = 10.0, NumStep = 0.5, NumDefault = 3.0,
                  Hint = "伤害/格挡倍率的硬上限，默认 x3.0。" },
        new Row { Key = GuModSettings.MayhemEnemyMultKey, Label = "大乱斗 · 敌方乘区下限",
                  IsNum = true, NumMin = 0.05, NumMax = 1.0, NumStep = 0.05, NumDefault = 0.30,
                  Hint = "厄道削敌方伤害的封顶，默认 0.30（最多削到三成）。" },
        new Row { Key = GuModSettings.MayhemWanxiangHpKey, Label = "万象大赛 · 起始生命上限",
                  IsNum = true, NumMin = 20, NumMax = 200, NumStep = 10, NumDefault = 60,
                  Hint = "仅 Wanxiang 档生效，默认 60。" },
        new Row { Key = GuModSettings.MayhemSingleLineKey, Label = "大乱斗 · 单线地图",
                  Hint = "开＝每幕换成一条主干（16 点固定序），关＝原版随机分叉图。默认开。" },
        // ── R626：能力牌遗物体系（参考工坊 PowerRelics；与 RitsuLib 设置页同键同默认，默认关）──
        // 溯源只留本注释，玩家可见文案不出现外部模组名。
        new Row { Key = GuModSettings.PowerRelicsKey, Label = "能力牌遗物",
                  Hint = "默认关。开启后把原版能力牌改造成独立遗物，按角色归属发放；关闭时不注册、不发放。开启需开新局或重启生效。" },
        // ── R649：技能特效总开关（与 RitsuLib 设置页同键 fx_on、同默认开）──
        new Row { Key = GuModSettings.FxKey, Label = "技能特效",
                  Hint = "默认开。尊者攻击/施法/受击/死亡按 ZunzheFrames\\<角色>\\fx\\<动作>\\ 或皮肤自带 fx 目录播序列帧特效；关掉则完全不介入。" },
        // ── R648：场景背景四房间（与 RitsuLib 设置页同键同默认 rotate；顺序即档位顺序）──
        new Row { Key = GuModSettings.BdBattleKey, Label = "战斗背景",
                  Cycles = new[] { "rotate", "fixed", "off" },
                  Hint = "rotate＝五域静图按幕选域后域内轮换；fixed＝固定第一张；off＝原版幕背景。" },
        new Row { Key = GuModSettings.BdShopKey, Label = "商店背景",
                  Cycles = new[] { "rotate", "fixed", "off" },
                  Hint = "垫在最底层，商人照旧在图上。" },
        new Row { Key = GuModSettings.BdTreasureKey, Label = "宝箱背景",
                  Cycles = new[] { "rotate", "fixed", "off" },
                  Hint = "盖住原版全屏黑底，宝箱在图上。" },
        new Row { Key = GuModSettings.BdRestKey, Label = "休息处背景",
                  Cycles = new[] { "rotate", "fixed", "off" },
                  Hint = "仙窍福地场景 182 张 + 皮肤库立绘 700 余张混合洗牌轮换（场景铺满 / 居中 / 挂轴 / 立绘叠加四类分派）；off＝原版幕背景。" },
        // ★R758：微动开关（此前只在 RitsuLib 设置页有，配置台缺，审计补口）
        new Row { Key = GuModSettings.RestAnimKey, Label = "休息处立绘微动",
                  Hint = "默认开。立绘入场淡入 + 轻微呼吸起伏（缩放 1.5%、浮动 0.6%，约 4.5 秒一周期），纯演出不改数值；关掉就是一张静止立绘。" },
        // ★R785：休息处轮换的场景占比（0–100，默认 50）—— 池里 917 格人物 / 160 格场景，
        //   不设比例的话 85% 的休息处都是人物图，仙窍场景几乎见不到。
        new Row { Key = GuModSettings.RestSceneRatioKey, Label = "休息处·场景占比",
                  IsNum = true, NumMin = 0, NumMax = 100, NumStep = 5, NumDefault = 50,
                  Hint = "0–100（%），默认 50＝场景与人物严格交替。调高到 70~80 会明显多出仙窍场景；100 只看场景，0 只看人物。" },
        // ★R758：事件房背景（第 5 类场景，与 RitsuLib 设置页同键 bd_event、同默认 rotate）
        new Row { Key = GuModSettings.BdEventKey, Label = "事件背景",
                  Cycles = new[] { "rotate", "fixed", "off" },
                  Hint = "垫底 + 压淡：我们的图铺最底层，事件自带背景压到 25% 透明度；文字与按钮不受影响。" },
        // ── R758：角色美术 8 槽位里已接的 3 个挂点（与 RitsuLib 设置页同键同默认开，双端同源）──
        new Row { Key = GuModSettings.CharArtTopIconKey, Label = "角色头像（顶部栏）",
                  Hint = "默认开。读 guwheel_char_art.json 的 topicon 槽；20 个角色全配 256×256 圆角文字卡（mods\\GuWheelMod\\char_icons\\official_*.png）。" },
        new Row { Key = GuModSettings.CharArtMapMarkerKey, Label = "地图标记图标",
                  Hint = "默认开。读 mapmarker 槽；20 个角色全配 128×128 圆形单字标记（char_icons\\officialmap_*.png）。" },
        new Row { Key = GuModSettings.CharArtSelectPortraitKey, Label = "选人界面立绘",
                  Hint = "默认开。读 selectportrait 槽，换的是选人界面**角色按钮图**（不是整屏背景）；20 个角色全配，另有 40 条皮肤级（切到对应皮肤时生效）。" },
        new Row { Key = GuModSettings.CharArtOutlineKey, Label = "描边图标",
                  Hint = "默认开。读 outline 槽，换图鉴/远古对话/多人投票里角色图标外的描边圈；此前借用「顶部头像」开关，现已独立。" },
        new Row { Key = GuModSettings.CharArtSelectBgKey, Label = "选人界面背景大图",
                  Hint = "默认开。读 selectbg 槽，换选人页**整屏背景**（挂点＝AssetCache.GetScene，运行时构造场景，不吃 pck）；20 个角色全配 1920×1200。" },
        new Row { Key = GuModSettings.CharArtSelectLockKey, Label = "锁定态选人立绘",
                  Hint = "默认开。角色未解锁时，选人页那张灰锁图换成 json 的 selectlock 槽；没配的角色沿用本体灰锁图，不会拿已解锁立绘冒充。" },
        // ── R758：静态立绘槽（篝火 / 商店 里的角色立绘）──
        //   本体这两处是 Spine 骨骼，骨骼数据换不了，只能「隐藏 SpineSprite + 叠自己的 Sprite2D」。
        //   默认关：高度/偏移必须按实机画面调，开着没调好会站歪。
        new Row { Key = GuModSettings.CharArtStaticKey, Label = "静态立绘（篝火/商店）",
                  Hint = "默认开。开后在篝火与商店里隐藏本体 Spine 小人，改立我们自己的立绘（优先 json 的 static 槽，其次 ZunzheFrames\\<角色>\\<角色>_idle_01.png 首帧，最后 char_icons 方图）。下面是高度与 XY 微调。" },
        new Row { Key = GuModSettings.CharArtStaticHKey, Label = "静态立绘·高度",
                  IsNum = true, NumMin = 0, NumMax = 600, NumStep = 20, NumDefault = 0 },
        new Row { Key = GuModSettings.CharArtStaticXKey, Label = "静态立绘·X 偏移",
                  IsNum = true, NumMin = -300, NumMax = 300, NumStep = 10, NumDefault = 0 },
        new Row { Key = GuModSettings.CharArtEnergyIconKey, Label = "能量图标",
                  Hint = "默认关。换掉战斗界面能量球里的贴图层（遍历 %Layers / %RotationLayers）。本体没有能量图标属性，只能这样换；形状不匹配会很难看。第一次开会在日志里打出节点树，可据此判断要不要开。" },
        new Row { Key = GuModSettings.CharArtStaticYKey, Label = "静态立绘·Y 偏移",
                  IsNum = true, NumMin = -300, NumMax = 300, NumStep = 10, NumDefault = 0 },
        // ★R1052：Z 轴与更新率上限。与模组设置页、本体设置界面「皮肤调节」页共用同一批 ca_* 键。
        new Row { Key = GuModSettings.CharArtStaticZKey, Label = "静态立绘·Z 缩放(%)",
                  Hint = "100＝原样。以底边中心为锚整体放大/缩小，所以放大后人仍站在地上。范围 30~300。",
                  IsNum = true, NumMin = 30, NumMax = 300, NumStep = 5, NumDefault = 100 },
        new Row { Key = GuModSettings.CharArtRefreshKey, Label = "静态立绘·更新率上限",
                  Hint = "0＝不限（用动画帧率本身）。30/60/90＝给播片设个帧率天花板，实际帧率取「动画帧率」与它的较小者，用来压显存与发烫。",
                  IsNum = true, NumMin = 0, NumMax = 90, NumStep = 30, NumDefault = 0 },
        new Row { Key = GuModSettings.CharArtAnimFpsKey, Label = "静态立绘·动画帧率",
                  Hint = "0 = 只显示一张静止图（默认，最省内存）；1~30 = 把帧目录里该动作的全部帧按这个帧率循环播放。20 个有帧角色都只有 6 帧上下（idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6），所以 10 fps 下 6 帧只有 0.6 秒一轮、比原速快约 2.5 倍 —— 想接近原速建议设 4。配合上面的高度 / X 偏移 / Y 偏移使用。",
                  IsNum = true, NumMin = 0, NumMax = 30, NumStep = 1, NumDefault = 0 },
        new Row { Key = GuModSettings.CharArtAnimActionKey, Label = "静态立绘·播哪个动作",
                  Hint = "0=idle 1=attack1 2=attack2 3=cast 4=ult 5=hurt。帧库实测：20 个角色 6 个动作全齐（idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6 帧），选到的动作该角色没有帧会自动回落 idle；die 全库无素材。",
                  IsNum = true, NumMin = 0, NumMax = 5, NumStep = 1, NumDefault = 0 },
    };

    /// <summary>与默认值不同的项数（遗物角标）。</summary>
    internal static int CountCustom()
    {
        try
        {
            int n = 0;
            foreach (var r in AllRows) if (r.IsCustom()) n++;
            return n;
        }
        catch { return 0; }
    }

    public GuConfigPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var head = new ColorRect { Color = CSeal, MouseFilter = MouseFilterEnum.Ignore };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 74;
        AddChild(head);

        var title = new Label
        {
            Text = "蛊 界 MOD 配 置",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 30);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 8; title.OffsetBottom = 46;
        AddChild(title);

        _sum = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _sum.AddThemeFontSizeOverride("font_size", 14);
        _sum.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        _sum.SetAnchorsPreset(LayoutPreset.TopWide);
        _sum.OffsetTop = 46; _sum.OffsetBottom = 70;
        AddChild(_sum);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 22);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -60; close.OffsetRight = -14;
        close.OffsetTop = 12; close.OffsetBottom = 54;
        close.Pressed += Close;
        AddChild(close);

        var btnReset = new Button { Text = "全部恢复默认" };
        btnReset.AddThemeFontSizeOverride("font_size", 15);
        btnReset.SetAnchorsPreset(LayoutPreset.TopRight);
        btnReset.OffsetLeft = -230; btnReset.OffsetRight = -74;
        btnReset.OffsetTop = 16; btnReset.OffsetBottom = 50;
        btnReset.Pressed += ResetAll;
        AddChild(btnReset);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.OffsetTop = 84; scroll.OffsetLeft = 16; scroll.OffsetRight = -16; scroll.OffsetBottom = -44;
        AddChild(scroll);

        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_rows);

        var hint = new Label
        {
            Text = "点行即改，立刻写入存档目录 gu_settings.json　·　ESC / 再点遗物 = 关闭　·　标 ★ 的项要重启游戏",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        hint.AddThemeFontSizeOverride("font_size", 13);
        hint.AddThemeColorOverride("font_color", CMute);
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -36; hint.OffsetBottom = -10;
        AddChild(hint);

        BuildRows();
    }

    private void BuildRows()
    {
        try
        {
            foreach (var r in AllRows)
            {
                var line = new HBoxContainer();
                line.AddThemeConstantOverride("separation", 10);

                var btn = new Button
                {
                    Text = r.Label + "　【" + r.Display() + "】",
                    CustomMinimumSize = new Vector2(560, 40),
                };
                btn.AddThemeFontSizeOverride("font_size", 17);
                Row captured = r;
                btn.Pressed += () => OnRowPressed(captured, btn);
                line.AddChild(btn);

                var note = new Label { Text = r.Hint, VerticalAlignment = VerticalAlignment.Center };
                note.AddThemeFontSizeOverride("font_size", 13);
                note.AddThemeColorOverride("font_color", CMute);
                line.AddChild(note);

                _rows.AddChild(line);

                var sep = new HSeparator();
                _rows.AddChild(sep);
            }
            // ★R1068（2026-12-27）皮肤工具：与模组设置页「皮肤答疑」分区调同一批 GuSkinDoctor 函数
            //   （一个事实只许一个算法 —— 这里不另写判断，只负责按钮与回显）。
            var skinTitle = new Label
            {
                Text = "皮 肤 工 具（切换器常见问题全解见 模组设置 →「皮肤答疑」）",
                MouseFilter = MouseFilterEnum.Ignore,
            };
            skinTitle.AddThemeFontSizeOverride("font_size", 16);
            skinTitle.AddThemeColorOverride("font_color", COn);
            _rows.AddChild(skinTitle);

            AddToolRow("皮肤体检（生成报告）",
                "统计皮肤库套数 / 12 位尊者选择档是否正确 / 手绘帧是否齐，并写 user://gu_skin_doctor.txt + 日志",
                () => GuSkinDoctor.SaveReport());

            AddToolRow("一键修尊者皮肤（写回 36 帧套）",
                "把 12 位尊者的 skin_choices.json 选择档写回各自 36 帧套（改前自动 .bak），并打开 _body_ 身体跟随。★重启后生效",
                () =>
                {
                    int n = GuSkinDoctor.FixZunzheChoices();
                    return "改档 " + n + " 个键";
                });

            AddToolRow("一键补手绘帧（ZunzheFrames）",
                "哪位的 ZunzheFrames 目录缺帧，就从皮肤库对应套复制 36 张并改名 <role>_<动作>_<号>.png。★重启后生效",
                () =>
                {
                    int n = GuSkinDoctor.FillHandDrawnFrames();
                    return "复制 " + n + " 张 png";
                });

            AddToolRow("打开皮肤切换器（选人界面那个真面板）",
                "挂载 SkinSwitcher 自己的面板本体（与选人界面同一个控件），再点一次＝收起/再打开；和模组设置页七个皮肤分区读写同一份 skin_choices.json",
                () => GuSkinPanelMount.Toggle());

            AddToolRow("关闭皮肤切换器面板",
                "只撤我们挂的那一层，不动 SkinSwitcher 自己的节点",
                () => GuSkinPanelMount.Close());

            AddToolRow("打开皮肤库目录",
                "用系统文件管理器打开 mods\\SkinSwitcher\\data\\skins（看套图与 skin.json 用）",
                () => { GuSkinDoctor.OpenSkinFolder(); return "已请求打开"; });

            RefreshSummary();
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 建行失败: " + e.Message); }
    }

    /// <summary>★R1068 皮肤工具行：按钮＋提示＋回显（回显写在自己的 Label 上，不占日志之外的弹窗）。</summary>
    private void AddToolRow(string label, string hint, Func<string> act)
    {
        try
        {
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 10);

            var btn = new Button
            {
                Text = label,
                CustomMinimumSize = new Vector2(300, 38),
            };
            btn.AddThemeFontSizeOverride("font_size", 16);
            btn.AddThemeColorOverride("font_color", COn);

            var note = new Label { VerticalAlignment = VerticalAlignment.Center };
            note.AddThemeFontSizeOverride("font_size", 13);
            note.AddThemeColorOverride("font_color", CMute);
            note.Text = hint;

            Func<string> captured = act;
            btn.Pressed += () =>
            {
                try
                {
                    string ret = captured();
                    note.Text = "✔ " + label + "：" + ret;
                    note.AddThemeColorOverride("font_color", COn);
                    RefreshSummary();
                }
                catch (Exception e)
                {
                    note.Text = "✘ " + label + " 失败：" + e.Message;
                    note.AddThemeColorOverride("font_color", COff);
                    GD.PrintErr("[蛊界配置] 皮肤工具失败: " + e.Message);
                }
            };

            line.AddChild(btn);
            line.AddChild(note);
            _rows.AddChild(line);
            _rows.AddChild(new HSeparator());
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 建皮肤工具行失败: " + e.Message); }
    }

    private void OnRowPressed(Row r, Button btn)
    {
        try
        {
            if (!r.Cycle()) return;
            btn.Text = r.Label + "　【" + r.Display() + "】";
            RefreshSummary();
            GD.Print("[蛊界配置] " + r.Label + " → " + r.Raw());
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 点行失败: " + e.Message); }
    }

    /// <summary>全部写回各行的首档（＝默认值），一次落盘。</summary>
    private void ResetAll()
    {
        try
        {
            foreach (var r in AllRows)
            {
                string def = r.DefaultRaw();
                GuModSettings.SetValue(r.Key, def);
            }
            Rebuild();
            GD.Print("[蛊界配置] 已恢复全部默认值（重启游戏后部分项才会重算）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 恢复默认失败: " + e.Message); }
    }

    private void Rebuild()
    {
        try
        {
            foreach (var c in _rows.GetChildren()) { _rows.RemoveChild(c); c.QueueFree(); }
            BuildRows();
        }
        catch (Exception e) { GD.PrintErr("[蛊界配置] 刷新失败: " + e.Message); }
    }

    private void RefreshSummary()
    {
        try
        {
            int n = CountCustom();
            _sum.Text = n == 0
                ? "当前全部为默认值　·　真值文件 user://gu_settings.json"
                : "已自定义 " + n + " 项　·　真值文件 user://gu_settings.json";
        }
        catch { }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }
}
