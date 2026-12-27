// 蛊界·网络序列化属性名注册器（第 28 轮，修「命败出牌后战斗卡死」）
//
// 【为什么需要这个文件 —— 日志实证，改动前必读】
//   本体每次动作结束后会算一份校验和（`ChecksumTracker.GenerateChecksum`），
//   它把整份战斗状态按包序列化一遍，卡牌走 `SerializableCard.Serialize` →
//   `SavedProperties.Serialize`，里面每个属性名都要换成 net ID：
//     SavedProperties.cs:357  WritePropertyName → ModelIdSerializationCache.GetNetIdForPropertyName(name)
//     而 GetNetIdForPropertyName(:290) 查不到就 throw new ArgumentException(
//       "SavedProperty name " + propertyName + " could not be mapped to any net ID!")
//
//   net ID 表在 `ModelIdSerializationCache.Init()`（OneTimeInitialization.cs:82）里建：
//   它遍历 `ModelDb.All` 的每个模型类型，只收集带 `[SavedProperty]` 标注的属性名。
//   ⇒ **我们的 `gu_extra_ench` 是写进 `SerializableCard.Props` 的自定义键，不属于任何模型类**，
//     自然不会进表 → 只要场上有「第 2 个附魔」，任何动作收尾都抛异常
//     → `ActionExecutor` 把该动作置为无效状态
//     → 日志 `GameAction PlayCardAction ... is in invalid state Finished!` 反复刷
//     → **战斗既结束不了也前进不了，控制台也打不开**（整条动作队列已死）。
//   实测触发链（用户本轮日志）：`[十绝体] 太日阳莽体：出牌蛇形 → 附魔蛇行 1 张`
//      → 该牌获得侧表附魔 → 下一次动作收尾 抛 `gu_extra_ench could not be mapped to any net ID!`
//      → 出「命败」时彻底卡死。
//
// 【修法】把键名补进本体的两张私有映射表。
//   刻意**追加在表尾**而不是抢在前面：追加不会改变已有属性名的 net ID，
//   因此 `ModelIdSerializationCache.Hash`（:= 联机/回放用的 ID 库指纹）保持本体原值不变，
//   不会让联机对手或回放判为「ID 库不一致」。
//   ★第 48 轮修正：**128 不是本体硬上限**，只是 Init() 按启动时条目数算出的位宽 7 的容量
//     （本机实测 Properties 从早期的 96 涨到 127 → ceil(log2(127))=7 → 只剩 1 个槽，
//      于是 9 个 MultiEnchantment* 键里只挤进 1 个，其余 8 个全部注册失败）。
//     本体这张表本身是动态字典，没有写死容量，**可以扩**：
//     追加键名后按新条目数把 `PropertyIdBitSize` 重算抬高即可（见 RefreshPropertyIdBitSize）。
//     写侧 SavedProperties.WritePropertyName(:357) 与读侧 ReadPropertyName(:362) 共用同一位宽，一起变即自洽。
//     参考先例 EnchantLib `Sts2V107.RefreshSavedPropertiesNetIdBitSize()`；它在 0.111+
//     走 IsV111Family 分支 ⇒ 刷新补丁根本不装，这才是本次键注册失败的真正根因。
//     ⚠ 绝不学影之诗 0.107 的「整表按字符串重排重编号」——会改动已有 net ID，让本体 Hash 变化、
//       旧回放与联机对端全部错位。
//     ⚠ 全部自定义键（含自有 gu_extra_ench）必须在**启动探针**里一次注册完，
//       使位宽在第一次序列化前就固定；否则战斗中变宽会把此前按旧位宽写出的包读坏。
//     仍保留兜底：万一反射失败、位宽确实抬不动，则放弃注册该键（宁可丢该键数据也不写截断 ID）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 把自定义的 SavedProperties 键名注册进本体的 net ID 表。幂等，可反复调用。
/// </summary>
internal static class GuNetIdRegistrar
{
    private static readonly HashSet<string> Done = new(StringComparer.Ordinal);

    /// <summary>
    /// ★★2026-11-30 第46轮：**替第三方模组补注册它们的自定义 SavedProperty 键**。
    ///
    /// 用户实测症状：「用命败把敌人生命归 0，战斗结束不了、前进不了、控制台也开不了」。
    /// 日志实证（godot.log:2345）：
    ///   `[ERROR] [sts2.piyixiajiuhenfen.rewind] TurnRewind serialize error:
    ///      System.ArgumentException: SavedProperty name MultiEnchantmentMergedStackAmounts
    ///      could not be mapped to any net ID!`
    ///
    /// 归属：`MultiEnchantmentMergedStackAmounts` 是 **EnchantLib（多重附魔模组）** 的键
    ///   （EnchantLib/Engine/StackSupport.cs:15 `MergedStackAmountsPropertyName`），
    ///   工坊 3747561525 / 3827534573 两份都把 EnchantLib.dll 装进了包。
    ///   它自己**没有**调用 `EnsurePropertyNetId`，所以键不在表里。
    ///
    /// 后果（与本项目第 28 轮 `gu_extra_ench` 完全同构）：
    ///   本体每次动作收尾都要算校验和 → `SavedProperties.Serialize` 把每个键名换成 net ID
    ///   → 查不到就 throw → `ActionExecutor` 把该动作置为无效
    ///   → **整条动作队列死掉：战斗结束不了、房间前进不了、控制台也打不开**。
    ///
    /// 修法：启动时把这些第三方键一并补进表尾。追加在末尾 ⇒ 已有 net ID 不变 ⇒ Hash 不变。
    /// 幂等、失败只记日志，绝不影响蛊界自身功能。
    /// </summary>
    internal static void RegisterKnownThirdPartyKeys()
    {
        // ★★2026-11-30 第47轮：**一次注册全 EnchantLib 的存档键**。
        //   第46轮只补了 MultiEnchantmentMergedStackAmounts，实测注册成功（net ID 96），
        //   但进游戏后改用命败仍出不了牌 —— 日志显示换成了另一个键报错：
        //     `SavedProperty name MultiEnchantmentOrderData could not be mapped to any net ID!`（11 次）
        //   ⇒ EnchantLib 用了**多个**自定义键，逐个补必然反复踩。
        //   这里把它声明的全部键一次补齐（来源：reference/multienchant/decompiled/EnchantLib/）：
        //     EnchantmentEngine.cs:4153 SavePropertyName               = MultiEnchantmentData
        //     EnchantmentEngine.cs:4155 OrderSavePropertyName          = MultiEnchantmentOrderData
        //     EnchantmentEngine.cs:4157 EnchantmentStatusSavePropertyName = MultiEnchantmentEnchantmentStatus
        //     CardChangeLedger.cs:286 KeywordPropertyName              = MultiEnchantmentKeywordDelta
        //     CardChangeLedger.cs:288 ValuePropertyName                = MultiEnchantmentValueDelta
        //     SaveSidecar.cs:380   InstanceIdPropertyName              = MultiEnchantmentInstanceId
        //     SaveSidecar.cs:382   CardInstanceIdPropertyName          = MultiEnchantmentCardInstanceId
        //     StackSupport.cs:15   MergedStackAmountsPropertyName     = MultiEnchantmentMergedStackAmounts
        //     另有 MultiEnchantmentScopeData（作用域数据）
        //   ⚠ 全部**追加表尾**，不动已有 net ID ⇒ 本体 Hash 不变，不影响联机/回放。
        TrySafe("gu_extra_ench");                                  // ★第48轮：自有键也提前到启动期注册
        TrySafe("MultiEnchantmentMergedStackAmounts");
        TrySafe("MultiEnchantmentOrderData");
        TrySafe("MultiEnchantmentData");
        TrySafe("MultiEnchantmentEnchantmentStatus");
        TrySafe("MultiEnchantmentKeywordDelta");
        TrySafe("MultiEnchantmentValueDelta");
        TrySafe("MultiEnchantmentInstanceId");
        TrySafe("MultiEnchantmentCardInstanceId");
        TrySafe("MultiEnchantmentScopeData");

        // ★2026-12-01 第52轮：弈仙塔（STS2YxpPak）三个卡牌附加状态键。
        //   ⚠ 只往上面的 ThirdPartyKeys 清单里加是不够的 —— 本方法是逐个显式调用，
        //     清单只用于 `AllThirdPartyReady()` 做就绪判定。两处都要加。
        //   不注册的症状：打死对面 → EndCombatInternal 写回放抛
        //     `SavedProperty name CardModel_STS2YxpPak_AddedSwordSeries could not be mapped to any net ID!`
        //     → CheckWinCondition 中断 → 回合结束卡死。
        TrySafe("STS2YxpPak_AddedSwordSeries");
        TrySafe("STS2YxpPak_SpatialFieldRearSlotReplacements");
        TrySafe("STS2YxpPak_DeckOperationId");

        // ★第48轮：键全部登记完后，一次性把位宽抬到带余量的水位。
        //   为什么必须预留而不是"够用就行"：位宽**在战斗中变化**才是致命的——
        //   此前按 7 位写出的回放/校验和会按 8 位读，直接错位。
        //   启动阶段多花几位（每个属性名多 2 位，包体积增幅可忽略）换取"整局位宽恒定"。
        ReserveBitHeadroom();
    }

    /// <summary>位宽预留的水位（够再容纳约 4 倍的现有键数，抵御后续模组继续加键）。</summary>
    private const int BitHeadroom = 2;

    private static bool _headroomLogged;

    /// <summary>
    /// 把 net ID 位宽一次性抬到 ceil(log2(条目数)) + BitHeadroom，只增不减、幂等。
    /// </summary>
    private static void ReserveBitHeadroom()
    {
        try
        {
            var revField = typeof(ModelIdSerializationCache).GetField(
                "_netIdToPropertyNameMap", BindingFlags.Static | BindingFlags.NonPublic);
            if (revField?.GetValue(null) is not List<string> rev) return;

            int target = (int)System.Math.Ceiling(System.Math.Log2(System.Math.Max(2, rev.Count))) + BitHeadroom;
            int cur = ModelIdSerializationCache.PropertyIdBitSize;
            if (target <= cur) return;

            var setter = typeof(ModelIdSerializationCache)
                .GetProperty(nameof(ModelIdSerializationCache.PropertyIdBitSize),
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetSetMethod(nonPublic: true);
            if (setter is null) return;

            setter.Invoke(null, new object[] { target });
            if (!_headroomLogged)
            {
                _headroomLogged = true;
                Log.Info($"[蛊界网络] 属性名 net ID 位宽锁定 {cur} → {target}"
                         + $"（当前 {rev.Count} 个键，容量 {1 << cur} → {1 << target}）；整局位宽恒定，回放/校验和不会错位。");
            }
        }
        catch (Exception e)
        {
            Log.Error("[蛊界网络] 预留位宽余量失败（已忽略）：" + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>
    /// 需要补注册的自定义键全集（供启动探针判断是否全部就绪）。
    /// ★第48轮：并入蛊界自有的 gu_extra_ench —— 位宽会在注册过程中被抬高，
    /// 必须让**所有**自定义键都在启动探针里注册完，位宽才能在第一次序列化前定死；
    /// 若留到战斗中第一次触发多重附魔才注册，位宽就会中途 7→8，
    /// 而此前按 7 位写出的回放/校验和会按 8 位读 ⇒ 错位。
    /// </summary>
    internal static readonly string[] ThirdPartyKeys =
    {
        "gu_extra_ench",
        "MultiEnchantmentMergedStackAmounts",
        "MultiEnchantmentOrderData",
        "MultiEnchantmentData",
        "MultiEnchantmentEnchantmentStatus",
        "MultiEnchantmentKeywordDelta",
        "MultiEnchantmentValueDelta",
        "MultiEnchantmentInstanceId",
        "MultiEnchantmentCardInstanceId",
        "MultiEnchantmentScopeData",
        // ★2026-12-01 第52轮：弈仙塔（STS2YxpPak）的三个卡牌附加状态键。
        //   实测症状：打死对面、回合结束时卡死，日志
        //     `SavedProperty name CardModel_STS2YxpPak_AddedSwordSeries could not be mapped to any net ID!`
        //     → `CombatManager.EndCombatInternal → RunManager.WriteReplay → CombatReplay.Serialize` 抛异常
        //     → `CheckWinCondition` 中断，战斗永远不结束（不是天道/动画的问题）。
        //   来源：`reference\yixianta\decompiled-public\STS2YxpPak.Systems.Persistence\YxpCardState.cs`
        //   三个 `SavedAttachedState<CardModel,int>` 的键名，只有三处，已全部收录。
        "STS2YxpPak_AddedSwordSeries",
        "STS2YxpPak_SpatialFieldRearSlotReplacements",
        "STS2YxpPak_DeckOperationId",
    };

    /// <summary>是否所有第三方键都已注册。未就绪时启动探针会持续重试。</summary>
    internal static bool AllThirdPartyReady()
    {
        foreach (var k in ThirdPartyKeys) if (!IsRegistered(k)) return false;
        return true;
    }

    private static void TrySafe(string name)
    {
        try
        {
            bool ok = EnsurePropertyNetId(name);
            if (ok) Log.Info("[蛊界网络] 已为第三方键补注册: " + name);
        }
        catch (Exception e)
        {
            Log.Error("[蛊界网络] 补注册第三方键 " + name + " 失败（已忽略）: " + e.Message);
        }
    }

    /// <summary>查询某个键当前是否已在 net ID 表里（供启动探针判断是否需要重试）。</summary>
    internal static bool IsRegistered(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        try
        {
            Type t = typeof(ModelIdSerializationCache);
            const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;
            var fwdField = t.GetField("_propertyNameToNetIdMap", F);
            if (fwdField?.GetValue(null) is not Dictionary<string, int> fwd) return false;
            return fwd.ContainsKey(name);
        }
        catch { return false; }
    }

    /// <summary>
    /// ★第 48 轮：按当前条目数重算本体写/读属性名 net ID 用的位宽 `PropertyIdBitSize`。
    /// 该属性是 auto-property `{ get; private set; }`，backing field 可用反射写
    /// （与 EnchantLib `Sts2V107.RefreshSavedPropertiesNetIdBitSize` 同一手法）。
    /// 只在**新条目数需要更多位**时抬高，绝不回退调小（位宽变小会让已写出的包读坏）。
    /// 返回 false = 反射失败，调用方自行兜底。
    /// </summary>
    private static bool RefreshPropertyIdBitSize(int newEntryCount)
    {
        try
        {
            int need = (int)System.Math.Ceiling(System.Math.Log2(System.Math.Max(2, newEntryCount)));
            int cur = ModelIdSerializationCache.PropertyIdBitSize;
            if (need <= cur) return false;   // 不需要扩 / 无法确认，交回调用方判容量

            var prop = typeof(ModelIdSerializationCache).GetProperty(
                nameof(ModelIdSerializationCache.PropertyIdBitSize),
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var setter = prop?.GetSetMethod(nonPublic: true);
            if (setter is null) return false;

            setter.Invoke(null, new object[] { need });
            Log.Info($"[蛊界网络] 属性名 net ID 位宽 {cur} → {need}（表容量 {1 << cur} → {1 << need}，当前条目 {newEntryCount}）");
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"[蛊界网络] 刷新属性位宽失败（已忽略）：{e.GetType().Name} {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 确保 <paramref name="name"/> 能查到 net ID。
    /// 返回 false 表示注册不了（缓存未初始化 / 表已满 / 反射失败），调用方**必须放弃写该键**。
    /// </summary>
    internal static bool EnsurePropertyNetId(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (Done.Contains(name)) return true;

        try
        {
            Type t = typeof(ModelIdSerializationCache);
            const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic;

            FieldInfo? fwdField = t.GetField("_propertyNameToNetIdMap", F);
            FieldInfo? revField = t.GetField("_netIdToPropertyNameMap", F);
            if (fwdField?.GetValue(null) is not Dictionary<string, int> fwd) return false;
            if (revField?.GetValue(null) is not List<string> rev) return false;

            lock (fwd)
            {
                if (fwd.ContainsKey(name)) { Done.Add(name); return true; }

                int newIndex = rev.Count;

                // ★★第 48 轮：先追加重算位宽，位宽不够再放弃。
                //   本体这张表本身是动态字典，**没有硬编码上限**；
                //   「128」只是 Init() 末尾按当时条目数算出的 `PropertyIdBitSize = 7` 对应的容量
                //   （本机实测启动时 Properties=127 → ceil(log2(127)) = 7 → 只能表示 net ID 0..127）。
                //   所以正确做法不是"表满了就放弃"，而是**追加键名后按新条目数把位宽重算一遍**
                //   ——写侧 `SavedProperties.WritePropertyName`(:357) 与
                //   读侧 `ReadPropertyName`(:362) 都读同一个 `PropertyIdBitSize`，一起变即自洽。
                //   参考先例：EnchantLib 0.107 分支 `Sts2V107.RefreshSavedPropertiesNetIdBitSize()`
                //   （注册完类型立刻 `NetIdBitSize = ceil(log2(count))`）；
                //   它在 0.111+ 走 `IsV111Family` 分支 ⇒ `ResolveOldSavedPropertyCacheInjection()`
                //   返回 null ⇒ 那个刷新补丁**根本不安装**，这正是本次键注册失败的根因之一。
                //   ⚠ 绝不学影之诗 0.107 的「把整张表按字符串重排再重编号」：那会改变已有 net ID，
                //     直接让本体 Hash 变化、旧回放与联机对端全部错位。
                if (!RefreshPropertyIdBitSize(rev.Count + 1))
                {
                    int capacity = 1 << ModelIdSerializationCache.PropertyIdBitSize;
                    if (newIndex >= capacity)
                    {
                        Log.Error($"[蛊界网络] 属性名表已满（{rev.Count}/{capacity}）且位宽无法扩容，放弃注册 {name}；该键将不写入存档。");
                        return false;
                    }
                }

                // 追加在表尾：已有属性的 net ID 一个都不动 ⇒ Hash 不变。
                fwd[name] = newIndex;
                rev.Add(name);
                Done.Add(name);
                Log.Info($"[蛊界网络] 已注册 SavedProperty 键名 {name} → net ID {newIndex}（位宽 {ModelIdSerializationCache.PropertyIdBitSize}）");
                return true;
            }
        }
        catch (Exception e)
        {
            Log.Error($"[蛊界网络] 注册属性名 {name} 失败：{e.GetType().Name} {e.Message}");
            return false;
        }
    }
}