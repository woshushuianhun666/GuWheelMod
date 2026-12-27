// ─────────────────────────────────────────────────────────────
//  GuPersonSkinLink —— 人物池 475 位 → 装机皮肤 role 接线（R672）
//
//  为什么不改 GuZunzheHandDrawn.cs：那文件是双方共用的、另一会话（千问）正在改。
//  这里走反射把「类名 → role」补进它的私有表 RoleByMonster：
//    · 命中后 GuZunzheHandDrawn 会照常给视觉节点写 meta `gu_hd_role`；
//    · SkinSwitcher 读这个 meta，去 data\skins\<role>_hand\frames 取帧 ⇒ 白凝冰穿阿克希亚皮。
//    · 找不到帧 ⇒ 自动回退借用本体骨骼，不崩、不黑屏。
//  触发时机：ModuleInitializer（程序集加载即跑），不依赖 ModEntry 改动。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPersonSkinLink
{
    private static bool _done;

    [ModuleInitializer]
    internal static void Boot()
    {
        try { Ensure(); }
        catch (Exception e) { GD.PrintErr("[人物池] 皮肤接线初始化异常: " + e.GetType().Name + " " + e.Message); }
    }

    /// <summary>把 475 条「类名 → role」灌进 GuZunzheHandDrawn.RoleByMonster（幂等）。</summary>
    internal static void Ensure()
    {
        if (_done) return;
        _done = true;

        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Static;
        var field = typeof(GuZunzheHandDrawn).GetField("RoleByMonster", F);
        if (field is null) { GD.PrintErr("[人物池] 找不到 RoleByMonster（皮肤接线跳过，全部回退骨骼）"); return; }

        object? raw = field.GetValue(null);
        if (raw is not IDictionary dict) { GD.PrintErr("[人物池] RoleByMonster 不是字典（皮肤接线跳过）"); return; }

        Type valType = dict.GetType().GetGenericArguments()[1];          // RoleVisual
        var ctor = valType.GetConstructor(new[] { typeof(string), typeof(float), typeof(float), typeof(float), typeof(float) });
        if (ctor is null) { GD.PrintErr("[人物池] RoleVisual 构造签名不符（皮肤接线跳过）"); return; }

        // 摆放参数与 54 只同源（同一画布尺度）
        const float X = -205.5163f, Y = -596.1174f, S = 0.801233f, HW = 193.5f;

        int added = 0, skipped = 0;
        foreach (var t in GuPersonRegistry.MonsterTypes)
        {
            string? role = GuPersonData.SkinOf(t.Name);
            if (string.IsNullOrEmpty(role)) { skipped++; continue; }
            try
            {
                if (!dict.Contains(t.Name))
                {
                    dict[t.Name] = ctor.Invoke(new object[] { role!, X, Y, S, HW });
                    added++;
                }
            }
            catch (Exception e)
            {
                skipped++;
                Log.Warn("[人物池] 皮肤接线失败 " + t.Name + " → " + role + ": " + e.Message);
            }
        }
        GD.Print("[人物池] 皮肤接线完成：" + added + " 位绑定装机皮肤 role，" + skipped + " 位回退本体骨骼");

        // ★R722：自检就挂在这里 —— 皮肤接线必然发生在「模型已注册完」之后，
        //   原来只挂在 GuPersonRank 静态构造上，怪物注册若没碰到该类型，
        //   [人物池] 注册 与 [怪物总表] 两行整段不打印（19:01 那局日志实测缺失）。
        try { GuPersonDiag.Boot(); } catch (Exception e) { GD.PrintErr("[人物池] 自检触发失败：" + e.Message); }
    }
}