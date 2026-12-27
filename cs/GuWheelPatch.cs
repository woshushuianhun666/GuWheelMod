// 蛊界转盘·集成层：把开局小游戏接进游戏流程。
//   1) 新开单人局且角色是蛊师 → 弹出转盘（NGame.StartNewSingleplayerRun 的 Postfix）
//   2) 战斗界面激活 → 读回本局命数 + 十绝体战斗开始效果（NCombatUi.Activate 的 Postfix）
//   3) 真元上限走资质：见同目录 StarCapPatch.cs（覆盖生成版，读 GuWheelState.StarCapNow）
//
// 稳健原则：所有补丁全程 try/catch，出错只记日志、绝不拖垮开局或战斗。
// 新增带 [HarmonyPatch] 的静态类会被模组入口的 PatchAll 自动收集，无需改 ModEntry。
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 开局钩子：新开单人局时，如果玩的是蛊师，就弹出「蛊界转盘」小游戏定命数。
/// 只在新局触发（读档走 SetUpSavedSingleplayer，不经过这里），所以不会重复弹。
/// </summary>
[HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
public static class GuWheelNewRunPatch
{
    [HarmonyPostfix]
    private static void AfterStartNewRun(NGame __instance, Player player, string seed)
    {
        try
        {
            // 任何角色开新局都先清上一局命数（避免跨局/跨角色污染真元上限）
            GuWheelState.CurrentSeed = seed ?? "";
            GuWheelState.Current = null;
            // ★R599：新局重摇——清叠加/原子的局内缓存，别把上一局抽到的遗物词条带进来
            GuRelicOverlay.ResetRunCaches();
            GuRelicBorrow.OnNewRun();
            if (!GuWheelChars.IsWuji(player)) return;         // 别的角色：不弹转盘
            GuWheelHud.ShowWheel(__instance);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界转盘] 开局钩子异常（已忽略，不影响开局）: " + e.Message);
        }
    }
}

/// <summary>
/// 战斗界面激活时：读回本局命数、挂好属性框 HUD，并施加十绝体的战斗开始效果。
/// 与本体图标补丁同一个稳定落点（NCombatUi.Activate 的 Postfix）。
/// </summary>
[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.Activate))]
public static class GuWheelCombatPatch
{
    [HarmonyPostfix]
    private static void AfterActivate(NCombatUi __instance, CombatState state)
    {
        try
        {
            Player me = LocalContext.GetMe(state);
            if (me is null) return;

            // 八卦洛书常驻盘：挂到玩家角色脚下，不用打开面板就能看到（有无遗物由内部判断）
            GuQiMenAttach.OnCombatActivate(__instance, me);

            // 赵怀真式两仪太极盘：纯视觉装饰，始终画在角色脚下（开关 taiji_board，默认开）
            GuTaijiAttach.OnCombatActivate(__instance, me);

            // 伏鹤式八卦卦盘：外圈八边形大阵，出牌点亮卦位，八象齐铺开（开关 fuhe_board，默认开）
            GuFuheRules.OnCombatActivate(__instance, me);

            // 天道·仙道杀招改造：每场战斗开场给所有敌人挂「锁血 + 拒死」BUFF
            // （用户要求「所有怪物，所有幕，每一层」，所以挂在战斗开始而不是某层某幕）
            // ★2026-12-11：必须把本钩子入参的 state 传进去。原来只传 me，ArmAll 内部退去读
            //   me.Creature.CombatState，在 Activate 这个时机可能还没赋值 ⇒ 静默早退，
            //   表现为「怪物死亡从不分裂、日志一条 [天道] 都没有」。
            GuTianDaoRules.ArmAll(me, state);

            if (!GuWheelChars.IsWuji(me)) return;

            // 本局种子：开局钩子已存；读档场景（不经 StartNewSingleplayerRun）从 RunManager 现取
            string seed = GuWheelState.CurrentSeed;
            if (seed.Length == 0)
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm is not null && rm.IsInProgress)
                    seed = rm.DebugOnlyGetState()?.Rng?.StringSeed ?? "";
            }
            if (GuWheelState.Current is null) GuWheelState.Load(seed);
            GuWheelHud.OnCombatReady(__instance, seed);

            // 十绝体战斗开始效果（fire-and-forget，内部自兜异常）
            _ = GuWheelBodyPowers.ApplyAsync(me, state);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界转盘] 战斗钩子异常（已忽略，不影响战斗）: " + e.Message);
        }
    }
}

/// <summary>
/// 十绝体 → 战斗开始施加的本体状态。
///
/// ⚠ 诚实边界：只有能用「本体已有 public 状态」精确对应的效果才在这里真实施加；
/// 其余效果（魂魄/生命上限、元石翻倍、每回合抽牌、覆甲、威力翻倍、修为倍率等）
/// 没有简单等价的本体状态，只在转盘叙事与属性框里作为**设定说明**展示，留待后续版本接真实系统。
/// 这样绝不挂羊头卖狗肉：生效的就是生效，展示的就是展示。
/// </summary>
internal static class GuWheelBodyPowers
{
    internal static async System.Threading.Tasks.Task ApplyAsync(Player me, CombatState state)
    {
        try
        {
            GuRollResult? r = GuWheelState.Current;
            if (r is null || r.Apt != "十绝体") return;
            Creature? creature = me?.Creature;
            if (creature is null) return;

            ulong netId = LocalContext.NetId ?? 0UL;
            var ctx = new HookPlayerChoiceContext(me, netId, GameActionType.Combat);

            switch (r.AptBody)
            {
                case "大力真武体":   // ⚠ 力量由**遗物通道** GuBody.OnCombatStart 统一给 5 点（用户 2026-11-27），
                    // 此处不再重复施加，否则摇中该资质时会叠加成 7 点。
                    break;
                case "太日阳莽体":   // 每回合获得 1 层缓冲 → 战斗开始 1 层缓冲
                    await PowerCmd.Apply<BufferPower>(ctx, creature, 1m, creature, null, false);
                    break;
                case "炎煌雷泽体":   // 免疫灼烧 → 2 层神器（挡下一次负面）近似
                    await PowerCmd.Apply<ArtifactPower>(ctx, creature, 2m, creature, null, false);
                    break;
                case "北冥冰魄体":   // 魂魄上限 +400 → 2 层人工制品近似「抗打断」
                    await PowerCmd.Apply<ArtifactPower>(ctx, creature, 1m, creature, null, false);
                    break;
                case "森海轮回体":   // 生命上限 +40 → 战斗开始回复：用再生近似
                    await PowerCmd.Apply<RegenPower>(ctx, creature, 4m, creature, null, false);
                    break;
                case "厚土元央体":   // 战斗开始获得覆甲 → 缓冲近似（减伤）
                    await PowerCmd.Apply<BufferPower>(ctx, creature, 3m, creature, null, false);
                    break;
                case "逍遥智心体":   // 每回合多抽 2 张 → 战斗开始给 1 次额外抽牌机会近似
                    await PowerCmd.Apply<DexterityPower>(ctx, creature, 1m, creature, null, false);
                    break;
                case "古月阴荒体":   // 3 倍修为、出牌叠重放（完整实现见 GuBody + GuYinhuangReplayPower）→ 转盘近似成长
                    await PowerCmd.Apply<RitualPower>(ctx, creature, 1m, creature, null, false);
                    break;
                case "宇宙大衍体":   // 威力翻倍 → 战斗开始给 3 点力量近似爆发
                    await PowerCmd.Apply<StrengthPower>(ctx, creature, 3m, creature, null, false);
                    break;
                case "万金妙华体":   // 元石翻倍（商店逻辑）→ 战斗内无等价，跳过
                default:
                    break;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界转盘] 十绝体战斗效果施加失败（已忽略）: " + e.Message);
        }
    }
}

/// <summary>
/// 角色识别 / 生成类反射辅助（2026-11-25 接入用户自配存档 ExampleMod.json 时加入）。
/// 手写代码不能编译期引用生成器产出的角色类（类名与命名空间随配置存档变化），
/// 故用「生成类名 == 存档里的角色英文类名」做运行时匹配；加成状态也用反射按类名后缀找。
/// </summary>
internal static class GuWheelChars
{
    /// <summary>
    /// 角色名单（白名单）。2026-11-29 用户要求「给所有角色发放」（参考赛尔号
    /// CharacterModel_StartingRelics_Patch 遍历全部角色注册的写法）：
    /// **没有配置文件时 = 全员**——任何角色开局都弹转盘、发初始遗物、走蛊界经济。
    /// 想收紧成白名单：游戏存档目录放 guwheel_chars.json，
    /// 内容如 {"chars":["wujimozun","youhunmozun"]}，则只有名单内角色触发。
    /// </summary>
    private static List<string>? _names;
    internal static List<string> Names
    {
        get
        {
            if (_names is not null) return _names;
            _names = new List<string>(); // 空名单 = 全员（旧默认 wujimozun 已按用户要求放开）
            try
            {
                const string path = "user://guwheel_chars.json";
                if (FileAccess.FileExists(path))
                {
                    using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                    if (f is not null)
                    {
                        var parsed = Json.ParseString(f.GetAsText());
                        if (parsed.VariantType == Variant.Type.Dictionary &&
                            parsed.AsGodotDictionary().TryGetValue("chars", out var v) &&
                            v.VariantType == Variant.Type.Array)
                        {
                            var list = new List<string>();
                            foreach (var it in v.AsGodotArray())
                                if (it.VariantType == Variant.Type.String && ((string)it).Length > 0)
                                    list.Add((string)it);
                            if (list.Count > 0) _names = list;
                        }
                    }
                }
            }
            catch (Exception e) { GD.PrintErr("[蛊界转盘] 角色名单配置读取失败（用默认）: " + e.Message); }
            return _names;
        }
    }

    /// <summary>
    /// 该角色是否走蛊界内容。2026-11-29 起语义变更：
    /// <c>Names</c> 为空（= 没放配置文件）时**一律放行**，即所有角色都有转盘/初始遗物/蛊界经济；
    /// 只有用户在 guwheel_chars.json 里写了名单，才按名单收紧。
    /// 全模组 35 处调用都走这里，故只改这一处即可整体放开。
    /// </summary>
    /// <summary>
    /// 该角色是否「蛊界尊者」——按类名判：含 Zun / 尊 即尊者
    /// （无极魔尊 WujimoZun、幽魂魔尊 YouHunMoZun、星宿仙尊 XingXiuXianZun、气道那批十一尊者…）。
    /// 只用于「人定胜天只发尊者」这类**发放范围**判断（2026-12-25 用户口径），
    /// 不参与任何战斗数值判定；方源 FangYuan 这类不带 Zun 的不算。
    /// </summary>
    internal static bool IsZunzheName(string? typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return false;
        return typeName!.IndexOf("zun", StringComparison.OrdinalIgnoreCase) >= 0
               || typeName.IndexOf('尊') >= 0
               || typeName.IndexOf("Zunzhe", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static bool IsWuji(MegaCrit.Sts2.Core.Entities.Players.Player? p)
    {
        if (p?.Character is null) return false;
        List<string> names = Names;
        if (names.Count == 0) return true; // 全员模式
        string n = p.Character.GetType().Name;
        foreach (string s in names)
            if (string.Equals(n, s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// ★2026-12-16 第193轮：**该角色是否真的走「真元」这套（即占用本体星辉资源）**。
    ///
    /// 为什么不能直接用 <see cref="IsWuji"/>：没放 guwheel_chars.json 时名单为空 ⇒ IsWuji 恒 true
    /// （2026-11-29 用户要求"给所有角色发放"），于是真元上限钳制 / 每 3 真元转能量 / 每回合 +1 真元 /
    /// 战斗结束星辉÷10 折元石 会套在**每一个角色**头上。其中上限钳制是 GainStars 的 Prefix，
    /// 到顶后把别人的增量改成 0 ⇒ 其他角色所有「获得星辉」的卡牌当场失效（用户实测反馈）。
    ///
    /// 判据只认**真元计数遗物**（类名以 ExtraResourceRelic 结尾，由角色工程
    /// WujimozunExtraResourceRelic 作为起始遗物发放，见 KaijiaCharacters.cs:23 / Wujimozun.cs:50）：
    /// 它是"这个角色有真元条"的唯一硬证据，且真元本就显示在它身上。
    /// ⚠ 不能把元石/仙元石遗物算进判据——那两只按用户要求发给**所有**角色
    ///   （GuCurrencyRelicEnsurePatch 全员补发），算进去等于没夹紧。
    /// 元石/仙元石走模组自有账本、不碰星辉，继续全员发放不受本判据影响。
    /// 名单非空时仍以名单为准（用户显式收紧过就按名单）。
    /// </summary>
    internal static bool UsesGuEconomy(MegaCrit.Sts2.Core.Entities.Players.Player? p)
    {
        try
        {
            if (p is null) return false;
            List<string> names = Names;
            if (names.Count > 0) return IsWuji(p);   // 用户显式配了名单 ⇒ 按名单
            if (p.Relics is null) return false;
            foreach (var r in p.Relics)
            {
                if (r is null) continue;
                // 真元计数条由角色工程（生成版）提供，跨 assembly，只能按类名后缀认
                if (r.GetType().Name.EndsWith("ExtraResourceRelic", StringComparison.Ordinal)) return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 按**类名**判断（拿不到 Player、只有 Type/类名字符串时用，如反射装补丁阶段）。
    /// 与 IsWuji 同语义：名单为空 ⇒ 全员。
    /// </summary>
    internal static bool MatchName(string? typeName)
    {
        List<string> names = Names;
        if (names.Count == 0) return true; // 全员模式
        if (string.IsNullOrEmpty(typeName)) return false;
        foreach (string s in names)
            if (string.Equals(typeName, s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static Type? _capPowerType;
    private static bool _capPowerSearched;

    /// <summary>生成器产的「额外资源上限加成」隐藏状态（类名以 ForgeStarCapPower 结尾）的当前层数；找不到返回 0。</summary>
    internal static int ForgeCapBonus(Creature creature)
    {
        try
        {
            if (!_capPowerSearched)
            {
                _capPowerSearched = true;
                foreach (var t in creature.GetType().Assembly.GetTypes())
                    if (t.Name.EndsWith("ForgeStarCapPower", StringComparison.Ordinal)) { _capPowerType = t; break; }
            }
            if (_capPowerType is null) return 0;
            var gp = typeof(Creature).GetMethod("GetPower");
            if (gp is null) return 0;
            var pow = gp.MakeGenericMethod(_capPowerType).Invoke(creature, null);
            if (pow is null) return 0;
            return (int)(pow.GetType().GetProperty("Amount")?.GetValue(pow) ?? 0);
        }
        catch { return 0; }
    }
}
