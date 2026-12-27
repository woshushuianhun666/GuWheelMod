// 蛊界·元素属性事件入池（第 62 轮，2026-12-13）
//
// ── 为什么必须写补丁 ──
//   自研 EventModel 会被 `ModelDb.AllAbstractModelSubtypes` 自动扫描收进模型库
//   （所以 `ModelDb.Event<T>()` 取得到），但**不会自动进任何随机池**：
//   本体 `AllEvents` 由「各幕 AllEvents + 写死的 19 件 AllSharedEvents」拼成，
//   自研事件不在这两处 ⇒ 永远不会被抽到。
//
// ── 为什么只挂 ModelDb.AllEvents 这一处 ──
//   ① 按幕 patch 需要反射遍历 `ModelDb.Acts` 再逐个找 `AllEvents` getter，
//      而 `ActModel.AllEvents` 是 **abstract**，patch 抽象方法会让 PatchAll 抛异常并
//      回滚整个模组（第29轮踩过）；只能挑具体幕类，还要担心 Acts 在初始化时是否已建好。
//   ② `ModelDb.AllEvents` 是**单一 public static getter**，且有 `_allEvents` 缓存：
//      首次取值之后每次命中缓存仍会跑 Postfix，追加结果稳定生效。
//   ③ 与已有的药水池接线（GuElementPotionPatches）同一套写法，风险最低。
//
//   副作用：事件在**所有幕**都可能出现（含第 1 幕）。这是可接受的——代价是掉血或花元石，
//   属于玩家自愿，不会强制扣东西。若要限定幕数，改这里会牵回①的抽象方法问题，不做。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 把 <see cref="GuElementAttributeEvent"/> 追加进总事件池。
/// ⚠ 不登记进 ModEntry 第 1 组白名单 ⇒ 静默不生效，事件永远不会出现。
/// </summary>
[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.AllEvents), MethodType.Getter)]
public static class GuElementEventPoolPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref IEnumerable<EventModel> __result)
    {
        try
        {
            if (__result is null) return;
            var list = __result.ToList();
            var ev = ModelDb.Event<GuElementAttributeEvent>();
            if (ev is null) return;
            if (list.Any(x => x.Id == ev.Id)) { __result = list; return; }
            list.Add(ev);
            __result = list;
        }
        catch (Exception e) { GD.PrintErr("[蛊界元素] 事件入池失败: " + e.Message); }
    }
}
