// 蛊界·十大尊者遭遇战 + 进入 BOSS 池（第 25 轮）。
//
// 需求：把上一步写好的十尊者怪物真正塞进游戏流程，而不是只存在于模型库。
//
// 【本体硬事实（逐行核对）】
//   · EncounterModel.RoomType == RoomType.Boss 只是「分类」；
//     真正决定它会不会出现在地图上的是 **幕（ActModel）的 GenerateAllEncounters()**。
//     ActModel.AllBossEncounters（ActModel.cs:164）由 AllEncounters 过滤而来，
//     ActModel.cs:393 `_rooms.Boss = rng.NextItem(AllBossEncounters)` —— 只从**本幕**列表里抽。
//     ⇒ 全局注册的遭遇战**不会**自动进图（ModelDb.AllEncounters 只服务于图鉴/存档/调试台）。
//   · 故本文件用 Postfix 挂 `ActModel.GenerateAllEncounters`，把十尊者遭遇战追加到**最后一幕**，
//     既不破坏前两幕的平衡，也不再需要另写一个幕。
//   · BossNodePath 缺图是安全的：NBossMapPoint.cs:82 走 PreloadManager.Cache.GetAsset，
//     拿不到资源只是没有占位图，不抛异常（本体九个 Boss 全是 placeholder 路径）。
//
// 【只借思路，不复制】赛尔号遭遇战靠 RitsuLib 的 [RegisterEncounter]；
//   本体是程序集扫描 + 幕列表，我们照本体规矩来。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 单一入口：把十尊者的 BOSS 遭遇战追加进幕的遭遇战列表。
/// 单个 Postfix 覆盖全部十位，避免写十个几乎一样的类（也避免补丁白名单膨胀）。
/// </summary>
// ★★第 28 轮：挂载点从 `GenerateAllEncounters` 改成 `AllEncounters`。
//   原因（日志实证，必读）：`ActModel.GenerateAllEncounters()` 在本体是
//     `public abstract IEnumerable<EncounterModel> GenerateAllEncounters();   // ActModel.cs:285`
//   而 Harmony 补一个**抽象方法**会在 `CreateClassProcessor(t).Patch()` 阶段直接抛
//     `Patching exception in method abstract virtual ... ActModel::GenerateAllEncounters()`
//   → 整个补丁类被跳过 → 十尊者从来没进过 BOSS 池（用户实测「没有加入怪物池子」正是此因）。
//
//   本体真实调用链（ActModel.cs:144/:164/:393）：
//     AllEncounters      => _allEncounters ??= GenerateAllEncounters();   ← 非抽象属性，可补
//     AllBossEncounters  => _allBossEncounters ??= AllEncounters.Where(RoomType==Boss)
//     _rooms.Boss        = rng.NextItem(AllBossEncounters)
//   ⇒ 补 `AllEncounters` 的 getter 就够了，且**只在最后一次生成时写入**，
//     因为 `_allEncounters` 会被本体缓存，属性 getter 每次访问都会走补丁。
//     用 `_allBossEncounters` 判断是否已过 Boss 筛选：进 Boss 抽取时该字段已被赋值，
//     此时再改 `AllEncounters` 已无意义（Boss 列表已固化），故直接跳过，避免无谓开销。
[HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEncounters), MethodType.Getter)]
internal static class GuZunzheEncounterPatch
{
    /// <summary>重入闸门：补丁内部会碰 ModelDb / GuModSettings，防重入。</summary>
    private static bool _running;

    /// <summary>每个幕只打一次「BOSS 池接管」日志（getter 每帧都可能被读，不能刷屏）。</summary>
    private static readonly HashSet<string> _loggedActs = new();

    [HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
    {
        if (_running) return;
        _running = true;
        try
        {
            // 只在最后一幕追加（Index 最大者＝第 3 幕，本体 Glory.Index=2）
            // 用「所有幕里的最大 Index」而不是写死 2，换幕 mod（我方岔路幕）也能兼容。
            // ★★2026-12-14 第41轮：新增配置键 zunzhe_all_maps（默认 false）。
            //   用户口径：「尊者的怪物只会出现在我们蛊界地图的池子里，也可以给 MOD 加个设置，
            //   所有地图都会遇到尊者 BOSS」。⇒ 开 = 每一幕的 BOSS 池都能抽到尊者；
            //   关 = 沿用旧行为（只有最后一幕）。注：Boss 型遭遇战只会进 AllBossEncounters，
            //   不会混进普通怪物房，所以这里放宽到全部幕是安全的。
            // ★R673（用户 2026-12-22 拍板）：默认只在**蛊界地图第 2 幕到最后一幕**的 Boss 池出尊者，
            //   原版幕一律不出。allMaps=true 时才放开到全部幕（含原版）。
            bool isGuAct = __instance is GuWheelMod.GuTemplateAct && __instance.Index >= 1;
            bool allMaps = GuModSettings.ZunzheAllMaps;
            if (!allMaps && !isGuAct) return;

            // 开关默认开；想临时关掉改 user://gu_settings.json 里的 zunzhe_boss = false
            if (!GuModSettings.ZunzheBossEnabled) return;

            var extra = GuZunzheEncounterRegistry.All;
            if (extra.Count == 0) return;
            if (__result is null) { __result = extra; return; }

            // 幂等：本体多次调用同一幕（可变实例/规范实例）时不能重复追加
            var list = __result.ToList();
            foreach (var e in extra)
                if (!list.Any(x => x.Id == e.Id)) list.Add(e);

            // ★R1163（2026-12-28 用户实测「第二层 BOSS 是知识恶魔」）：
            //   旧实现只「追加」，本体再 `_rooms.Boss = rng.NextItem(AllBossEncounters)`（ActModel.cs:393）
            //   从「模板幕自带 BOSS + 十尊者」的混合池里随机抽 ⇒ 有概率抽回本体 BOSS。
            //   用户口径：蛊界专属图的固定 BOSS 就是尊者 BOSS。⇒ 蛊界幕里把模板幕的 boss 遭遇战
            //   从返回值里剔掉（AllBossEncounters 是 AllEncounters 过滤 RoomType==Boss 得来的，
            //   剔干净就没有第二个候选），原版幕（只有 allMaps=true 才会进来）保持「追加」不动。
            int dropped = 0;
            if (isGuAct)
            {
                dropped = list.RemoveAll(x => x.RoomType == RoomType.Boss
                                              && x is not GuZunzheBossEncounter);
                // 兜底：万一剔空了（extra 全被过滤），退回原列表，绝不让 BOSS 池空掉
                if (!list.Any(x => x.RoomType == RoomType.Boss)) { list = __result.ToList(); dropped = -1; }
            }
            __result = list;

            if (isGuAct && dropped != 0 && _loggedActs.Add(__instance.Id.ToString()))
                Log.Info("[蛊界尊者] BOSS 池接管：" + __instance.Id + " 尊者 " + extra.Count
                         + " 个，剔除本体 BOSS " + (dropped < 0 ? 0 : dropped) + " 个"
                         + (dropped < 0 ? "（剔除后为空，已退回本体列表）" : "（本幕 BOSS 必为尊者）"));
        }
        catch (Exception ex)
        {
            Log.Error("[蛊界尊者] 遭遇战注入失败（已放行本体列表）: " + ex.Message);
        }
        finally { _running = false; }
    }

    /// <summary>本体现有幕的最大 Index（Glory=2）。</summary>
    private static int MaxActIndex
    {
        get
        {
            try { return ModelDb.Acts.Max(a => a.Index); }
            catch { return 2; }
        }
    }
}

/// <summary>十尊者 BOSS 遭遇战清单（集中一处，方便增删与调试台直接调用）。</summary>
internal static class GuZunzheEncounterRegistry
{
    internal static List<EncounterModel> All => new()
    {
        ModelDb.Encounter<GuYuanShiZunBoss>(),
        ModelDb.Encounter<GuXingXiuZunBoss>(),
        ModelDb.Encounter<GuWuJiZunBoss>(),
        ModelDb.Encounter<GuKuangManZunBoss>(),
        ModelDb.Encounter<GuHongLianZunBoss>(),
        ModelDb.Encounter<GuYuanLianZunBoss>(),
        ModelDb.Encounter<GuDaoTianZunBoss>(),
        ModelDb.Encounter<GuJuYangZunBoss>(),
        ModelDb.Encounter<GuYouHunZunBoss>(),
        ModelDb.Encounter<GuLeTuZunBoss>(),
    };
}

/// <summary>
/// 十尊者遭遇战公共基类：Boss 房、单怪、无自定义 BGM（沿用所在幕的 BOSS 音乐）。
/// 单怪出场的写法照本体 KnowledgeDemonBoss / AeonglassBoss。
/// </summary>
public abstract class GuZunzheBossEncounter : EncounterModel
{
    public override RoomType RoomType => RoomType.Boss;

    /// <summary>不做专属地图骨骼图标：null ⇒ 走 placeholder 图片路径。</summary>
    public override MegaSkeletonDataResource? BossNodeSpineResource => null;

    // ★地图图标：本体只提供 9 张 BOSS 占位图（aeonglass / kaiser_crab / knowledge_demon /
    //   lagavulin_matriarch / soul_fysh / test_subject / the_kin / vantom / waterfall_giant），
    //   我们没有自己的 png 可放。若照 Id 拼路径会指向不存在的文件 ⇒ 节点虽不崩、但地图上是一个空白方块。
    //   故改为「借一张气质相近的本体 BOSS 占位图」，零新增美术资源、地图上一定有图。
    //   路径格式与本体九个 Boss 完全一致（EncounterModel.cs:194 默认值就是这个拼法）。
    protected abstract string MapIconName { get; }

    public override string BossNodePath =>
        "res://images/map/placeholder/" + MapIconName + "_boss_icon";

    /// <summary>空串＝沿用本幕 BOSS 音乐（EncounterModel.cs:186 默认值就是空串）。</summary>
    public override string CustomBgm => "";

    /// <summary>子类只需给出怪物类型。</summary>
    protected abstract MonsterModel BossProto { get; }

    public override IEnumerable<MonsterModel> AllPossibleMonsters => new[] { BossProto };

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        // 每次进战斗都要一份可变副本：直接放规范实例会被 AssertMutable 拒绝
        MonsterModel boss = BossProto.ToMutable();
        return new (MonsterModel, string?)[] { (boss, null) };
    }
}

public sealed class GuYuanShiZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "waterfall_giant";
    protected override MonsterModel BossProto => ModelDb.Monster<GuYuanShiZunMonster>();
}

public sealed class GuXingXiuZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "the_kin";
    protected override MonsterModel BossProto => ModelDb.Monster<GuXingXiuZunMonster>();
}

public sealed class GuWuJiZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "vantom";
    protected override MonsterModel BossProto => ModelDb.Monster<GuWuJiZunMonster>();
}

public sealed class GuKuangManZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "lagavulin_matriarch";
    protected override MonsterModel BossProto => ModelDb.Monster<GuKuangManZunMonster>();
}

public sealed class GuHongLianZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "aeonglass";
    protected override MonsterModel BossProto => ModelDb.Monster<GuHongLianZunMonster>();
}

public sealed class GuYuanLianZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "the_kin";
    protected override MonsterModel BossProto => ModelDb.Monster<GuYuanLianZunMonster>();
}

public sealed class GuDaoTianZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "vantom";
    protected override MonsterModel BossProto => ModelDb.Monster<GuDaoTianZunMonster>();
}

public sealed class GuJuYangZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "kaiser_crab";
    protected override MonsterModel BossProto => ModelDb.Monster<GuJuYangZunMonster>();
}

public sealed class GuYouHunZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "soul_fysh";
    protected override MonsterModel BossProto => ModelDb.Monster<GuYouHunZunMonster>();
}

public sealed class GuLeTuZunBoss : GuZunzheBossEncounter
{
    protected override string MapIconName => "lagavulin_matriarch";
    protected override MonsterModel BossProto => ModelDb.Monster<GuLeTuZunMonster>();
}