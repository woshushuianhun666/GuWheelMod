// RitsuLib 反射桥（2026-11-29 第10轮，用户需求"再用一下 RitsuLib 的注册表，保险一下"
// + "在 MOD 设置页面模组管理单独加一个开关选项，参考三国杀一将成名和赛尔号模组的相关 RitsuLib 设置"）。
//
// ★★ 为什么全程反射、绝不写 using STS2RitsuLib（本项目最重要的约束）
//   RitsuLib 在本机**没有安装**：mods 目录里没有它，全盘也没有编译好的 dll，
//   只有一份源码 STS2-RitsuLib-main（被移进 mods_disabled_backup）。
//   一旦在 csproj 里加它的引用，没装框架的机器上 GuWheelMod 会**直接加载失败**（整个模组变砖）。
//   ⇒ 所以：框架在 → 反射启用两条能力；框架不在 → 打一行日志跳过，模组其余功能照常。
//   （参考的赛尔号 CharacterModel_StartingRelics_Patch / 一将成名 WuZhugeliangSettings
//     都是编译期直接引用框架，那是因为它们**硬依赖**框架；我们不能照抄这一点。）
//
// ── 能力一：MOD 设置页（需求 B）──
//   本体自己的模组管理页**没有每模组设置插槽**（NModMenuRow 只有"启用/停用"整模组的勾选框），
//   图形开关只能由框架渲染。注册链路照赛尔号 SeerSettingsRegistry：
//     ModSettingsBindings.Callback<T>(modId, key, read, write, save, scope) → 值绑定
//     RitsuLibFramework.RegisterModSettings(modId, page => page.WithTitle(...).AddSection(...))
//   真值仍然只存本地 JSON（GuModSettings，user://gu_settings.json），
//   框架只当渲染器 + 回调，不当存储 ⇒ 没装框架也能靠改 JSON 生效。
//   委托怎么造：Action<T> 是**逆变**委托，Delegate.CreateDelegate 允许把
//   形参写成 object 的静态方法绑到 Action<ModSettingsPageBuilder> 上（松弛绑定），
//   这样我方代码**不需要在编译期认识 builder 类型**。
//
// ── 能力二：注册表双保险（需求 A）──
//   框架的 ModContentRegistry.RegisterCharacterStarterRelic(角色Type, 遗物Type, 1) 是
//   赛尔号给全员发初始遗物用的那条路。框架自己会 patch 所有角色类的 StartingRelics getter
//   把注册项追加进去（DynamicCharacterStarterContentPatcher）。
//   ⚠⚠ 关键去重问题（读框架源码得到，不是猜的）：框架那条 Postfix 是
//     `__result = [.. __result, .. extraTypes.Select(...)]` —— **完全不去重**；
//     而我方 GuRelicStartingPatch.Postfix 是**按 Id 去重**的。
//     两条若同时作用在同一个角色上，11 件蛊界遗物会**发两遍**（不是双保险，是翻车）。
//   ⇒ 正确做法＝**互补而非并行**：只把"我方补丁没能装上的那些角色"交给框架注册表。
//     哪些角色没装上由 GuRelicStartingPatch.PatchConcrete 记进 FailedTypes。
//     正常情况那个集合为空（注册表也就不注册任何东西），框架真出事时它自动接管 ⇒ 这才叫保险。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRitsuBridge
{
    /// <summary>注册表按这个 ID 归属内容，必须与 mod_manifest.json 的 id 逐字一致。</summary>
    private const string ModId = "GuWheelMod";

    private const string NS = "STS2RitsuLib.";
    private static bool _tried;

    /// <summary>RitsuLib 是否已被游戏加载（设置页/注册表任一能力的前置）。</summary>
    internal static bool FrameworkLoaded { get; private set; }

    // ══════════════════════ 入口 ══════════════════════
    // 由 ModEntry 在所有 Harmony 补丁装完之后调用（注册表兜底要先知道哪些角色没装上）。
    internal static void TryRegister()
    {
        if (_tried) return;
        _tried = true;
        try
        {
            Type? fw = Find("RitsuLibFramework", "STS2RitsuLib.RitsuLibFramework");
            if (fw is null)
            {
                GD.Print("[蛊界设置] 未检测到 RitsuLib 框架（本机未安装）——设置页不渲染，" +
                         "开关改用配置文件 " + GuModSettings.ConfigPath + " 生效，功能不受影响。");
                return;
            }
            FrameworkLoaded = true;
            GD.Print("[蛊界设置] 检测到 RitsuLib，开始注册设置页与注册表兜底…");
            RegisterSettingsPage(fw);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界设置] RitsuLib 接入失败（已忽略，走配置文件）: " + e.Message);
        }
    }

    /// <summary>注册表兜底：把"我方初始遗物补丁没装上的角色"交给框架注册。失败只记日志。</summary>
    internal static void RegisterStarterRelicFallback()
    {
        try
        {
            var failed = GuRelicStartingPatch.FallbackTypes;
            if (failed.Count == 0)
            {
                GD.Print("[蛊界注册表] 初始遗物补丁已覆盖全部角色，注册表兜底无需启用（避免重复发放）。");
                return;
            }
            if (!FrameworkLoaded)
            {
                GD.PrintErr("[蛊界注册表] 有 " + failed.Count + " 个角色没装上初始遗物补丁，" +
                            "但 RitsuLib 未安装，无法兜底发放。");
                return;
            }
            Type? fw = Find("RitsuLibFramework", NS + "RitsuLibFramework");
            Type? regType = Find("ModContentRegistry", NS + "Content.ModContentRegistry");
            var getReg = fw?.GetMethod("GetContentRegistry", new[] { typeof(string) });
            var regMethod = regType?.GetMethod("RegisterCharacterStarterRelic",
                new[] { typeof(Type), typeof(Type), typeof(int) });
            if (fw is null || regType is null || getReg is null || regMethod is null)
            {
                GD.PrintErr("[蛊界注册表] 框架接口签名与预期不符，跳过兜底。");
                return;
            }

            object? reg = getReg.Invoke(null, new object[] { ModId });
            if (reg is null) { GD.PrintErr("[蛊界注册表] 取不到注册表实例。"); return; }

            var relics = GuRelicStartingPatch.StarterRelicTypes();
            int n = 0, err = 0;
            foreach (Type charType in failed)
            {
                foreach (Type relic in relics)
                {
                    try { regMethod.Invoke(reg, new object[] { charType, relic, 1 }); n++; }
                    catch (Exception ex)
                    {
                        err++;
                        // 框架会在校验失败时抛（ID 冲突/注册期已冻结等），逐条跳过不影响其它角色。
                        GD.PrintErr("[蛊界注册表] " + charType.Name + " × " + relic.Name +
                                    " 注册失败（已跳过）: " + ShortMsg(ex));
                    }
                }
                // ★R936：人定胜天按两个独立开关判（发给所有人 / 发给尊者，默认都开）——兜底路径同口径。
                if (GuModSettings.RenDingGrantedTo(charType.Name))
                {
                    try { regMethod.Invoke(reg, new object[] { charType, typeof(GuRenDingShengTianRelic), 1 }); n++; }
                    catch (Exception ex) { err++; GD.PrintErr("[蛊界注册表] 人定胜天 × " + charType.Name + " 注册失败（已跳过）: " + ShortMsg(ex)); }
                }
                GD.Print("[蛊界注册表] 已用 RitsuLib 注册表兜底发放初始遗物: " + charType.FullName);
            }
            GD.Print("[蛊界注册表] 兜底注册完成：成功 " + n + " 条 / 失败 " + err + " 条。");
        }
        catch (Exception e) { GD.PrintErr("[蛊界注册表] 兜底注册异常（已忽略）: " + e.Message); }
    }

    // ══════════════════ 设置页（反射版）══════════════════
    private static void RegisterSettingsPage(Type fw)
    {
        var regM = fw.GetMethod("RegisterModSettings",
            BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(string), typeof(Action<>).MakeGenericType(FindTypeOrThrow(NS + "Settings.ModSettingsPageBuilder")), typeof(string) },
            null);
        if (regM is null)
        {
            // 框架版本可能没有 pageId 重载，退一步按名字找。
            regM = fw.GetMethods(BindingFlags.Public | BindingFlags.Static)
                     .FirstOrDefault(m => m.Name == "RegisterModSettings");
        }
        if (regM is null) { GD.PrintErr("[蛊界设置] 框架没有 RegisterModSettings，设置页跳过。"); return; }

        Type pageBuilder = FindTypeOrThrow(NS + "Settings.ModSettingsPageBuilder");
        Type act = typeof(Action<>).MakeGenericType(pageBuilder);
        MethodInfo cfg = typeof(GuRitsuBridge).GetMethod(nameof(PageConfig),
            BindingFlags.NonPublic | BindingFlags.Static)!;

        // Action<ModSettingsPageBuilder> ← void PageConfig(object)：逆变 + 松弛绑定，合法。
        Delegate d = Delegate.CreateDelegate(act, cfg, throwOnBindFailure: false)
                  ?? throw new InvalidOperationException("无法绑定设置页配置委托");

        regM.Invoke(fw, BuildArgs(regM, new object?[] { ModId, d, null }));
        GD.Print("[蛊界设置] 模组设置页注册完成（页面在 RitsuLib 的模组设置分组下）");
    }

    /// <summary>设置页内容。形参用 object 才能被松弛绑定到框架的 Action&lt;Builder&gt;。</summary>
    private static void PageConfig(object page)
    {
        Type pb = page.GetType();
        Call(pb, page, "WithTitle", Text("蛊界·转盘 模组设置"));
        Call(pb, page, "WithModDisplayName", Text("蛊界转盘（独立）"));
        // ⚠ 框架用 Assembly.GetCallingAssembly() 记录来源程序集，我们经反射调用时它会失真
        //   （指向框架自己），可能导致侧边栏按清单归错组 ⇒ 显式关掉清单查找，以上面手动设的显示名为准。
        Call(pb, page, "WithoutSourceAssemblyManifestLookup");
        Type surface = FindTypeOrThrow(NS + "Settings.ModSettingsHostSurface");
        Call(pb, page, "WithVisibleOnHostSurfaces", EnumValue(surface, 7)); // All = 主菜单1|局内暂停2|战斗暂停4

        Call(pb, page, "AddSection", new object[] { "gu_relic_pool", SectionDelegate(nameof(SectionRelicPool)) });
        Call(pb, page, "AddSection", new object[] { "gu_starting_deck", SectionDelegate(nameof(SectionStartingDeck)) });
        // ★2026-11-29 第20轮：移除「卡面道属」设置板块。
        //   实测日志：点该下拉框切值的瞬间卡死，最后一行正是
        //   `[蛊界设置] 已保存 card_dao_label=true` ⇒ 崩在保存后的框架 UI 刷新。
        //   前两个板块同为 AddChoiceString 却能正常用，差别只在这个是两档 true/false
        //   （框架对两档项可能按 toggle 渲染，与本绑定的 string 类型不匹配）。
        //   功能没删：开关仍留在 user://gu_settings.json 的 card_dao_label 里，手改即生效。
        Call(pb, page, "AddSection", new object[] { "gu_info", SectionDelegate(nameof(SectionInfo)) });
    }

    /// <summary>卡面道属（2026-11-29）：卡面描述末尾是否追加「道属 · X道」。</summary>
    private static void SectionCardLabel(object section)
    {
        Type sb = section.GetType();
        Call(sb, section, "WithTitle", Text("卡面道属显示"));
        AddChoiceString(sb, section, "card_dao_label", "卡面上是否显示这张牌属于哪一道",
            "开启后，卡牌描述末尾多一行「道属 · 金道」，与《道痕谱》里的道一一对应；" +
            "判不出道属的卡不显示（不会瞎标）。关掉即恢复原版卡面。改动立即生效。",
            new[] {
                new[] { "true",  "显示（默认）" },
                new[] { "false", "不显示" },
            },
            GuModSettings.CardDaoLabelKey);
    }

    private static void SectionRelicPool(object section)
    {
        Type sb = section.GetType();
        Call(sb, section, "WithTitle", Text("蛊界遗物·掉落池归属"));
        AddChoiceString(sb, section, "relic_pool_scope", "蛊界遗物可出现在哪些角色的奖励池",
            "控制本局之后生成的战斗奖励、商店与宝箱会不会出蛊界遗物。" +
            "「仅蛊界角色」＝只进无极/幽魂魔尊的池，不影响其它模组；" +
            "「所有模组角色」会把蛊界遗物混进其它模组的池子，" +
            "「全部角色」还会混进本体角色。改动重启游戏后生效。",
            new[] {
                new[] { GuModSettings.ScopeOwn,  "仅蛊界角色（默认）" },
                new[] { GuModSettings.ScopeMod,  "所有模组角色" },
                new[] { GuModSettings.ScopeAll,  "全部角色（含本体，污染面大）" },
                new[] { GuModSettings.ScopeNone, "关闭" },
            },
            GuModSettings.RelicPoolKey);
    }

    private static void SectionStartingDeck(object section)
    {
        Type sb = section.GetType();
        Call(sb, section, "WithTitle", Text("「十张一转杀道杀蛊」初始卡组"));
        AddChoiceString(sb, section, "starting_deck_scope", "这套初始卡组给哪些角色",
            "选中的角色开局会**清空自带初始牌**再放十张「一转杀道杀蛊」。" +
            "默认只作用于幽魂魔尊；选「全部角色」会把本体与其它模组角色的开局卡组一并清空，请谨慎。" +
            "改动重启游戏后生效。",
            new[] {
                new[] { GuModSettings.DeckDefaultList, "仅幽魂魔尊（默认）" },
                new[] { GuModSettings.ScopeOwn,  "所有蛊界角色" },
                new[] { GuModSettings.ScopeMod,  "所有模组角色" },
                new[] { GuModSettings.ScopeAll,  "全部角色（会清空所有人初始牌）" },
                new[] { GuModSettings.ScopeNone, "关闭" },
            },
            GuModSettings.StartingDeckKey);
    }

    private static void SectionInfo(object section)
    {
        Type sb = section.GetType();
        Call(sb, section, "WithTitle", Text("初始遗物发放（RitsuLib 双保险）"));
        bool fallbackOn = GuRelicStartingPatch.FallbackTypes.Count > 0;
        // ⚠ 框架有两个 AddButton 重载且参数个数相同（Action / Action<IModSettingsUiActionHost>），
        // GetMethod("AddButton") 会 AmbiguousMatchException ⇒ 必须按参数类型挑无 host 的那个。
        var addBtn = sb.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .First(m => m.Name == "AddButton"
                     && m.GetParameters().Length >= 4
                     && m.GetParameters()[3].ParameterType == typeof(Action));
        Call(sb, section, "AddButton", new object[] {
            "gu_show_config",
            Text("打开配置文件目录"),
            Text("真值存在本地文件，框架不可用时也能手改"),
            (Action)(() => OpenConfigFolder()),
            EnumValue(Find("ModSettingsButtonTone", NS + "Settings.ModSettingsButtonTone") ?? typeof(int), 0),
            Text("真值文件：" + GuModSettings.ConfigPath +
                 (fallbackOn ? "（本局已启用注册表兜底）" : "（本局无需兜底）")),
        });
    }

    private static void OpenConfigFolder()
    {
        try
        {
            string dir = OS.GetUserDataDir();
            GD.Print("[蛊界设置] 存档目录: " + dir);
#if WORKSHOP_BUILD
            // ★R914 工坊合规：OS.ShellOpen 会拉起资源管理器，属 MegaCrit rule 2「禁止启动任何程序」。
            //   工坊版改为把路径复制到剪贴板，并打印到日志，玩家自己粘贴到地址栏。
            DisplayServer.ClipboardSet(dir);
            GD.Print("[蛊界设置] 工坊版不自动打开目录，已把路径复制到剪贴板");
#else
            OS.ShellOpen(dir);
#endif
        }
        catch (Exception e) { GD.PrintErr("[蛊界设置] 打开目录失败: " + e.Message); }
    }

    // ── 一个「下拉四档」设置项的完整反射装配（Callback 绑定 + ChoiceOption 数组）──
    private static void AddChoiceString(Type sb, object section, string id, string label,
        string desc, string[][] options, string dataKey)
    {
        object binding = MakeBinding(dataKey);
        var addChoice = sb.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .First(m => m.Name == "AddChoice" && m.IsGenericMethodDefinition);
        var generic = addChoice.MakeGenericMethod(typeof(string));
        var p = generic.GetParameters();

        Type optOpen = FindTypeOrThrow(NS + "Settings.ModSettingsChoiceOption`1");
        Type opt = optOpen.MakeGenericType(typeof(string));
        Array arr = Array.CreateInstance(opt, options.Length);
        for (int i = 0; i < options.Length; i++)
            arr.SetValue(Activator.CreateInstance(opt, new object[] { options[i][0], Text(options[i][1]) }), i);

        object[] args = new object[p.Length];
        args[IndexOf(p, "id")] = id;
        args[IndexOf(p, "label")] = Text(label);
        args[IndexOf(p, "binding")] = binding;
        args[IndexOf(p, "options")] = arr;
        if (p.Length > 4) args[4] = Text(desc);
        if (p.Length > 5) args[5] = EnumValue(FindTypeOrThrow(NS + "Settings.ModSettingsChoicePresentation"), 1); // Dropdown
        generic.Invoke(section, args);
    }

    /// <summary>
    /// ModSettingsBindings.Callback&lt;string&gt;(modId, dataKey, read, write, save, scope)
    /// 读写都落到 GuModSettings 的本地 JSON；scope=0(Global)，与赛尔号一致。
    /// </summary>
    private static object MakeBinding(string dataKey)
    {
        Type binder = FindTypeOrThrow(NS + "Settings.ModSettingsBindings");
        var callback = binder.GetMethod("Callback")!.MakeGenericMethod(typeof(string));
        Func<string> read = () => GuModSettings.GetValue(dataKey);
        Action<string> write = v => GuModSettings.SetValue(dataKey, v);
        Action save = () => { }; // SetValue 内部已落盘，这里只需满足框架的非空校验
        return callback.Invoke(null, new object[] { ModId, dataKey, read, write, save, EnumValue(
            Find("SaveScope", NS + "Utils.Persistence.SaveScope") ?? typeof(int), 0) })!;
    }

    // ══════════════════ 反射小工具 ══════════════════
    private static Delegate SectionDelegate(string methodName)
    {
        Type secBuilder = FindTypeOrThrow(NS + "Settings.ModSettingsSectionBuilder");
        MethodInfo mi = typeof(GuRitsuBridge).GetMethod(methodName,
            BindingFlags.NonPublic | BindingFlags.Static)!;
        return Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(secBuilder), mi, throwOnBindFailure: false)
            ?? throw new InvalidOperationException("无法绑定 section 配置委托: " + methodName);
    }

    private static object Text(string s)
    {
        Type t = FindTypeOrThrow(NS + "Settings.ModSettingsText");
        return t.GetMethod("Literal", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(string) }, null)!.Invoke(null, new object[] { s })!;
    }

    /// <summary>调框架的链式方法，按实参运行时类型匹配重载（builder 方法都有可选参数重载）。</summary>
    private static void Call(Type type, object inst, string name, params object[] args)
    {
        // 只允许"必填参数个数 == 实参个数"的重载：零参数调用（如 WithoutSourceAssemblyManifestLookup）
        // 若条件放宽，会误命中其它全可选参数的方法，调到不相干的功能。
        var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == name && m.GetParameters().Count(p => !p.HasDefaultValue) == args.Length)
            .OrderBy(m => m.GetParameters().Length)
            .ToArray();
        foreach (var m in candidates)
        {
            try
            {
                object[] full = BuildArgs(m, args);
                if (full.Length != m.GetParameters().Length) continue;
                m.Invoke(inst, full);
                return;
            }
            catch (TargetInvocationException) { /* 换下一个重载 */ }
            catch (ArgumentException) { /* 参数个数/类型不符，换下一个重载 */ }
        }
        GD.PrintErr("[蛊界设置] 框架方法调用失败: " + type.Name + "." + name);
    }

    /// <summary>把可选参数补齐成该方法的完整实参数组。</summary>
    private static object?[] BuildArgs(MethodBase m, object?[] args)
    {
        var p = m.GetParameters();
        var full = new object?[p.Length];
        for (int i = 0; i < p.Length; i++)
        {
            if (i < args.Length && args[i] is not null) full[i] = args[i];
            else if (p[i].HasDefaultValue) full[i] = p[i].DefaultValue;
            else if (i < args.Length) full[i] = args[i];
            else if (!p[i].ParameterType.IsValueType) full[i] = null;
            else throw new ArgumentException("缺少必需参数 " + p[i].Name);
        }
        return full;
    }

    private static int IndexOf(ParameterInfo[] p, string name)
    {
        for (int i = 0; i < p.Length; i++) if (p[i].Name == name) return i;
        throw new ArgumentException("框架方法没有名为 " + name + " 的参数");
    }

    private static object EnumValue(Type enumType, int raw)
        => enumType.IsEnum ? Enum.ToObject(enumType, raw) : raw;

    private static Type FindTypeOrThrow(string fullName)
        => Find(fullName.Substring(fullName.LastIndexOf('.') + 1), fullName)
           ?? throw new TypeLoadException("找不到框架类型 " + fullName + "（框架版本可能已变动）");

    /// <summary>按全名在已加载程序集里找类型；找不到返回 null（不抛，调用方决定降级）。</summary>
    private static Type? Find(string shortName, string fullName)
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName);
                if (t is not null) return t;
            }
            catch { /* 动态程序集枚举可能抛，忽略 */ }
        }
        return null;
    }

    private static string ShortMsg(Exception e)
    {
        var inner = e is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : e;
        return inner.GetType().Name + ": " + inner.Message;
    }
}
