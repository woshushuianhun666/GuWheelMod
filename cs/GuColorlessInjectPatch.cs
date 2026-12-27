// 把两张仙道杀招卡注入本体「无色卡池」（2026-11-28）。
//
// 为什么走 patch 本体池，而不是自建 CardPoolModel：
//   · 本体的卡池要能被奖励引用才会出现在卡牌奖励里，而角色卡池绑定角色、共享池列表
//     （ModelDb.AllSharedCardPools）是本体硬编码的 7 个；自建池要么无人引用（玩家永远拿不到），
//     要么还得再 patch 那个共享池列表，绕一圈回来还是打补丁。
//   · 直接 Postfix 本体 ColorlessCardPool.GenerateAllCards 追加，卡立刻进无色奖励池，
//     免建池、免解锁条件、免动时间线。
//   · 写法完全照本模组已验证的 GuRelicRegisterPatch.cs:72-125（反射取 protected 方法 +
//     Postfix ref IEnumerable<T> + 按 Id 去重），不引新写法。
//
// ⚠ 时间线过滤实测（CardPoolModel.cs:119 / ColorlessCardPool.cs 末尾的 FilterThroughEpochs）：
//   它只 RemoveAll「在 Colorless1..5Epoch.Cards 名单里」的卡。我们的两张不在任何 Epoch 名单，
//   所以不会被剔掉 —— 这点已读源码确认，不是猜的。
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
/// 由 ModEntry 手动注册（本体 ColorlessCardPool 是 sealed，且方法为 protected，
/// 不能用 [HarmonyPatch] 批量注解那条路）。
/// </summary>
public static class GuColorlessInjectPatch
{
    internal static void PatchConcrete(Harmony harmony)
    {
        try
        {
            Type? pool = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.CardPools.ColorlessCardPool");
            if (pool is null) { GD.PrintErr("[九转] 找不到本体无色卡池，两张新卡不会出现在奖励里"); return; }

            // ⚠ 不用 AccessTools.Method(第3参是 Type[] 签名重载)，protected 实例方法直接反射取
            MethodInfo? m = pool.GetMethod("GenerateAllCards",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (m is null) { GD.PrintErr("[九转] 找不到 GenerateAllCards，两张新卡不会出现在奖励里"); return; }

            var postfix = new HarmonyMethod(typeof(GuColorlessInjectPatch), nameof(Postfix));
            harmony.Patch(m, postfix: postfix);
            GD.Print("[九转] 已把「前有古人」「命败」「一转杀道杀蛊」注入本体无色卡池");
        }
        catch (Exception e) { GD.PrintErr("[九转] 注入无色卡池失败: " + e.Message); }
    }

    /// <summary>
    /// 追加两张卡。⚠ 必须按 Id 去重：GenerateAllCards 可能被多次调用（ModelDb 重建），
    /// 重复返回同一个 Id 会让本体的卡池字典炸 DuplicateModelException。
    /// </summary>
    /// <summary>
    /// ⚠ 形参类型必须与被 patch 方法的返回类型**逐字一致**：本体是
    /// `protected override CardModel[] GenerateAllCards()`（ColorlessCardPool.cs:24），
    /// 写成 IEnumerable&lt;CardModel&gt; 会导致 Harmony 找不到匹配 → Patch 抛异常、注入整体失效
    /// （ModEntry 的 try/catch 只会打一行日志，表现为"两张卡永远拿不到"这种极难查的静默故障）。
    /// </summary>
    private static void Postfix(ref CardModel[] __result)
    {
        try
        {
            var list = (__result ?? Array.Empty<CardModel>()).ToList();
            void Add<T>() where T : CardModel
            {
                try
                {
                    CardModel c = ModelDb.Card<T>();
                    if (!list.Any(x => x.Id == c.Id)) list.Add(c);
                    // R963：复用卡是「代码里只有层数、效果跑上游」，出问题最难查的就是「卡本身装进了什么数值」。
                    // 所以在进池这一瞬间把运行时的费/型/稀/目标打出来（反射取值，避免依赖本体的属性命名）。
                    if (typeof(T).Name.StartsWith("GuGzr", StringComparison.Ordinal))
                    {
                        try
                        {
                            string extra = "";
                            if (c is GuGzrPowCardBase gc)
                                extra = " 费=" + gc.DeclaredCost + " 型=" + gc.DeclaredType
                                      + " 稀=" + gc.DeclaredRarity + " 目标=" + gc.DeclaredTarget;
                            // 本体真实属性也打一份（名字随版本变，取不到就写 -），用来交叉核对声明值有没有被本体改写。
                            object o = c;
                            string Prop(params string[] names)
                            {
                                foreach (string n in names)
                                {
                                    var pi = o.GetType().GetProperty(n);
                                    if (pi == null) continue;
                                    object v = pi.GetValue(o);
                                    return v == null ? "null" : v.ToString();
                                }
                                return "-";
                            }
                            GD.Print("[GzrPow卡] 卡详情 " + typeof(T).Name + extra
                                     + " | 本体 费=" + Prop("EnergyCost", "Cost", "BaseCost")
                                     + " 稀=" + Prop("Rarity"));
                        }
                        catch { }
                    }
                }
                catch (Exception e) { GD.PrintErr("[九转] 取卡失败 " + typeof(T).Name + ": " + e.Message); }
            }
            Add<GuQianYouGuRen>();
            Add<GuMingBaiCard>();
            // 「一转杀道杀蛊」虽然靠 GuStartingDeckPatch 直接进开局牌组，但**仍必须入池**：
            // CardModel.Pool（CardModel.cs:359-378）在卡不属于任何卡池时直接
            // throw InvalidProgramException("Card ... is not in any card pool!")，
            // 而卡面配色 FrameMaterial（:346）/预览/牌组界面都会读它 ⇒ 不入池 = 一进牌组界面就崩。
            Add<GuYiZhuanShaGu>();
            // ★2026-12-02「无极搜索」九张（一到九转，一一对应）。
            //   同样**必须入池**（同上 Pool 规则，不入池一进牌组界面就崩）。
            //   走这个已验证的 Postfix，不另建补丁：本体 ColorlessCardPool.GenerateAllCards
            //   返回 CardModel[]，形参写错会让 Harmony 匹配失败、注入静默失效。
            Add<GuWujiSearch1Card>(); Add<GuWujiSearch2Card>(); Add<GuWujiSearch3Card>();
            Add<GuWujiSearch4Card>(); Add<GuWujiSearch5Card>(); Add<GuWujiSearch6Card>();
            Add<GuWujiSearch7Card>(); Add<GuWujiSearch8Card>(); Add<GuWujiSearch9Card>();
            // ★2026-12-01：三张新仙道杀招（用户长期规则「仙道杀招一律无色牌」）。
            //   GuChongShiNiTu  = 仙道杀招 冲师逆徒（把后两张塞进手牌）
            //   GuBaBaBaShiBa   = 仙道杀招 八八八十八（怪自身 -1/8 上限、玩家下回合 +8 能量）
            //   GuBaBaLiuShiLiu = 仙道杀招 八八六十六（怪自身 -1/6 上限、玩家下回合 +6 能量）
            //   ⚠ 后两张是 CombatState.CreateCard 在战斗内生成的衍生卡，**同样必须入池**，
            //     否则衍生卡一渲染卡面就崩（同上 Pool 规则）。
            Add<GuChongShiNiTu>();
            Add<GuBaBaBaShiBa>();
            Add<GuBaBaLiuShiLiu>();
            // ★2026-12-19 智道 9 卡（骨架接入；杀意/天意已挂 Power，其余附魔效果待侧表接线）。
            Add<GuZhiWanYiCard>();
            Add<GuZhiXinYiCard>();
            Add<GuZhiShaYiCard>();
            Add<GuZhiTianYiCard>();
            Add<GuZhiJiaYiCard>();
            Add<GuZhiKeYiCard>();
            Add<GuZhiTeYiCard>();
            Add<GuZhiLiuYiCard>();
            Add<GuZhiZhiNianCard>();
            // ★2026-12-25 R960「上游复用卡」三张（血饮归一 / 澄心自持 / 莽劲）。
            //   效果由 GuGzrPowBridge 反射调上游 PowerCmd.Apply<T> 跑上游自己的代码，我方零副本。
            //   ⚠ 只在检测到上游《蛊真人》时才进池：没装上游时这些上游 Power 类根本不存在，
            //     卡进池就是「打出去什么都不发生」的假卡（用户明确禁止这种空壳卡）。
            if (GuWheelMod.GuGzrPowBridge.Available && GuModSettings.GzrPowCards)
            {
                Add<GuGzrYouLongCard>();
                Add<GuGzrZiAiCard>();
                Add<GuGzrCaoMangCard>();
                Add<GuGzrHuaShaCard>();
                Add<GuGzrDouZhuanCard>();
                Add<GuGzrGuiGuaYiCard>();
                Add<GuGzrLangJingCard>();
                Add<GuGzrMingJiaCard>();
                Add<GuGzrTieBiCard>();
                Add<GuGzrJiTuCard>();
                Add<GuGzrQingCard>();
                Add<GuGzrGangQiCard>();
                Add<GuGzrPaiNanCard>();
                Add<GuGzrGuCiCard>();
                Add<GuGzrTemporaryHpCard>();
                Add<GuGzrFeiXingCard>();
                // 第六批（R963 续二）：失血转化一系 + 敌人减伤
                Add<GuGzrWoLiCard>();
                Add<GuGzrXueZhanCard>();
                Add<GuGzrXuePiaoLiuCard>();
                Add<GuGzrZhiXueCard>();
                Add<GuGzrXueMuTianHuaCard>();
                Add<GuGzrXinXueCard>();
                Add<GuGzrYiCard>();
                Add<GuGzrZhenChiGaoFeiCard>();
                Add<GuGzrHaoYouCard>();
                // 第七批（R963 续三）：减伤 / 力量成长 / 状态转化
                Add<GuGzrJiuLongWenHuShenCard>();
                Add<GuGzrLongYuShangBinCard>();
                Add<GuGzrZhuanYiCard>();
                // 第八批（R963 续四）
                Add<GuGzrXueZouGuNextTurnDrawCard>();
                Add<GuGzrYunTouZhuanXiangCard>();
                // 第九批（R963 续五）
                Add<GuGzrFenShenCard>();
                Add<GuGzrShuiMuTianHuaGuCard>();
                GD.Print("[GzrPow卡] 上游可用（" + GuWheelMod.GuGzrPowBridge.AssemblyName
                         + "），32 张复用卡已进无色池：血饮归一/澄心自持/莽劲/卸甲流沙/回澜/鬼卦之衣/止澜/护命壳/"
                         + "重岩叠壁/聚土成台/情丝缠心/刚气自守/荡秽/刺甲/借命/凌虚/一击二度/血锋淬力/血引抽丝/凝血归元/血幕垂华/心血同蚀/意转情生/振羽凌霄/解仇之契/鳞纹护体/损元铸锋/意转成壁/余血续抽/迷障缠神/燃元自续/水幕垂帘");
                GuWheelMod.GuGzrPowBridge.AuditOnceLazy();
                GD.Print("[GzrPow卡] 卡→上游类映射（本次已实例化 " + GuGzrPowCardBase.Built.Count + " 条）："
                         + (GuGzrPowCardBase.Built.Count > 0
                            ? string.Join("、", GuGzrPowCardBase.Built)
                            : "卡实例按需创建，映射在首次实例化时才登记；自测/打牌时会补齐"));
            }
            else
            {
                GD.Print("[GzrPow卡] 未检测到上游《蛊真人》，32 张复用卡本局不进池（避免空壳卡）");
            }
            __result = list.ToArray();
        }
        catch (Exception e) { GD.PrintErr("[九转] 追加卡牌失败: " + e.Message); }
    }
}
