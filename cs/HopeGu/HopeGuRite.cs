// HopeGuRite.cs —— 希望蛊开窍：数值与规则核心（v2：三次咬牙）
//
// v1 复刻 -> v2 改动：
//   原作是"开局掷定、演出无法干预"，玩家数完步数只能接受结果，手感是看抽奖。
//   v2 保留全部演出语法，但在 10 / 20 / 30 步设三个"咬牙节点"：
//     每节点可花 1 层反噬，换 2~4 点元海（资质/真元上限/回真元一起涨）。
//   结果是"拿命换资质"，而不是"等运气"。
//
// 纯 C#，不依赖任何引擎或 STS2 API；所有随机都走传入的 Random，存档可复现。

using System;
using System.Text;

namespace GuZhenRenWujiGuzhenrenChar
{
    /// <summary>反噬：咬牙换来的代价。层数越深，开窍后的底子越虚。</summary>
    public readonly struct Backlash
    {
        public readonly int Stacks;

        public Backlash(int stacks) => Stacks = Math.Max(0, stacks);

        /// <summary>真元上限乘数：每层 −8%。</summary>
        public float ZhenYuanMul => 1f - 0.08f * Stacks;

        /// <summary>开窍当下能灌满的真元比例：每层 −15%，最低 15%（不至于开局就残废）。</summary>
        public float InitRatio => Math.Max(0.15f, 1f - 0.15f * Stacks);

        /// <summary>每时辰回真元的惩罚：每层 −1，最终下限 1（由 HopeGuRite.RegenPerKe 兜底）。</summary>
        public int RegenPenalty => Stacks;

        public string Line => Stacks <= 0
            ? "经脉无伤"
            : $"{HopeGuRite.Cn(Stacks)}层反噬：真元上限 −{8 * Stacks}%，开窍真元仅{Mathf100(InitRatio)}，每时辰回真元 −{Stacks}";

        private static string Mathf100(float v) => $"{(int)Math.Round(v * 100)}%";
    }

    /// <summary>一次开窍的完整结果。</summary>
    public readonly struct AptitudeResult
    {
        public readonly int Fen;        // 元海占空窍的百分比（20~99）
        public readonly int Steps;      // 实际走到的步数（含咬牙后延长的部分）
        public readonly string Grade;   // 丁 / 丙 / 乙 / 甲
        public readonly string Sea;     // "八成"/"八成七"
        public readonly int Stacks;     // 反噬层数

        public AptitudeResult(int fen, int stacks = 0)
        {
            Fen = fen;
            Steps = HopeGuRite.BurstSteps(fen);
            Grade = HopeGuRite.GradeOf(fen);
            Sea = HopeGuRite.SeaText(fen);
            Stacks = stacks;
        }

        public string Line => $"{Grade}等资质 · 元海占空窍{Sea}（{Steps}步，{new Backlash(Stacks).Line}）";
    }

    public static class HopeGuRite
    {
        // —— 资质分档：原著 甲乙丙丁，切点 20/40/60/80；weight 沿用原作抽取权重 ——
        private static readonly (string Name, int Lo, int Hi, int Weight)[] Grades =
        {
            ("丁", 20, 39, 25),
            ("丙", 40, 59, 45),
            ("乙", 60, 79, 22),
            ("甲", 80, 99,  8),
        };

        public const int MinFen = 20;
        public const int MaxFen = 99;
        public const int StepsAtMin = 10;
        public const int StepsAtMax = 49;

        // 转盘七档资质 → 元海成数（与 GuWheelData.AptFraction 对齐）。
        // 演出内部按成数折 fen/档位强度；结果文案仍直显七档原文，不折成甲乙丙丁。
        private static readonly (string Apt, double Fraction)[] AptTable =
        {
            ("十绝体", 1.0), ("甲等九成九", 0.99), ("甲等", 0.85), ("乙等", 0.65),
            ("丙等", 0.45), ("丁等", 0.25), ("未开窍", 0.05),
        };

        /// <summary>转盘七档资质 → 演出内部 fen（20~99）；未开窍走保底低 fen，未知档取中值 44。</summary>
        public static int FenFromApt(string apt)
        {
            foreach (var (a, f) in AptTable)
                if (string.Equals(a, apt, StringComparison.Ordinal))
                    return Math.Max(MinFen, Math.Min(MaxFen, (int)Math.Round(f * 100)));
            return 44;
        }

        /// <summary>咬牙节点的步数。三个节点各只给一次机会，顺序触发。</summary>
        public static readonly int[] NodeSteps = { 10, 20, 30 };

        /// <summary>每次咬牙涨的元海点数（2~4，含端点）。</summary>
        public static int PushGain(Random rng) => rng.Next(2, 5);

        /// <summary>咬牙一次：元海 +gain，封顶 99。返回新的 fen。</summary>
        public static int PushFen(int fen, int gain) => Math.Min(MaxFen, fen + gain);

        /// <summary>
        /// 咬牙是否已经到头：甲等封顶、或三次机会用尽、或再咬牙也换不动（fen 已经 99）。
        /// UI 用它决定要不要显示"咬牙"按钮。
        /// </summary>
        public static bool CanPush(int fen, int stacks, int pushedAtNodes)
            => fen < MaxFen && stacks < NodeSteps.Length && pushedAtNodes < NodeSteps.Length;

        /// <summary>掷一次资质（加权抽档 + 档内均匀）。</summary>
        public static int RollFen(Random rng)
        {
            int total = 0;
            foreach (var g in Grades) total += g.Weight;

            int r = rng.Next(1, total + 1);
            foreach (var g in Grades)
            {
                r -= g.Weight;
                if (r <= 0) return rng.Next(g.Lo, g.Hi + 1);
            }
            return 44;
        }

        public static string GradeOf(int fen)
        {
            foreach (var g in Grades)
                if (fen >= g.Lo && fen <= g.Hi) return g.Name;
            return fen < MinFen ? "丁" : "甲";
        }

        /// <summary>
        /// 元海百分比 → 步数：10 + max(0, fen-20)/2。
        /// 20→10、40→20、60→30、80→40、99→49。
        /// 咬牙涨 fen 会顺手把终点往后推，所以"再走一步"是有代价的实感来源。
        /// </summary>
        public static int BurstSteps(int fen) => StepsAtMin + Math.Max(0, fen - MinFen) / 2;

        /// <summary>每时辰回真元：max(1, fen/10 − 反噬层数)。</summary>
        public static int RegenPerKe(int fen, int stacks = 0)
            => Math.Max(1, fen / 10 - stacks);

        /// <summary>真元上限：(fen × 境界系数 + 加成) × (1 − 0.08×反噬层数)。</summary>
        public static int ZhenYuanMax(int fen, float realmMult = 1f, float bonus = 0f, int stacks = 0)
            => (int)Math.Floor((fen * realmMult + bonus) * (1f - 0.08f * stacks));

        /// <summary>开窍当下灌进去的真元：上限 × 初始比例（反噬越深，开局越虚）。</summary>
        public static int InitZhenYuan(int fen, int stacks = 0)
            => (int)Math.Floor(ZhenYuanMax(fen, 1f, 0f, stacks) * new Backlash(stacks).InitRatio);

        public static string SeaText(int fen)
        {
            int cheng = fen / 10;
            int rest = fen % 10;
            var sb = new StringBuilder();
            sb.Append(Cn(cheng)).Append('成');
            if (rest > 0) sb.Append(Cn(rest));
            return sb.ToString();
        }

        public static string AptitudeText(int fen) => $"{GradeOf(fen)}等 · {SeaText(fen)}";

        /// <summary>阿拉伯数字 → 中文数字（0~99），等价原作 Cal.cn_number。</summary>
        public static string Cn(int n)
        {
            if (n < 0) return n.ToString();
            if (n < 10) return "零一二三四五六七八九"[n].ToString();
            if (n < 20) return n == 10 ? "十" : "十" + Cn(n % 10);
            if (n < 100)
            {
                string s = Cn(n / 10) + "十";
                int r = n % 10;
                return r == 0 ? s : s + Cn(r);
            }
            return n.ToString();
        }

        /// <summary>"再入元泉"取舍：只升不降。</summary>
        public static int KeepBetter(int oldFen, int newFen) => Math.Max(oldFen, newFen);
    }
}