// ─────────────────────────────────────────────────────────────────────────────
//  能量盘兜底（第156轮，2026-12-15）
//
//  ── 现场 ──
//    气道 11 位尊者没有 `scenes/combat/energy_counters/<entry>_energy_counter.tscn`，
//    走本体 ironclad / silent 场景兜底时，导出包里 VFX 子节点实例化被降级成空类型 Node2D：
//      Node vfx_common_ring_polar_a of type  cannot be created.
//      InvalidCastException: Node2D → NParticlesContainer at NEnergyCounter._Ready()
//    ⇒ 进战斗即黑屏/闪退。补 pck 复制 tscn 已验证无效（E-107）。
//
//  ── 做法 ──
//    直接接管 NEnergyCounter.Create：给尊者这类角色在运行时自建一个
//    「Control + Label + %Layers + %RotationLayers + %EnergyVfxBack/Front」的最小能量盘，
//    节点类型全部是真实 C# 类，_Ready() 里的 GetNode<NParticlesContainer> 不会再强转失败。
//    代价：没有能量球的 5 层贴图与粒子，只有数字（先保证不崩）。
//
//  ── 另 ──
//    气道声明能量图标为 `energy_qidao.png`，包里没有这张图，每次能量变化都重试加载
//    （= 打一张牌卡一下）。这里给 `EnergyIconHelper.GetPath(string)` 打 Postfix，
//    探不到就把路径换成本体确定存在的 energy_ironclad 图集 sprite。
//
//  ⚠ 两个类都已登记 ModEntry.cs 的 Group1 白名单。
// ─────────────────────────────────────────────────────────────────────────────
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter), nameof(MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter.Create))]
internal static class GuEnergyCounterSafePatch
{
    private static readonly FieldInfo? PlayerField =
        typeof(MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter)
            .GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic);

    // ★R1076（2026-12-27）：原来只按 path 里有没有 "_character_energy_counter"/"_mo_zun"/"_xian_zun"
    //   来判要不要接管。无极魔尊的 path 是 `energy_counters/wujimozun_energy_counter.tscn`，
    //   三个关键词一个都不命中，于是走了原生 Create —— 场景缺件 → GetScene 返回 null →
    //   原生方法里解引用 null → NullReferenceException → 异常从 NCombatUi.Activate 冒出去，
    //   战斗界面初始化中断（手牌不齐、出牌悬空、点结束回合没反应）。
    //   现在判据换成「场景真不存在就接管」，另加三个原命名判据 + 同程序集角色，最后再挂 Finalizer 总兜。
    [HarmonyPrefix]
    private static bool Prefix(Player player, ref MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter? __result)
    {
        try
        {
            if (player == null)
            {
                return true;
            }

            string path;
            try { path = player.Character?.EnergyCounterPath ?? string.Empty; }
            catch (Exception) { return true; }

            if (!ShouldTakeOver(player, path))
            {
                return true;
            }

            var counter = BuildSafe(player);
            if (counter == null)
            {
                return true;
            }

            __result = counter;
            return false;
        }
        catch (Exception e)
        {
            GD.Print($"[能量盘兜底] 自建失败，回落原生: {e.GetType().Name} {e.Message}");
            return true;
        }
    }

    /// <summary>
    /// 原生 Create 自己抛了也别让 NCombatUi.Activate 中断：这里换上一个自建能量盘，把异常吃掉。
    /// 有总兜之后，哪怕别的模组同钩改顺序、或我方角色又缺了新件，也只会少几个能量球贴图，不会卡死战斗界面。
    /// </summary>
    [HarmonyFinalizer]
    private static Exception? Finalizer(
        Exception? __exception,
        Player player,
        ref MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter? __result)
    {
        if (__exception == null)
        {
            return null;
        }
        try
        {
            var counter = BuildSafe(player);
            if (counter != null)
            {
                __result = counter;
                GD.Print($"[能量盘兜底] 原生 Create 抛 {__exception.GetType().Name}，已用自建能量盘兜住战斗界面");
                return null;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[能量盘兜底] 兜底也失败: {e.GetType().Name} {e.Message}");
        }
        return __exception;
    }

    /// <summary>要不要由我们接管这个角色的能量盘。</summary>
    private static bool ShouldTakeOver(Player player, string path)
    {
        // ① 场景缺件（最常见、也最致命）：不管哪个角色，缺件就让原生方法去撞 null 之前先接管
        if (string.IsNullOrEmpty(path) || !ResourceLoader.Exists(path))
        {
            return true;
        }

        // ② 历史命名判据：气道等尊者走本体场景兜底时，场景在但内部 VFX 被降级成空类型 Node2D，
        //    _Ready() 里 GetNode<NParticlesContainer> 会 InvalidCastException（E-107）
        if (path.IndexOf("_character_energy_counter", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("_mo_zun", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("_xian_zun", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        // ③ 我方角色一律自建：只要角色模型出在本程序集里，就别指望它的场景件在导出包里是完整的
        try
        {
            var ch = player.Character;
            if (ch != null && ch.GetType().Assembly == typeof(GuEnergyCounterSafePatch).Assembly)
            {
                return true;
            }
        }
        catch (Exception) { }

        return false;
    }

    /// <summary>造一个最小可用能量盘：Control + Label + %Layers + %RotationLayers + %EnergyVfxBack/Front。</summary>
    private static MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter? BuildSafe(Player player)
    {
        if (player == null)
        {
            return null;
        }

        string path = string.Empty;
        try { path = player.Character?.EnergyCounterPath ?? string.Empty; }
        catch (Exception) { }

        var counter = new MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter
        {
            Name = "GuSafeEnergyCounter"
        };
        counter.CustomMinimumSize = new Vector2(128f, 128f);

        // ⚠ MegaLabel._Ready() 会先 AssertThemeFontOverride("font")，没有 font override 直接抛
        //   InvalidOperationException，异常从 AddChildSafely 冒到 NCombatUi.Activate，
        //   后果是战斗界面初始化中断——表现就是「进战斗没有手牌」。所以必须先补字体。
        var label = new MegaLabel();
        var font = ResolveFont();
        if (font != null)
        {
            label.AddThemeFontOverride("font", font);
        }
        AddChild(counter, label, "Label", false);

        AddChild(counter, new Control(), "Layers", true);
        AddChild(counter, new Control(), "RotationLayers", true);
        AddChild(counter, new NParticlesContainer(), "EnergyVfxBack", true);
        AddChild(counter, new NParticlesContainer(), "EnergyVfxFront", true);

        PlayerField?.SetValue(counter, player);

        GD.Print($"[能量盘兜底] 自建能量盘: {(string.IsNullOrEmpty(path) ? "（无路径）" : path)}");
        return counter;
    }

    private static void AddChild(Node parent, Node child, string name, bool unique)
    {
        child.Name = name;
        parent.AddChild(child);
        child.Owner = parent;
        if (unique)
        {
            child.UniqueNameInOwner = true;
        }
    }

    private static Font? _font;

    /// <summary>拿一份真实字体：优先抄现有 Label 的 font override，退到 ThemeDB 兜底字体。</summary>
    private static Font? ResolveFont()
    {
        if (_font != null)
        {
            return _font;
        }
        try
        {
            if (Engine.GetMainLoop() is SceneTree tree)
            {
                foreach (var n in tree.Root.FindChildren("*", "Label", true, false))
                {
                    if (n is Control c)
                    {
                        if (!c.HasThemeFontOverride("font"))
                        {
                            continue;
                        }
                        var f = c.GetThemeFont("font");
                        if (f != null)
                        {
                            _font = f;
                            GD.Print($"[能量盘兜底] 字体取自 {c.GetPath()}");
                            return _font;
                        }
                    }
                }
            }
        }
        catch (Exception e)
        {
            GD.Print($"[能量盘兜底] 抄字体失败: {e.GetType().Name} {e.Message}");
        }
        try
        {
            _font = ThemeDB.FallbackFont;
            GD.Print("[能量盘兜底] 字体退到 ThemeDB.FallbackFont");
        }
        catch (Exception)
        {
            _font = null;
        }
        return _font;
    }
}

/// <summary>`EnergyIconHelper.GetPath(string)` —— 气道 `energy_qidao.png` 不存在时改道本体图集。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Helpers.EnergyIconHelper), nameof(MegaCrit.Sts2.Core.Helpers.EnergyIconHelper.GetPath), new[] { typeof(string) })]
internal static class GuEnergyIconPathPatch
{
    private static readonly string[] Candidates =
    {
        "atlases/ui_atlas.sprites/card/energy_ironclad.tres",
        "atlases/ui_atlas.sprites/card/energy_silent.tres",
    };

    private static string? _cached;

    [HarmonyPostfix]
    private static void Postfix(ref string __result)
    {
        try
        {
            if (string.IsNullOrEmpty(__result))
            {
                return;
            }
            if (__result.IndexOf("energy_qidao", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            if (_cached != null)
            {
                __result = _cached;
                return;
            }

            foreach (var rel in Candidates)
            {
                var p = MegaCrit.Sts2.Core.Helpers.ImageHelper.GetImagePath(rel);
                if (!string.IsNullOrEmpty(p) && ResourceLoader.Exists(p))
                {
                    _cached = p;
                    __result = p;
                    GD.Print($"[能量图标] energy_qidao 缺图 → {p}");
                    return;
                }
            }
            GD.Print("[能量图标] energy_qidao 缺图，本体候选也没探到");
        }
        catch (Exception)
        {
            // 只做美化，失败不影响出牌
        }
    }
}