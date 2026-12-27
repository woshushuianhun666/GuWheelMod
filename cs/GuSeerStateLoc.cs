// GuSeerStateLoc.cs —— 自建状态的标题与描述注入（R753，2026-12-24）
//
// 与 GuLocInject / GuSeerPowerLoc 同一套手法：运行时 LocTable.MergeWith，零 pck 改动。
// 键名规则照本体 StringHelper.Slugify(类名)：GuSeerLiudianPower → GU_SEER_LIUDIAN_POWER。
// 描述统一写「只累计层数」，不编造不存在的结算。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerStateLoc
{
    private const string Tag = "[自建状态loc] ";
    private const string Probe = "GU_SEER_LIUDIAN_POWER.title";

    private static readonly System.Collections.Generic.Dictionary<string, string> Powers = new()
    {
        ["GU_SEER_LIUDIAN_POWER.title"] = "道痕·流电",
        ["GU_SEER_LIUDIAN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_LEIJIE_POWER.title"] = "道痕·雷解",
        ["GU_SEER_LEIJIE_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_DUOLUO_POWER.title"] = "道痕·堕落",
        ["GU_SEER_DUOLUO_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_QIDIAN_POWER.title"] = "道痕·契点",
        ["GU_SEER_QIDIAN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_CHANGCI_POWER.title"] = "道痕·唱词",
        ["GU_SEER_CHANGCI_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_MORAN_POWER.title"] = "道痕·墨染",
        ["GU_SEER_MORAN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_XIANZHI_POWER.title"] = "道痕·先制",
        ["GU_SEER_XIANZHI_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_SUDU_POWER.title"] = "道痕·速度",
        ["GU_SEER_SUDU_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_JUEKE_POWER.title"] = "道痕·爵刻",
        ["GU_SEER_JUEKE_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_XUE_DUN_POWER.title"] = "道痕·神王血盾",
        ["GU_SEER_XUE_DUN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_XUE_QI_POWER.title"] = "道痕·神王血契",
        ["GU_SEER_XUE_QI_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_XULI_POWER.title"] = "道痕·蓄力",
        ["GU_SEER_XULI_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_YINJI_POWER.title"] = "道痕·致命印记",
        ["GU_SEER_YINJI_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_LIEHEN_POWER.title"] = "道痕·致命裂痕",
        ["GU_SEER_LIEHEN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_TAITAN_POWER.title"] = "道痕·泰坦之灵",
        ["GU_SEER_TAITAN_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_JIN_HUO_POWER.title"] = "道痕·金火",
        ["GU_SEER_JIN_HUO_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_LAN_HUO_POWER.title"] = "道痕·蓝火",
        ["GU_SEER_LAN_HUO_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_LV_HUO_POWER.title"] = "道痕·绿火",
        ["GU_SEER_LV_HUO_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
        ["GU_SEER_ZI_HUO_POWER.title"] = "道痕·紫火",
        ["GU_SEER_ZI_HUO_POWER.description"] = "本能力只累计层数；层数高低由施加方读取，本体不做额外结算。",
    };

    /// <summary>幂等注入；LocManager 未就绪时直接返回，等下一次调用。</summary>
    internal static void EnsureInjected()
    {
        try
        {
            LocManager? lm = LocManager.Instance;
            if (lm is null) return;
            if (LocString.Exists("powers", Probe)) return;
            lm.GetTable("powers").MergeWith(Powers);
            GD.Print(Tag + "补 " + Powers.Count + " 条 powers 键，生效=" + LocString.Exists("powers", Probe));
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "注入失败: " + e.GetType().Name + " " + e.Message);
        }
    }
}
