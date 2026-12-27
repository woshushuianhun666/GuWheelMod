// 「主菜单两处异常」修复（2026-12-17 第 203 轮）
//
// ── 用户原话 ──
//   「两个主菜单 bug（气道 `data.tree` null、过场缺片）一起在下一轮清完 修复这个」
//
// ── bug 1：气道主菜单底图在「节点还没进树」时就挂 → 报 data.tree is null ──
//   反编译实证（`QiDao.Patches.MainMenuPatch.Probe`，来自 qidao.dll）：
//     Probe 是在 `SceneTree.NodeAdded` 里被调的，命中 MainMenuBg 后立刻
//     `_installed = true; MainMenuBackdrop.Attach(val); MainMenuIntro.Play(val);`
//   而 `MainMenuBackdrop.Attach` 第一件事就是 `menu.GetTree()` 拿 Root ——
//   此刻节点刚 AddChild、还没进树，`data.tree` 是 null ⇒
//     `ERROR: Parameter "data.tree" is null. at: get_tree (scene/main/node.h:507)`
//     ＋ 一条完整的 C# 堆栈（Attach ← Probe ← NodeAddedTrampoline ← SetCurrentScene）。
//   更关键的是 Attach 因此走的是**兜底分支**（把自己 AddChild 到菜单节点上、Layer = -1），
//   而不是设计意图里的「挂到 tree.Root」。Layer = -1 又排在本体那层云海背景之后 ⇒
//   底图即使加上也被本体背景挡掉，等于白挂。
//   修法（不动别家 dll）：Harmony Prefix 拦在 Attach 前面 ——
//     · 节点已在树里 → 原样放行（走 tree.Root 正确分支）；
//     · 还没进树   → 返回 false 跳过这次调用，用 SceneTreeTimer 每 0.2 秒重试，
//                    最多 20 次（4 秒）；进树后再反射调一次真正的 Attach。
//   验收日志：`[蛊界菜单修复] 主菜单底图已挂上（第 N 次重试…）`，且 godot.log 里
//   不再出现 `Parameter "data.tree" is null`。
//
// ── bug 2：蛊真人主菜单过场配了 4 段根本不存在的 ogv ──
//   实测：`GuZhenRen/video/mainmenu/cinematic.json` 指向 clip_4/3/1/2.ogv，
//   而 `GuZhenRen.pck`（独立模组）与 `ExampleMod\GuZhenRen.pck` 里
//   **一个 mainmenu 视频都没有**（只有 character_select 下 11 段选人片段）。
//   后果（反编译 `GuZhenRen.UI.MainMenuCinematic` 实证）：
//     `_Ready` 看 `_clips.Count != 0` ⇒ 照样 `BuildNodes()` 建一块
//     **全屏纯黑 ColorRect（Layer = 200，盖住整个菜单）** → 定时器 → `PlayClip(0)`
//     → 四段全部 `Load<VideoStream>` 返回 null → 每段打一条
//     `[MainMenuCinematic] 片段加载失败，已跳过：…` → 索引越界 → 淡出关闭。
//     玩家侧表现就是「进主菜单先黑一下 + 日志刷 4 条警告」。
//   修法：Postfix 拦在 `LoadConfig` 之后，把 `_clips` 里 `ResourceLoader.Exists` 为假的条目剔掉。
//     剔空之后 `_Ready` 会在 `BuildNodes()` **之前** 走
//     `_clips.Count == 0` 分支 → 打一条「没有配置任何片段，直接跳过过场」→ QueueFree
//     ⇒ 黑屏与刷警告一并消失，将来真补了 ogv 又自动恢复播放（不需要再改代码）。
//
// ── 为什么放在这里（不进 Group1/2 白名单）──
//   两个目标方法都在**别家模组**的 dll 里，编译期类型不存在，只能用
//   `AccessTools.TypeByName` + `Harmony.Patch(MethodInfo, …)` 手动挂（与音乐盒/豁免闸同型）。
//   带 [HarmonyPatch] 反而会被 ModEntry 的 `allow.Contains(t.Name)` 静默跳过。
//   两处各自 try/catch：别家模组没装、或方法签名改了，都只打一行「跳过」，绝不影响本模组。
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuMenuFix
{
    private const string HarmonyId = "GuWheelMod.MenuFix";
    private const int MaxRetry = 20;
    private const double RetrySeconds = 0.2;

    private static bool _installed;
    private static bool _cinematicPatched;
    private static int _cinematicAttempts;
    private static MethodInfo? _backdropAttach;
    private const int MaxCinematicAttempts = 90;

    internal static void EnsureInstalled()
    {
        if (_installed) return;
        _installed = true;
        InstallBackdropDefer();
        InstallCinematicClipGuard();
        InstallCinematicSpawn();
    }

    // ───────────────────────── bug 1：气道主菜单底图 ─────────────────────────

    private static void InstallBackdropDefer()
    {
        try
        {
            var t = AccessTools.TypeByName("QiDao.UI.MainMenuBackdrop");
            if (t == null)
            {
                Log.Info("[蛊界菜单修复] 未发现主菜单底图类（该模组未装或已改名），跳过");
                return;
            }
            var m = AccessTools.Method(t, "Attach", new[] { typeof(Node) });
            if (m == null)
            {
                Log.Warn("[蛊界菜单修复] MainMenuBackdrop.Attach(Node) 签名变了，跳过（不影响其它功能）");
                return;
            }
            _backdropAttach = m;
            var prefix = new HarmonyMethod(typeof(GuMenuFix).GetMethod(
                nameof(AttachPrefix), BindingFlags.NonPublic | BindingFlags.Static));
            new Harmony(HarmonyId).Patch(m, prefix);
            Log.Info("[蛊界菜单修复] 主菜单底图改为「进树后再挂」（消除 data.tree is null）");
        }
        catch (Exception ex)
        {
            Log.Error("[蛊界菜单修复] 主菜单底图补丁挂载失败（跳过）: " + ex.Message);
        }
    }

    /// <summary>
    /// Attach 是 static、只有一个 Node 参数。用 object[] 接参避免编译期依赖别家类型。
    /// </summary>
    private static bool AttachPrefix(object[] __args)
    {
        try
        {
            var node = __args != null && __args.Length > 0 ? __args[0] as Node : null;
            if (node == null) return false;          // 参数都没了，原方法也只会早退
            if (node.IsInsideTree()) return true;    // 已经进树 → 放行，让它挂到 tree.Root
            ScheduleRetry(node, 0);
            return false;                            // 这次先跳过，等进树后自己再调
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 底图 Prefix 异常（放行原逻辑）: " + ex.Message);
            return true;
        }
    }

    private static void ScheduleRetry(Node node, int attempt)
    {
        try
        {
            if (Engine.GetMainLoop() is not SceneTree tree) return;
            var timer = tree.CreateTimer(RetrySeconds, true, false, false);
            if (timer == null) return;
            timer.Timeout += () => OnRetry(node, attempt + 1);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 底图重试排程失败: " + ex.Message);
        }
    }

    // ── ★R764/R773：主菜单就绪那一刻做一次模型自检 ─────────────────────────────
    //   原意是「等 8 秒」再做，好让装载收尾；但本机实测**三种延时手段全部不生效**：
    //     ① SceneTreeTimer.Timeout 不回调  ② 宿主上的 Timer 节点 Timeout 不回调
    //     ③ 自研 Node 覆写 _Process 不 tick（inTree=True 也不 tick，主菜单这条子树在菜单态不跑帧）
    //   而且主菜单就绪时 ModelDb 其实已经齐了 —— R771 实测「即时快照」是 1040/1040。
    //   所以 R773 起**直接同步打**，不再依赖任何计时器；进幕后那次入口仍在（一次性标记去重）。
    private static bool _auditScheduled;

    private static void ScheduleModelAudit(Node? host = null)
    {
        if (_auditScheduled) return;
        _auditScheduled = true;
        try
        {
            string where = (host != null && GodotObject.IsInstanceValid(host)) ? host.Name : "无宿主";
            GuStallTrace.Mark("主菜单底图已挂上", where);
            Log.Info("[模型自检] 主菜单就绪，立即快照（宿主=" + where + "）");
            using (GuStallTrace.Scope("模型自检"))
            {
            GuModelDbAudit.RunOnce("主菜单就绪即时快照");
            using (GuStallTrace.Scope("图标自检"))
            GuWheelMod.GuIconAudit.RunOnce();   // ★R790：主动把四个图标属性各摸一遍，把「磁盘兜底/两处都没有」数出来（R834 补命名空间限定：GuIconAudit 在 GuWheelMod 命名空间，本文件在 GuZhenRenWujiGuzhenrenChar）
            }

            // ★R836：loc 注入一定要在主菜单就绪时再补一遍。原因（本轮实测）：
            //   LocManager.Initialize() 在本体启动后半段才 `Instance = new LocManager()`，
            //   而 ModEntry 里的注入发生在更早的 mod 初始化阶段 —— 那时 Instance 还是 null，
            //   早注入要么没执行、要么注入了随后被替换掉的旧实例。
            //   两条注入都做成「探针读回为准」的幂等函数，晚点再调一次就能补上。
            try { GuZhenRenWujiGuzhenrenChar.GuSeerPowerLoc.EnsureInjected(); } catch (Exception le1) { Log.Warn("[loc] 道痕改造改名补注入失败: " + le1.Message); }
            try { GuZhenRenWujiGuzhenrenChar.GuSeerStateLoc.EnsureInjected(); } catch (Exception le2) { Log.Warn("[loc] 自建状态补注入失败: " + le2.Message); }

            // ★R836-6：卡注册自检 + 主动补注册。
            // 起因（E-746）：食道/星道 20 张卡因为「没写进取卡手工 if 链 + 没注册进 ModelDb」两条叠加，
            // 局内取卡直接抛「未登记的卡类型」。取卡处已经加了反射兜底，这里再在**主菜单**把所有
            // 我方卡类型扫一遍：缺的当场 ModelDb.Inject(Type) 补上，并把数量/名单打进日志，
            // 以后新增卡漏登记能一眼看到，不用等玩家抽到才暴露。
            try { GuCardRegistrationAudit.RunOnce(); } catch (Exception le3) { Log.Warn("[卡注册自检] 失败: " + le3.Message); }

            // ★R836-7：图标/卡面自检再「复核」两轮（25s、70s）。
            // 起因（2026-12-24 22:50 实测）：主菜单第一次快照时 ModelDb.AllCards 只枚举到 24 张我方卡，
            //   而卡注册自检同一刻能数到 109 个我方卡类型 —— 说明 AllCards 是随卡池/图鉴逐步铺开的，
            //   一次快照会低估卡面口径（上一轮绿的 133 就是晚照到的）。这里补两轮延迟快照，
            //   日志里以「[图标自检] 复核」开头，判绿一律看最后一轮。
            //   延迟回调走 Callable.From(...).CallDeferred()，编组回主线程（CreateTimer/Node Timer 在本体菜单态不 tick，见上文）。
            foreach (int delayMs in new[] { 25000, 70000 })
            {
                try
                {
                    _ = System.Threading.Tasks.Task.Delay(delayMs).ContinueWith(_ =>
                    {
                        try
                        {
                            Godot.Callable.From(() =>
                            {
                                try
                                {
                                    Log.Info("[图标自检] 复核（延迟 " + (delayMs / 1000) + "s 快照）");
                                    GuWheelMod.GuIconAudit.RunOnce();
                                }
                                catch (Exception re) { Log.Warn("[图标自检] 复核失败: " + re.Message); }
                            }).CallDeferred();
                        }
                        catch { }
                    });
                }
                catch (Exception te) { Log.Warn("[图标自检] 复核排程失败: " + te.Message); }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[模型自检] 主菜单快照失败: " + ex.Message);
        }
    }

    private static void OnRetry(Node node, int attempt)    {
        try
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            if (!node.IsInsideTree())
            {
                if (attempt < MaxRetry) ScheduleRetry(node, attempt);
                else Log.Warn($"[蛊界菜单修复] 主菜单节点 {(int)(MaxRetry * RetrySeconds)} 秒后仍未进树，放弃挂底图");
                return;
            }
            var layer = _backdropAttach?.Invoke(null, new object[] { node });
            if (layer is CanvasLayer cl)
            {
                Log.Info($"[蛊界菜单修复] 主菜单底图已挂上（第 {attempt} 次重试，宿主={node.Name}，层={cl.Layer}）");
                ScheduleModelAudit(node);   // ★R764/R770：主菜单就绪 = 装载基本完成，借这个点做一次模型自检
            }
            else
            {
                // 返回 null = 该模组自己判断「配置里没开底图/素材不存在」，属于正常早退
                Log.Info($"[蛊界菜单修复] 主菜单底图未生成（第 {attempt} 次重试，宿主={node.Name}）：对方配置未启用或素材缺失");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 底图重试调用失败: " + ex.Message);
        }
    }

    // ───────────────────────── bug 2：蛊真人主菜单过场缺片 ─────────────────────────

    private static void InstallCinematicClipGuard()
    {
        // ⚠ 时序坑（本轮首次实机就撞上，日志实证）：
        //   ModEntry.Init 跑的时候 `mods\GuZhenRen\GuZhenRen.dll` **还没被加载**
        //   （godot.log 里 `Loading assembly DLL …GuZhenRen.dll` 在我们这几行之后），
        //   所以此刻 `AccessTools.TypeByName("GuZhenRen.UI.MainMenuCinematic")` 必然返回 null。
        //   气道能被找到纯属它先加载 —— 不能靠运气，改成「每秒重试一次，最多 90 秒」。
        if (TryInstallCinematic()) return;
        ScheduleCinematicRetry();
    }

    private static bool TryInstallCinematic()
    {
        if (_cinematicPatched) return true;
        try
        {
            var t = AccessTools.TypeByName("GuZhenRen.UI.MainMenuCinematic");
            if (t == null) return false;
            var m = AccessTools.Method(t, "LoadConfig");
            if (m == null)
            {
                Log.Warn("[蛊界菜单修复] MainMenuCinematic.LoadConfig 签名变了，跳过（不影响其它功能）");
                _cinematicPatched = true;
                return true;
            }
            var postfix = new HarmonyMethod(typeof(GuMenuFix).GetMethod(
                nameof(LoadConfigPostfix), BindingFlags.NonPublic | BindingFlags.Static));
            new Harmony(HarmonyId).Patch(m, postfix: postfix);
            _cinematicPatched = true;
            Log.Info($"[蛊界菜单修复] 主菜单过场已挂「缺片剔除」（第 {_cinematicAttempts + 1} 次尝试；避免进菜单先黑屏 + 刷 4 条警告）");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("[蛊界菜单修复] 主菜单过场补丁挂载失败（跳过）: " + ex.Message);
            _cinematicPatched = true;
            return true;
        }
    }

    private static void ScheduleCinematicRetry()
    {
        try
        {
            if (Engine.GetMainLoop() is not SceneTree tree) return;
            var timer = tree.CreateTimer(1.0, true, false, false);
            if (timer == null) return;
            timer.Timeout += () =>
            {
                _cinematicAttempts++;
                if (TryInstallCinematic()) return;
                if (_cinematicAttempts < MaxCinematicAttempts) ScheduleCinematicRetry();
                else Log.Info($"[蛊界菜单修复] 主菜单过场类 {MaxCinematicAttempts} 秒内始终未加载，放弃（该模组可能未启用）");
            };
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 过场补丁重试排程失败: " + ex.Message);
        }
    }

    private static void LoadConfigPostfix(object __instance)
    {
        try
        {
            if (__instance == null) return;
            var f = AccessTools.Field(__instance.GetType(), "_clips");
            if (f?.GetValue(__instance) is not List<string> clips || clips.Count == 0) return;

            int removed = 0;
            var missing = new List<string>();
            for (int i = clips.Count - 1; i >= 0; i--)
            {
                string path = clips[i];
                bool ok = !string.IsNullOrEmpty(path) && ResourceLoader.Exists(path);
                if (ok) continue;
                missing.Add(System.IO.Path.GetFileName(path));
                clips.RemoveAt(i);
                removed++;
            }
            if (removed > 0)
            {
                // 一段一行会刷 4 条 WARN；合成一行更好扫日志（内容不变，仍是「真缺」）。
                // 降级成 Info：这是稳定状态（上游 GuZhenRen 一直没 ship 这 4 段 ogv），
                // 打 WARN 会让每次排障都被这条红字牵走注意力；真补了 ogv 时 `removed` 会变 0 自然消失。
                Log.Info($"[蛊界菜单修复] 过场片段不存在，已剔除 {removed} 段：{string.Join("、", missing)}");
            }
            if (removed <= 0) return;

            if (clips.Count == 0)
            {
                // 4 段全缺。默认**不**用别的片段顶替：包里能顶上的只有 B 站剪辑来的选人片，
                // 实机截图确认会带「阿泽amy bilibili」水印与字幕，每次启动放那个观感很差。
                // 想开的话，在 mods\GuWheelMod\ 下放一个空文件 `menu_fix_cinematic_substitute.on`
                // 即可（不用改代码、不用改别家的 pck）；一个能用的片段都探测不到时仍会自动跳过。
                if (SubstituteEnabled())
                {
                    var fallback = SubstituteClips();
                    if (fallback.Count > 0)
                    {
                        clips.AddRange(fallback);
                        Log.Info($"[蛊界菜单修复] 过场配置 {removed} 段全缺 → 开关已开，用包内现成片段 {clips.Count} 段顶上");
                        return;
                    }
                    Log.Warn("[蛊界菜单修复] 开关已开但没有可用的替代片段（选人片不在包里），本次跳过");
                }
                Log.Info($"[蛊界菜单修复] 过场配置 {removed} 段全部缺失 → 本次整段跳过（不建黑底、不刷 4 条警告；想开顶替见说明）");
            }
            else
            {
                Log.Info($"[蛊界菜单修复] 过场剔除缺片 {removed} 段，保留 {clips.Count} 段继续播放");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 过场缺片剔除失败（放行原逻辑）: " + ex.Message);
        }
    }

    /// <summary>
    /// 开关文件：`mods\GuWheelMod\menu_fix_cinematic_substitute.on` 存在才允许用替代片段。
    /// 用 System.IO 直接读磁盘（res:// 指向 pck，读不到这种外置开关）。
    /// </summary>
    private static bool SubstituteEnabled()
    {
        try
        {
            string exe = OS.GetExecutablePath();
            string dir = System.IO.Path.GetDirectoryName(exe) ?? "";
            string flag = System.IO.Path.Combine(dir, "mods", "GuWheelMod", "menu_fix_cinematic_substitute.on");
            return System.IO.File.Exists(flag);
        }
        catch { return false; }
    }

    /// <summary>
    /// 包里现成可用的替代片段（实测存在于 `ExampleMod\GuZhenRen.pck` 的 11 段尊者选人片）。
    /// ⚠ 实机确认这些片段带 B 站水印与字幕，所以默认不用，只在开关文件存在时启用。
    /// </summary>
    private static List<string> SubstituteClips()
    {
        var list = new List<string>();
        try
        {
            string[] prefer =
            {
                "res://GuZhenRen/video/character_select/yuanshi.ogv",   // 元始
                "res://GuZhenRen/video/character_select/youhun.ogv",    // 幽魂
                "res://GuZhenRen/video/character_select/wuji.ogv",      // 无极
                "res://GuZhenRen/video/character_select/xingxiu.ogv",   // 星宿
            };
            foreach (var p in prefer)
            {
                if (ResourceLoader.Exists(p)) list.Add(p);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 替代片段探测失败: " + ex.Message);
        }
        return list;
    }

    // ───────────────── 过场的「出场」兜底：该模组自己的挂载补丁没注册 ─────────────────

    private static void InstallCinematicSpawn()
    {
        // 实证：`GuZhenRen.Patches.MainMenuCinematicPatch` 这份 dll 里虽然定义了，
        // 但它的 RitsuLib 补丁清单里**根本没注册**（godot.log 里 23 个 `[Patcher - xxx]`
        // 没有 `main_menu_cinematic`），所以 MainMenuCinematic 从来没被 new 出来过
        // —— 这解释了「过了主菜单 8500 行日志里 0 命中」。
        // 这里由我们代它挂：NMainMenu._Ready 之后补一个同名子节点（它自己会读设置，
        // 关了就自行 QueueFree；片段剔空也会在建黑底之前退出）。
        try
        {
            var t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu");
            if (t == null)
            {
                Log.Warn("[蛊界菜单修复] 未找到主菜单节点类型，过场出场兜底跳过");
                return;
            }
            var m = AccessTools.Method(t, "_Ready");
            if (m == null)
            {
                Log.Warn("[蛊界菜单修复] NMainMenu._Ready 签名变了，过场出场兜底跳过");
                return;
            }
            var postfix = new HarmonyMethod(typeof(GuMenuFix).GetMethod(
                nameof(MainMenuReadyPostfix), BindingFlags.NonPublic | BindingFlags.Static));
            new Harmony(HarmonyId).Patch(m, postfix: postfix);

            // ★R770c：NMainMenu 没有实现 _Process（Harmony 直接报 "can only patch implemented methods"，
            //   还把本段后面的日志一起吞了），所以自检改由自研节点 GuMenuAuditTick 的 _Process 计时。
            Log.Info("[蛊界菜单修复] 主菜单过场「出场」兜底已挂（该模组自身未注册 main_menu_cinematic 补丁）");
        }
        catch (Exception ex)
        {
            Log.Error("[蛊界菜单修复] 过场出场兜底挂载失败（跳过）: " + ex.Message);
        }
    }

    private static bool _cinematicSpawned;

    private static void MainMenuReadyPostfix(object __instance)
    {
        // ★R769：这里才是「主菜单真的进树了」的确定锚点（底图那条路可能被本体自己挂成功、
        //   从而不走 OnRetry，R764 把自检排在这里所以一直没打出来）。两条路都排，一次性标记去重。
        if (__instance is Node readyHost && GodotObject.IsInstanceValid(readyHost)) ScheduleModelAudit(readyHost);
        try
        {
            if (_cinematicSpawned) return;
            if (__instance is not Node host || !GodotObject.IsInstanceValid(host)) return;
            var t = AccessTools.TypeByName("GuZhenRen.UI.MainMenuCinematic");
            if (t == null) return;                       // 该模组没装
            if (host.HasNode("GuZhenRenMainMenuCinematic")) { _cinematicSpawned = true; return; }

            var node = Activator.CreateInstance(t) as Node;
            if (node == null) return;
            node.Name = "GuZhenRenMainMenuCinematic";
            host.AddChild(node);
            _cinematicSpawned = true;
            Log.Info("[蛊界菜单修复] 主菜单过场节点已生成（设置里关掉即不播）");
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界菜单修复] 过场节点生成失败: " + ex.Message);
        }
    }
}

