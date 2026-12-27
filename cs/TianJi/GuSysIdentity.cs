using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GuWheelMod.GuSystem
{
    /// <summary>系统的脾气。名字定下来，脾气就定下来；脾气定下来，说话的口气就定下来。</summary>
    public enum GuSysTemper { Cold = 0, Tease = 1, Kind = 2, Mad = 3 }

    /// <summary>
    /// 系统自己的名字（R1036）。
    ///
    /// 为什么要有这一层：R1029 之前，系统一律自称「万象」——那是**模组的名字**，
    /// 不是**它的名字**。系统流小说的规矩是：每局穿越，天上掉下来的那个东西都叫得不一样，
    /// 「万古蛊道签到系统」「九幽命格典当系统」「最强蛊途商城系统」……
    /// 玩家第一眼看到的、第一声「叮」里报出来的，就该是这一局独有的那个名字。
    ///
    /// 三条硬口径：
    ///   1 **确定性**：名字只由局种子派生（splitmix64），同局重进/读档必然同名。
    ///      ★禁止用 string.GetHashCode()——.NET Core 每进程随机化，读一次档就换一个名字。
    ///   2 **够散**：18×20×16 组合 ×4 种形态 ≈ 数千名，两局撞名概率极低；撞了也不算错，只是巧合。
    ///   3 **有序**：名 → 编号 → 代次 → 脾气，全部同源，面板与台词拿到的必然是同一个「它」。
    ///
    /// 这一层不认识 Godot，也不认识游戏：给它一个 ulong，它给你一个系统。
    /// </summary>
    public sealed class GuSysIdentity
    {
        /// <summary>名字没派生出来时的兜底（真空才会用到：0 号种子）。</summary>
        public const string FallbackName = "万象系统";

        // ── 一档：字号。要的是「一开口就知道来头不小」 ──
        //   R1038 全量并入 B 版网文定语：24 古雅 + 18 网文 = 42 个。
        //   42×26×40 = 43680 种主体组合，三千局里同名撞上的期望不到 0.2 次。
        private static readonly string[] GradePool =
        {
            "太初", "混元", "鸿蒙", "九幽", "万古", "诸天", "轮回", "无极", "玄黄",
            "紫府", "赤霄", "镇狱", "逆命", "苍冥", "碧落", "长生", "太虚", "空冥",
            "冥河", "星陨", "斩天", "覆海", "焚天", "渡厄",
            // ↓ 并入的那批：网文那股「一开口就横」的劲。与上面古雅字号混着抽，才不至于一水儿仙气
            "无敌", "大道", "万界", "无限", "永恒", "究极", "暗中", "低调", "稳健",
            "阴阳", "幕后", "全局", "全知", "单机", "隐藏", "民间", "开局", "横推",
        };

        // ── 二档：领域。必须长在蛊界的具体物件上，不能是「诸天」「万界」这种空词 ──
        //   26 个（R1038 +2：因果 / 寿命）：从道统（蛊道 / 炼蛊）一路排到肉身（骨肉 / 皮囊 / 寿元）。
        private static readonly string[] DomainPool =
        {
            "蛊道", "蛊途", "蛊虫", "炼蛊", "春秋", "命格", "气运", "功德", "杀伐", "造化",
            "天机", "因缘", "业障", "道痕", "空窍", "血食", "食色", "孽债", "人间", "山门",
            "骨肉", "皮囊", "寿元", "血河",
            "因果", "寿命",
        };

        // ── 三档：职能。系统流小说里，系统总得有个「干什么用的」 ──
        //   40 个（R1038 全量并入 B 版网文功能）：原 20 个偏蛊界买卖，新增 20 个是网文里
        //   最出戏的那批——打脸 / 逆袭 / 氪金 / 开箱 / 挂机 / 秒杀 / 收尸。混着抽才不像同一个模子。
        private static readonly string[] TradePool =
        {
            "签到", "任务", "兑换", "商城", "加点", "模拟", "复制", "吞噬",
            "进化", "抽奖", "图鉴", "悬赏", "典当", "巡天", "播种", "点卯",
            "抽成", "记账", "放贷", "催收",
            "打脸", "逆袭", "氪金", "返利", "开箱", "盲盒", "捡漏", "挂机", "托管", "提现",
            "秒杀", "刷宝", "洗点", "双开", "外挂", "封神", "登顶", "打工", "领奖", "收尸",
        };

        // ── 第四形态的抬头：只有少数名字用得上，用多了就俗 ──
        private static readonly string[] PrefixPool = { "最强", "神级", "至尊", "逆天", "无上" };

        private static readonly string[] TemperZhPool = { "冷峻", "戏谑", "慈和", "疯魔" };
        private static readonly string[] TemperEnPool = { "Cold", "Teasing", "Kind", "Mad" };

        // ── 名字定下来之后，脾气先说话：自称、称呼、句尾各一套 ──
        private static readonly string[] SelfCallPool = { "本座", "本系统", "吾", "本尊" };
        private static readonly string[] AddressPool = { "宿主", "宿主", "小友", "命奴" };

        private static readonly string[][] Taglines =
        {
            // Cold：不哄人，但护短
            new[]
            {
                "记着：本座不替你打架，只负责把你干的事记下来，日后一条条念给你听。",
                "你打得难看，本座也认。认了才记得住。",
                "日子不会因为你怕就变短。走。",
                "账上不写漂亮话。你干了什么，我就写什么。",
                "死不可怕，可怕的是死了没人记得你怎么死的——本座替你记着，所以你最好晚点死。",
                "你今日的每一步，五百年后都是别人翻的旧账。",
                "别指望本座夸你。夸多了，人会飘。",
                "蛊界不缺天才，缺的是活到老的。",
                "你若非要送死，本座会把这段写得体面些。",
                "翻这本账的时候，你最好还活着。",
            },
            // Tease：嘴上全是刀，账上一笔不落
            new[]
            {
                "你这一手，搁在蛊界叫勇，搁在本座账上叫莽。",
                "别急，等你死了，本座会把这段写得体面些——顺手添两句好话，反正你也看不见。",
                "哟，还活着？账本都替你翻到下一页了。",
                "宿主啊，你这打法，本座得提前把悼词润色一遍。",
                "人家用蛊是养命，你用蛊是赌命，赌得还挺起劲。",
                "本座见过蠢的，没见过蠢得这么有节奏的。",
                "记一笔：今日宿主又以为自己是主角。",
                "你这运气，说好听叫天命所归，说难听叫回光返照。",
                "行吧，赢了。本座把刚才那句「必死」划掉，别谢我。",
                "蛊界万里，你偏往刀口上撞。勇气可嘉，脑子欠费。",
            },
            // Kind：不催命，只记账
            new[]
            {
                "慢慢来。你走一步，我记一笔，日子长了就是一部书。",
                "疼就说疼。账上不丢人。",
                "今天不死，就是赢了一天。",
                "你不必事事都对。错了，我替你记着，下次绕开。",
                "累了就歇一站。蛊界不催人，催人的是心。",
                "你活着，这本账才有下一页。",
                "别怕慢，只怕停。",
                "你走过的每一步，我都留着。将来回头看，不会空。",
                "这世上没人替你疼，但有人替你记。够了。",
                "今日这笔写得比昨日好。你自己不觉得，我看得见。",
            },
            // Mad：亢奋，亢奋，还是亢奋
            new[]
            {
                "好！好得很！这一刀砍得本座都想收租了！",
                "杀！……咳，本座失态了。记账，记账。",
                "你这血掉得漂亮！本座爱看！",
                "死？死不了！本座还没写够你！",
                "哈哈哈——蛊界这么好玩，你怎么才来！",
                "再狠点！账上留白太多，本座手痒！",
                "本座做了九千年的账，头回见有人这么记账的！",
                "痛快！这一页本座要用朱笔写！",
                "别停！停了本座就只剩翻旧账的乐趣了！",
                "你越惨，本座写得越带劲——这话你别往心里去。",
            },
        };

        // ── 开场的五种说法：同一个「叮」，五种性子 ──
        private static readonly string[] IntroZhPool =
        {
            "叮——恭喜宿主穿越蛊界。本座「{sig}」，{code}，{gen}。从今日起，你的路你自己走，你的账本座替你记。",
            "叮。绑定成功。「{sig}」，{code}。别问本座从哪来——蛊界不问来处，只问你还剩几口气。",
            "叮——「{sig}」已就位，{code}。宿主，本座不替你打架，本座只负责把你打的每一架写清楚，日后一条条念给你听。",
            "叮。「{sig}」，{code}，{gen}，自今日起为你护道。护道不是替你活，是替你把每一天写明白。",
            "叮——检测到活人一名。「{sig}」认领，{code}。恭喜宿主，从今往后你有人记账了。",
        };

        private static readonly string[] IntroEnPool =
        {
            "DING. Host, you have crossed into the Gu World. I am {sig}, {code}, {gen}. Your road is yours; your ledger is mine.",
            "DING. Bonding complete. {sig}, {code}. Do not ask where I came from. The Gu World never asks that — only how many breaths you have left.",
            "DING. {sig} online, {code}. I do not fight for you. I write down every fight you pick, and read it back to you later.",
            "DING. {sig}, {code}, {gen}. From today I keep your road. Not by living it for you — by writing down every day of it.",
            "DING. One living host detected. {sig} claims you, {code}. Congratulations: someone keeps your books now.",
        };

        // ── 实例 ──
        public ulong Seed { get; private set; }
        public string Grade { get; private set; } = "";
        public string Domain { get; private set; } = "";
        public string Trade { get; private set; } = "";
        public string Prefix { get; private set; } = "";
        /// <summary>0 纯字号 / 1 不带职能 / 2 带抬头 / 3 只有领域+职能。</summary>
        public int Form { get; private set; }
        public int No { get; private set; } = 1000;
        public int Gen { get; private set; } = 1;
        public GuSysTemper Temper { get; private set; }

        /// <summary>名字本体：「太初蛊道签到系统」。</summary>
        public string Name { get; private set; } = FallbackName;
        /// <summary>短名：顶栏徽标、一行提示用。>8 字的名字（第四形态带抬头）退成「字号+领域+系统」。</summary>
        public string ShortName { get; private set; } = FallbackName;
        /// <summary>带引号的名字：「「太初蛊道签到系统」」——气泡里要的就是这个。</summary>
        public string Signature => "「" + Name + "」";
        public string Code => "No." + No.ToString("0000", CultureInfo.InvariantCulture);
        public string GenZh => "第" + Gen.ToString(CultureInfo.InvariantCulture) + "代";
        public string GenEn => "Gen " + Gen.ToString(CultureInfo.InvariantCulture);
        public string TemperZh => TemperZhPool[(int)Temper];
        public string TemperEn => TemperEnPool[(int)Temper];
        public string SelfCall => SelfCallPool[(int)Temper];
        public string Address => AddressPool[(int)Temper];

        private GuSysIdentity() { }

        // ── splitmix64：一个 ulong 掰成四个互不相关的数，跨进程跨平台一致 ──
        private static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static int Pick(ulong v, int n) => n <= 0 ? 0 : (int)(v % (ulong)n);

        /// <summary>给一个局种子，还你一个系统。同一个种子永远是同一个它。</summary>
        public static GuSysIdentity FromSeed(ulong seed)
        {
            ulong a = Mix(seed ^ 0x6775_5379_7349_6400UL);   // "guSysId" 的骨灰级魔数，改它=换一批名字
            ulong b = Mix(a + 0x9E3779B97F4A7C15UL);
            ulong c = Mix(b + 0xC2B2AE3D27D4EB4FUL);
            ulong d = Mix(c + 0x165667B19E3779F9UL);

            var id = new GuSysIdentity { Seed = seed };

            int form = Pick(a, 100);
            // 70% 主体（字号+领域+职能）/ 5% 不带职能 / 20% 带抬头 / 5% 只有领域+职能。
            //   不带职能那一档把空间压到 576，所以只给 5%：多了撞名，少了也不好听。
            id.Form = form < 70 ? 0 : form < 75 ? 1 : form < 95 ? 2 : 3;

            id.Grade = GradePool[Pick(b, GradePool.Length)];
            id.Domain = DomainPool[Pick(c, DomainPool.Length)];
            id.Trade = TradePool[Pick(d, TradePool.Length)];
            id.Prefix = PrefixPool[Pick(Mix(d + 7UL), PrefixPool.Length)];

            id.No = 1000 + Pick(Mix(a ^ 0xA5A5A5A5A5A5A5A5UL), 9000);
            id.Gen = 1 + Pick(Mix(b ^ 0x5A5A5A5A5A5A5A5AUL), 99);
            id.Temper = (GuSysTemper)Pick(Mix(c ^ 0x3C3C3C3C3C3C3C3CUL), 4);

            id.Name = id.Form switch
            {
                1 => id.Grade + id.Domain + "系统",
                2 => id.Prefix + id.Domain + id.Trade + "系统",
                3 => id.Domain + id.Trade + "系统",
                _ => id.Grade + id.Domain + id.Trade + "系统",
            };
            id.ShortName = id.Name.Length <= 8 ? id.Name : id.Grade + id.Domain + "系统";
            return id;
        }

        // ── 全局当前身份：天机层只认这一个来源（面板、开场、台词都问它） ──
        private static GuSysIdentity? _current;

        /// <summary>当前这一局的系统。还没开局时为 null，调用方要用 <see cref="Ensure"/> 或兜底。</summary>
        public static GuSysIdentity? Current => _current;

        /// <summary>按种子确认身份：种子没变就不重算，变了就换一个新的「它」。</summary>
        public static GuSysIdentity Ensure(ulong seed)
        {
            var cur = _current;
            if (cur is not null && cur.Seed == seed) return cur;
            _current = FromSeed(seed);
            return _current;
        }

        /// <summary>拿当前身份，没有就按 0 号种子给一个兜底（不写进 _current，避免污染真种子）。</summary>
        public static GuSysIdentity CurrentOrFallback() => _current ?? FromSeed(0UL);

        /// <summary>清空（换局/换档时由接线层调，避免上一局的它串进下一局）。</summary>
        public static void Reset() => _current = null;

        // ═════════════════════════════════════════════
        // 开口
        // ═════════════════════════════════════════════

        private string Fill(string tpl)
        {
            if (string.IsNullOrEmpty(tpl)) return "";
            return tpl
                .Replace("{sig}", Name)
                .Replace("{code}", Code)
                .Replace("{gen}", GenZh)
                .Replace("{self}", SelfCall)
                .Replace("{addr}", Address);
        }

        /// <summary>开场那句「叮」。host 还没输入时传空——它自己会用「宿主」兜着。</summary>
        public string IntroZh(string? host = "")
        {
            int i = Pick(Mix(Seed + 11UL), IntroZhPool.Length);
            string s = Fill(IntroZhPool[i]);
            if (!string.IsNullOrWhiteSpace(host))
                s = s.Replace("宿主", host!.Trim());
            return s;
        }

        public string IntroEn(string? host = "")
        {
            int i = Pick(Mix(Seed + 13UL), IntroEnPool.Length);
            string s = Fill(IntroEnPool[i]).Replace("{gen}", GenEn);
            if (!string.IsNullOrWhiteSpace(host))
                s = s.Replace("Host,", host!.Trim() + ",", StringComparison.Ordinal);
            return s;
        }

        /// <summary>面板底部那句。salt 变，句子变——每次翻面板都能换一句听。</summary>
        public string Tagline(int salt = 0)
        {
            var pool = Taglines[(int)Temper];
            ulong v = Mix(Seed + (ulong)(uint)salt * 0x9E3779B1UL + 0x54A6_1F00UL);
            return pool[Pick(v, pool.Length)];
        }

        /// <summary>面板顶部那一行：「「太初蛊道签到系统」　No.0483　第 7 代　性冷峻」。</summary>
        public string HeaderLine(string sep = "　")
        {
            var sb = new StringBuilder();
            sb.Append(Signature).Append(sep).Append(Code)
              .Append(sep).Append(GenZh).Append(sep).Append("性").Append(TemperZh);
            return sb.ToString();
        }

        /// <summary>一行诊断（控制台 sys dump / 日志用）。</summary>
        public string Describe() =>
            string.Format(CultureInfo.InvariantCulture,
                "{0} {1} 形态{2} 脾气{3} 种子{4}",
                Signature, Code, Form, TemperZh, Seed);

        /// <summary>台词池自检用：某一性子的全部句子（探针查重、查空）。</summary>
        public static IReadOnlyList<string> LinesOf(GuSysTemper t) => Taglines[(int)t];

        /// <summary>词池规模自检用。</summary>
        public static (int grade, int domain, int trade, int prefix) PoolSizes() =>
            (GradePool.Length, DomainPool.Length, TradePool.Length, PrefixPool.Length);
    }
}
