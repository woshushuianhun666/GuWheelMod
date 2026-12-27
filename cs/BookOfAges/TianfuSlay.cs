using System;
using System.Collections.Generic;

// V3.24：TianfuSlay 复刻（9,723 B / 9 方法 / 5 常量）
// 事件与本体实体全部抽成入参，本文件只保留可判定的纯逻辑。
namespace Baishishu.Tianfu;

public static class TianfuSlay
{
    // ---- 常量（ConstantValue 已坐实） ----
    public const int DailyCap = 50;
    public const long RepeatReset = 1200;
    public const long DecayInterval = 6000;
    public const double DevourPerField = 5.0;
    public const int DevourDailyCap = 30;

    public const double SlayTizhi = 54.0;   // = TianfuPool 的 shashen 条目 tizhi

    // ---- 三个实体标签（guzhenren 命名空间） ----
    public const string TagShengwu = "guzhenren:shengwu";
    public const string TagRenzu = "guzhenren:renzu";
    public const string TagTexiao = "guzhenren:texiao";

    public const string DevourTalentId = "shiyuan_zhixing";
    public const string DecayKey = "decayAt";

    /// <summary>isSlay：体质编号等于 54.0（= 杀神）。NaN 判 false。</summary>
    public static bool IsSlay(double tizhi) => tizhi == SlayTizhi;

    /// <summary>
    /// multiplier：杀戮总分 → 伤害倍率（6 档 + 兜底 1.0）。
    /// 注意这是战斗侧用的，onDeath 的连杀倍率是另一个函数。
    /// </summary>
    public static double Multiplier(int killScore)
    {
        if (killScore >= 1000) return 5.0;
        if (killScore >= 500) return 4.2;
        if (killScore >= 300) return 3.4;
        if (killScore >= 100) return 2.6;
        if (killScore >= 50) return 1.96;
        if (killScore >= 10) return 1.4;
        return 1.0;
    }

    /// <summary>
    /// baseWeight：按 typePath 的精确匹配 + 三个标签。
    /// 顺序固定：四种 hunshou → TEXIAO(0) → RENZU(-5) → SHENGWU(1) → 其他(0)。
    /// </summary>
    public static int BaseWeight(string typePath, bool isTexiao, bool isRenzu, bool isShengwu)
    {
        if (typePath == "hunshou") return 15;
        if (typePath == "hunshou_3" || typePath == "hunshou_4") return 6;
        if (typePath == "hunshou_1" || typePath == "hunshou_2") return 3;
        if (isTexiao) return 0;
        if (isRenzu) return -5;
        if (isShengwu) return 1;
        return 0;
    }

    /// <summary>⑥ 的放行判定：w0==0 时只有玩家与 texiao 还能进去。</summary>
    public static bool PassesZeroWeightGate(int baseWeight, bool deadIsPlayer, bool deadIsTexiao)
        => baseWeight != 0 || deadIsPlayer || deadIsTexiao;

    /// <summary>⑬ 连杀步进：同类型且间距 &lt; 1200 tick 才 +1，否则重置为 1。</summary>
    public static int NextStreak(string type, string lastType, long now, long lastKill, int streak)
        => type == lastType && now - lastKill < RepeatReset ? streak + 1 : 1;

    /// <summary>⑭ 连杀倍率：1 → 1.0，2 → 0.5，3 及以上 → 0.25。</summary>
    public static double StreakMult(int streak)
        => streak <= 1 ? 1.0 : streak == 2 ? 0.5 : 0.25;

    /// <summary>⑩ 击杀玩家按 10 分算，否则用 baseWeight。</summary>
    public static int EffectiveWeight(int baseWeight, bool deadIsPlayer)
        => deadIsPlayer ? 10 : baseWeight;

    /// <summary>⑮ 与 ⑳ 共用：Java Math.round 语义（floor(x+0.5)）。</summary>
    public static int JavaRound(double x) => (int)Math.Floor(x + 0.5);

    /// <summary>⑮ 加权后的整数权重。</summary>
    public static int WeightedWeight(int weight, double mult) => JavaRound(weight * mult);

    /// <summary>⑯ 每日封顶：超过 50 就把本次截成 max(0, 50 - daily)。</summary>
    public static int CapDaily(int w, int daily, int cap)
        => daily + w > cap ? Math.Max(0, cap - daily) : w;

    /// <summary>① 死亡惩罚：floor(slay * 0.8)，无保底。</summary>
    public static int DeathPenalty(int slay) => (int)Math.Floor(slay * 0.8);

    /// <summary>onTick 的门：距上次击杀与距上次衰减都 ≥ 6000 才继续。</summary>
    public static bool TickGate(long now, long lastKill, long decayAt)
    {
        if (decayAt <= 0) return false;                    // 首次只写 decayAt，不衰减
        if (now - lastKill < DecayInterval) return false;
        if (now - decayAt < DecayInterval) return false;
        return true;
    }

    /// <summary>onTick 的衰减步长（返回负数）：-max(1, ceil(slay * 0.02))。</summary>
    public static int DecayStep(int slay) => -Math.Max(1, (int)Math.Ceiling(slay * 0.02));

    /// <summary>⑳ 噬元每日量：round(5.0 * mult)，再按 30 封顶。</summary>
    public static int DevourAmount(double mult, int devourDaily)
    {
        int amt = JavaRound(DevourPerField * mult);
        if (devourDaily + amt > DevourDailyCap) amt = Math.Max(0, DevourDailyCap - devourDaily);
        return amt;
    }

    /// <summary>addDevourDaohen 的回退目标：7 个字段（前两个是 dahen_ 笔误）。</summary>
    public static readonly string[] DevourFallbackFields =
    {
        "dahen_qidao", "dahen_zhoudao", "daohen_jindao", "daohen_lvdao",
        "daohen_tudao", "daohen_xuedao", "daohen_yudao",
    };

    /// <summary>没有主道时的雨露均沾：7 个字段各加 amt。</summary>
    public static void ApplyDevourFallback(IDictionary<string, double> pv, double amt)
    {
        foreach (var f in DevourFallbackFields)
            pv[f] = (pv.TryGetValue(f, out var v) ? v : 0.0) + amt;
    }
}
