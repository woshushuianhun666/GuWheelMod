// 助战候选池 + 选角色界面开关（2026-11-28 用户需求）。
//
// 需求（用户原话）：「召唤助战，是召唤游玩角色，比如铁甲战士，静默猎手等，在选角色界面加一个开关
// 模组角色是否也可助战，勾选可以参加助战的模组角色任务，可以让怪物池的怪物也参加助战。」
//
// 事实依据（全部源码级核对，见工作笔记第十六节）：
//   · ModelDb.AllCharacters（ModelDb.cs:146）**硬编码 6 个**角色，**不可 Add** →
//     要枚举「模组加的角色」只能用 ModelDb.All（:95 => _contentById.Values）过滤 CharacterModel
//     并排除这 6 个本体角色。
//   · 怪物池 = ModelDb.Monsters（:202 = Acts∪EventEncounters Distinct）。MonsterModel 没有
//     Act/Pool 字段，无法再细分，所以怪物只给「总开关」，不逐个勾选（池子几百条，逐个勾选会把
//     选角界面卡死）。模组角色数量少，按用户要求做**逐个勾选**。
//   · 本体**没有任何模组配置 API**：ModSettings（Core/Modding/ModSettings.cs:8）只有启用/禁用，
//     PrefsSave/ProfileSave 是带 SchemaVersion 的版本化结构不能塞字段 ⇒ 只能自管文件。
//     落盘位置用 OS.GetUserDataDir()（本体自己也用它写 logs/godot.log，AutoSlayLog.cs:83，
//     即 %APPDATA%\SlayTheSpire2），跟着存档走，不污染游戏目录。
//   · 选角界面注入点 = NCharacterSelectScreen.OnSubmenuOpened（:275，public override，
//     **每次打开都会跑**）。该屏实例被 NMainMenuSubmenuStack 单例缓存、只 _Ready 一次 ⇒
//     注入前必须按节点名清掉上一次的，否则每开一次多一套复选框。
//   · 本体无 UI hook（Hook.cs 84 个钩子全是 gameplay）⇒ 只能 Harmony postfix。
//
// 未实机验证：注入位置是否被角色按钮/背景遮挡，需实机看一次；功能逻辑本身不依赖 UI。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Saves;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>助战开关的持久化。纯文本行式存储，不用序列化器，坏了也只是回到默认值。</summary>
internal static class GuAssistSettings
{
    private const string MON = "monsters=";
    private const string MOD = "modchar=";
    // ★2026-12-15 第190轮（用户：「设置有可以选择角色和怪物池子添加上」）：
    //   原来怪物只能「全开/全关」、本体角色只能「全开」，没法点名。
    //   新增两组点名清单。★两组都用**空集合＝全部**的向后兼容口径
    //   ⇒ 老存档里只有 monsters=1 / modchar=xxx 时行为与改动前完全一致。
    private const string MONSEL = "monsel=";
    private const string CHARSEL = "charsel=";

    private static readonly string FilePath =
        Path.Combine(OS.GetUserDataDir(), "guwheelmod_guren_assist.txt");

    private static bool _loaded;
    private static bool _monsters;
    private static readonly HashSet<string> _modChars = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _monSel = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _charSel = new(StringComparer.Ordinal);

    /// <summary>怪物池怪物是否可作为古人出现（总开关）。</summary>
    internal static bool Monsters
    {
        get { Load(); return _monsters; }
        set { Load(); _monsters = value; Save(); }
    }

    internal static bool IsModCharOn(string entry)
    {
        Load();
        return _modChars.Contains(entry);
    }

    internal static void SetModChar(string entry, bool on)
    {
        Load();
        if (on) _modChars.Add(entry); else _modChars.Remove(entry);
        Save();
    }

    /// <summary>本体角色点名清单为空 ⇒ 不限制（全部已解锁角色可当古人）。</summary>
    internal static bool CharAllowed(string entry)
    {
        Load();
        return _charSel.Count == 0 || _charSel.Contains(entry);
    }

    internal static bool IsCharOn(string entry)
    {
        Load();
        return _charSel.Contains(entry);
    }

    internal static void SetChar(string entry, bool on)
    {
        Load();
        if (on) _charSel.Add(entry); else _charSel.Remove(entry);
        Save();
    }

    /// <summary>怪物点名清单为空 ⇒ 不限制（怪物池全部可当古人）。</summary>
    internal static bool MonAllowed(string entry)
    {
        Load();
        return _monSel.Count == 0 || _monSel.Contains(entry);
    }

    internal static bool IsMonOn(string entry)
    {
        Load();
        return _monSel.Contains(entry);
    }

    internal static void SetMon(string entry, bool on)
    {
        Load();
        if (on) _monSel.Add(entry); else _monSel.Remove(entry);
        Save();
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                // ⚠ 判定顺序：monsters= 与 monsel= 前三字符同为 "mon"，
                //   第 4 字符分别是 't' / 's' ⇒ 两个前缀互不为前缀 ⇒ 任何顺序都安全。
                if (line.StartsWith(MON, StringComparison.Ordinal))
                    _monsters = line.Substring(MON.Length).Trim() == "1";
                else if (line.StartsWith(MONSEL, StringComparison.Ordinal))
                {
                    string e = line.Substring(MONSEL.Length).Trim();
                    if (e.Length > 0) _monSel.Add(e);
                }
                else if (line.StartsWith(CHARSEL, StringComparison.Ordinal))
                {
                    string e = line.Substring(CHARSEL.Length).Trim();
                    if (e.Length > 0) _charSel.Add(e);
                }
                else if (line.StartsWith(MOD, StringComparison.Ordinal))
                {
                    string e = line.Substring(MOD.Length).Trim();
                    if (e.Length > 0) _modChars.Add(e);
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[古人] 读取助战设置失败，改用默认值: " + e.Message); }
    }

    private static void Save()
    {
        try
        {
            var lines = new List<string> { MON + (_monsters ? "1" : "0") };
            lines.AddRange(_modChars.Select(e => MOD + e));
            // 空清单不落盘 ⇒ 读回来仍是"不限制"，与老版本行为一致。
            lines.AddRange(_charSel.Select(e => CHARSEL + e));
            lines.AddRange(_monSel.Select(e => MONSEL + e));
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception e) { GD.PrintErr("[古人] 保存助战设置失败（本次会话内仍生效）: " + e.Message); }
    }
}

/// <summary>一次召唤所需的外观/血量来源。要么是某个游玩角色，要么是怪物池里的某个怪。</summary>
internal sealed class GuAssistLook
{
    internal CharacterModel? Character;
    internal MonsterModel? Monster;

    internal static GuAssistLook CharacterOnly(CharacterModel c) => new GuAssistLook { Character = c };
    internal static GuAssistLook MonsterOnly(MonsterModel m) => new GuAssistLook { Monster = m };
}

internal static class GuAssistCandidates
{
    /// <summary>
    /// 本体自带的 6 个角色（ModelDb.cs:146）。用它把「模组加的角色」区分出来 —— AllCharacters
    /// 是硬编码数组，模组角色不会出现在里面，所以只能这样取补集。
    /// </summary>
    private static HashSet<string> VanillaCharacterEntries()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try { foreach (CharacterModel c in ModelDb.AllCharacters) set.Add(c.Id.Entry); }
        catch { }
        return set;
    }

    /// <summary>选角界面列出的模组角色（按 Id 排序保证每次顺序一致，勾选才不会错位）。</summary>
    /// <remarks>
    /// 2026-11-29：结果缓存一次。原先每次开选角界面都要全量枚举 ModelDb.All 并逐个取标题，
    /// 与「点标准模式卡死」同源，缓存后回调里只剩读列表，开销降到可忽略。
    /// </remarks>
    internal static List<CharacterModel> ModCharacters()
    {
        if (_modCharsCache is not null) return _modCharsCache;
        var result = new List<CharacterModel>();
        try
        {
            HashSet<string> vanilla = VanillaCharacterEntries();
            result = ModelDb.All.OfType<CharacterModel>()
                .Where(c => !vanilla.Contains(c.Id.Entry))
                .GroupBy(c => c.Id.Entry, StringComparer.Ordinal)
                .Select(g => g.First())
                .OrderBy(c => c.Id.Entry, StringComparer.Ordinal)
                .ToList();
            _modCharsCache = result;   // 只有枚举成功才缓存（异常时保持 null，下次再试）
        }
        catch (Exception e) { GD.PrintErr("[古人] 枚举模组角色失败: " + e.Message); }
        return result;
    }

    private static List<CharacterModel>? _modCharsCache;

    /// <summary>
    /// 怪物池快照。**一次成功枚举后永久复用**。
    /// </summary>
    /// <remarks>
    /// 2026-11-29 优化（借鉴赛尔号 SeerAbnormalStatus.cs:10-14,35-72 的「静态只读池一次构建」）：
    /// `ModelDb.Monsters`（ModelDb.cs:202）= `Acts.SelectMany(act => act.AllMonsters)
    /// .Concat(EventEncounters.SelectMany(e => e.AllPossibleMonsters)).Distinct()`。
    /// 只有最内层 `ActModel.AllMonsters`（ActModel.cs:169）带 `_allMonsters` 缓存，
    /// **外层这个 LINQ 链每次访问都重新展开一遍全量遭遇战再去重** ——
    /// 原先 MonsterCount() 与 Pick() 各枚举一次，等于每次开界面 / 每次召唤都全量重算。
    /// 怪物池在模型注册完成后不再变化，故快照一次即可。
    /// 失败（模型尚未注册完）时**不写缓存**，下次再试，避免把 0 永久固化。
    /// </remarks>
    internal static List<MonsterModel> MonsterPool()
    {
        if (_monsterCache is not null) return _monsterCache;
        try
        {
            var list = ModelDb.Monsters.ToList();
            if (list.Count > 0) _monsterCache = list;   // 空池视作未就绪，不缓存
            return list;
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人] 枚举怪物池失败: " + e.Message);
            return EmptyMonsters;
        }
    }

    private static List<MonsterModel>? _monsterCache;
    private static readonly List<MonsterModel> EmptyMonsters = new();

    /// <summary>怪物池种数。走 MonsterPool() 快照，不再每次重算 LINQ 链。</summary>
    internal static int MonsterCount() => MonsterPool().Count;

    /// <summary>
    /// 抽一个本次要扮演的对象。默认池 = 本体角色（已解锁、排除玩家自己在玩的那个）；
    /// 勾选后并入被勾选的模组角色、怪物池怪物。
    /// 随机不进存档（只影响"这次长谁样"，不影响数值），故用本地随机源，不去碰 RunState.Rng。
    /// </summary>
    internal static GuAssistLook Pick(Player owner)
    {
        var pool = new List<GuAssistLook>();
        CharacterModel? mine = null;
        try { mine = owner.Character; } catch { }

        try
        {
            UnlockState? unlocks = null;
            try { unlocks = SaveManager.Instance.GenerateUnlockStateFromProgress(); } catch { }

            foreach (CharacterModel c in ModelDb.AllCharacters)
            {
                try
                {
                    if (!c.IsPlayable) continue;
                    if (mine is not null && c.Id == mine.Id) continue;   // 不召唤"自己"，否则场上两个同名同外观
                    if (unlocks is not null && !unlocks.Characters.Contains(c)) continue;
                    // ★第190轮：本体角色也能点名（清单为空＝不限制，行为与改动前一致）
                    if (!GuAssistSettings.CharAllowed(c.Id.Entry)) continue;
                    pool.Add(GuAssistLook.CharacterOnly(c));
                }
                catch { }
            }

            foreach (CharacterModel c in ModCharacters())
            {
                try
                {
                    if (!GuAssistSettings.IsModCharOn(c.Id.Entry)) continue;
                    if (mine is not null && c.Id == mine.Id) continue;
                    pool.Add(GuAssistLook.CharacterOnly(c));
                }
                catch { }
            }

            if (GuAssistSettings.Monsters)
            {
                // 走快照，不再重算 ModelDb.Monsters 的 LINQ 链（见 MonsterPool 注释）
                foreach (MonsterModel m in MonsterPool())
                {
                    try
                    {
                        if (m is GuGurenPet) continue;                    // 别把自己召出来
                        // ★第190轮：怪物也能点名（清单为空＝不限制，行为与改动前一致）
                        if (!GuAssistSettings.MonAllowed(m.Id.Entry)) continue;
                        pool.Add(GuAssistLook.MonsterOnly(m));
                    }
                    catch { }
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[古人] 构建助战候选池失败: " + e.Message); }

        if (pool.Count == 0) return GuAssistLook.CharacterOnly(FallbackCharacter(mine));
        return pool[ThreadSafeRandom.Next(pool.Count)];
    }

    /// <summary>一个都选不出来（比如只玩 Fool 又勾了怪但池子取空）时的保底外观。</summary>
    private static CharacterModel FallbackCharacter(CharacterModel? mine)
    {
        try
        {
            foreach (CharacterModel c in ModelDb.AllCharacters)
                if (c.IsPlayable && (mine is null || c.Id != mine.Id)) return c;
        }
        catch { }
        return ModelDb.AllCharacters.First();
    }
}

/// <summary>只用于外观抽签的本地随机源，不参与存档回放。</summary>
internal static class ThreadSafeRandom
{
    private static readonly Random Rng = new();
    private static readonly object Gate = new();

    internal static int Next(int maxExclusive)
    {
        if (maxExclusive <= 1) return 0;
        lock (Gate) { return Rng.Next(maxExclusive); }
    }
}

/// <summary>
/// 选角色界面注入复选框。postfix 打在 OnSubmenuOpened（每次打开都跑），
/// 先按名字清掉上一套再重建，避免单例屏上越叠越多。
/// </summary>
public static class GuAssistSelectPatch
{
    private const string PanelName = "GuGurenAssistPanel";

    /// <summary>
    /// 收起状态（第191轮）。用户「太影响观感了」⇒ **默认收起**成一条窄标题栏，
    /// 只在本次会话内记住用户手动展开/收起的选择（跨局重新回到收起）。
    /// </summary>
    private static bool _collapsed = true;

    internal static void PatchConcrete(Harmony harmony)
    {
        try
        {
            Type? screen = AccessTools.TypeByName(
                "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen");
            if (screen is null) { GD.PrintErr("[古人] 找不到选角色界面，助战开关不会出现"); return; }

            MethodInfo? m = AccessTools.Method(screen, "OnSubmenuOpened");
            if (m is null) { GD.PrintErr("[古人] 找不到 OnSubmenuOpened，助战开关不会出现"); return; }

            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuAssistSelectPatch), nameof(Postfix)));
            GD.Print("[古人] 已在选角色界面注入助战名单开关");
        }
        catch (Exception e) { GD.PrintErr("[古人] 注入选角色界面失败: " + e.Message); }
    }

    private static void Postfix(NCharacterSelectScreen __instance)
    {
        try
        {
            var self = (Node)__instance;
            GD.Print("[古人] OnSubmenuOpened Postfix 进入, queued=" + _queued);
            if (_queued) return;
            _queued = true;
            Callable.From(() => RebuildPanel(self)).CallDeferred();
            GD.Print("[古人] 已排队 RebuildPanel");
        }
        catch (Exception e) { _queued = false; GD.PrintErr("[古人] 构建助战开关失败: " + e.Message); }
    }

    private static bool _queued;

    /// <summary>延迟到帧末真正建面板（Postfix 只负责排队，见上面的卡死修复说明）。</summary>
    private static void RebuildPanel(Node self)
    {
        try
        {
            GD.Print("[古人] RebuildPanel 开始");
            if (self is null || !GodotObject.IsInstanceValid(self)) { GD.Print("[古人] self 无效,跳过"); return; }
            self.GetNodeOrNull(PanelName)?.QueueFree();
            GD.Print("[古人] Build() 前");
            PanelContainer panel = Build();
            GD.Print("[古人] Build() 后, AddChild 前");
            self.AddChild(panel);
            panel.MoveToFront();
            GD.Print("[古人] 助战开关面板已构建");
        }
        catch (Exception e) { GD.PrintErr("[古人] 构建助战开关失败: " + e.Message); }
        finally { _queued = false; }
    }

    private static PanelContainer Build()
    {
        // ═══ R191：整块面板改「半透明悬浮＋可收起」。用户「太影响观感了」⇒ 默认收起，
        // 收起态只剩标题栏＋「展开」按钮一条；展开后才出现 R190 那套勾选名单。═══
        var panel = new PanelContainer
        {
            Name = PanelName,
            ZIndex = 20,
            CustomMinimumSize = _collapsed ? Vector2.Zero : new Vector2(330f, 0f)
        };
        panel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        panel.Position = new Vector2(26f, 96f);

        var bg = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.05f, 0.05f, _collapsed ? 0.30f : 0.46f),
            BorderColor = new Color(0.83f, 0.69f, 0.22f, 0.55f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        };
        bg.SetBorderWidthAll(2);
        bg.SetContentMarginAll(8);
        panel.AddThemeStyleboxOverride("panel", bg);

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 4);
        panel.AddChild(outer);

        // ── ① 标题栏：收起态唯一可见元素（inline 建，不走 Line()——它固定 310 宽会撑破窄条）──
        var titleBar = new HBoxContainer();
        titleBar.AddThemeConstantOverride("separation", 10);
        outer.AddChild(titleBar);

        var title = new Label
        {
            Text = "「仙道杀招 前有古人」助战名单",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        title.AddThemeFontSizeOverride("font_size", 16);
        title.AddThemeColorOverride("font_color", new Color(0.83f, 0.69f, 0.22f));
        titleBar.AddChild(title);

        var toggleBtn = new Button { Text = _collapsed ? "展开 ▸" : "收起 ▾" };
        toggleBtn.AddThemeFontSizeOverride("font_size", 13);
        titleBar.AddChild(toggleBtn);

        // ── ② 正文：收起时隐藏；内容仍是 R190 那一套 ──
        var body = new VBoxContainer { Visible = !_collapsed };
        body.AddThemeConstantOverride("separation", 4);
        outer.AddChild(body);

        // 就地切换（不重建面板 ⇒ 名单的滚动位置与焦点不丢）
        toggleBtn.Pressed += () =>
        {
            _collapsed = !_collapsed;
            body.Visible = !_collapsed;
            toggleBtn.Text = _collapsed ? "展开 ▸" : "收起 ▾";
            bg.BgColor = new Color(0.06f, 0.05f, 0.05f, _collapsed ? 0.30f : 0.46f);
            panel.CustomMinimumSize = _collapsed ? Vector2.Zero : new Vector2(330f, 0f);
            GD.Print("[古人] 助战名单" + (_collapsed ? "收起" : "展开") + " => collapsed=" + _collapsed);
        };

        var v = body;   // 别名：R190 之后的构造代码全部照旧往 v 里挂
        v.AddChild(Line("古人会从上面对象里随机一位，生命上限等于你正在玩的角色的上限。", 12, new Color(0.62f, 0.56f, 0.45f)));
        v.AddChild(Line("召唤数量不设上限；默认收起，点右上「展开」挑选。", 12, new Color(0.62f, 0.56f, 0.45f)));
        v.AddChild(new HSeparator());

        // ═══ ① 怪物池：第190轮由「只能全开全关」升级为**逐个点名** ═══
        GD.Print("[古人] Build: MonsterCount 前");
        int mc = GuAssistCandidates.MonsterCount();
        GD.Print("[古人] Build: MonsterCount=" + mc);

        var mon = new CheckBox
        {
            Text = "怪物池的怪物也可参加助战",
            ButtonPressed = GuAssistSettings.Monsters
        };
        mon.AddThemeFontSizeOverride("font_size", 14);
        mon.Toggled += on => GuAssistSettings.Monsters = on;
        v.AddChild(mon);

        if (mc > 0)
        {
            List<MonsterModel> mons = GuAssistCandidates.MonsterPool();
            var monWrap = BuildCheckList(
                mons.Select(m => (m.Id.Entry, SafeMonsterTitle(m))),
                GuAssistSettings.IsMonOn,
                GuAssistSettings.SetMon,
                mon.ButtonPressed,
                enabledGate: mon,
                gateOnHelps: false);
            v.AddChild(monWrap);
            v.AddChild(Line("勾选其中一些＝只从勾选里随机；一个都不勾＝怪物池全部纳入（共 "
                + mc + " 种）。", 12, new Color(0.62f, 0.56f, 0.45f)));
        }
        v.AddChild(new HSeparator());

        // ═══ ② 角色：本体角色（第190轮新增点名）＋ 模组角色（原有） ═══
        List<CharacterModel> vanilla = VanillaPlayableCharacters();
        if (vanilla.Count > 0)
        {
            var charToggle = new CheckBox
            {
                Text = "限定可扮演的本体角色（不勾＝全部可用）",
                ButtonPressed = vanilla.Any(c => GuAssistSettings.IsCharOn(c.Id.Entry))
            };
            charToggle.AddThemeFontSizeOverride("font_size", 14);
            v.AddChild(charToggle);

            var charWrap = BuildCheckList(
                vanilla.Select(c => (c.Id.Entry, SafeTitle(c))),
                GuAssistSettings.IsCharOn,
                GuAssistSettings.SetChar,
                charToggle.ButtonPressed,
                enabledGate: charToggle,
                gateOnHelps: true);
            v.AddChild(charWrap);
            v.AddChild(Line("已点名 " + vanilla.Count(c => GuAssistSettings.IsCharOn(c.Id.Entry))
                + " / " + vanilla.Count + " 个本体角色。", 12, new Color(0.62f, 0.56f, 0.45f)));
        }
        v.AddChild(new HSeparator());

        GD.Print("[古人] Build: ModCharacters 前");
        List<CharacterModel> mods = GuAssistCandidates.ModCharacters();
        GD.Print("[古人] Build: ModCharacters=" + mods.Count);

        var modToggle = new CheckBox
        {
            Text = "允许模组角色参加助战",
            ButtonPressed = mods.Any(c => GuAssistSettings.IsModCharOn(c.Id.Entry))
        };
        modToggle.AddThemeFontSizeOverride("font_size", 14);
        v.AddChild(modToggle);
        if (mods.Count == 0)
        {
            v.AddChild(Line("（未检测到模组角色）", 12, new Color(0.62f, 0.56f, 0.45f)));
            modToggle.Disabled = true;
            modToggle.ButtonPressed = false;
        }
        else
        {
            var modWrap = BuildCheckList(
                mods.Select(c => (c.Id.Entry, SafeTitle(c))),
                GuAssistSettings.IsModCharOn,
                GuAssistSettings.SetModChar,
                modToggle.ButtonPressed,
                enabledGate: modToggle,
                gateOnHelps: true);
            v.AddChild(modWrap);
            v.AddChild(Line("已启用 " + mods.Count(c => GuAssistSettings.IsModCharOn(c.Id.Entry))
                + " / " + mods.Count + " 个模组角色。", 12, new Color(0.62f, 0.56f, 0.45f)));
        }

        return panel;
    }

    /// <summary>
    /// 本体可游玩角色（用来给面板列"角色"名单；模组角色另走 ModCharacters()）。
    /// </summary>
    private static List<CharacterModel> VanillaPlayableCharacters()
    {
        var list = new List<CharacterModel>();
        try
        {
            foreach (CharacterModel c in ModelDb.AllCharacters)
            {
                try { if (c.IsPlayable) list.Add(c); } catch { }
            }
        }
        catch (Exception e) { GD.PrintErr("[古人] 枚举本体角色失败: " + e.Message); }
        return list;
    }

    /// <summary>
    /// 通用「滚动勾选列表」。三处（怪物池 / 本体角色 / 模组角色）共用一份，避免三份副本漂移。
    /// </summary>
    /// <param name="items">(点名用的 Id.Entry, 显示标题)</param>
    /// <param name="gateOnHelps">
    /// 勾选子项时是否顺带把上面的总开关点亮。
    /// 怪物池那栏**不点亮**（勾了具体怪但总开关关着＝就是不参加，语义更清楚）；
    /// 角色两栏点亮（原本逻辑就是"勾任一角色⇒总开关自动开"）。
    /// </param>
    private static ScrollContainer BuildCheckList(
        IEnumerable<(string entry, string title)> items,
        Func<string, bool> getOn,
        Action<string, bool> setOn,
        bool enabled,
        CheckBox enabledGate,
        bool gateOnHelps)
    {
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(310f, 150f),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);

        foreach ((string entry, string title) in items)
        {
            string e = entry;
            var cb = new CheckBox
            {
                Text = title,
                ButtonPressed = getOn(e),
                Disabled = !enabled
            };
            cb.AddThemeFontSizeOverride("font_size", 13);
            cb.Toggled += on =>
            {
                setOn(e, on);
                if (on && gateOnHelps && !enabledGate.ButtonPressed) enabledGate.SetPressedNoSignal(true);
            };
            list.AddChild(cb);
        }

        enabledGate.Toggled += on =>
        {
            foreach (Node child in list.GetChildren())
                if (child is CheckBox box && box.Text != enabledGate.Text) box.Disabled = !on;
        };
        return scroll;
    }

    private static readonly Dictionary<string, string> _monTitleCache = new(StringComparer.Ordinal);

    /// <summary>怪物显示名。<c>MonsterModel.Title</c>（MonsterModel.cs:54 是 virtual LocString）取不到就退回 entry。</summary>
    private static string SafeMonsterTitle(MonsterModel m)
    {
        string entry = m.Id.Entry;
        if (_monTitleCache.TryGetValue(entry, out string? cached)) return cached;
        string t;
        try
        {
            string s = m.Title.GetFormattedText();
            t = string.IsNullOrWhiteSpace(s) ? entry : s;
        }
        catch { t = entry; }
        _monTitleCache[entry] = t;
        return t;
    }

    private static readonly Dictionary<string, string> _titleCache = new(StringComparer.Ordinal);

    private static string SafeTitle(CharacterModel c)
    {
        string entry = c.Id.Entry;
        if (_titleCache.TryGetValue(entry, out string? cached)) return cached;
        string t;
        try
        {
            string s = c.Title.GetFormattedText();
            t = string.IsNullOrWhiteSpace(s) ? entry : s;
        }
        catch { t = entry; }
        _titleCache[entry] = t;
        return t;
    }

    private static Label Line(string text, int size, Color color)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(310f, 0f);
        return l;
    }
}
