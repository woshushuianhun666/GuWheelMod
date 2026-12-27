// 「无极搜索」遗物九件（2026-12-02 用户需求，选"9 件一一对应"）
//
// ── 需求口径 ──
//   一到九转各一件「X转无极搜索」遗物，与九档 BUFF 一一对应。
//   效果：佩戴**对应档位**的遗物后，无极搜索不再锁玩家自己的牌（怪物侧照旧）。
//   这与 BUFF 文件里 ShouldPlay 的"闸门三"配套（GuWujiSearch.cs）。
//
// ── ★为何"一一对应"取等号而不是"大于等于" ──
//   用户原话是「一转到九转无极搜索，要注册对应 BUFF 表」，遗物按同一档对应该档，
//   语义最直白：身上挂几转 BUFF，就要戴几转遗物才免疫。
//   ⚠ 若后续想改成"高档遗物覆盖低档"，只改 IsUnlocked 里的比较符即可（一处）。
//   本条属实现选择，已在回复里向用户标注待确认。
//
// ── 图标 ──
//   ⚠ 不复用同一张图：交接文档第 3 条风险就是"15 件成尊遗物共用一张图标，玩家无法区分"。
//   这里每件用各自的 IconBaseName（gu_wuji_search_1 .. _9），对应
//   images/relics/gu_wuji_search_N.png，共 9 张，需一并导入并重导 pck。
//   若某张 png 缺失，本体 AtlasTexture 取不到图会显示占位图（不崩），但表现上是空图标。
//
// ── 入池 ──
//   ⚠ 必须进遗物池：RelicModel.Pool 用 ModelDb.AllRelicPools.First(...)，
//   悬停一次就抛「Sequence contains no matching element」，表现为黑屏（第 28/37 轮踩过的坑）。
//   本模组的池由 GuRelicPoolPatch.PatchConcrete 动态给各角色 GenerateAllRelics 装 Postfix，
//   所以新遗物只要①带 [RelicPoolInjection] 语义被它扫到、②或显式进 GuRelicWujiSearchInjectPatch。
//   为不改动既有注入逻辑，这里单独走 GuRelicWujiSearchInjectPatch 追加（见本文件下半部分）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 无极搜索遗物基类。子类只声明档位 <see cref="Tier"/>，
/// "佩戴即免锁"的判定由 <see cref="IsUnlocked"/> 统一提供，BUFF 侧只调这一个入口。
/// </summary>
public abstract class GuWujiSearchRelic : RelicModel
{
    /// <summary>
    /// 九件统一按稀有遗物投放。
    /// ⚠ RelicModel.Rarity 是 abstract（RelicModel.cs:174），必须在基类给出实现，
    ///   否则九个子类全部 CS0534。放基类只写一次，九件共用。
    /// 不用 Starter：Starter 会走初始遗物通道，等于开局白送免疫。
    /// </summary>
    public override RelicRarity Rarity => RelicRarity.Rare;

    /// <summary>本件遗物对应第几档无极搜索（1..9）。</summary>
    public abstract int Tier { get; }

    /// <summary>
    /// 该玩家是否已免疫"当前档位"的无极搜索。
    /// ⚠ BUFF 侧每次判牌都会调这里（热路径），故只做一次 Relics 线性扫，不建表、不反射。
    /// </summary>
    public static bool IsUnlocked(Player p, int lockTurn)
    {
        if (lockTurn <= 0) return false;
        try
        {
            var relics = p.Relics;
            if (relics is null) return false;
            for (int i = 0; i < relics.Count; i++)
            {
                if (relics[i] is GuWujiSearchRelic r && r.Tier == lockTurn && !relics[i].IsMelted)
                    return true;
            }
        }
        catch { }
        return false;
    }
}

// ── 九件遗物：类名即本地化键来源（GU_WUJI_SEARCH_1_RELIC …），改名要同步 relics.json ──
public sealed class GuWujiSearch1Relic : GuWujiSearchRelic { public override int Tier => 1; protected override string IconBaseName => "gu_wuji_search_1"; }
public sealed class GuWujiSearch2Relic : GuWujiSearchRelic { public override int Tier => 2; protected override string IconBaseName => "gu_wuji_search_2"; }
public sealed class GuWujiSearch3Relic : GuWujiSearchRelic { public override int Tier => 3; protected override string IconBaseName => "gu_wuji_search_3"; }
public sealed class GuWujiSearch4Relic : GuWujiSearchRelic { public override int Tier => 4; protected override string IconBaseName => "gu_wuji_search_4"; }
public sealed class GuWujiSearch5Relic : GuWujiSearchRelic { public override int Tier => 5; protected override string IconBaseName => "gu_wuji_search_5"; }
public sealed class GuWujiSearch6Relic : GuWujiSearchRelic { public override int Tier => 6; protected override string IconBaseName => "gu_wuji_search_6"; }
public sealed class GuWujiSearch7Relic : GuWujiSearchRelic { public override int Tier => 7; protected override string IconBaseName => "gu_wuji_search_7"; }
public sealed class GuWujiSearch8Relic : GuWujiSearchRelic { public override int Tier => 8; protected override string IconBaseName => "gu_wuji_search_8"; }
public sealed class GuWujiSearch9Relic : GuWujiSearchRelic { public override int Tier => 9; protected override string IconBaseName => "gu_wuji_search_9"; }

// ── 入池：不另建补丁，并入既有 GuRelicPoolPatch.Postfix ──
//
// 本文件曾经自带一个 GuRelicWujiSearchInjectPatch，已删除，原因两条：
//   ① 重复挂载：GuRelicPoolPatch.PatchConcrete（ModEntry 在 RestoreStartRelics 分支里调用）
//      已经给各角色池的 GenerateAllRelics 装了 Postfix 并往里追加遗物，再叠一个 Postfix
//      等于同一方法挂两次，白拿风险。
//   ② ★形参类型写错：本体 GenerateAllRelics 返回的是 **IEnumerable<RelicModel>**
//      （GuRelicRegisterPatch.cs:121 那个已验证的 Postfix 即为证据），
//      我当时写的是 `ref RelicModel[]` —— 正是 GuColorlessInjectPatch 注释里警告过的坑：
//      形参与返回类型不一致 ⇒ Harmony Patching exception ⇒ 注入静默失效，只留一行日志。
//
// 所以九件的 Add 调用统一写进 GuRelicRegisterPatch.cs 的 GuRelicPoolPatch.Postfix 清单末尾。
// ⚠ 遗物**必须**进池：RelicModel.Pool 用 ModelDb.AllRelicPools.First(...)，
//   取不到池会抛「Sequence contains no matching element」，鼠标悬停即黑屏（第22/37轮踩过）。
