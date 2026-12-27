#nullable enable
// 食道 / 星道 的归属接线（2026-12-18 R439）
//
// 用户定：食道挂幽魂魔尊，星道挂星宿仙尊的初始卡牌。
// 实测落点（反编译确认，不是猜）：
//   幽魂魔尊 = 独立模组 YouHunMoZun，卡池类 `YouHunMoZun.YouHunMoZunCardPool`，
//      `protected override CardModel[] GenerateAllCards()`（内部 Strike/Defend/七式共用卡/Copy2..5）。
//      他的初始卡组已被 GuStartingDeckPatch 改成"纯十张一转杀道杀蛊" ⇒ **食道只进卡池，不动初始卡组**，
//      否则会破坏用户 2026-11-28 定的"初始卡组就是十张"。
//   星宿仙尊 = 我们气道 qidao（QiDao_Mod）的角色 `QiDao.Characters.XingxiuXianZunCharacter`
//      （Id = "xingxiu_xian_zun"，初始 10 张：气之×4 / 闭气×4 / 吐纳 / 呼气），
//      卡池 `XingxiuXianZunCardPool : NuCardPoolBase`，CardTypes 只有 StarterPool 四张，
//      `protected override CardModel[] GenerateAllCards()`。
//      ⇒ 星道卡**同时**进他的卡池与初始卡组（追加，不清空他自带的十张）。
//
// ⚠ 加载顺序：本模组 Initialize 早于这两个模组（实测幽魂 DLL 在我们之后加载），
//   所以不能在 Initialize 里直接 patch —— 走「逐帧探型」探针，直到两个类型都出现再打补丁（幂等）。
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

public static class GuShiXingAttach
{
    private const string YouHunPoolTypeName = "YouHunMoZun.YouHunMoZunCardPool";
    private const string XingXiuPoolTypeName = "QiDao.Characters.XingxiuXianZunCardPool";
    private const string XingXiuCharTypeName = "XingxiuXianZunCharacter";
    private const string XingXiuCharId = "xingxiu_xian_zun";

    /// <summary>食道（进幽魂魔尊卡池）。</summary>
    internal static readonly Type[] EatDaoCards =
    {
        typeof(GuShiTianWeiGu), typeof(GuShiShiXiangGu),
        // 批 2（R452）食用 25 张
        typeof(GuShiChuShiGu),
        typeof(GuShiTongJiaGu),
        typeof(GuShiLiuFuGu),
        typeof(GuShiQingKeGu),
        typeof(GuShiZeWeiGu),
        typeof(GuShiDanZhanGu),
        typeof(GuShiMoDanGu),
        typeof(GuShiQiaoXingGu),
        typeof(GuShiJiaShaoGu),
        typeof(GuShiPianAiGu),
        typeof(GuShiMianTangGu),
        typeof(GuShiTongTianGu),
        typeof(GuShiBanJiaGu),
        typeof(GuShiTunYouGu),
        typeof(GuShiDaBaoGu),
        typeof(GuShiLianDanGu),
        typeof(GuShiHuiGanGu),
        typeof(GuShiShengYanGu),
        typeof(GuShiXieXueGu),
        typeof(GuShiTunTongGu),
        typeof(GuShiWanDanGu),
        typeof(GuShiChangKaiGu),
        typeof(GuShiShuangGanGu),
        typeof(GuShiFanHouGu),
        typeof(GuShiWuDiGu),
        // 一转补牌（R467）
        typeof(GuShiChuWeiGu),
        // §5 通用组 + 补牌（R473）：初蜜/换装/园艺/掉包/旧影/莲香/别室/伪造/揭面/分甘/共翻/并肩/聚光/同炉/饕餮
        typeof(GuShiChuMiGu),
        typeof(GuShiHuanZhuangGu),
        typeof(GuShiYuanYiGu),
        typeof(GuShiDiaoBaoGu),
        typeof(GuShiJiuYingGu),
        typeof(GuShiLianXiangGu),
        typeof(GuShiBieShiGu),
        typeof(GuShiWeiZaoGu),
        typeof(GuShiJieMianGu),
        typeof(GuShiFenGanGu),
        typeof(GuShiGongFanGu),
        typeof(GuShiBingJianGu),
        typeof(GuShiJuGuangGu),
        typeof(GuShiTongLuGu),
        typeof(GuShiTaoTieGu),
        // §5 剩余 5 张（R480）
        typeof(GuShiHuHouGu), typeof(GuShiTuoGaoGu), typeof(GuShiBuGuGu),
        typeof(GuShiZhenCangGu), typeof(GuShiMingTieGu),
    };

    /// <summary>
    /// 星道（进星宿仙尊卡池）。R443 首批 2 张 + 批 1 十三张；R452 起追加食用 25 张（用户要求）。
    /// 卡池放全部，初始卡组只放入门的那几张（见 <see cref="StarDaoStarterCards"/>），
    /// 否则星宿开局牌组会从 10 张膨胀到 25 张，直接废掉他的气道节奏。
    /// </summary>
    internal static readonly Type[] StarDaoCards =
    {
        typeof(GuXingDianXingGu), typeof(GuXingGuanXingGu),
        // 批 1（R443）
        typeof(GuXingChuXingGu), typeof(GuXingWeiXingGu), typeof(GuXingYeYaoGu), typeof(GuXingQingSuGu),
        typeof(GuShiRaoDiGu), typeof(GuXingYueZhuanGu), typeof(GuShiJiGongGu),
        typeof(GuXingJinYuanGu), typeof(GuXingLiuXingGu), typeof(GuXingLieSuGu),
        typeof(GuXingXingYuGu), typeof(GuXingBaiLianGu), typeof(GuXingXingNuoGu),
        // 批 2 食用 25 张（用户 2026-12-19 要求也进星宿仙尊牌库）
        typeof(GuShiChuShiGu),
        typeof(GuShiTongJiaGu),
        typeof(GuShiLiuFuGu),
        typeof(GuShiQingKeGu),
        typeof(GuShiZeWeiGu),
        typeof(GuShiDanZhanGu),
        typeof(GuShiMoDanGu),
        typeof(GuShiQiaoXingGu),
        typeof(GuShiJiaShaoGu),
        typeof(GuShiPianAiGu),
        typeof(GuShiMianTangGu),
        typeof(GuShiTongTianGu),
        typeof(GuShiBanJiaGu),
        typeof(GuShiTunYouGu),
        typeof(GuShiDaBaoGu),
        typeof(GuShiLianDanGu),
        typeof(GuShiHuiGanGu),
        typeof(GuShiShengYanGu),
        typeof(GuShiXieXueGu),
        typeof(GuShiTunTongGu),
        typeof(GuShiWanDanGu),
        typeof(GuShiChangKaiGu),
        typeof(GuShiShuangGanGu),
        typeof(GuShiFanHouGu),
        typeof(GuShiWuDiGu),
        // 批 3 星卜 25 张（R461）
        typeof(GuXingPaiYuGu),
        typeof(GuXingBuBuGu),
        typeof(GuXingChuBuGu),
        typeof(GuXingXingYunGu),
        typeof(GuXingShuMingGu),
        typeof(GuXingMingYunGu),
        typeof(GuXingShuMianGu),
        typeof(GuXingSuMingGu),
        typeof(GuXingHuanQianGu),
        typeof(GuXingJingQiuGu),
        typeof(GuXingTunQianGu),
        typeof(GuXingXingDuGu),
        typeof(GuXingChiYunGu),
        typeof(GuXingZaiWenGu),
        typeof(GuXingQianYunGu),
        typeof(GuXingHaoShiGu),
        typeof(GuXingShouZhuGu),
        typeof(GuXingWangPaiGu),
        typeof(GuXingYuShiGu),
        typeof(GuXingChongXiGu),
        typeof(GuXingJieMingGu),
        typeof(GuXingChengJingGu),
        typeof(GuXingChongErGu),
        typeof(GuXingJianZhongGu),
        typeof(GuXingJinJieGu),
        // 一转补牌（R467）
        typeof(GuXingZhuiXingGu),
        typeof(GuXingWangXingGu),
        // 星阵组补牌 12 张（R472）
        typeof(GuXingNiGuangGu), typeof(GuXingHuiTianGu),
        typeof(GuXingYuWuGu), typeof(GuXingShiYueGu), typeof(GuXingShuangShengGu),
        typeof(GuXingJiChenGu), typeof(GuXingJingXingGu),
        typeof(GuXingNangXingGu), typeof(GuXingGuanChenGu),
        typeof(GuXingChongYanGu), typeof(GuXingZengWeiGu),
        typeof(GuXingXingXunGu),
        // 星阵组常驻能力卡 5 张（R472）
        typeof(GuXingTunGuangGu), typeof(GuXingZhaoXingGu), typeof(GuXingBuMianGu),
        typeof(GuXingYinHeGu), typeof(GuXingWuJinGu),
        // §6 补牌（R473）：晶明蛊 / 星陨蛊
        typeof(GuXingJingMingGu), typeof(GuXingYunGu),
    };

    /// <summary>星宿仙尊**初始卡组**追加的星道卡（入门向：一转~二转 + 首批两张）。</summary>
    internal static readonly Type[] StarDaoStarterCards =
    {
        typeof(GuXingDianXingGu), typeof(GuXingGuanXingGu),
        typeof(GuXingChuXingGu), typeof(GuXingWeiXingGu), typeof(GuXingYeYaoGu), typeof(GuXingQingSuGu),
    };

    private static readonly HashSet<string> _patched = new HashSet<string>();
    /// <summary>走过通用兜底（不在手工登记表里）的卡类型，用于每种只打一次日志。</summary>
    private static readonly HashSet<Type> _fallbackLogged = new HashSet<Type>();
    private static int _patchedPools;

    internal static int PatchedPools => _patchedPools;

    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null)
            {
                GD.PrintErr("[食道星道] 无场景树，归属接线跳过（两个角色都拿不到我们的卡）");
                return;
            }
            var probe = new GuShiXingAttachProbe { Name = "GuShiXingAttachProbe" };
            probe.Bind(harmony);
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print("[食道星道] 归属接线钩子已挂载（等待幽魂/星宿所在模组加载）");
        }
        catch (Exception e) { GD.PrintErr("[食道星道] 归属接线挂载失败: " + e.Message); }
    }

    /// <summary>幂等：已打过的不再打。返回本次新增的补丁数。</summary>
    internal static void PatchAll(HarmonyLib.Harmony harmony)
    {
        int poolsBefore = _patchedPools;
        PatchStarterDeck(harmony);
        PatchPool(harmony, YouHunPoolTypeName, EatDaoCards);
        PatchPool(harmony, XingXiuPoolTypeName, StarDaoCards);

        // R1015：**只在本次真的新挂了池补丁时**才失效缓存（PatchAll 每帧都会被探针调，
        // 无条件失效会在启动阶段刷一屏日志）。池补丁挂上后必须失效一次，否则选人/展示
        // 阶段先建好的 _allCards/_allCardIds 里永远没有追加卡 ⇒ CardModel.Pool 抛
        // 「not in any card pool」⇒ 抽牌协程被打断 ⇒ 玩家侧「打出后结束不了回合」。
        if (_patchedPools == poolsBefore) return;
        try
        {
            int n = GuCardPoolGuard.InvalidatePools();
            if (n > 0) GD.Print($"[食道星道] 卡池缓存已失效重建（{n} 个池），追加卡可正常入池");
        }
        catch (Exception e) { GD.PrintErr("[食道星道] 卡池缓存失效失败: " + e.Message); }
    }

    private static void PatchStarterDeck(HarmonyLib.Harmony harmony)
    {
        const string key = "starterdeck";
        if (_patched.Contains(key)) return;
        try
        {
            Type player = AccessTools.TypeByName("MegaCrit.Sts2.Core.Entities.Players.Player");
            MethodInfo m = player?.GetMethod("PopulateStartingDeck", BindingFlags.Instance | BindingFlags.NonPublic);
            if (m == null) return;
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuShiXingAttach), nameof(Postfix_StartingDeck)));
            _patched.Add(key);
            GD.Print("[食道星道] 已挂 Player.PopulateStartingDeck（星宿仙尊初始卡组追加星道卡）");
        }
        catch (Exception e) { GD.PrintErr("[食道星道] 初始卡组钩子失败: " + e.Message); }
    }

    /// <summary>
    /// ★★2026-12-20 R598 修 BUG（godot.log 里同一条刷了 55 次）：
    ///   [食道星道] 卡池注入失败 QiDao.Characters.XingxiuXianZunCardPool:
    ///     You can only patch implemented methods/constructors.
    ///     Patch the declared method virtual …NuCardPoolBase::GenerateAllCards() instead.
    /// 根因：在**子类**上 GetMethod 取到的是继承来的方法（ReflectedType=子类、DeclaringType=基类），
    ///   Harmony 一律拒绝这种落点；星宿仙尊的卡池正好没 override GenerateAllCards
    ///   （只 override 了 CardTypes），所以整条星道注入静默失效。
    /// 修法：沿继承链找到「自己声明、有 IL 体」的那个 GenerateAllCards 再打，
    ///   具体是哪个池子交给 Postfix 按 __instance 的运行时类型分辨（不再看 __originalMethod）。
    /// </summary>
    private static void PatchPool(HarmonyLib.Harmony harmony, string typeName, Type[] cards)
    {
        string key = "pool:" + typeName;
        if (_patched.Contains(key)) return;
        try
        {
            Type pool = AccessTools.TypeByName(typeName);
            if (pool == null) return;   // 对方模组还没加载，下一帧重试

            MethodInfo target = FindPatchableGenerateAllCards(pool);
            if (target == null)
            {
                GD.PrintErr("[食道星道] " + typeName + " 沿继承链找不到可打补丁的 GenerateAllCards");
                return;
            }

            // 多个池子可能共用同一个基类方法 ⇒ 按「声明它的类型」去重，避免同一方法装两条 Postfix。
            string declKey = "pooldecl:" + target.DeclaringType.FullName;
            if (!_patched.Contains(declKey))
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(GuShiXingAttach), nameof(Postfix_Pool)));
                _patched.Add(declKey);
            }
            _patched.Add(key);
            _patchedPools++;
            GD.Print($"[食道星道] 已挂 {target.DeclaringType.Name}.GenerateAllCards（{typeName} 追加 {cards.Length} 张）");
        }
        catch (Exception e) { GD.PrintErr("[食道星道] 卡池注入失败 " + typeName + ": " + e.Message); }
    }

    /// <summary>沿继承链找「自己声明 + 非抽象 + 有 IL 体」的 GenerateAllCards；找不到返回 null。</summary>
    private static MethodInfo FindPatchableGenerateAllCards(Type pool)
    {
        for (Type t = pool; t != null; t = t.BaseType)
        {
            MethodInfo cand;
            try
            {
                cand = t.GetMethod("GenerateAllCards",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            catch { continue; }
            if (cand == null || cand.IsAbstract) continue;
            if (cand.GetMethodBody() == null) continue;   // 无方法体 = 外部/经 P/Invoke，Harmony 打不上
            return cand;
        }
        return null;
    }

    /// <summary>按池类型决定追加哪一组卡；按 Id 去重（重复 Id 会让本体卡池字典炸）。</summary>
    /// <remarks>落点可能是基类方法（见 PatchPool），所以**必须**按 __instance 分辨池子。</remarks>
    private static void Postfix_Pool(MethodBase __originalMethod, object __instance, ref CardModel[] __result)
    {
        try
        {
            string declaring = __instance?.GetType().FullName
                               ?? __originalMethod?.DeclaringType?.FullName ?? "";
            Type[] group = declaring.EndsWith("YouHunMoZunCardPool", StringComparison.Ordinal) ? EatDaoCards
                : declaring.EndsWith("XingxiuXianZunCardPool", StringComparison.Ordinal) ? StarDaoCards
                : null;
            if (group == null) return;

            var list = (__result ?? Array.Empty<CardModel>()).ToList();
            var ids = new HashSet<string>(list.Select(c => c?.Id.ToString() ?? ""), StringComparer.Ordinal);
            foreach (Type t in group)
            {
                CardModel c;
                try { c = Make(t); } catch (Exception e) { GD.PrintErr("[食道星道] 取卡失败 " + t.Name + ": " + e.Message); continue; }
                if (c == null) continue;
                if (ids.Contains(c.Id.ToString())) continue;
                ids.Add(c.Id.ToString());
                list.Add(c);
            }
            __result = list.ToArray();
        }
        catch (Exception e) { GD.PrintErr("[食道星道] 卡池追加异常: " + e.Message); }
    }

    /// <summary>星宿仙尊开局：在他自带十张之后**追加**星道卡（每张 1 份，按 Id 去重）。</summary>
    private static void Postfix_StartingDeck(object __instance)
    {
        try
        {
            if (__instance is not MegaCrit.Sts2.Core.Entities.Players.Player p) return;
            var ch = p.Character;
            if (ch == null) return;

            string typeName = ch.GetType().Name;
            string id = "";
            try { id = ch.GetType().GetField("Id", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string ?? ""; } catch { }
            bool isXingXiu = string.Equals(typeName, XingXiuCharTypeName, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(id, XingXiuCharId, StringComparison.OrdinalIgnoreCase);
            if (!isXingXiu) return;

            var deck = p.Deck;
            if (deck == null) return;

            // R1015：开局时再失效一次，保证「进牌组的那几张」在进战斗前就已经在池子的 _allCardIds 里。
            try { GuCardPoolGuard.InvalidatePools(); } catch { }

            int added = 0;
            foreach (Type t in StarDaoStarterCards)
            {
                CardModel canonical;
                try { canonical = Make(t); } catch { continue; }
                if (canonical == null) continue;
                if (deck.Cards.Any(c => c.Id == canonical.Id)) continue;

                CardModel copy = canonical.ToMutable();
                copy.FloorAddedToDeck = 1;
                deck.AddInternal(copy, -1, silent: true);
                added++;
            }
            if (added > 0) GD.Print($"[星道] 星宿仙尊开局追加星道卡 {added} 张");
        }
        catch (Exception e) { GD.PrintErr("[星道] 初始卡组追加失败: " + e.Message); }
    }

    /// <summary>
    /// R1015 自检：逐张确认我们追加的卡**真的**在某个池子的 AllCards 里。
    /// 起因：星宿仙尊抽到「初星蛊」时本体抛 `not in any card pool`，抽牌协程被打断 ⇒ 结束不了回合。
    /// 这条自检不看 CardModel.Pool（那条路已被兜底闸门吞掉异常，永远显示成功），
    /// 而是直接扫池子内容，所以能真暴露漏池。
    /// </summary>
    internal static void SelfCheckPools()
    {
        try
        {
            int okStar = 0, badStar = 0, okEat = 0, badEat = 0;
            var badNames = new List<string>();

            foreach (Type t in StarDaoCards)
            {
                try
                {
                    CardModel c = Make(t);
                    if (c != null && GuCardPoolGuard.InAnyPool(c)) okStar++;
                    else { badStar++; badNames.Add(t.Name); }
                }
                catch { badStar++; badNames.Add(t.Name); }
            }
            foreach (Type t in EatDaoCards)
            {
                try
                {
                    CardModel c = Make(t);
                    if (c != null && GuCardPoolGuard.InAnyPool(c)) okEat++;
                    else { badEat++; badNames.Add(t.Name); }
                }
                catch { badEat++; badNames.Add(t.Name); }
            }

            GD.Print($"[食道星道][入池自检] 星道 {okStar}/{StarDaoCards.Length} 入池，食道 {okEat}/{EatDaoCards.Length} 入池"
                     + (badStar + badEat == 0 ? " —— 全部可解析" : $" —— 漏池 {badStar + badEat} 张"));
            if (badNames.Count > 0)
                GD.PrintErr("[食道星道][入池自检] 漏池明细: " + string.Join(",", badNames));

            // 全库自检：把我方程序集里**所有** CardModel 子类（不止星道/食道，含所有尊者）
            // 逐类型对照池子里的实例类型。用类型比对而不是 ModelDb.AllCards 遍历——
            // AllCards 本身只含「已进池」的卡，漏池的那批根本不会出现在里面（会漏报）。
            try
            {
                var pooledTypes = new HashSet<Type>();
                foreach (CardPoolModel pool in GuCardPoolGuard.EnumeratePools())
                {
                    if (pool == null) continue;
                    try
                    {
                        var cards = pool.AllCards;
                        if (cards == null) continue;
                        foreach (CardModel c in cards)
                            if (c != null) pooledTypes.Add(c.GetType());
                    }
                    catch { }
                }
                var asm = typeof(GuShiXingAttach).Assembly;
                int total = 0, missing = 0;
                var miss = new List<string>();
                foreach (Type t in asm.GetTypes())
                {
                    if (t.IsAbstract || !typeof(CardModel).IsAssignableFrom(t)) continue;
                    total++;
                    if (pooledTypes.Contains(t)) continue;
                    missing++;
                    if (miss.Count < 40) miss.Add(t.Name);
                }
                GD.Print($"[食道星道][全库自检] 我方卡类 {total} 个，漏池 {missing} 个" + (missing == 0 ? " —— 全部可解析" : ""));
                if (missing > 0) GD.PrintErr("[食道星道][全库自检] 漏池明细（最多 40）: " + string.Join(",", miss));
            }
            catch (Exception e) { GD.PrintErr("[食道星道][全库自检] 失败: " + e.Message); }
        }
        catch (Exception e) { GD.PrintErr("[食道星道][入池自检] 失败: " + e.Message); }
    }

    /// <summary>
    /// 按 CLR 类型取本体（等价 ModelDb.Card&lt;T&gt;()）。
    /// ⚠ 不能靠 Activator 新建实例：卡池要的是 ModelDb 里的原型，否则 Id/数值对不上。
    /// </summary>
    internal static CardModel Make(Type t)
    {
        if (t == typeof(GuShiTianWeiGu)) return ModelDb.Card<GuShiTianWeiGu>();
        if (t == typeof(GuShiShiXiangGu)) return ModelDb.Card<GuShiShiXiangGu>();
        if (t == typeof(GuXingDianXingGu)) return ModelDb.Card<GuXingDianXingGu>();
        if (t == typeof(GuXingGuanXingGu)) return ModelDb.Card<GuXingGuanXingGu>();
        // 批 1（R443）
        if (t == typeof(GuXingChuXingGu)) return ModelDb.Card<GuXingChuXingGu>();
        if (t == typeof(GuXingWeiXingGu)) return ModelDb.Card<GuXingWeiXingGu>();
        if (t == typeof(GuXingYeYaoGu)) return ModelDb.Card<GuXingYeYaoGu>();
        if (t == typeof(GuXingQingSuGu)) return ModelDb.Card<GuXingQingSuGu>();
        if (t == typeof(GuShiRaoDiGu)) return ModelDb.Card<GuShiRaoDiGu>();
        if (t == typeof(GuXingYueZhuanGu)) return ModelDb.Card<GuXingYueZhuanGu>();
        if (t == typeof(GuShiJiGongGu)) return ModelDb.Card<GuShiJiGongGu>();
        if (t == typeof(GuXingJinYuanGu)) return ModelDb.Card<GuXingJinYuanGu>();
        if (t == typeof(GuXingLiuXingGu)) return ModelDb.Card<GuXingLiuXingGu>();
        if (t == typeof(GuXingLieSuGu)) return ModelDb.Card<GuXingLieSuGu>();
        if (t == typeof(GuXingXingYuGu)) return ModelDb.Card<GuXingXingYuGu>();
        if (t == typeof(GuXingBaiLianGu)) return ModelDb.Card<GuXingBaiLianGu>();
        if (t == typeof(GuXingXingNuoGu)) return ModelDb.Card<GuXingXingNuoGu>();
        // 批 2 食用（R452）
        if (t == typeof(GuShiChuShiGu)) return ModelDb.Card<GuShiChuShiGu>();
        if (t == typeof(GuShiTongJiaGu)) return ModelDb.Card<GuShiTongJiaGu>();
        if (t == typeof(GuShiLiuFuGu)) return ModelDb.Card<GuShiLiuFuGu>();
        if (t == typeof(GuShiQingKeGu)) return ModelDb.Card<GuShiQingKeGu>();
        if (t == typeof(GuShiZeWeiGu)) return ModelDb.Card<GuShiZeWeiGu>();
        if (t == typeof(GuShiDanZhanGu)) return ModelDb.Card<GuShiDanZhanGu>();
        if (t == typeof(GuShiMoDanGu)) return ModelDb.Card<GuShiMoDanGu>();
        if (t == typeof(GuShiQiaoXingGu)) return ModelDb.Card<GuShiQiaoXingGu>();
        if (t == typeof(GuShiJiaShaoGu)) return ModelDb.Card<GuShiJiaShaoGu>();
        if (t == typeof(GuShiPianAiGu)) return ModelDb.Card<GuShiPianAiGu>();
        if (t == typeof(GuShiMianTangGu)) return ModelDb.Card<GuShiMianTangGu>();
        if (t == typeof(GuShiTongTianGu)) return ModelDb.Card<GuShiTongTianGu>();
        if (t == typeof(GuShiBanJiaGu)) return ModelDb.Card<GuShiBanJiaGu>();
        if (t == typeof(GuShiTunYouGu)) return ModelDb.Card<GuShiTunYouGu>();
        if (t == typeof(GuShiDaBaoGu)) return ModelDb.Card<GuShiDaBaoGu>();
        if (t == typeof(GuShiLianDanGu)) return ModelDb.Card<GuShiLianDanGu>();
        if (t == typeof(GuShiHuiGanGu)) return ModelDb.Card<GuShiHuiGanGu>();
        if (t == typeof(GuShiShengYanGu)) return ModelDb.Card<GuShiShengYanGu>();
        if (t == typeof(GuShiXieXueGu)) return ModelDb.Card<GuShiXieXueGu>();
        if (t == typeof(GuShiTunTongGu)) return ModelDb.Card<GuShiTunTongGu>();
        if (t == typeof(GuShiWanDanGu)) return ModelDb.Card<GuShiWanDanGu>();
        if (t == typeof(GuShiChangKaiGu)) return ModelDb.Card<GuShiChangKaiGu>();
        if (t == typeof(GuShiShuangGanGu)) return ModelDb.Card<GuShiShuangGanGu>();
        if (t == typeof(GuShiFanHouGu)) return ModelDb.Card<GuShiFanHouGu>();
        if (t == typeof(GuShiWuDiGu)) return ModelDb.Card<GuShiWuDiGu>();
        // 批 3 星卜（R461）
        if (t == typeof(GuXingPaiYuGu)) return ModelDb.Card<GuXingPaiYuGu>();
        if (t == typeof(GuXingBuBuGu)) return ModelDb.Card<GuXingBuBuGu>();
        if (t == typeof(GuXingChuBuGu)) return ModelDb.Card<GuXingChuBuGu>();
        if (t == typeof(GuXingXingYunGu)) return ModelDb.Card<GuXingXingYunGu>();
        if (t == typeof(GuXingShuMingGu)) return ModelDb.Card<GuXingShuMingGu>();
        if (t == typeof(GuXingMingYunGu)) return ModelDb.Card<GuXingMingYunGu>();
        if (t == typeof(GuXingShuMianGu)) return ModelDb.Card<GuXingShuMianGu>();
        if (t == typeof(GuXingSuMingGu)) return ModelDb.Card<GuXingSuMingGu>();
        if (t == typeof(GuXingHuanQianGu)) return ModelDb.Card<GuXingHuanQianGu>();
        if (t == typeof(GuXingJingQiuGu)) return ModelDb.Card<GuXingJingQiuGu>();
        if (t == typeof(GuXingTunQianGu)) return ModelDb.Card<GuXingTunQianGu>();
        if (t == typeof(GuXingXingDuGu)) return ModelDb.Card<GuXingXingDuGu>();
        if (t == typeof(GuXingChiYunGu)) return ModelDb.Card<GuXingChiYunGu>();
        if (t == typeof(GuXingZaiWenGu)) return ModelDb.Card<GuXingZaiWenGu>();
        if (t == typeof(GuXingQianYunGu)) return ModelDb.Card<GuXingQianYunGu>();
        if (t == typeof(GuXingHaoShiGu)) return ModelDb.Card<GuXingHaoShiGu>();
        if (t == typeof(GuXingShouZhuGu)) return ModelDb.Card<GuXingShouZhuGu>();
        if (t == typeof(GuXingWangPaiGu)) return ModelDb.Card<GuXingWangPaiGu>();
        if (t == typeof(GuXingYuShiGu)) return ModelDb.Card<GuXingYuShiGu>();
        if (t == typeof(GuXingChongXiGu)) return ModelDb.Card<GuXingChongXiGu>();
        if (t == typeof(GuXingJieMingGu)) return ModelDb.Card<GuXingJieMingGu>();
        if (t == typeof(GuXingChengJingGu)) return ModelDb.Card<GuXingChengJingGu>();
        if (t == typeof(GuXingChongErGu)) return ModelDb.Card<GuXingChongErGu>();
        if (t == typeof(GuXingJianZhongGu)) return ModelDb.Card<GuXingJianZhongGu>();
        if (t == typeof(GuXingJinJieGu)) return ModelDb.Card<GuXingJinJieGu>();
        // §5 通用组 + 补牌（R473）
        if (t == typeof(GuShiChuMiGu)) return ModelDb.Card<GuShiChuMiGu>();
        if (t == typeof(GuShiHuanZhuangGu)) return ModelDb.Card<GuShiHuanZhuangGu>();
        if (t == typeof(GuShiYuanYiGu)) return ModelDb.Card<GuShiYuanYiGu>();
        if (t == typeof(GuShiDiaoBaoGu)) return ModelDb.Card<GuShiDiaoBaoGu>();
        if (t == typeof(GuShiJiuYingGu)) return ModelDb.Card<GuShiJiuYingGu>();
        if (t == typeof(GuShiLianXiangGu)) return ModelDb.Card<GuShiLianXiangGu>();
        if (t == typeof(GuShiBieShiGu)) return ModelDb.Card<GuShiBieShiGu>();
        if (t == typeof(GuShiWeiZaoGu)) return ModelDb.Card<GuShiWeiZaoGu>();
        if (t == typeof(GuShiJieMianGu)) return ModelDb.Card<GuShiJieMianGu>();
        if (t == typeof(GuShiFenGanGu)) return ModelDb.Card<GuShiFenGanGu>();
        if (t == typeof(GuShiGongFanGu)) return ModelDb.Card<GuShiGongFanGu>();
        if (t == typeof(GuShiBingJianGu)) return ModelDb.Card<GuShiBingJianGu>();
        if (t == typeof(GuShiJuGuangGu)) return ModelDb.Card<GuShiJuGuangGu>();
        if (t == typeof(GuShiTongLuGu)) return ModelDb.Card<GuShiTongLuGu>();
        if (t == typeof(GuShiTaoTieGu)) return ModelDb.Card<GuShiTaoTieGu>();
        if (t == typeof(GuXingJingMingGu)) return ModelDb.Card<GuXingJingMingGu>();
        if (t == typeof(GuXingYunGu)) return ModelDb.Card<GuXingYunGu>();
        if (t == typeof(GuShiHuHouGu)) return ModelDb.Card<GuShiHuHouGu>();
        if (t == typeof(GuShiTuoGaoGu)) return ModelDb.Card<GuShiTuoGaoGu>();
        if (t == typeof(GuShiBuGuGu)) return ModelDb.Card<GuShiBuGuGu>();
        if (t == typeof(GuShiZhenCangGu)) return ModelDb.Card<GuShiZhenCangGu>();
        if (t == typeof(GuShiMingTieGu)) return ModelDb.Card<GuShiMingTieGu>();
        // ★R836：兜底改成「在已装载的卡里按类型找」，不再抛。
        // 起因：日志里 `[食道星道] 取卡失败 GuXingXxxGu: 未登记的卡类型` 共 20 张 —— 卡类本身编译进来了、
        // 也进了卡池，只是没写进上面这张手工登记表，于是取卡直接抛异常、这 20 张永远拿不到。
        // 手工表继续用（快、且能暴露拼写错），只在没命中时扫一遍 ModelDb.AllCards。
        // ★R836-5：先按「官方泛型取卡」反射兜一层。
        // 病根其实只是「新加的卡类型没写进上面这条手工 if 链」，而本体取卡的标准入口就是
        // `ModelDb.Card<T>()`（内部 Get<T>() 读 _contentById）。用 MakeGenericMethod 反射一次、
        // 按类型缓存 MethodInfo，就能覆盖**所有已注册的卡**（含以后新增的），不必再维护巨型 if 链。
        var viaGeneric = CardViaGeneric(t);
        if (viaGeneric != null)
        {
            if (_fallbackLogged.Add(t))
                GD.Print("[食道星道] 取卡走 ModelDb.Card<T>() 反射兜底（未登记手工表）: " + t.Name);
            return viaGeneric;
        }

        var hit = ModelDb.AllCards.FirstOrDefault(c => c != null && c.GetType() == t);
        if (hit != null)
        {
            // 每种类型只打一次，避免战斗里每次抽卡刷屏；后续要清理手工表时按这条日志收口。
            if (_fallbackLogged.Add(t))
                GD.Print("[食道星道] 取卡走通用兜底（未登记手工表）: " + t.Name);
            return hit;
        }

        // ★R836-4：真正的病根在这里 —— 这 20 张卡**从来没被注册进 ModelDb**，所以 AllCards 里也没有。
        // 本体 ModelDb.Inject(Type) 的注释原文就是「Should only be used in tests and mods.」，
        // 等于官方给了 mod 一个注册口子：Inject 会 Activator.CreateInstance 并写进 _contentById。
        // 注入后 _contentById 有了这条，取实例走私有 Get(Type)（反射一次、结果缓存）。
        try
        {
            ModelDb.Inject(t);
            var inst = InjectedCard(t);
            if (inst != null)
            {
                if (_fallbackLogged.Add(t))
                    GD.Print("[食道星道] 取卡走了「补注册」：ModelDb.Inject(" + t.Name + ")");
                return inst;
            }
        }
        catch (Exception e)
        {
            if (_fallbackLogged.Add(t))
                GD.PrintErr("[食道星道] 补注册失败 " + t.Name + ": " + e.GetType().Name + " " + e.Message);
        }

        throw new ArgumentException("未登记的卡类型: " + t.FullName);
    }

    private static System.Reflection.MethodInfo? _modelDbGetByType;
    private static System.Reflection.MethodInfo? _modelDbCardGeneric;
    private static readonly Dictionary<Type, System.Reflection.MethodInfo> _cardGenericCache = new();

    /// <summary>反射调 `ModelDb.Card&lt;T&gt;()`：已注册的卡一律能取到；没注册/构造失败则返回 null（不抛）。</summary>
    private static CardModel? CardViaGeneric(Type t)
    {
        try
        {
            if (!_cardGenericCache.TryGetValue(t, out var mi))
            {
                _modelDbCardGeneric ??= typeof(ModelDb)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "Card" && m.IsGenericMethodDefinition
                                         && m.GetGenericArguments().Length == 1);
                if (_modelDbCardGeneric == null) return null;
                mi = _modelDbCardGeneric.MakeGenericMethod(t);
                _cardGenericCache[t] = mi;
            }
            return mi.Invoke(null, null) as CardModel;
        }
        catch { return null; }
    }

    /// <summary>取刚 Inject 进去的卡实例：私有 `ModelDb.Get(Type)` 反射调用一次，结果由 ModelDb 自己持有。</summary>
    private static CardModel? InjectedCard(Type t)
    {
        _modelDbGetByType ??= typeof(ModelDb).GetMethod("Get",
            BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Type) }, null);
        return _modelDbGetByType?.Invoke(null, new object[] { t }) as CardModel;
    }
}

/// <summary>逐帧探型：两个模组都加载到、且两个卡池都打上后自拆。</summary>
public sealed partial class GuShiXingAttachProbe : Node
{
    private HarmonyLib.Harmony _harmony;
    private int _frames;
    private int _still;

    private const int MaxFrames = 600;
    private const int StillLimit = 120;

    internal void Bind(HarmonyLib.Harmony harmony) => _harmony = harmony;

    public override void _Process(double delta)
    {
        try
        {
            if (_harmony == null) { QueueFree(); return; }
            if (++_frames < 5) return;

            GuShiXingAttach.PatchAll(_harmony);

            if (GuShiXingAttach.PatchedPools >= 2)
            {
                if (++_still >= StillLimit)
                {
                    GD.Print("[食道星道] 两个卡池接线已完成（幽魂魔尊 / 星宿仙尊）");
                    GuShiXingAttach.SelfCheckPools();
                    QueueFree();
                }
            }
            else
            {
                _still = 0;
                if (_frames > MaxFrames)
                {
                    GD.PrintErr($"[食道星道] 探型达上限，仅接上 {GuShiXingAttach.PatchedPools}/2 个卡池（确认两个角色模组是否装载）");
                    QueueFree();
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[食道星道] 探型异常: " + e.Message);
            QueueFree();
        }
    }
}
