// 卡面倾斜（Card Tilt）—— 移植自「星宿仙尊」的卡面工艺，去掉其专属美术与主题逻辑，
// 只保留可复用的三件事：Transform2D 伪 3D 投影、深度分层视差、视角驱动反光。
//
// 设计约定：
// 1. 不替换任何原版贴图/边框，只改变换与材质参数 —— 换卡面美术时不会和本组件打架。
// 2. 全程 try/catch 兜底，任何一张卡的视觉异常都不允许影响出牌、结算。
// 3. CardTiltSettings.StaticCardArt 打开后立刻回正并停止跟手（无障碍/减少晕动）。
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace GuZhenRen.UI.CardTilt;

/// <summary>卡面倾斜的可调参数。运行期改这些值，下一帧生效。</summary>
public static class CardTiltSettings
{
    /// <summary>true = 卡面静止（不跟鼠标倾斜、不反光），保留分层样式。</summary>
    public static bool StaticCardArt;

    /// <summary>只对这些卡生效；返回 false 的卡保持原样。</summary>
    public static Func<CardModel, bool>? AppliesTo;

    /// <summary>偏航系数（rad / 归一化单位），0.48 ≈ 单侧最大 27.5°。</summary>
    public static float YawGain = 0.48f;
    /// <summary>俯仰系数，0.32 ≈ 单侧最大 18.3°。</summary>
    public static float PitchGain = 0.32f;
    /// <summary>静息偏航角（rad），负值让卡像平放桌面、朝右前方。</summary>
    public static float YawRest = -0.12f;
    /// <summary>静息俯仰角（rad）。</summary>
    public static float PitchRest = -0.06f;

    /// <summary>文本层浮空深度（像素）。0 = 与卡面同层，44 = 明显分层。</summary>
    public static float TextDepth = 44f;
    /// <summary>透视焦距，越大透视越弱。</summary>
    public static float FocalLength = 1000f;

    /// <summary>跟手平滑速度（越大越跟手）。</summary>
    public static float FollowSpeed = 12f;

    /// <summary>反光强度（0 关闭）。</summary>
    public static float FoilStrength = 0.20f;
    /// <summary>高稀有度卡的反光强度。</summary>
    public static float FoilStrengthRare = 0.42f;

    /// <summary>反光着色器路径；不存在时自动跳过反光，只保留倾斜。</summary>
    public static string FoilShaderPath = "res://GuZhenRen/ui/card-tilt/card-foil.gdshader";

    /// <summary>是否启用整个组件。</summary>
    public static bool Enabled = true;
}

/// <summary>给一张 NCard 挂上倾斜装置；NCard 被复用/回收时自动还原。</summary>
internal sealed class CardTiltRig
{
    private static readonly ConditionalWeakTable<NCard, CardTiltRig> Rigs = new();

    private readonly NCard _card;
    private readonly Control _container;

    private readonly Node2D _assembly = new() { Name = "GuCardTiltAssembly" };
    private readonly Node2D _title = new() { Name = "GuCardTiltTitlePlane" };
    private readonly Node2D _rules = new() { Name = "GuCardTiltRulesPlane" };

    private readonly List<CanvasItem> _ownSurfaces = new();
    private readonly Dictionary<CanvasItem, Material?> _originalMaterials = new();

    private ShaderMaterial? _foil;
    private readonly List<string> _foilNodes = new()
    {
        "Frame", "PortraitBorder", "TitleBanner", "EnergyIcon", "AncientBorder",
    };

    private bool _built;
    private bool _enabled;
    private bool _hooked;
    private SceneTree? _tree;

    private Vector2 _view;
    private float _lift;
    private Vector2 _lastFoil = new(float.MaxValue, 0f);

    private static readonly Rect2 HoverRect = new(-163f, -227f, 327f, 449f);
    private static readonly Rect2 TitleRect = new(-139f, -197f, 278f, 52f);
    private static readonly Rect2 RulesRect = new(-130f, 6f, 260f, 178f);

    private CardTiltRig(NCard card, Control container)
    {
        _card = card;
        _container = container;
    }

    internal static CardTiltRig For(NCard card)
    {
        var rig = Rigs.GetValue(card, c =>
        {
            var container = c.GetNodeOrNull<Control>("%CardContainer");
            return new CardTiltRig(c, container!);
        });
        return rig;
    }

    internal bool HasContainer => _container != null;

    // ---------------- 构建 ----------------

    private void Build()
    {
        if (_built || _container == null) return;
        _built = true;

        // 原卡子节点整体搬进 assembly，保留全局变换，否则会跳到左上角
        var children = new List<Node>();
        foreach (var child in _container.GetChildren()) children.Add(child);
        _container.AddChild(_assembly);
        foreach (var child in children) child.Reparent(_assembly, true);

        _assembly.AddChild(_rules);
        _assembly.AddChild(_title);
        AddPlate(_title, TitleRect);
        AddPlate(_rules, RulesRect);

        Move(_title, "TitleBanner", "TitleLabel", "EnergyIcon", "EnergyLabel", "UnplayableEnergyIcon");
        Move(_rules, "TypePlaque", "TypeLabel", "DescriptionLabel");

        var shader = ResourceLoader.Exists(CardTiltSettings.FoilShaderPath)
            ? GD.Load<Shader>(CardTiltSettings.FoilShaderPath)
            : null;
        if (shader != null)
        {
            _foil = new ShaderMaterial { Shader = shader };
        }
    }

    private void AddPlate(Node2D plane, Rect2 bounds)
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.012f, 0.016f, 0.024f, 0.30f),
            BorderColor = new Color(0.75f, 0.70f, 0.58f, 0.12f),
            BorderWidthTop = 0,
            BorderWidthBottom = 0,
            ShadowColor = new Color(0f, 0f, 0f, 0.16f),
            ShadowSize = 3,
            ShadowOffset = new Vector2(-2f, 4f),
            CornerRadiusTopLeft = 2,
            CornerRadiusTopRight = 2,
            CornerRadiusBottomLeft = 2,
            CornerRadiusBottomRight = 2,
        };
        var panel = new Panel
        {
            Name = "GuTiltGlass",
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        panel.AddThemeStyleboxOverride("panel", style);
        plane.AddChild(panel);
        _ownSurfaces.Add(panel);
    }

    private void Move(Node2D plane, params string[] names)
    {
        foreach (var name in names)
        {
            var node = _card.GetNodeOrNull<Control>("%" + name);
            if (node != null && !plane.IsAncestorOf(node)) node.Reparent(plane, true);
        }
    }

    // ---------------- 应用 / 还原 ----------------

    internal void Apply(CardModel model)
    {
        Build();
        if (_foil != null)
        {
            var rare = (int)model.Rarity >= 5;
            foreach (var name in _foilNodes)
            {
                var node = _card.GetNodeOrNull<CanvasItem>("%" + name);
                if (node == null) continue;
                if (!_originalMaterials.ContainsKey(node)) _originalMaterials[node] = node.Material;
                node.Material = _foil;
            }
            _foil.SetShaderParameter("foil_strength",
                rare ? CardTiltSettings.FoilStrengthRare : CardTiltSettings.FoilStrength);
            _foil.SetShaderParameter("surface_opacity", 1.0f);
        }

        foreach (var surface in _ownSurfaces) surface.Visible = true;
        _enabled = true;
        Hook();
        UpdateView();
    }

    internal void Restore()
    {
        foreach (var kv in _originalMaterials)
        {
            if (GodotObject.IsInstanceValid(kv.Key)) kv.Key.Material = kv.Value;
        }
        _originalMaterials.Clear();

        foreach (var surface in _ownSurfaces) surface.Visible = false;
        _enabled = false;
        _lift = 0f;
        _view = Vector2.Zero;
        _assembly.Transform = Transform2D.Identity;
        _title.Transform = Transform2D.Identity;
        _rules.Transform = Transform2D.Identity;
        Unhook();
    }

    private void Hook()
    {
        if (_hooked || !_card.IsInsideTree()) return;
        _tree = _card.GetTree();
        if (_tree != null)
        {
            _tree.ProcessFrame += UpdateView;
            _hooked = true;
        }
    }

    private void Unhook()
    {
        if (!_hooked) return;
        if (GodotObject.IsInstanceValid(_tree)) _tree!.ProcessFrame -= UpdateView;
        _tree = null;
        _hooked = false;
    }

    // ---------------- 每帧 ----------------

    private void UpdateView()
    {
        if (!GodotObject.IsInstanceValid(_card))
        {
            Unhook();
            return;
        }
        if (!_enabled || !_card.IsVisibleInTree() || _container == null) return;

        var staticMode = CardTiltSettings.StaticCardArt;
        var cursor = staticMode ? Vector2.Zero : _container.GetLocalMousePosition();
        var delta = (float)_card.GetProcessDeltaTime();

        var inside = !staticMode && HoverRect.HasPoint(cursor);
        var target = inside
            ? new Vector2(
                Mathf.Clamp(cursor.X / 150f, -1f, 1f),
                Mathf.Clamp(cursor.Y / 211f, -1f, 1f))
            : Vector2.Zero;

        // 帧率无关的指数插值；delta 钳制防止卡顿后一帧甩飞
        var k = 1f - Mathf.Exp(-CardTiltSettings.FollowSpeed * Math.Min(delta, 0.1f));
        _view = _view.Lerp(target, k);
        _lift = Mathf.Lerp(_lift, inside ? 1f : 0f, k);
        if (_lift < 0.001f && !inside)          // 死区：必须真正归零，否则永远残留微变换
        {
            _lift = 0f;
            _view = Vector2.Zero;
        }

        _assembly.Transform = Project(0f);
        // 关键：父矩阵要反过来乘掉，否则位移叠加两次
        var plane = _assembly.Transform.AffineInverse() * Project(CardTiltSettings.TextDepth);
        _title.Transform = plane;
        _rules.Transform = plane;

        if (_foil != null)
        {
            var foil = new Vector2(
                Mathf.Clamp(cursor.X / 300f, -1f, 1f),
                Mathf.Clamp(cursor.Y / 422f, -1f, 1f));
            if (foil.DistanceSquaredTo(_lastFoil) > 1e-5f)
            {
                _lastFoil = foil;
                _foil.SetShaderParameter("view_direction", foil);
            }
        }
    }

    /// <summary>把 (view, depth) 投影成一个 2D 仿射矩阵：横压 + 纵压 + 斜切 + 视差。</summary>
    private Transform2D Project(float depth)
    {
        var yaw = _view.X * CardTiltSettings.YawGain + CardTiltSettings.YawRest;
        var pitch = -_view.Y * CardTiltSettings.PitchGain + CardTiltSettings.PitchRest;
        var focal = CardTiltSettings.FocalLength;
        var k = focal / (focal - depth);

        var xAxis = new Vector2(Mathf.Cos(yaw), 0f) * k;
        var yAxis = new Vector2(Mathf.Sin(yaw) * Mathf.Sin(pitch), Mathf.Cos(pitch)) * k;
        var origin = new Vector2(Mathf.Sin(yaw) * Mathf.Cos(pitch), -Mathf.Sin(pitch)) * depth;
        return new Transform2D(xAxis, yAxis, origin);
    }
}

/// <summary>挂在 NCard 的三个刷新点后：视觉重建、换模型、换铭牌。</summary>
[HarmonyPatch]
internal static class CardTiltPatch
{
    private static string? _warned;

    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "UpdateVisuals", "Reload", "UpdateTypePlaque" })
        {
            var m = AccessTools.Method(typeof(NCard), name);
            if (m != null) yield return m;
        }
    }

    private static void Postfix(NCard __instance)
    {
        if (!CardTiltSettings.Enabled) return;
        if (!__instance.IsNodeReady() || __instance.Model == null) return;

        try
        {
            var applies = CardTiltSettings.AppliesTo?.Invoke(__instance.Model) ?? true;
            if (applies)
            {
                var rig = CardTiltRig.For(__instance);
                if (rig.HasContainer) rig.Apply(__instance.Model);
            }
            else
            {
                // 换回不归本组件管的卡：必须还原，NCard 是复用的
                var rig = CardTiltRig.For(__instance);
                rig.Restore();
            }
        }
        catch (Exception e)
        {
            var key = e.GetType().Name + ":" + e.Message;
            if (_warned != key)          // 同一条错误只报一次，避免刷屏拖慢战斗
            {
                _warned = key;
                GD.PushWarning("[CardTilt] skipped: " + key);
            }
        }
    }
}