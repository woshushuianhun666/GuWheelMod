// ─────────────────────────────────────────────────────────────
//  GuSpineBoneFollowSafeGuard  —— Spine 骨骼跟随兜底（R722 并树补回）
//
//  来源：装机件 BEB5E777（19:00:08）里有这个类且日志已见「[骨骼兜底] 已接管」，
//  但主树/staging 两棵树都没有源码（E-634）。这里按装机件反编译出的行为 1:1 重写。
//
//  为什么要有：NSpineSpriteBoneFollower._Process 在目标 Spine 已释放后仍每帧读 _targetSprite，
//  触发 ObjectDisposedException 刷屏（godot.log 里成片）。这里给 _Process 挂
//  Prefix（目标无效就把节点 SetProcess(false) 并跳过）+ Finalizer（吞掉 ObjectDisposedException）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Linq.Expressions;
using Expr = System.Linq.Expressions.Expression;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSpineBoneFollowSafeGuard
{
    private static bool _done;
    private static FieldInfo? _targetField;
    private static PropertyInfo? _boundProp;

    // ★R866：原来 Prefix 每次都用 FieldInfo.GetValue / PropertyInfo.GetValue 读，
    //   这两个反射调用是"每次骨骼跟随、每帧"级别的开销（一个战斗里几十个 follower × 60fps），
    //   而且 GetValue 会装箱。改成启动时编译一次强类型委托，之后每次只花十纳秒级。
    private static Func<object, object?>? _getTarget;
    private static Func<object, object?>? _getBound;

    private static int _skipped;

    internal static void Install(Harmony harmony)
    {
        if (_done) return;
        try
        {
            Type? t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NSpineSpriteBoneFollower");
            if (t == null) { GD.Print("[骨骼兜底] 未找到 NSpineSpriteBoneFollower，跳过"); return; }

            MethodInfo? m = AccessTools.Method(t, "_Process", new[] { typeof(double) });
            if (m == null) { GD.Print("[骨骼兜底] NSpineSpriteBoneFollower 没有 _Process(double)，跳过"); return; }

            _targetField = AccessTools.Field(t, "_targetSprite");
            Type? t2 = AccessTools.TypeByName("MegaCrit.Sts2.Core.Bindings.MegaSpine.MegaSpineBinding");
            _boundProp = t2 == null ? null : AccessTools.Property(t2, "BoundObject");

            _getTarget = BuildGetter(_targetField);
            _getBound = BuildGetter(_boundProp);

            MethodInfo? prefix = typeof(GuSpineBoneFollowSafeGuard)
                .GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo? finalizer = typeof(GuSpineBoneFollowSafeGuard)
                .GetMethod(nameof(Finalizer), BindingFlags.Static | BindingFlags.NonPublic);

            harmony.Patch(m, new HarmonyMethod(prefix), null, null, new HarmonyMethod(finalizer));
            _done = true;
            GD.Print("[骨骼兜底] 已接管 NSpineSpriteBoneFollower._Process（目标 Spine 已释放时不再每帧抛 ObjectDisposed；R866 改委托读取，去掉每帧反射）");
        }
        catch (Exception ex) { GD.PrintErr("[骨骼兜底] 安装失败: " + ex.Message); }
    }

    /// <summary>把 FieldInfo / PropertyInfo 编译成 Func&lt;object,object?&gt;；失败返回 null（回退到反射）。</summary>
    private static Func<object, object?>? BuildGetter(MemberInfo? mi)
    {
        try
        {
            if (mi is null) return null;
            Type owner = mi.DeclaringType!;
            var p = Expr.Parameter(typeof(object), "o");
            Expr access = mi switch
            {
                FieldInfo f => Expr.Field(Expr.Convert(p, owner), f),
                PropertyInfo pr => Expr.Property(Expr.Convert(p, owner), pr),
                _ => throw new InvalidOperationException("unsupported member"),
            };
            var body = Expr.Convert(access, typeof(object));
            return Expr.Lambda<Func<object, object?>>(body, p).Compile();
        }
        catch { return null; }
    }

    private static bool Prefix(object __instance)
    {
        try
        {
            if (_targetField == null) return true;

            var getTarget = _getTarget;
            object? target = getTarget is not null
                ? getTarget(__instance)
                : _targetField.GetValue(__instance);
            if (target == null) return true;

            var getBound = _getBound;
            object? bound = getBound is not null ? getBound(target) : _boundProp?.GetValue(target);
            if (bound is GodotObject go && GodotObject.IsInstanceValid(go)) return true;
        }
        catch { /* 反射/委托失败就当目标无效，走兜底 */ }

        try
        {
            if (__instance is Node node && GodotObject.IsInstanceValid(node)) node.SetProcess(false);
        }
        catch { }

        _skipped++;
        if (_skipped == 1 || _skipped % 500 == 0)
            GD.Print("[骨骼兜底] 跟随目标已释放，已停用该节点（累计 " + _skipped + " 次）");
        return false;
    }

    private static Exception? Finalizer(Exception __exception)
        => __exception is ObjectDisposedException ? null : __exception;
}
