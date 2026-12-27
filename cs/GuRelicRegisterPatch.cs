// 蛊界·遗物注册：把自研遗物登记进 ModelDb，并替换角色初始遗物为空窍。
// 独立模组不能改角色类源码（那是角色模组的生成产物），故用 Harmony 在 getter 上追加。
// 落点参照生成工程 Patches.cs 的 AllRelics / AllRelicPools 写法。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 遗物注册说明（**不需要手动注册**）。
/// ⚠ BUGFIX 2026-11-25：本体 `ModelDb.AllAbstractModelSubtypes` 会通过
/// `ReflectionHelper.GetSubtypesInMods&lt;AbstractModel&gt;()` **自动扫描模组里的模型类**，
/// 且 `ModelDb.Init` 在模组加载**之后**才跑。此前手动 `ModelDb.Inject` 会先建一个实例，
/// 随后本体 Init 再建一次 → DuplicateModelException（RELIC.GU_KONG_QIAO_RELIC）→ 开局中断。
/// 故这里只保留一个「确认已被本体收录」的自检，不做任何注入。
/// </summary>
public static class GuRelicAllRelicsPatch
{
    internal static void VerifyRegistered()
    {
        try
        {
            bool ok = ModelDb.Contains(typeof(GuKongQiaoRelic))
                   && ModelDb.Contains(typeof(GuTianYiZuoJuRelic))
                   && ModelDb.Contains(typeof(GuXianJiYangShouRelic));
            GD.Print("[蛊界遗物] 本体收录检查: " + (ok ? "已收录" : "尚未收录（Init 未跑，属正常）"));
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 收录自检失败: " + e.Message); }
    }
}

/// <summary>
/// 把三个自研遗物加入**角色遗物池**。
/// ⚠ BUGFIX 2026-11-25：`RelicModel.Pool` 实现是
/// `ModelDb.AllRelicPools.First(p => p.AllRelicIds.Contains(Id))` —— 用的是 **First()**，
/// 遗物不属于任何池就抛 `Sequence contains no matching element`，
/// 直接打断角色选择界面渲染（用户反馈「选角色界面卡住什么都没有」）。
/// 故必须让遗物进池。这里 patch 具体角色池类的 GenerateAllRelics（protected，反射取）。
/// </summary>
public static class GuRelicPoolPatch
{
    /// <summary>
    /// 2026-11-27 去重：角色工程若自带「空窍链」遗物（GuKongQiao1，编译进角色 assembly），
    /// 旧空窍/仙窍就不再注入，否则开局会出现两套窍互相抢账本。反射探测，缓存一次。
    /// </summary>
    internal static bool ChainInstalled
    {
        get
        {
            if (_chain.HasValue) return _chain.Value;
            bool found = false;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType("GuKongQiaoChain.GuKongQiao1");
                    if (t is not null && typeof(RelicModel).IsAssignableFrom(t)) { found = true; break; }
                }
                catch { }
            }
            _chain = found;
            GD.Print("[蛊界遗物] 空窍链检测: " + (found ? "已安装（旧空窍让位）" : "未安装（用旧空窍）"));
            return found;
        }
    }
    private static bool? _chain;

    /// <summary>
    /// 蛊界遗物**奖励池归属**（哪些角色的掉落池里可以出现蛊界遗物）。
    /// 2026-11-29：与转盘/初始遗物的"全员"模式**刻意分开**——开局发放在 GuRelicStartingPatch
    /// 里已对所有角色放行，这里若也放开，等于把蛊界遗物塞进其它模组（赛尔号/影之诗等）
    /// 上百个遗物池，属污染。
    /// ★ 同日第10轮：不再写死，改读模组设置开关 <see cref="GuModSettings.RelicPoolScope"/>
    ///   （默认 own_mod_characters＝只认蛊界自己角色＝与写死时行为一致）。
    ///   档位见 GuModSettings；改配置需重启游戏（池子归属在加载期就装好，无法中途改）。
    /// </summary>
    internal static void PatchConcrete(HarmonyLib.Harmony harmony)
    {
        try
        {
            string scope = GuModSettings.RelicPoolScope;
            if (string.Equals(scope, GuModSettings.ScopeNone, StringComparison.OrdinalIgnoreCase))
            {
                GD.Print("[蛊界遗物] 掉落池归属已在模组设置里关闭，蛊界遗物不进任何奖励池");
                return;
            }
            var postfix = new HarmonyLib.HarmonyMethod(typeof(GuRelicPoolPatch), nameof(Postfix));
            int patched = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
                catch { continue; }
                foreach (var t in types)
                {
                    if (t is null || t.IsAbstract) continue;
                    if (!typeof(RelicPoolModel).IsAssignableFrom(t)) continue;
                    // 归属范围由设置开关决定（默认＝只认蛊界自己角色的池，如 WujimozunRelicPool）。
                    if (!GuModSettings.MatchScope(scope, t, GuModSettings.IsOwnGujie(t))) continue;
                    var m = t.GetMethod("GenerateAllRelics",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (m is null || m.IsAbstract) continue;
                    harmony.Patch(m, postfix: postfix);
                    patched++;
                    GD.Print("[蛊界遗物] 已加入遗物池: " + t.FullName);
                }
            }
            GD.Print("[蛊界遗物] 掉落池归属=" + scope + "，共 " + patched + " 个池");
            if (patched == 0) GD.PrintErr("[蛊界遗物] 未找到角色遗物池，遗物可能无归属池");
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 遗物池补丁失败: " + e.Message); }
    }

    private static void Postfix(RelicPoolModel __instance, ref IEnumerable<RelicModel> __result)
    {
        try
        {
            var list = __result.ToList();
            void Add(Func<RelicModel> get)
            {
                try
                {
                    var r = get();
                    if (!list.Any(x => x.Id == r.Id)) list.Add(r);
                }
                catch { }
            }
            Add(() => ModelDb.Relic<GuTianYiZuoJuRelic>());
            Add(() => ModelDb.Relic<GuXianJiYangShouRelic>());
            if (!ChainInstalled)
            {
                Add(() => ModelDb.Relic<GuKongQiaoRelic>());
                Add(() => ModelDb.Relic<GuXianQiaoRelic>());
            }
            Add(() => ModelDb.Relic<GuXianFanYouBieRelic>());
            Add(() => ModelDb.Relic<GuXianQiaoChanChuRelic>());
            Add(() => ModelDb.Relic<GuManualRelic>());
            Add(() => ModelDb.Relic<GuDaoHenRelic>());
            Add(() => ModelDb.Relic<GuBeiDaoHenRelic>());
            Add(() => ModelDb.Relic<GuQiMenRelic>());   // 2026-11-28 奇门盘
            Add(() => ModelDb.Relic<GuBenchRelic>());   // 2026-11-28 养蛊囊（备置系统总开关）
            // ★2026-12-21 R627 阵道玉简（开周天星斗大阵全屏星图）。
            //   ⚠ 顺手把文案并进 relics 表：本件遗物的 title/description/flavor 不走 pck，
            //   靠 LocTable.MergeWith 在运行期注入（见 GuArrayAtlasRelic.EnsureLoc），
            //   原型一建出来就注入，保证第一次悬停不会抛缺键异常。
            Add(() =>
            {
                var relic = ModelDb.Relic<GuArrayAtlasRelic>();
                try { relic.EnsureLoc(); } catch { }
                return relic;
            });
            // ★2026-11-29 第43轮：天意侵蚀遗物（每打出 1 张牌 +9 天意侵蚀）。
            //   必须进池，否则鼠标移上去就会抛 `RelicModel.Pool` 的 First() 异常（第22轮同类坑）。
            Add(() => ModelDb.Relic<GuTianYiShiRelic>());
            // ★2026-12-19 R540：人定胜天（智道初始遗物，五钩子累加天意/人意）。同样必须进池，否则悬停抛 Pool 异常。
            Add(() => ModelDb.Relic<GuRenDingShengTianRelic>());
            // ★R936：人意（「三元问道」人意岔发放）。进池理由同上——不进池悬停即抛。
            Add(() => ModelDb.Relic<GuRenYiShiRelic>());
            // ★R936：天意（「三元问道」天意岔发放，每张牌 +9 天意 = GuTianYiPower）。同样必须进池。
            Add(() => ModelDb.Relic<GuTianYiRelic>());
            // ★2026-12-01：天道·仙道杀招改造遗物。同样必须进池，
            //   否则鼠标移上去会抛 `RelicModel.Pool` 的 First() 异常（第22轮同类坑）。
            Add(() => ModelDb.Relic<GuTianDaoRelic>());
            // ★2026-12-26 R1031：百世书·天命（全员初始遗物）。**必须进池**，否则悬停即抛
            //   RelicModel.Pool 的 First() 异常（第 22/37 轮同坑）。
            //   与阵道玉简同一写法：建原型时就注入 relics 表文案，保证第一次悬停不抛缺键。
            Add(() =>
            {
                var relic = ModelDb.Relic<GuBookOfAgesRelic>();
                try { relic.EnsureLoc(); } catch { }
                return relic;
            });
            // ★2026-12-26 R1037：蛊界纪事·冒险日志（全员初始遗物，左右键开纯日志面板）。
            //   **必须进池**，否则悬停即抛 RelicModel.Pool 的 First() 异常（第 22/37 轮同坑）。
            //   同百世书写法：建原型时就注入 relics 表文案，保证第一次悬停不抛缺键。
            Add(() =>
            {
                var relic = ModelDb.Relic<GuAdventureLogRelic>();
                try { relic.EnsureLoc(); } catch { }
                return relic;
            });
            // ★2026-12-26 R1059：天机·本命系统（全员初始遗物，左右键开系统面板，与 F6 同一条路）。
            //   用户口径：「这个系统做成通用初始遗物吧」「F6也可以唤出」。
            //   **必须进池**，否则悬停即抛 RelicModel.Pool 的 First() 异常（第 22/37 轮同坑）。
            //   与纪事那件的差别：本件文案**每局覆盖**（名字每局换），故建原型时就刷一次。
            Add(() =>
            {
                var relic = ModelDb.Relic<GuTianJiRelic>();
                try { GuTianJiRelic.RefreshLoc(); } catch { }
                return relic;
            });
            // ★2026-11-29 第22轮：补齐遗漏。元石/仙元石这两件一直作为**初始遗物**发放
            //   （见 GuRelicStartingPatch.Postfix、GuCurrencyRelics 的 Obtain），却**从来没进过任何池**，
            //   于是任何取到它们的遗物都让 `RelicModel.Pool` 的 First() 抛
            //   「Sequence contains no matching element」，只能靠下面的 Finalizer 兜底掩盖。
            //   本体的 EnergyIconHelper.GetPrefix(relic) 等解析要读 Pool.EnergyColorName，
            //   选角界面渲染初始遗物描述时必然走到 ⇒ 每次都触发兜底。补进池后不再需要兜底。
            Add(() => ModelDb.Relic<GuYuanShiRelic>());
            Add(() => ModelDb.Relic<GuXianYuanShiRelic>());
            // ★2026-11-29 第37轮：成尊劫遗物必须进池。
            //   它是八转后**由代码直接发放**的（GuProgress.EnsureChengZunRelic），
            //   不进池的话一旦玩家把鼠标移到它上面就会抛 Pool 取池异常 ⇒ 界面黑屏。
            Add(() => ModelDb.Relic<GuChengZunRelic>());
            // ★2026-12-02「无极搜索」九件（一到九转，佩戴对应档即免疫该档锁牌）。
            //   同样**必须进池**，否则悬停即抛 Pool 取池异常 ⇒ 黑屏（第22/37轮同坑）。
            //   ⚠ 走这个已验证的入口，不另建 Postfix：本体 GenerateAllRelics 返回
            //   IEnumerable<RelicModel>，另写形参不一致会让 Harmony 静默挂载失败。
            Add(() => ModelDb.Relic<GuWujiSearch1Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch2Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch3Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch4Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch5Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch6Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch7Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch8Relic>());
            Add(() => ModelDb.Relic<GuWujiSearch9Relic>());
            // ★2026-12-13 第62轮：元素属性两件。
            //   GuElementSealRelic 同时是**初始遗物**（见 GuRelicStartingPatch 的两个清单），
            //   任何初始遗物都必须进池（第22/37轮同坑：不进池 ⇒ 悬停抛 RelicModel.Pool 的 First()）。
            //   GuElementBonusRelic 由事件发，同样必须进池。
            Add(() => ModelDb.Relic<GuElementSealRelic>());
            Add(() => ModelDb.Relic<GuElementBonusRelic>());
            // ★R341 · 十六件仙蛊/杀招复刻遗物（定稿配对表 16 机制）。
            Add(() => ModelDb.Relic<GuWanWoDaShouYinRelic>());
            Add(() => ModelDb.Relic<GuJunZiRuZhuRelic>());
            Add(() => ModelDb.Relic<GuFangBeiGuRelic>());
            Add(() => ModelDb.Relic<GuYiShiTongRenRelic>());
            Add(() => ModelDb.Relic<GuLiangBianGuRelic>());
            Add(() => ModelDb.Relic<GuJinZhongTuTengRelic>());
            Add(() => ModelDb.Relic<GuXiShaRelic>());
            Add(() => ModelDb.Relic<GuFenMingTuRelic>());
            Add(() => ModelDb.Relic<GuYiJianZongHengRelic>());
            Add(() => ModelDb.Relic<GuQiShaHongGuangRelic>());
            Add(() => ModelDb.Relic<GuZhongShengJieKuRelic>());
            Add(() => ModelDb.Relic<GuFuRenXinGuRelic>());
            Add(() => ModelDb.Relic<GuQiSiHuiShenGuRelic>());
            Add(() => ModelDb.Relic<GuCaiFuGuRelic>());
            Add(() => ModelDb.Relic<GuXueMai2GuRelic>());
            Add(() => ModelDb.Relic<GuDingLiRelic>());
            // ★R363 后 · 第二批：赛尔号可复刻遗物（10 件）。
            Add(() => ModelDb.Relic<GuLieYiGuRelic>());
            Add(() => ModelDb.Relic<GuShiLiGuRelic>());
            Add(() => ModelDb.Relic<GuCuiXueGuRelic>());
            Add(() => ModelDb.Relic<GuChuZhangGuRelic>());
            Add(() => ModelDb.Relic<GuJiPiGuRelic>());
            Add(() => ModelDb.Relic<GuXunJiaGuRelic>());
            Add(() => ModelDb.Relic<GuZhiFuGuRelic>());
            Add(() => ModelDb.Relic<GuBoLiGuRelic>());
            Add(() => ModelDb.Relic<GuShiJinGuRelic>());
            Add(() => ModelDb.Relic<GuYuanMingGuRelic>());
            // ★R371 · 第三批复刻遗物（S1 新 6 + S2 可落地 5，共 11 件）。
            Add(() => ModelDb.Relic<GuGangJingGuRelic>());
            Add(() => ModelDb.Relic<GuBoBiGuRelic>());
            Add(() => ModelDb.Relic<GuBoGeGuRelic>());
            Add(() => ModelDb.Relic<GuJingYanChongGuRelic>());
            Add(() => ModelDb.Relic<GuMoShiDiLuRelic>());
            Add(() => ModelDb.Relic<GuXiaoHuoHouGuRelic>());
            Add(() => ModelDb.Relic<GuJieLiGuRelic>());
            Add(() => ModelDb.Relic<GuKaSangGuRelic>());
            Add(() => ModelDb.Relic<GuKunLunGuRelic>());
            Add(() => ModelDb.Relic<GuMaErGuRelic>());
            Add(() => ModelDb.Relic<GuSanJiaoShouGuRelic>());
            // ★R513 · 两件尊者六转稀有遗物：星宿念意情 / 盗天成双入对（六转后代码发放，必须进池）。
            Add(() => ModelDb.Relic<GuXingXiuNianYiQingRelic>());
            Add(() => ModelDb.Relic<GuDaoTianChengShuangRuDuiRelic>());
            // ★R660 · 第四批赛尔复刻 6 件（S1 待骨架首批落地，落已实证 Hook 通路）。
            //   类现居 GuSeerRelics.cs 末尾（原 GuSeerRelics3.cs 曾被并行清理当"残留3系骨架"隔离两次，
            //   R660 已并入稳定文件；本行组请勿删）。
            Add(() => ModelDb.Relic<GuDuHunGuRelic>());
            Add(() => ModelDb.Relic<GuDuoShiGuRelic>());
            Add(() => ModelDb.Relic<GuQingHuiGuRelic>());
            Add(() => ModelDb.Relic<GuWeiYanGuRelic>());
            Add(() => ModelDb.Relic<GuJuQiGuRelic>());
            Add(() => ModelDb.Relic<GuFuShengHuPoGuRelic>());
            // ★R629 阶段C 能力牌遗物：目录驱动，按当前池角色归属进池。
            //   总开关关闭时一件不进池；通用件(All)进所有池，专属件只进对应角色池。
            if (GuAbilityRelicCatalog.Enabled)
            {
                var poolChar = GuAbilityRelicCatalog.PoolCharFromTypeName(__instance?.GetType().Name);
                foreach (var entry in GuAbilityRelicCatalog.ByCharacter(poolChar))
                {
                    if (entry.RelicType is null) continue;
                    var captured = entry.RelicType;
                    Add(() => GuRelicStartingPatch.StarterRelicByType(captured));
                }
            }
            // ★R663：赛尔 920 全量复刻 893 件统一进池（生成文件 GuSeerAllRegister.g.cs）
            GuSeerAllPool.AddAll(list);
            __result = list;
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 遗物池追加失败: " + e.Message); }
    }
}

/// <summary>
/// 初始遗物替换：把角色开头的「七的护符」换成空窍，并附上两个效果遗物。
/// ⚠ BUGFIX 2026-11-25：`CharacterModel.StartingRelics` 是 **abstract** 属性，
/// Harmony 不能 patch 抽象方法（Patching exception → PatchAll 全量回滚 → 整个模组失效）。
/// 故这里**不加 [HarmonyPatch]**，改由入口在 PatchAll 之后反射找到具体角色类再手动 patch。
/// </summary>
public static class GuRelicStartingPatch
{
    /// <summary>
    /// 2026-11-29 双保险用：**本该发蛊界初始遗物、但 Harmony 补丁没能装上**的角色类。
    /// 正常情况为空（每个角色都装上了）⇒ GuRitsuBridge 就不走 RitsuLib 注册表，
    /// 因为框架那条 Postfix **不去重**（<c>__result = [.. __result, .. extra]</c>），
    /// 两条并行会把 11 件遗物发两遍。只有这里漏装时注册表才接管，这才叫"保险"。
    /// </summary>
    internal static readonly List<Type> FallbackTypes = new();

    /// <summary>初始遗物清单（与 Postfix 同一口径，供 RitsuLib 注册表兜底使用）。</summary>
    internal static Type[] StarterRelicTypes()
    {
        var list = new List<Type>();
        if (!GuRelicPoolPatch.ChainInstalled) list.Add(typeof(GuKongQiaoRelic));
        // ★2026-11-29 第29轮修复（用户实测「静默猎手第一层打完还是一转修为」）：
        //   链在位时我们**自己那套空窍不发**（避免两套抢账本），但链的 GuKongQiao1
        //   **从来没有任何代码发过它** —— 链只管晋升结算，不管注册初始遗物。
        //   结果：ChainInstalled=true 时玩家身上根本没有空窍遗物 ⇒
        //     · GuChainBridge.Nudge 找不到 GuAbstractKongQiao ⇒ 不晋升 ⇒ 修为永远是 1 转；
        //     · GuProgress 也没有转数来源。
        //   修法：显式把链的首个空窍 GuKongQiao1 放进初始遗物清单（用反射按类名取，
        //   因为它编译在角色程序集里，本模组无法直接引用类型）。
        var chainRoot = ChainRootType();
        if (chainRoot is not null) list.Add(chainRoot);
        list.Add(typeof(GuTianYiZuoJuRelic));
        list.Add(typeof(GuXianJiYangShouRelic));
        list.Add(typeof(GuXianQiaoChanChuRelic));
        list.Add(typeof(GuManualRelic));
        list.Add(typeof(GuDaoHenRelic));
        list.Add(typeof(GuBeiDaoHenRelic));
        list.Add(typeof(GuYuanShiRelic));
        list.Add(typeof(GuXianYuanShiRelic));
        list.Add(typeof(GuQiMenRelic));
        list.Add(typeof(GuBenchRelic));
        // ★★R936（2026-12-25 用户明令）：「天意 / 人意 / 人定胜天」三件遗物**不再是初始遗物**，
        //   改为「三元问道」事件按玩家所选岔路发放：天意岔 → 天意侵蚀；人意岔 → 人意；
        //   本心岔 → 人定胜天。故这里整段移除（不是注释掉，避免下次又照抄回来）。
        //   ⚠ 只从初始清单里摘掉，**遗物池注册不能删**（GuRelicRegisterPatch 顶部仍 Add 三件），
        //     否则悬停会抛 RelicModel.Pool 的 First() 异常（第22/37轮坑）。
        // ★2026-12-01：天道·仙道杀招改造遗物（右键开关，战斗开场给所有敌人挂锁血 BUFF）。
        list.Add(typeof(GuTianDaoRelic));
        // ★2026-12-13 第62轮：属性转化印记（开局自带，记「我是哪个属性」并在每战开战重挂）。
        //   ⚠ 双清单陷阱：CachedStarterTypes 里也要加。
        list.Add(typeof(GuElementSealRelic));
        // ★2026-12-15 第177轮：蛊界配置遗物（全员初始，右键开 MOD 配置面板）。
        list.Add(typeof(GuConfigRelic));
        // ★2026-12-21 R627：阵道玉简（全员初始，开周天星斗大阵星图）。双清单，另一处在 CachedStarterTypes。
        // ★2026-12-21：蛊界书阁（全员初始，左右键开小说阅读面板）。双清单，另一处在 CachedStarterTypes。
        list.Add(typeof(GuNovelRelic));
        list.Add(typeof(GuArrayAtlasRelic));
        // ★2026-12-26 R1027：蛊界万象·控制台（全员初始，左右键反射打开 GuWanxiang 万象面板）。
        //   用户口径：「不是有蛊界万象控制台这个遗物，你倒是给我发放这个遗物啊」。
        //   ⚠ 双清单陷阱：另一处在 CachedStarterTypes。
        list.Add(typeof(GuWanxiangConsoleRelic));
        // ★2026-12-26 R1031：百世书·天命（全员初始，左右键开命格书册——难度/点数/掷命/126 条天赋/
        //   十八烛/功绩里程碑/书目）。用户口径：「百世书做成一个初始遗物，有百世书和天命的所有功能」
        //   +「所有角色通用初始遗物」。
        //   ⚠ 双清单陷阱：另一处在 CachedStarterTypes；池注册在 GuRelicPoolPatch.Postfix。
        list.Add(typeof(GuBookOfAgesRelic));
        // ★2026-12-26 R1037：蛊界纪事·冒险日志（全员初始，左右键开纯日志面板）。
        //   用户口径：「蛊界万象里的冒险日志……独立出来单独做成一个所有角色通用初始遗物」。
        //   ⚠ 双清单陷阱：另一处在 CachedStarterTypes；池注册在 GuRelicPoolPatch 的 Add 列表。
        list.Add(typeof(GuAdventureLogRelic));
        // ★2026-12-26 R1059：天机·本命系统（全员初始，左右键开系统面板 = F6 同一条路）。
        //   用户口径：「这个系统做成通用初始遗物吧」「F6也可以唤出」。
        //   ⚠ 双清单陷阱：另一处在 CachedStarterTypes；池注册在 GuRelicPoolPatch 的 Add 列表。
        list.Add(typeof(GuTianJiRelic));
        return list.ToArray();
    }

    /// <summary>反射定位具体角色类的 StartingRelics getter 并打补丁；失败只记日志不拖垮模组。</summary>
    ///
    /// ★★2026-11-29 第29轮：**修复漏装角色**（用户实测：幽魂魔尊没有蛊界初始遗物、没有修为、
    ///   也没有 10 张「一转杀道杀蛊」初始牌）。
    ///   根因＝**模组加载顺序**：本模组 Initialize 在第 185 行跑，而幽魂魔尊的 DLL 到第 202 行才加载，
    ///   那一刻 `AppDomain.GetAssemblies()` 里还没有它 ⇒ 扫不到它的 CharacterModel 子类 ⇒ 补丁没装上。
    ///   无极魔尊所在的 ExampleMod 恰好排在前面，所以「只有无极魔尊有遗物」。
    ///   修法：本方法改为**可重复调用**（幂等），并在入口用 `_patched` 集合去重 + 挂一个
    ///   延迟重试（见 ModEntry 的延迟补扫），确保后加载的模组角色也能被接管。
    private static readonly HashSet<System.Reflection.MethodInfo> _patched = new();

    /// <summary>★R598：已打过补丁的「声明处」键（一个基类 getter 可能服务多个角色，只装一次）。</summary>
    private static readonly HashSet<string> _patchedDecls = new();

    /// <summary>★R598：已接管的角色类型（计数口径按角色，不按补丁条数）。</summary>
    private static readonly HashSet<Type> _covered = new();

    /// <summary>已接管的角色数（供延迟补扫判断是否扫全）。</summary>
    internal static int PatchedCount => _covered.Count;

    /// <summary>
    /// 角色工程「空窍链」的首个空窍类型（GuKongQiaoChain.GuKongQiao1）。
    /// 它编译在角色程序集里，本模组不能直接引用 ⇒ 反射按全名取。取不到返回 null。
    /// </summary>
    private static Type? ChainRootType()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType("GuKongQiaoChain.GuKongQiao1");
                if (t is not null && typeof(RelicModel).IsAssignableFrom(t)) return t;
            }
        }
        catch { }
        return null;
    }

    internal static void PatchConcrete(HarmonyLib.Harmony harmony)
    {
        try
        {
            var postfix = new HarmonyLib.HarmonyMethod(typeof(GuRelicStartingPatch), nameof(Postfix));
            int patched = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
                catch { continue; }
                foreach (var t in types)
                {
                    if (t is null || t.IsAbstract) continue;
                    if (!typeof(CharacterModel).IsAssignableFrom(t)) continue;
                    if (!GuWheelChars.MatchName(t.Name)) continue;

                    // ★每个角色单独 try：以前整段一个 try，某个角色打不上就 throw 出循环，
                    //   后面的 10 个角色全被跳过（日志里 11 条同样的报错就是这么来的）。
                    try
                    {
                        var getter = t.GetProperty("StartingRelics",
                            BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)?.GetGetMethod();
                        if (getter is null || getter.IsAbstract)
                        {
                            if (FallbackTypes.Contains(t)) continue;
                            FallbackTypes.Add(t);
                            GD.PrintErr("[蛊界遗物] " + t.FullName + " 拿不到 StartingRelics getter，转交注册表兜底");
                            continue;
                        }

                        // ★★2026-12-20 R598 修 BUG：继承来的 getter 不能直接打，Harmony 会报
                        //   "You can only patch implemented methods/constructors.
                        //    Patch the declared method virtual …NuCharacterBase::get_StartingRelics() instead."
                        //   所以落到「声明它的那个类型」上（基类/闭合泛型模板），
                        //   具体哪个角色由 Postfix 里的 GuWheelChars.MatchName(__instance.GetType().Name) 过滤。
                        MethodInfo target = getter;
                        Type? decl = getter.DeclaringType;
                        if (decl is not null && decl != t)
                        {
                            if (decl.IsGenericTypeDefinition)
                            {
                                if (!FallbackTypes.Contains(t)) FallbackTypes.Add(t);
                                GD.PrintErr("[蛊界遗物] " + t.FullName + " 的 StartingRelics 来自开放泛型基类，转交注册表兜底");
                                continue;
                            }
                            var declared = decl.GetProperty("StartingRelics",
                                BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                                ?.GetGetMethod();
                            if (declared is null || declared.IsAbstract || declared.GetMethodBody() is null)
                            {
                                if (!FallbackTypes.Contains(t)) FallbackTypes.Add(t);
                                GD.PrintErr("[蛊界遗物] " + t.FullName + " 的 StartingRelics 声明在 " + decl.FullName +
                                            " 但拿不到可打补丁的 getter，转交注册表兜底");
                                continue;
                            }
                            target = declared;
                        }

                        string declKey = "sr:" + (target.DeclaringType?.FullName ?? t.FullName);
                        if (!_patchedDecls.Add(declKey))
                        {
                            // 这条声明（基类 getter）已经装过了，本角色同样受它保护。
                            _covered.Add(t);
                            continue;
                        }
                        harmony.Patch(target, postfix: postfix);
                        _patched.Add(target);
                        _covered.Add(t);
                        patched++;
                        GD.Print("[蛊界遗物] 已接管初始遗物: " + t.FullName +
                                 (target.DeclaringType != t ? "（打在声明处 " + target.DeclaringType?.Name + "）" : ""));
                    }
                    catch (Exception ex)
                    {
                        if (!FallbackTypes.Contains(t)) FallbackTypes.Add(t);
                        GD.PrintErr("[蛊界遗物] " + t.FullName + " 初始遗物补丁装不上，转交注册表兜底: " + ex.Message);
                    }
                }
            }
            if (patched == 0)
                GD.Print("[蛊界遗物] 本次扫描无新增补丁（已接管 " + _covered.Count + " 个角色）");
            else
                GD.Print("[蛊界遗物] 本次新装 " + patched + " 条补丁，累计接管 " + _covered.Count + " 个角色");
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 初始遗物补丁失败（不影响其他功能）: " + e.Message); }
    }

    /// <summary>
    /// ★2026-11-29 第24轮：按角色类型缓存组装结果。
    ///
    /// 为什么必须缓存（这是「点标准游戏卡死」的直接原因）：
    ///   `CharacterModel.StartingRelics` 是**属性 getter**，选角界面每次刷新都会读它，
    ///   实测同一份日志里被触发 **17 次**（Wujimozun×3 + Ironclad×3 + 其余各 1~2 次），
    ///   而每次都要 `new List` + 调 11 次 `ModelDb.Relic&lt;T&gt;()`（每次都走模型库解析）。
    ///   这活在 UI 主线程上，刷新一密集就卡死。缓存后同一角色只组装一次。
    ///
    /// 缓存键用**角色 Type**（不是实例）——原型对象是单例，Type 足够区分。
    /// ⚠ 缓存的是 Type 列表而非 RelicModel：`ModelDb.Relic&lt;T&gt;()` 返回的是**原型**，
    ///   若缓存实例，后续 ToMutable 会共享同一份状态，属经典错误。每次仍按 Type 现取。
    /// </summary>
    private static readonly Dictionary<Type, Type[]> _starterCache = new();

    private static Type[] CachedStarterTypes(Type charType)
    {
        if (_starterCache.TryGetValue(charType, out var hit)) return hit;
        var list = new List<Type>();
        if (!GuRelicPoolPatch.ChainInstalled) list.Add(typeof(GuKongQiaoRelic));
        // ★★2026-11-29 第31轮关键修正（用户实测「修为还是不加」）：
        //   上一轮我只把链空窍加进了 `StarterRelicTypes()`，但**真正发放走的是本方法**，
        //   两个清单是分开的！结果链空窍依然没发 ⇒ 玩家没有 GuAbstractKongQiao
        //   ⇒ `GuChainBridge.Nudge` 找不到晋升目标 ⇒ 修为数字在涨（日志确实 +1 到 6）
        //   但转数永远停在 1 转。
        //   ⚠ 以后改初始遗物清单，**两个方法都要改**（这是双清单陷阱）。
        var chainRoot = ChainRootType();
        if (chainRoot is not null) list.Add(chainRoot);
        list.Add(typeof(GuTianYiZuoJuRelic));
        list.Add(typeof(GuXianJiYangShouRelic));
        list.Add(typeof(GuXianQiaoChanChuRelic));
        list.Add(typeof(GuManualRelic));
        list.Add(typeof(GuDaoHenRelic));
        list.Add(typeof(GuBeiDaoHenRelic));
        list.Add(typeof(GuYuanShiRelic));
        list.Add(typeof(GuXianYuanShiRelic));
        list.Add(typeof(GuQiMenRelic));
        list.Add(typeof(GuBenchRelic));
        // ★★R936：天意侵蚀 / 人定胜天 已从初始遗物清单移除（改由「三元问道」事件发放），
        //   见上方 StarterRelicTypes 同段注释。此处同样删掉两条，保持双清单口径一致。
        // ★2026-12-01：天道·仙道杀招改造遗物（右键开关）。★双清单陷阱：两处都要加。
        list.Add(typeof(GuTianDaoRelic));
        // ★2026-12-13 第62轮：属性转化印记（与上面 StarterRelicTypes 保持同一口径）。
        list.Add(typeof(GuElementSealRelic));
        // ★2026-12-15 第177轮：蛊界配置台（全员初始，右键/左键开 MOD 配置面板）。
        //   ⚠ 双清单陷阱：本方法才是**真正发放**的那条路，上面 StarterRelicTypes 只是兜底口径。
        list.Add(typeof(GuConfigRelic));
        // ★2026-12-21 R627：阵道玉简（真正发放口径，与 StarterRelicTypes 同口径）。
        list.Add(typeof(GuArrayAtlasRelic));
        // ★2026-12-21：蛊界书阁（真正发放口径，与上面 StarterRelicTypes 同口径）。双清单陷阱。
        list.Add(typeof(GuNovelRelic));
        // ★2026-12-26 R1027：蛊界万象·控制台（真正发放口径，与上面的兜底口径同清单）。双清单陷阱。
        list.Add(typeof(GuWanxiangConsoleRelic));
        // ★2026-12-26 R1031：百世书·天命（真正发放口径，与 StarterRelicTypes 同一清单）。双清单陷阱。
        //   本方法才是**真正发放**的那条路，上面 StarterRelicTypes 只是兜底口径。
        list.Add(typeof(GuBookOfAgesRelic));
        // ★2026-12-26 R1037：蛊界纪事·冒险日志（真正发放口径，与 StarterRelicTypes 同一清单）。
        //   本方法才是**真正发放**的那条路，上面 StarterRelicTypes 只是兜底口径。双清单陷阱。
        list.Add(typeof(GuAdventureLogRelic));
        // ★2026-12-26 R1059：天机·本命系统（真正发放口径，与 StarterRelicTypes 同一清单）。
        //   本方法才是**真正发放**的那条路，上面 StarterRelicTypes 只是兜底口径。双清单陷阱。
        list.Add(typeof(GuTianJiRelic));
        // ★★R936（2026-12-25 用户口径，最终版）：「人定胜天」按**两个独立开关**决定发不发，
        //   ① 发给所有角色（默认开） ② 发给尊者角色（默认开），任一命中即发，两个都关＝谁都不发。
        //   判据统一在 GuModSettings.RenDingGrantedTo(角色类名)。
        //   注意：它**不再**出现在 StarterRelicTypes()（全员兜底口径），只在本方法按角色判。
        if (GuModSettings.RenDingGrantedTo(charType.Name))
            list.Add(typeof(GuRenDingShengTianRelic));
        var arr = list.ToArray();
        _starterCache[charType] = arr;
        return arr;
    }

    /// <summary>★每角色只打一次日志，避免刷屏（同时也证明缓存生效）。</summary>
    private static readonly HashSet<Type> _logged = new();

    /// <summary>
    /// 按运行时 Type 取遗物**原型**。本体只有 `ModelDb.Relic&lt;T&gt;()` 泛型入口，
    /// 没有公开的 `Get(Type)` ⇒ 用反射调用泛型方法（与 GuBodyGrant 里同一套做法）。
    /// 返回的是原型（canonical），调用方负责 ToMutable 后才可给玩家。
    /// </summary>
    /// <summary>缓存 ModelDb.Relic&lt;T&gt; 的 MethodInfo，避免每次 GetMethods 全量扫描。</summary>
    private static MethodInfo? _relicMethod;
    private static readonly Dictionary<Type, MethodInfo> _relicGenericCache = new();

    internal static RelicModel StarterRelicByType(Type t)
    {
        if (_relicMethod is null)
        {
            _relicMethod = typeof(ModelDb)
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .FirstOrDefault(x => x.Name == "Relic" && x.IsGenericMethodDefinition
                                     && x.GetParameters().Length == 0);
            if (_relicMethod is null) throw new InvalidOperationException("找不到 ModelDb.Relic<T>()");
        }
        if (!_relicGenericCache.TryGetValue(t, out var gm))
        {
            gm = _relicMethod.MakeGenericMethod(t);
            _relicGenericCache[t] = gm;
        }
        return (RelicModel)gm.Invoke(null, null)!;
    }

    private static void Postfix(CharacterModel __instance, ref IReadOnlyList<RelicModel> __result)
    {
        try
        {
            if (__instance is null) return;
            if (!GuWheelChars.MatchName(__instance.GetType().Name)) return;

            var list = new List<RelicModel>(__result);
            void AddNew(Func<RelicModel> get)
            {
                try
                {
                    var r = get();
                    if (!list.Any(x => x.Id == r.Id)) list.Add(r);
                }
                catch (Exception ex) { GD.PrintErr("[蛊界遗物] 取遗物失败（已跳过）: " + ex.Message); }
            }
            foreach (var t in CachedStarterTypes(__instance.GetType()))
            {
                Type captured = t;
                var __swOne = System.Diagnostics.Stopwatch.StartNew();   // ★诊断：单件计时
                AddNew(() => StarterRelicByType(captured));
                __swOne.Stop();
                if (__swOne.ElapsedMilliseconds >= 50)
                    GD.PrintErr("[诊断-遗物] 单件慢 " + __swOne.ElapsedMilliseconds + "ms: " + captured.Name);
            }
            __result = list;

            if (_logged.Add(__instance.GetType()))
            {
                GD.Print("[蛊界遗物] 已为该角色补齐初始遗物: " + __instance.GetType().Name
                         + " 共 " + list.Count + " 件（此后命中缓存，不再重复组装）");
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 初始遗物替换失败: " + e.Message); }
    }

    private static void TryAdd(List<RelicModel> list, Func<RelicModel> get)
    {
        try { list.Add(get()); }
        catch (Exception ex) { GD.PrintErr("[蛊界遗物] 取遗物失败（已跳过）: " + ex.Message); }
    }
}

/// <summary>
/// 遗物池查询**诊断**（2026-11-29 按用户要求：**去掉兜底**，改为只报错并带调用栈）。
///
/// ⚠ 本体：`RelicModel.Pool => ModelDb.AllRelicPools.First(p => p.AllRelicIds.Contains(Id))`
///   用的是 **First**，遗物不属于任何池就抛 `Sequence contains no matching element`。
///
/// ★为什么要拆掉兜底：旧版把异常吞掉、`__result` 改成 `AllRelicPools.FirstOrDefault()`，
///   于是"任何遗物都拿到一个池子"这件事变成了噪音，真问题被永久掩盖；
///   而 `AllRelicPools.FirstOrDefault()` 本身要枚举 `AllCharacters`，在遗物池尚未建完时
///   每次取值都重算一遍全量角色，在渲染/选角回调里就是卡死。**取消兜底即可同时排掉这两点。**
///
/// 现在的行为：**不改** `__result`、**不清** `__exception`，异常照常向上抛给调用方，
///   仅在日志里打一条带调用栈的记录，方便一眼看出是谁在查池。
///   用 **Finalizer** 是因为原方法抛异常时 Postfix 根本不执行。
/// </summary>
// ★★R121 2026-12-13：**这里就是「选标准模式就闪退」的真正死因**（WER 全量转储实证）。
//   转储主线程栈（自下而上）：
//     NSubmenuButton 点击「单人模式」→ NSingleplayerSubmenu.OpenCharacterSelect
//     → NSubmenuStack.Push_Patch3 → NCharacterSelectScreen.OnSubmenuOpened_Patch2
//     → NCharacterSelectButton.Select_Patch1 → NCharacterSelectScreen.SelectCharacter_Patch4
//     → RelicModel.get_DynamicDescription_Patch2（画卡面描述）
//     → EnergyIconHelper.GetPool → RelicModel.get_Pool_Patch3（本类）
//     → [FaultingExceptionFrame] → RhThrowHwEx(0xc0000005 @ coreclr+0x112ef0)
//     → EH.DispatchEx → RhpCallCatchFunclet
//   ⇒ 两层问题叠加：
//     ① 本体 `RelicModel.Pool => AllRelicPools.First(p => p.AllRelicIds.Contains(Id))` 用 First；
//        我方蛊界遗物不在任何池的 AllRelicIds（RelicPoolModel._allRelicIds 是**缓存**，
//        一旦在 GenerateAllRelics 的 Postfix 之前被算过就永远不含我们的遗物）→ 抛
//        Sequence contains no matching element。
//     ② 本诊断类当时**取消兜底**、只记日志，且在 Finalizer 里用 `new StackTrace(1,false)` 走栈。
//        NativeAOT 的异常分发态中走栈 = 直接 AV，异常绕过托管 catch ⇒ 进程 failfast
//        （.NET Runtime 1023 / exit 0x80131506），日志里连一行 PrintErr 都没有。
//   ⇒ 现改为：**恢复兜底**（但把兜底池记忆化，只算一次，不再每次枚举全量角色），
//      **彻底去掉 StackTrace 走栈**，同一 Id 只报一次。
// ★★R121 第三次改法（前两次都把进程打死，转储逐次定位）：
//   dump1（原版，Finalizer 里 new StackTrace）→ AV @ Fix 首行
//   dump2（我加了兜底，Finalizer 里枚举 AllRelicPools）→ 同样 AV @ Fix 首行（`if (__exception is null) return;`）
//   ⇒ 结论：**不是我在 finalizer 里写了什么的问题，而是 NativeAOT 的 EH 分发态里根本
//      不能安全进入这个 Harmony finalizer**。只要本体那个 `First()` 抛出来，必死。
//   ⇒ 唯一稳的路：**让它别抛**。改成 Prefix 直接给答案，绕开本体整条 LINQ，
//      异常/分发态/finalizer 全都不再出现。
[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.Pool), MethodType.Getter)]
public static class GuRelicPoolDiagnosticPatch
{
    /// <summary>Id → 池 的一次性映射（本体每次取值都要扫全部池＋扫全部 mod 程序集，这里只扫一次）。</summary>
    private static Dictionary<ModelId, RelicPoolModel>? _map;
    /// <summary>兜底池：确实哪个池都不含的遗物用它顶替（能量图标颜色不准确，但不崩）。</summary>
    private static RelicPoolModel? _fallback;
    /// <summary>防重入：建表过程中若又有人查 Pool，直接放行给本体，避免无限递归。</summary>
    private static bool _building;
    /// <summary>同一个 Id 只报一次，避免刷屏。</summary>
    private static readonly HashSet<string> _reported = new();

    [HarmonyPrefix]
    private static bool Prefix(RelicModel __instance, ref RelicPoolModel __result)
    {
        try
        {
            if (__instance is null) return true;
            if (_building) return true;

            var map = EnsureMap();
            if (map is null || map.Count == 0) return true;

            if (map.TryGetValue(__instance.Id, out var pool))
            {
                __result = pool;      // 命中：等价于本体 First() 的结果，且不再枚举
                return false;
            }

            if (_fallback is not null)
            {
                string id = "?";
                try { id = __instance.Id.Entry ?? "?"; } catch { }
                if (_reported.Add(id))
                    GD.PrintErr("[蛊界遗物] 遗物不在任何掉落池 → 走兜底池（不崩）: " + id
                                + " | 兜底池=" + _fallback.GetType().Name);
                __result = _fallback;
                return false;         // **不执行本体**，那个 First() 就是闪退源头
            }
            return true;
        }
        catch
        {
            return true;              // 任何意外都退回本体，绝不比本体更糟
        }
    }

    private static Dictionary<ModelId, RelicPoolModel>? EnsureMap()
    {
        if (_map is not null) return _map;
        _building = true;
        try
        {
            var d = new Dictionary<ModelId, RelicPoolModel>();
            foreach (var p in ModelDb.AllRelicPools)
            {
                if (p is null) continue;
                _fallback ??= p;
                IEnumerable<RelicModel> relics;
                try { relics = p.AllRelics; } catch { continue; }
                foreach (var r in relics)
                {
                    if (r is null) continue;
                    if (!d.ContainsKey(r.Id)) d[r.Id] = p;
                }
            }
            if (d.Count > 0) _map = d;
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[蛊界遗物] 遗物池映射建表失败（退回本体）: " + e.Message); } catch { }
        }
        finally { _building = false; }
        return _map;
    }
}
