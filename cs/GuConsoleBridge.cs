// ── 蛊界 × 中文控制台：「ModelDb 没就绪就永久退回预设表」的桥接补丁 ──
// 轮次：R1162（2026-12-28）
//
// 【对方实测证据】logs\godot.log L7806-L7811（每次启动都一模一样）：
//   [chinese_console] ModelDb.AllCards  枚举失败: The given key 'CHARACTER.IRONCLAD' was not present in the dictionary.
//   [chinese_console] ModelDb.AllPowers 枚举失败: Model id=POWER.ACCELERANT_POWER not found
//   [chinese_console] ModelDb.Monsters  枚举失败: The given key 'ACT.OVERGROWTH' was not present in the dictionary.
//   [chinese_console] 数据提取返回 0 条，ModelDb 数据尚未就绪，加载预设回退数据
//   [chinese_console] 回退数据加载完成: 54 卡牌, 15 能力, 8 敌人
//   ⇒ 所以控制台里只有本体那 54 张卡 / 8 只怪（大颚虫、真菌兽…），
//     我们的 14 幕、尊者怪物、几百只怪一只都进不去，幕名也查不到。
//
// 【对方代码里真正的病根】（反编译件 StS2ChineseConsole\Data\GameDataProvider.cs）
//   Initialize():  ExtractFromModelDb() → 若 _cardIndex.Count == 0 就 LoadFallbackData()，
//                  **然后无条件 `_initialized = true`**。
//   ⇒ 它只在「控制台 UI 第一次 _Ready」时枚举一次 ModelDb。那时 ModelDb 还没建完（主菜单阶段），
//     于是把 54 卡 / 8 怪的预设表写死，之后再也不重扫（Initialize 第二行 `if (_initialized) return true;`）。
//   它自己的 ConsoleUI 里其实留了重试口子：
//     Show()        : if (_cardIndex.Count == 0 && _dataProvider.Initialize() && ...)   ← 开控制台时重试
//     OnCombatStarted(): if (_cardIndex.Count > 0) return; Initialize();                ← 进战时重试
//   但预设表一灌进去 `_cardIndex.Count` 就是 54，两个口子全部失效。
//
// 【本补丁做什么】只做两件事，不改对方任何逻辑：
//   ① Prefix 闸门：ModelDb 真没就绪时**跳过原方法**（返回 false），
//      `_initialized` 与三个索引都保持空 ⇒ `_cardIndex.Count == 0` ⇒ 对方自己那两个重试口子重新有效。
//      进局后打开控制台 / 开战，它就会按 ModelDb 真数据建表（我们全部卡、全部怪、全部遭遇都在里面）。
//      安全阀：连续推迟 MaxSkip 次仍未就绪时放行它自己的预设表，保证控制台永远可用（不会被我方补丁搞死）。
//   ② Postfix 记账：这次真是按 ModelDb 建的表，就记一行总数 + 蛊界系怪物只数，便于实机验收。
//   另加 RetroReset：如果控制台先于我们初始化（模组加载序不同），已经把预设表灌进去了，
//      就在 NDevConsole._Ready 后清空那三张索引、把 `_initialized` 打回 false，重新交给重试口子。
//
// 【为什么不用属性补丁类（[HarmonyPatch]）登记 Group1】
//   目标是**第三方模组**的类型，编译期不存在引用。因此本类在 ModEntry 里手工 Patch（Harmony id 独立），
//   不进 Group1 白名单。但 GuConsoleBridgeDevConsoleReady 是打在本体 NDevConsole 上的，必须登记 Group1。
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace GuWheelMod;

internal static class GuConsoleBridge
{
    private const string HarmonyId = "guwheelmod.consolebridge";
    private const string ProviderTypeName = "StS2ChineseConsole.Data.GameDataProvider";

    /// <summary>最多推迟多少次仍不就绪就放行预设表（安全阀，防止控制台被我方补丁彻底搞死）。</summary>
    private const int MaxSkip = 12;

    private static bool _applied;
    private static int _skip;
    private static bool _readyAtCall;

    /// <summary>把 Initialize 的闸门打上。控制台没装 / 还没加载 ⇒ 静默跳过（不报错）。</summary>
    internal static void Apply()
    {
        if (_applied) return;
        try
        {
            Type? provider = FindType(ProviderTypeName);
            if (provider is null) return;   // 没装中文控制台，什么也不做

            MethodInfo? init = provider.GetMethod("Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (init is null)
            {
                Log.Warn("[蛊界·控制台桥] 没找到 " + ProviderTypeName + ".Initialize()，版本可能变了，跳过", 2);
                return;
            }

            var harmony = new Harmony(HarmonyId);
            harmony.Patch(init,
                prefix: new HarmonyMethod(typeof(GuConsoleBridge), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(GuConsoleBridge), nameof(Postfix)));
            _applied = true;
            Log.Info("[蛊界·控制台桥] 已接管中文控制台的数据索引构建：ModelDb 未就绪时不再写死「54 卡/8 怪」预设表", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 挂载失败（控制台功能不受影响）: " + ex.Message, 2);
        }
    }

    /// <summary>
    /// 闸门。返回 false = 跳过原 Initialize（不写预设表、不置 _initialized）。
    /// 判据必须四个枚举全部通过：对方正是这四处抛异常，少判一处就会得到「卡有了、敌人 0 只」的半残表。
    /// </summary>
    private static bool Prefix()
    {
        try
        {
            if (ModelDbReady())
            {
                _readyAtCall = true;
                return true;
            }
            _readyAtCall = false;
            if (_skip < MaxSkip)
            {
                _skip++;
                // 只在第 1 次和每 4 次记一行，免得每次开控制台刷屏
                if (_skip == 1 || _skip % 4 == 0)
                {
                    Log.Info("[蛊界·控制台桥] ModelDb 尚未就绪（第 " + _skip + " 次推迟建表，不写预设表）；"
                             + "进局后打开控制台或开战会自动按真数据重建", 2);
                }
                return false;
            }
            Log.Warn("[蛊界·控制台桥] 已推迟 " + _skip + " 次仍未就绪，放行控制台自己的回退数据", 2);
            return true;
        }
        catch
        {
            return true;   // 任何异常都放行，绝不拦死控制台
        }
    }

    /// <summary>真按 ModelDb 建表成功时记一笔账（卡/能力/敌人总数 + 蛊界系怪物只数）。</summary>
    private static void Postfix(object __instance)
    {
        try
        {
            if (!_readyAtCall) return;   // 走的是预设表，不是我们的功劳，不记账
            var t = __instance.GetType();
            int cards = CountOf(__instance, t, "_cardIndex");
            int powers = CountOf(__instance, t, "_powerIndex");
            int enemies = CountOf(__instance, t, "_enemyIndex");
            int guMonsters = 0;
            try
            {
                foreach (var m in ModelDb.Monsters)
                {
                    string? ns = m?.GetType().Namespace;
                    if (ns != null && ns.StartsWith("Gu", StringComparison.Ordinal)) guMonsters++;
                }
            }
            catch { }
            Log.Info("[蛊界·控制台桥] 中文控制台索引已按 ModelDb 真数据重建：卡牌 " + cards
                     + " / 能力 " + powers + " / 敌人 " + enemies
                     + "（其中蛊界系怪物 " + guMonsters + " 只）", 2);
        }
        catch { }
    }

    /// <summary>四个枚举都能出至少一条 ⇒ 才算 ModelDb 就绪。这几处缓存是「成功后才写入」的，探测不会把半成品固化下来。</summary>
    private static bool ModelDbReady()
    {
        try
        {
            if (!Any(ModelDb.AllCards)) return false;
            if (!Any(ModelDb.AllPowers)) return false;
            if (!Any(ModelDb.Monsters)) return false;
            if (!Any(ModelDb.AllEncounters)) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool Any(IEnumerable src)
    {
        var e = src.GetEnumerator();
        try { return e.MoveNext(); }
        finally { (e as IDisposable)?.Dispose(); }
    }

    private static int CountOf(object host, Type hostType, string fieldName)
    {
        var f = hostType.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        object? idx = f?.GetValue(host);
        if (idx is null) return -1;
        var p = idx.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
        return p?.GetValue(idx) is int n ? n : -1;
    }

    /// <summary>
    /// 兜底：万一控制台比我们早完成第一次建表（已经把 54 卡/8 怪写死），
    /// 就把它那三张索引清空、_initialized 打回 false，让它自己的 Show()/OnCombatStarted() 重扫。
    /// 只动「确实处于预设表状态」的实例，正常路径下不会触发。
    /// </summary>
    internal static void RetroReset(Node? host)
    {
        try
        {
            if (host is null) return;
            foreach (var child in host.GetChildren())
            {
                var t = child.GetType();
                if (t.FullName != "StS2ChineseConsole.UI.ConsoleUI") continue;

                var fProv = t.GetField("_dataProvider", BindingFlags.Instance | BindingFlags.NonPublic);
                object? prov = fProv?.GetValue(child);
                if (prov is null) continue;

                var fInit = prov.GetType().GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic);
                if (fInit?.GetValue(prov) is not bool inited || !inited) continue;

                int cards = CountOf(child, t, "_cardIndex");
                if (cards <= 0) continue;

                // 清空三张索引（EnemyIndex/CardIndex/PowerIndex 都有 BuildFromList(IEnumerable<string>)，内部会 Clear）
                foreach (var name in new[] { "_cardIndex", "_powerIndex", "_enemyIndex" })
                {
                    object? idx = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(child);
                    idx?.GetType()
                       .GetMethod("BuildFromList", BindingFlags.Instance | BindingFlags.Public)
                       ?.Invoke(idx, new object[] { new List<string>() });
                }
                fInit.SetValue(prov, false);
                Log.Info("[蛊界·控制台桥] 检测到控制台已写死预设表（" + cards
                         + " 卡），已清空索引并把 _initialized 打回 false；下次打开控制台/开战会按真数据重建", 2);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 预设表清理失败（不影响正常路径）: " + ex.Message, 2);
        }
    }

    private static Type? FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            catch { }
        }
        return null;
    }
}

/// <summary>
/// 本体 NDevConsole._Ready（调试控制台层创建）——控制台模组在这里把自己的 UI 挂进来。
/// 我们在同一时机 ensure 一次桥接补丁，并尝试清掉已被写死的预设表。
/// ★ 属性补丁类，必须在 ModEntry.cs 的 Group1 白名单里登记，否则被静默 skip。
/// </summary>
[HarmonyPatch(typeof(NDevConsole), "_Ready")]
internal static class GuConsoleBridgeDevConsoleReady
{
    private static void Postfix(NDevConsole __instance)
    {
        try
        {
            GuConsoleBridge.Apply();
            GuConsoleBridge.RetroReset(__instance);
        }
        catch { }
    }
}
