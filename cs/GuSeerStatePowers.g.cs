// GuSeerStatePowers.g.cs —— 全量遗物引用的「自建状态」（R753，2026-12-24）
//
// 为什么要有这一层：893 条遗物里有一批动作是「获得 / 施加 N 层〈某状态〉」，而这些状态
// 本体没有同名 Power（流电、雷解、堕落、契点、唱词、墨染、先制、速度、爵刻、神王血盾、
// 神王血契、蓄力、致命印记、致命裂痕、泰坦之灵）。此前这类条目全部落到「真无动作」。
//
// 做法：每个状态各建一个 GuDaoHenBuffPowerBase 子类，Effect 一律 Marker——
//   · 层数、悬停标题、描述都能正常显示（真记账）；
//   · 不复刻来源模组那套状态结算（本体没有对应钩子，硬翻译只会翻出永远不成立的分支）；
//   · 具体机制留给消费方，描述里已写明「只累计层数」。
//
// 标题与描述在 GuSeerStateLoc.cs 里用本体的 LocTable.MergeWith 注入，不改 pck。
#nullable enable
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道痕·流电（自建状态，只累计层数）。</summary>
public sealed class GuSeerLiudianPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·雷解（自建状态，只累计层数）。</summary>
public sealed class GuSeerLeijiePower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·堕落（自建状态，只累计层数）。</summary>
public sealed class GuSeerDuoluoPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·契点（自建状态，只累计层数）。</summary>
public sealed class GuSeerQidianPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·唱词（自建状态，只累计层数）。</summary>
public sealed class GuSeerChangciPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·墨染（自建状态，只累计层数）。</summary>
public sealed class GuSeerMoranPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·先制（自建状态，只累计层数）。</summary>
public sealed class GuSeerXianzhiPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·速度（自建状态，只累计层数）。</summary>
public sealed class GuSeerSuduPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·爵刻（自建状态，只累计层数）。</summary>
public sealed class GuSeerJuekePower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·神王血盾（自建状态，只累计层数）。</summary>
public sealed class GuSeerXueDunPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·神王血契（自建状态，只累计层数）。</summary>
public sealed class GuSeerXueQiPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·蓄力（自建状态，只累计层数）。</summary>
public sealed class GuSeerXuliPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·致命印记（自建状态，只累计层数）。</summary>
public sealed class GuSeerYinjiPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·致命裂痕（自建状态，只累计层数）。</summary>
public sealed class GuSeerLiehenPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·泰坦之灵（自建状态，只累计层数）。</summary>
public sealed class GuSeerTaitanPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}


/// <summary>道痕·金火（自建状态，只累计层数）。</summary>
public sealed class GuSeerJinHuoPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·蓝火（自建状态，只累计层数）。</summary>
public sealed class GuSeerLanHuoPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·绿火（自建状态，只累计层数）。</summary>
public sealed class GuSeerLvHuoPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>道痕·紫火（自建状态，只累计层数）。</summary>
public sealed class GuSeerZiHuoPower : GuDaoHenBuffPowerBase
{
    protected override GuDaoHenEffect Effect => GuDaoHenEffect.Marker;
}

/// <summary>
/// 把「全量遗物」里的自建状态 tag 落到上面对应的类。
/// 引擎 NamedPower 的 default 分支调这里；本体的 10 个同名 Power 仍走原来的 case。
/// </summary>
internal static class GuSeerStatePowers
{
    public static async Task Apply(PlayerChoiceContext ctx, Creature t, string tag, int amount, Creature? self)
    {
        switch (tag)
        {
            case "Liudian": await PowerCmd.Apply<GuSeerLiudianPower>(ctx, t, amount, self, null, false); break;
            case "Leijie": await PowerCmd.Apply<GuSeerLeijiePower>(ctx, t, amount, self, null, false); break;
            case "Duoluo": await PowerCmd.Apply<GuSeerDuoluoPower>(ctx, t, amount, self, null, false); break;
            case "Qidian": await PowerCmd.Apply<GuSeerQidianPower>(ctx, t, amount, self, null, false); break;
            case "Changci": await PowerCmd.Apply<GuSeerChangciPower>(ctx, t, amount, self, null, false); break;
            case "Moran": await PowerCmd.Apply<GuSeerMoranPower>(ctx, t, amount, self, null, false); break;
            case "Xianzhi": await PowerCmd.Apply<GuSeerXianzhiPower>(ctx, t, amount, self, null, false); break;
            case "Sudu": await PowerCmd.Apply<GuSeerSuduPower>(ctx, t, amount, self, null, false); break;
            case "Jueke": await PowerCmd.Apply<GuSeerJuekePower>(ctx, t, amount, self, null, false); break;
            case "XueDun": await PowerCmd.Apply<GuSeerXueDunPower>(ctx, t, amount, self, null, false); break;
            case "XueQi": await PowerCmd.Apply<GuSeerXueQiPower>(ctx, t, amount, self, null, false); break;
            case "Xuli": await PowerCmd.Apply<GuSeerXuliPower>(ctx, t, amount, self, null, false); break;
            case "Yinji": await PowerCmd.Apply<GuSeerYinjiPower>(ctx, t, amount, self, null, false); break;
            case "Liehen": await PowerCmd.Apply<GuSeerLiehenPower>(ctx, t, amount, self, null, false); break;
            case "Taitan": await PowerCmd.Apply<GuSeerTaitanPower>(ctx, t, amount, self, null, false); break;
            case "JinHuo": await PowerCmd.Apply<GuSeerJinHuoPower>(ctx, t, amount, self, null, false); break;
            case "LanHuo": await PowerCmd.Apply<GuSeerLanHuoPower>(ctx, t, amount, self, null, false); break;
            case "LvHuo": await PowerCmd.Apply<GuSeerLvHuoPower>(ctx, t, amount, self, null, false); break;
            case "ZiHuo": await PowerCmd.Apply<GuSeerZiHuoPower>(ctx, t, amount, self, null, false); break;
            default: GD.PrintErr("[全量遗物] 自建状态未映射: " + tag); break;
        }
    }
}
