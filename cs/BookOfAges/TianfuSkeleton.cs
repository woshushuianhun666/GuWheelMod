using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    // ============================================================
    // TianfuNames —— 体质编号 → 中文体质名（源：net.guzhenren.tianfu.TianfuNames，1,352 B）
    // NAMES 是 length=55 的 String[]，只填了 21 个下标（20 体质 + 54 杀神），其余为 null。
    // ============================================================
    public static class TianfuNames
    {
        /// <summary>NAMES.length = 55。</summary>
        public const int Length = 55;

        /// <summary>bodyName 的下界：idx ≥ 17 才查表。</summary>
        public const int MinIndex = 17;

        /// <summary>
        /// ⟨clinit⟩ 只 aastore 了 21 个下标，其余保持 null。
        /// `45 御空踏云体` 存在但不在十八烛里，正对应 `FLY_TIZHI = 45`。
        /// </summary>
        public static readonly string[] Names = Build();

        private static string[] Build()
        {
            var a = new string[Length];
            a[17] = "九命不灭体";
            a[18] = "百战金戈体";
            a[19] = "寒渊素雪体";
            a[21] = "长风破浪体";
            a[22] = "白玉铁骨体";
            a[24] = "幽魂凝识体";
            a[25] = "断岳剑心体";
            a[26] = "百炼庚金体";
            a[28] = "搬山撼岳体";
            a[30] = "苍木回春体";
            a[31] = "太息养元体";
            a[33] = "修罗战体";
            a[37] = "太虚化形体";
            a[39] = "如影随形体";
            a[40] = "明月入怀体";
            a[42] = "慧心通明体";
            a[43] = "光阴逆转体";
            a[45] = "御空踏云体";
            a[48] = "南柯一梦体";
            a[53] = "血煞蜕变体";
            a[54] = "杀神";
            return a;
        }

        /// <summary>
        /// bodyName(double)（28 B）：`(int)Math.round(d)` 双截断 →
        /// `idx &lt; 17 || idx &gt;= NAMES.length` 返 null；否则返 NAMES[idx]（本身可能为 null）。
        /// </summary>
        public static string BodyName(double tizhiD)
        {
            int idx = JavaRoundToInt(tizhiD);
            if (idx < MinIndex || idx >= Length) return null;
            return Names[idx];
        }

        /// <summary>Java `Math.round(double)` = `(int)Math.floor(d + 0.5)`；NaN → 0。</summary>
        public static int JavaRoundToInt(double d)
        {
            if (double.IsNaN(d)) return 0;
            double r = Math.Floor(d + 0.5);
            if (r > int.MaxValue) return int.MaxValue;
            if (r < int.MinValue) return int.MinValue;
            return (int)r;
        }
    }

    // ============================================================
    // TianfuTianyiCompat —— 与「天意」模组的寿元封顶冲突解释（971 B）
    // ============================================================
    public static class TianfuTianyiCompat
    {
        public const string TianyiModId = "tianyi";

        public const string ExplainMessage =
            "[天命] 命烛残尽生效：本世寿元封顶优先于天意世界意志的寿元扶持（设计如此，非故障）";

        /// <summary>explained 静态标记：只解释一次。由宿主传入以避免静态可变状态。</summary>
        public static bool ExplainLifespanCapOnce(ref bool explained, bool tianyiLoaded)
        {
            if (explained) return false;
            if (!tianyiLoaded) return false;
            explained = true;
            return true;
        }
    }

    // ============================================================
    // TianfuNet —— 三个发包入口（3,192 B）
    // ============================================================
    public sealed class TianfuStatePayloadArgs
    {
        public int KongqiaoD;
        public int Points;
        public int Difficulty;
        public List<string> Purchased = new();
        public bool Confirmed;
        public int RollCount;
        public List<string> RollPending = new();
    }

    public static class TianfuNet
    {
        /// <summary>
        /// sendState（59 B）：7 个参数按序装 `TianfuStatePayload(int,int,int,List,boolean,int,List)`，
        /// kongqiaoD 走 `Math.round(D)` 双截断（round 得 long 再 l2i）。
        /// </summary>
        public static TianfuStatePayloadArgs BuildState(
            double kongqiaoD, int points, int difficulty,
            IEnumerable<string> purchased, bool confirmed,
            int rollCount, IEnumerable<string> rollPending)
        {
            return new TianfuStatePayloadArgs
            {
                KongqiaoD = TianfuNames.JavaRoundToInt(kongqiaoD),
                Points = points,
                Difficulty = difficulty,
                Purchased = new List<string>(purchased ?? Array.Empty<string>()),
                Confirmed = confirmed,
                RollCount = rollCount,
                RollPending = new List<string>(rollPending ?? Array.Empty<string>()),
            };
        }

        public const string V2SendFailLog = "天赋 V2 状态发送失败，未打开不完整的旧界面";
        public const string OpenFailLog = "天赋界面状态同步失败";
        public const string OpenFailMessage = "天赋状态同步失败，请稍后重试；详情请查看服务端日志。";

        /// <summary>
        /// sendAll（41 B）：① 发 V2 快照包；② catch → 记 V2SendFailLog 并 **重新抛出**（不吞）；
        /// ③ 只有没抛才继续 sendState。所以 V2 侧失败时整套同步中断，不会给出半残界面。
        /// </summary>
        public static bool SendAll(bool v2ReadThrows, List<string> log)
        {
            try
            {
                if (v2ReadThrows) throw new InvalidOperationException("v2 read");
            }
            catch (Exception)
            {
                log.Add(V2SendFailLog);
                throw;   // ← rethrow，与原作一致
            }
            log.Add("sendState");
            return true;
        }

        /// <summary>
        /// openSelection（35 B）：① `TianfuV2Store.migrate()`（返回值丢弃）；② sendAll；
        /// ③ catch → 记 OpenFailLog + 给玩家 OpenFailMessage（**不重抛**）。
        /// </summary>
        public static bool OpenSelection(bool migrateThrows, bool v2ReadThrows, List<string> log)
        {
            try
            {
                if (migrateThrows) throw new InvalidOperationException("migrate");
                log.Add("migrate");
                SendAll(v2ReadThrows, log);
            }
            catch (Exception)
            {
                log.Add(OpenFailLog);
                log.Add("msg:" + OpenFailMessage);
                return false;
            }
            return true;
        }
    }

    // ============================================================
    // TianfuEvents —— 10 个事件处理器的调用序（5,410 B）
    // ============================================================
    public static class TianfuEvents
    {
        /// <summary>
        /// onClone（52 B）：① onClone（开窍侧，带 wasDeath）→ ② copyCooldownOnClone →
        /// ③ CombaT.forget(uuid) → ④ Effects.forget(uuid)。
        /// 顺序关键：**copyCooldown 必须在 forget 之前**，否则刚带过来的冷却立刻被清掉。
        /// </summary>
        public static List<string> OnClone(bool isServerPlayer)
        {
            var s = new List<string>();
            if (!isServerPlayer) return s;
            s.Add("TianfuOpening.onClone");
            s.Add("TianfuCombat.copyCooldownOnClone");
            s.Add("TianfuCombat.forget");
            s.Add("TianfuEffects.forget");
            return s;
        }

        /// <summary>
        /// onDeath（40 B）：① Slay.onDeath（先结算杀戮，无论实体类型）→ ② ZhuCombat.forget(entity) →
        /// ③ 若 ServerPlayer：VfxEntity.forget → ④ Combat.forget(uuid)。
        /// </summary>
        public static List<string> OnDeath(bool isServerPlayer)
        {
            var s = new List<string> { "TianfuSlay.onDeath", "TianfuZhuCombat.forget" };
            if (isServerPlayer)
            {
                s.Add("TianfuVfxEntity.forget");
                s.Add("TianfuCombat.forget");
            }
            return s;
        }

        /// <summary>onRespawn（37 B）：总是 sync；仅当 `!isEndConquered` 才 setHealth(maxHealth)。</summary>
        public static List<string> OnRespawn(bool isServerPlayer, bool isEndConquered)
        {
            var s = new List<string>();
            if (!isServerPlayer) return s;
            s.Add("TianfuAttributes.sync");
            if (!isEndConquered) s.Add("setHealth(maxHealth)");
            return s;
        }

        /// <summary>onLoggedOut（36 B）：VfxEntity.forget → Combat.forget → Effects.forget。</summary>
        public static List<string> OnLoggedOut(bool isServerPlayer)
        {
            var s = new List<string>();
            if (!isServerPlayer) return s;
            s.Add("TianfuVfxEntity.forget");
            s.Add("TianfuCombat.forget");
            s.Add("TianfuEffects.forget");
            return s;
        }

        /// <summary>onLeaveLevel（18 B）：**仅服务端**才 ZhuCombat.forget（客户端侧直接 return）。</summary>
        public static bool OnLeaveLevel(bool isClientSide)
            => !isClientSide;

        /// <summary>onPlayerTick / onLoggedIn / onChangedDimension：单调用，服务端才有。</summary>
        public const string TickTarget = "TianfuEffects.onTick";
        public const string LoginTarget = "TianfuOpening.onLogin";
        public const string DimChangeTarget = "TianfuVfxEntity.forget";
        public const string IncomingDamageTarget = "TianfuCombat.onIncomingDamage";
        public const string UndyingTarget = "TianfuCombat.onDeathUndying";
    }
}
