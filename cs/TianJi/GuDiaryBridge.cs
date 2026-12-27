// GuDiaryBridge —— 把「本体钩子信号」翻译成「日记该记哪一笔」。
//
// 这一层补的是 R981 最大的一个洞：日记表里 14 类事件写得再好，若没有信号喂进来，
// 玩家真玩一局，日记十天里只落两三笔——「系统会写日记」就成了一句空话。
//
// 为什么单独一层、不塞进 Router：
//   Router 管的是「说什么话」（对应 gu_system_voice.json 的 44 个类别）；
//   日记管的是「记哪一笔」（对应 gu_system_diary.json 的 beat）。
//   两者的事件粒度不一样：Router 每个房间都要说话，日记只记值得记的。
//   硬塞在一起会让日记变吵——日记的分量在「稀」，不在「全」。
//
// 靠什么接：GuNarrBridge.OnFed 是「只记账不说话」的旁路观察者（R976 三志层已挂在那里），
//   本桥挂同一条通路，零侵入主树。已接的 11 个 Hook Patch 全部覆盖得到：
//     BeforeRoomEntered / BeforeCombatStart / AfterDeath / AfterCurrentHpChanged /
//     AfterItemPurchased / AfterRestSiteHeal / AfterRestSiteSmith / AfterRewardTaken /
//     AfterPotionUsed / AfterGoldGained / AfterActEntered
//
// 哪几类接不上（已取证，见 README 第三节）：
//   本体 Hook 类（MegaCrit.Sts2.Core.Hooks.Hook）**没有**通关钩子、**没有**事件选项钩子。
//   所以 winFinal / choiceMade / mapPick 三类只能由主树在对应位置主动调 OnRunWin / OnChoice / OnMapPick。
//   这三类在表里 bridge.sources 标的是 manual，不装作自动。
//
// 纪律：
//   · 信号不满足条件就不记，不硬凑（宁可空着，也不写一句假的）。
//   · 一次性（首夜/首杀/终局）整局只记一次，重开才清。
//   · 同类跨日冷却，避免「濒死」这种高频事件把日记刷成流水账。
//   · 桥自己不造句：正文与尾刺全部来自 gu_system_diary.json。

using System;
using System.Collections.Generic;
using GuTianJi.Route;

namespace GuTianJi.Diary
{
    /// <summary>
    /// 信号 → 日记 beat 的桥。纯 C#，零引擎依赖，可在探针里离线跑满分。
    /// </summary>
    public static class GuDiaryBridge
    {
        /// <summary>本桥能产生的全部 beat。探针拿它与表、与 bridge.sources 三方对齐。</summary>
        public static readonly string[] BeatIds =
        {
            "firstNight", "nearDeath", "firstKill", "eliteWin", "deathFinal",
            "bossDread", "restTalk", "haggle", "badCard", "curseGet",
            "potionWaste", "greed", "actClear",
            "choiceMade", "mapPick", "winFinal",
            "askName", "nameKnown", "nameFinal",
            // R990 三类：都不靠游戏事件触发，全靠日推（空白日由 Tick 自己补，另两类在 OnTick）
            "idleDay", "selfDay", "selfCritique",
        };

        /// <summary>整局只记一次的 beat。</summary>
        public static readonly string[] OnceIds =
        {
            "firstNight", "firstKill", "deathFinal", "winFinal",
            "askName", "nameKnown", "nameFinal",
        };

        /// <summary>
        /// 命名转折的日子：这一天系统才开口问他叫什么。
        /// 为什么是七日而不是首日：R981 最好的东西就是"他"这个距离感，一上来就叫名字，那层东西就没了。
        /// 七日是第一个里程碑（表里 milestones 也有 7），玩家在这个节点已经走了七八个房间，听过七八句嘴臭，
        /// 此刻系统忽然想知道他是谁——这个转折才有分量。
        /// </summary>
        public static int AskAt = 7;

        /// <summary>濒死门槛：血量比例低于它才值得记。设 0.25 而不是 0.35——0.35 天天踩，日记会变成病历。</summary>
        public static double LethalRatio = 0.25;

        /// <summary>见钱门槛：身上金币到这个数才记。这不是「捡到钱」，是「他手里有钱了」。</summary>
        public static int GreedGold = 150;

        /// <summary>还价门槛：单笔花费到这个数才算真掏了钱。</summary>
        public static int HaggleCost = 40;

        /// <summary>诊断计数。</summary>
        public static int Fed;
        public static int Wrote;
        public static int Skipped;
        public static string LastError = "";
        public static string LastBeat = "";
        public static string LastWhy = "";

        static readonly HashSet<string> _onceDone = new HashSet<string>(StringComparer.Ordinal);
        static readonly Dictionary<string, int> _lastDay = new Dictionary<string, int>(StringComparer.Ordinal);
        static readonly HashSet<string> _onceSet = new HashSet<string>(OnceIds, StringComparer.Ordinal);

        /// <summary>问过了没有。只挡 askName，不挡 nameKnown（名字可能是问完之后才设进来的）。</summary>
        static bool _asked;
        /// <summary>「知了名」这一笔写过了没有。</summary>
        static bool _nameWrote;
        /// <summary>系统此刻知不知道他叫什么。它决定终局用 deathFinal 还是 nameFinal。</summary>
        static bool _nameKnown;

        /// <summary>上一次「自记」发生在第几日。防止同一日重复写。</summary>
        static int _lastSelfDay;
        /// <summary>上一次「自评」发生在第几日。</summary>
        static int _lastCritDay;

        /// <summary>系统知不知道宿主名字。</summary>
        public static bool NameKnown => _nameKnown;
        /// <summary>问过了没有（诊断用）。</summary>
        public static bool Asked => _asked;

        /// <summary>同类跨日冷却：至少隔几日记一条。表里 bridge.sources 的 cool 与此处一致。</summary>
        public static int CoolOf(string beat)
        {
            switch (beat)
            {
                case "nearDeath": return 2;
                case "restTalk": return 2;
                case "haggle": return 2;
                case "badCard": return 2;
                case "curseGet": return 2;
                case "potionWaste": return 2;
                case "greed": return 3;
                case "actClear": return 1;
                case "choiceMade": return 1;
                case "mapPick": return 1;
                default: return 0;
            }
        }

        /// <summary>开新一局时清状态：一次性集合必须清，否则第二局永远不会写「第一夜」。</summary>
        public static void Reset()
        {
            _onceDone.Clear();
            _lastDay.Clear();
            _asked = false;
            _nameWrote = false;
            _nameKnown = false;
            _lastSelfDay = 0;
            _lastCritDay = 0;
            Fed = 0;
            Wrote = 0;
            Skipped = 0;
            LastError = "";
            LastBeat = "";
            LastWhy = "";
        }

        // =====================================================================
        // 信号 → beat
        // =====================================================================

        /// <summary>
        /// 这条信号该记哪一类。返回 null 表示「这一下不值得记」。
        /// 判断只看标量，不碰引擎对象——这样探针能造任意组合来验。
        /// </summary>
        public static string BeatOf(HookSignal sig)
        {
            if (sig is null) return null;
            switch (sig.Point)
            {
                // 进第一个房间 = 第一夜。后续房间由一次性挡住。
                case "BeforeRoomEntered":
                    return "firstNight";

                // 只有 BOSS 战前那一下才叫「尽头」。普通战不记。
                case "BeforeCombatStart":
                    return sig.Room == RoomKind.Boss ? "bossDread" : null;

                case "AfterDeath":
                    // 已知名的时候，终这一笔走 nameFinal——同一件事，但他有了名字。
                    // 这是整条命名线的落点：活到最后那一笔写着名字，和只写着「他」，是完全不同的两本书。
                    if (sig.IsPlayer) return _nameKnown ? "nameFinal" : "deathFinal";
                    if (sig.Room == RoomKind.Elite) return "eliteWin";           // 斩精英
                    if (sig.Room == RoomKind.Boss) return null;                  // BOSS 死不记首杀（另有 bossDread 铺垫）
                    return "firstKill";                                          // 一次性挡住第二次起

                case "AfterCurrentHpChanged":
                    if (!sig.IsPlayer || !sig.Alive) return null;
                    return sig.HpRatio <= LethalRatio ? "nearDeath" : null;

                case "AfterItemPurchased":
                    return sig.Cost >= HaggleCost ? "haggle" : null;

                case "AfterRestSiteHeal":
                case "AfterRestSiteSmith":
                    return "restTalk";

                case "AfterRewardTaken":
                    if (sig.Tag == "card") return "badCard";
                    if (sig.Tag == "curse") return "curseGet";
                    return null;

                case "AfterPotionUsed":
                    return "potionWaste";

                case "AfterGoldGained":
                    return sig.Gold >= GreedGold ? "greed" : null;

                case "AfterActEntered":
                    return "actClear";

                // 下面三个本体 Hook 不提供，只能靠主树调 OnXxx 造出来（R967 的 Router 里也预留了同名 Point）
                case "RunWin":
                    return _nameKnown ? "nameFinal" : "winFinal";
                case "EventChoice":
                    return "choiceMade";
                case "MapPointChosen":
                    return "mapPick";

                // 诅咒还有一条独立通路（若主树补了 CurseAdded 补丁）
                case "CurseAdded":
                    return "curseGet";

                default:
                    return null;
            }
        }

        // =====================================================================
        // 主入口
        // =====================================================================

        /// <summary>喂一条引擎信号。返回真写下的那一条；被门槛挡掉返回 null（不算错误）。</summary>
        public static GuDiaryEntry Feed(GuDiary diary, HookSignal sig)
        {
            if (diary is null || sig is null) return null;
            Fed++;
            string beat;
            try { beat = BeatOf(sig); }
            catch (Exception e) { LastError = "beat:" + e.Message; Skipped++; return null; }
            if (string.IsNullOrEmpty(beat)) { Skipped++; return null; }
            return Commit(diary, beat, "hook:" + sig.Point + (string.IsNullOrEmpty(sig.Tag) ? "" : "/" + sig.Tag));
        }

        /// <summary>事件三选一：主树在玩家点完选项后调。tag 可填选项标识，只进诊断。</summary>
        public static GuDiaryEntry OnChoice(GuDiary diary, string tag = "")
            => Feed(diary, new HookSignal { Source = SignalSource.System, Point = "EventChoice", Tag = tag ?? "" });

        /// <summary>挑路：主树在地图上选完下一个点后调。</summary>
        public static GuDiaryEntry OnMapPick(GuDiary diary, string tag = "")
            => Feed(diary, new HookSignal { Source = SignalSource.System, Point = "MapPointChosen", Tag = tag ?? "" });

        /// <summary>通关：本体无钩子，主树在结算页调。整局只记一次。</summary>
        public static GuDiaryEntry OnRunWin(GuDiary diary)
            => Feed(diary, new HookSignal { Source = SignalSource.System, Point = "RunWin" });

        /// <summary>
        /// 每推进一日调一次（接线器 TickDay 里）。只有这件事挂在这里，因为它不由任何游戏事件触发——
        /// 系统是在某个平常日子里自己开口的，不是打死了什么才问的。
        /// 两笔分开挡：askName 只问一次；nameKnown 等名字真到了才写，所以名字设得晚也补得上。
        /// </summary>
        public static void OnTick(GuDiary diary)
        {
            if (diary is null) return;
            if (!_asked && diary.Day >= AskAt)
            {
                _asked = true;
                Commit(diary, "askName", "tick:第" + diary.Day + "日开口");
            }
            if (_asked && !_nameWrote && !string.IsNullOrEmpty(diary.HostName))
            {
                _nameWrote = true;
                _nameKnown = true;
                Commit(diary, "nameKnown", "tick:名字到了");
            }

            // —— 下面两笔是 R990 加的：这一层从「记他」扩到「也记我自己」——
            // 一个只会记录宿主的系统，读起来是仪表盘。会数日子、会挑自己毛病的，才像个活物。
            int selfEvery = diary.Table?.SelfEvery ?? 5;
            int critEvery = diary.Table?.CritiqueEvery ?? 10;

            // 自评当天不写自记：一天里连落两笔「我自己的事」太吵，
            // 而且第 30 日会撞上里程碑，三笔并置就成了堆砌。
            bool critToday = critEvery > 0 && diary.Day % critEvery == 0 && _lastCritDay != diary.Day;

            if (selfEvery > 0 && diary.Day % selfEvery == 0 && _lastSelfDay != diary.Day && !critToday)
            {
                _lastSelfDay = diary.Day;
                Commit(diary, "selfDay", "tick:第" + diary.Day + "日 自记");
            }

            if (critToday)
            {
                _lastCritDay = diary.Day;
                Commit(diary, "selfCritique", "tick:第" + diary.Day + "日 自评");
            }
        }

        static GuDiaryEntry Commit(GuDiary diary, string beat, string why)
        {
            if (_onceSet.Contains(beat) && _onceDone.Contains(beat))
            {
                Skipped++; LastWhy = why + " · 一次性已记过"; return null;
            }
            int cool = CoolOf(beat);
            if (cool > 0 && _lastDay.TryGetValue(beat, out int last) && diary.Day - last < cool)
            {
                Skipped++; LastWhy = why + " · 冷却中（上次第" + last + "日）"; return null;
            }

            // 口气优先用「此刻的心情」（看过往几笔），没有明显心情才回落到这件事本身的口气。
            // 这一行就是「系统会吐槽」的全部机制：同一件事，心情不同说的话不同。
            string tone = Mood(diary);
            if (string.IsNullOrEmpty(tone)) tone = ToneOf(beat);

            var e = diary.Write(beat, WeatherOf(beat), tone);
            if (e is null)
            {
                Skipped++;
                LastError = "write:" + diary.LastError;
                LastWhy = why + " · 表拒绝";
                return null;
            }

            Wrote++;
            _lastDay[beat] = diary.Day;
            if (_onceSet.Contains(beat)) _onceDone.Add(beat);
            LastBeat = beat;
            LastWhy = why;
            return e;
        }

        // =====================================================================
        // 天候与口气：让同一句正文在不同状态下读起来不一样
        // =====================================================================

        public static string WeatherOf(string beat)
        {
            switch (beat)
            {
                case "nearDeath": return "redsun";   // 赤日：晒得人发昏，适合濒死
                case "firstKill": return "bloodfog"; // 血雾：头一次见血，天是红的
                case "eliteWin": return "gutide";    // 蛊潮：灵力涨，打得凶
                case "bossDread": return "bonerain"; // 骨雨：老人说这种天不该出门
                case "restTalk": return "stillwind"; // 无风：连灰都不动，他才睡得着
                case "actClear": return "bonerain";  // 过层如过雨
                default: return null;                // 其余交给表随机
            }
        }

        /// <summary>
        /// 系统此刻的心情。看**已经写下的最近三笔**，而不是看当前这一笔是什么事。
        /// 为什么：情绪有惯性。刚斩了精英，接下来几笔都该是带劲的；刚从鬼门关爬回来，接下来几笔都该是疲的。
        /// 如果每条都按事件硬编码口气，那就是一张对照表，不是一个人。
        /// 空串 = 没有明显情绪，交回表的随机（`GuDiary.PickTone`）。
        /// </summary>
        public static string Mood(GuDiary diary)
        {
            if (diary is null || diary.Count == 0) return "";
            var last = diary.Latest(3);
            for (int i = last.Count - 1; i >= 0; i--)      // 从最近往回找，最近的情绪最强
            {
                switch (last[i].BeatId)
                {
                    case "nearDeath": case "badCard": case "potionWaste": case "curseGet":
                        return "tired";
                    case "greed": case "haggle":
                        return "sour";
                    case "eliteWin": case "firstKill": case "actClear":
                        return "keen";
                    case "bossDread": case "deathFinal": case "nameFinal":
                        return "heavy";
                    case "restTalk": case "mapPick":
                        return "dry";
                    case "selfCritique":
                        return "sour";
                    // idleDay / selfDay 故意不参与心情：空白的一天没有情绪可言，
                    // 它不该把前后几笔都染成「干」——情绪该从最近那件**真事**接着走。
                }
            }
            return "";
        }

        public static string ToneOf(string beat)
        {
            switch (beat)
            {
                case "nearDeath": return "heavy";
                case "firstKill": return "cold";
                case "restTalk": return "tired";
                case "greed": return "keen";
                case "haggle": return "sour";
                case "badCard": return "dry";
                case "deathFinal": return "heavy";
                case "winFinal": return "tired";
                case "choiceMade": return "keen";
                case "mapPick": return "dry";
                case "idleDay": return "dry";
                case "selfDay": return "dry";
                case "selfCritique": return "sour";
                default: return null;
            }
        }

        // =====================================================================
        // 覆盖自检：表 / 桥 / 信号源 三方对齐
        // =====================================================================

        /// <summary>表里有、桥永远产不出来的 beat（milestoneN 是 Tick 自动写的伪类，不算缺口）。</summary>
        public static string[] Unmapped(GuDiaryTable t)
        {
            var miss = new List<string>();
            if (t is null) return miss.ToArray();
            foreach (var k in t.Beats.Keys)
            {
                if (k.StartsWith("milestone", StringComparison.Ordinal)) continue;
                if (Array.IndexOf(BeatIds, k) < 0) miss.Add(k);
            }
            return miss.ToArray();
        }

        /// <summary>桥会产生、但表里没有的 beat（会让 Write 返回 null，等于白记）。</summary>
        public static string[] Missing(GuDiaryTable t)
        {
            var miss = new List<string>();
            if (t is null)
            {
                miss.AddRange(BeatIds);
                return miss.ToArray();
            }
            foreach (var k in BeatIds) if (t.BeatOf(k) is null) miss.Add(k);
            return miss.ToArray();
        }

        public static string Describe()
        {
            int onceDone = _onceDone.Count;
            var sb = new System.Text.StringBuilder();
            sb.Append("日记桥 喂=").Append(Fed)
              .Append(" 写=").Append(Wrote)
              .Append(" 跳=").Append(Skipped)
              .Append(" 一次性=").Append(onceDone).Append("/").Append(OnceIds.Length)
              .Append(" 类=").Append(BeatIds.Length)
              .Append(" 门槛=血<=").Append(LethalRatio.ToString("0.00"))
              .Append("/金>=").Append(GreedGold)
              .Append("/花>=").Append(HaggleCost)
              .Append(" 名=").Append(_nameKnown ? "已知" : (_asked ? "问过未答" : "未问"));
            if (!string.IsNullOrEmpty(LastBeat)) sb.Append(" 末笔=").Append(LastBeat);
            if (!string.IsNullOrEmpty(LastError)) sb.Append(" 错=").Append(LastError);
            return sb.ToString();
        }
    }
}
