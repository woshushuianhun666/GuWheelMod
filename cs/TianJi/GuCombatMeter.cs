using System;
using System.Globalization;

namespace GuTianJi.Chron
{
    /// <summary>
    /// 一场仗的账（R1000）。
    ///
    /// 三志的战志通道（GuChronicle.Cmb）从 R976 起就写好了，参数是
    /// （层, 回合, 打了多少, 挨了多少, 倒了几个），但一直没人喂 —— 于是「战斗日志」
    /// 在游戏里永远空白。缺的不是模板，是口径：这四个数必须从本体 Hook 里抠。
    ///
    /// 本类只管算：回合数、输出、承伤、击杀。判词分档（high/低/odd）与表里的
    /// verdicts 三键一一对应，别自造第四档，自造后表里查不到会静默回落 odd。
    /// 纯 C#，不引用 Godot / Harmony，探针能直接跑。
    /// </summary>
    public sealed class GuCombatMeter
    {
        public bool InCombat { get; private set; }
        public int Floor { get; private set; }
        /// <summary>宿主自己的回合数（敌人回合不数）。</summary>
        public int Turns { get; private set; }
        /// <summary>对敌人造成的总伤害。</summary>
        public int Dealt { get; private set; }
        /// <summary>宿主自己承受的总伤害。</summary>
        public int Taken { get; private set; }
        /// <summary>这一场倒下的敌人数。</summary>
        public int Kills { get; private set; }

        public void Begin(int floor)
        {
            InCombat = true;
            Floor = floor;
            Turns = 0;
            Dealt = 0;
            Taken = 0;
            Kills = 0;
        }

        public void Turn()
        {
            if (InCombat) Turns++;
        }

        /// <summary>宿主造成的伤害（敌人掉血）。</summary>
        public void Given(int amount)
        {
            if (!InCombat || amount <= 0) return;
            Dealt += amount;
        }

        /// <summary>宿主承受的伤害。</summary>
        public void Got(int amount)
        {
            if (!InCombat || amount <= 0) return;
            Taken += amount;
        }

        public void Kill()
        {
            if (InCombat) Kills++;
        }

        /// <summary>
        /// 判词分档。只出三种，与表的 verdicts 键严格一致：
        ///   high = 压着打（承伤不到输出的一成，或零伤速杀）
        ///   low  = 硬扛（挨的比打的多一倍）
        ///   odd  = 平常（多数仗都该落这里，别把平常说成精彩）
        /// </summary>
        public string Verdict()
        {
            if (!InCombat || (Dealt == 0 && Taken == 0 && Kills == 0)) return "odd";
            if (Taken == 0 && Turns <= 4) return "high";
            if (Dealt > 0 && Taken * 10 <= Dealt) return "high";
            if (Taken >= Dealt * 2 && Taken > 0) return "low";
            return "odd";
        }

        /// <summary>一句话战报（页脚/日志用，不走表）。</summary>
        public string Brief()
        {
            if (!InCombat) return "没开打";
            return string.Format(CultureInfo.InvariantCulture,
                "第{0}层 {1}回合 打{2} 挨{3} 倒{4}", Floor, Turns, Dealt, Taken, Kills);
        }

        /// <summary>收账并清场。返回结算前的快照（回合/输出/承伤/击杀/层）。</summary>
        public (int turns, int dealt, int taken, int kills, int floor, string verdict) End()
        {
            var snap = (Turns, Dealt, Taken, Kills, Floor, Verdict());
            InCombat = false;
            Turns = 0;
            Dealt = 0;
            Taken = 0;
            Kills = 0;
            return snap;
        }

        /// <summary>没打完就换房/读档：丢掉不算，别把半场仗写成一条战志。</summary>
        public void Abort()
        {
            InCombat = false;
            Turns = 0;
            Dealt = 0;
            Taken = 0;
            Kills = 0;
        }
    }
}
