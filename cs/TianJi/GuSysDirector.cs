using System;
using System.Collections.Generic;
using GuTianJi.Route;

namespace GuWheelMod.TianJi
{
    /// <summary>
    /// 系统语汇导演：专门管「模组自有事件」该怎么开口。
    ///
    /// 为什么不是塞进 GuHookRouter：Router 的规则全部来自本体 Hook（BeforeRoomEntered /
    /// AfterDeath / AfterItemPurchased 这类），它的 Point 命名空间是「本体在哪个回调点」。
    /// 而任务发布、面板打开、成就解锁、连击、沉默、流水小结这些是**模组自己的事**，
    /// 本体根本没有对应回调，硬塞进 Router 会让「Point 来自本体」这条取证纪律失效。
    ///
    /// 于是分成两条管线，出口都是 SayReq，统一交给 GuNarrPresenterShim：
    ///   本体事件：Hook → GuNarrEnginePatches → GuNarrBridge.Feed → GuHookRouter.Dispatch → SayReq
    ///   模组事件：主树调用点 → GuSysDirector.Fire → SayReq
    ///
    /// 三条硬纪律与 Router 一致：参数不够就不说（宁缺不错）；同类有冷却；一拍最多 MaxPerBeat 条。
    /// </summary>
    public sealed class GuSysDirector
    {
        private readonly struct Spec
        {
            public readonly string Category;
            public readonly int Cool;
            public readonly int Prio;
            public readonly bool NeedsArgs;
            public readonly int MaxArgs;

            public Spec(string cat, int cool, int prio, bool needsArgs, int maxArgs)
            {
                Category = cat; Cool = cool; Prio = prio; NeedsArgs = needsArgs; MaxArgs = maxArgs;
            }
        }

        /// <summary>一拍最多说几条（含 Router 那条之外的额外声）。</summary>
        public int MaxPerBeat = 2;

        private readonly Dictionary<string, Spec> _spec = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _lastBeat = new(StringComparer.Ordinal);
        private readonly List<SayReq> _pending = new(4);
        private readonly Action<string>? _log;

        private int _beat;
        private int _streak;
        private int _quietBeats;
        private int _records;
        private int _lastRecapAt;

        public int Suppressed { get; private set; }
        public int Emitted { get; private set; }
        public int Streak => _streak;

        /// <summary>连续多少拍一声没吭（宿主在连点、或者在发呆）。</summary>
        public int QuietBeats => _quietBeats;

        public IReadOnlyCollection<string> EventKeys => _spec.Keys;

        /// <summary>这个事件键会说的类别（给探针核对"每个键都指向表里存在的类别"）。</summary>
        public string CategoryOf(string eventKey)
            => _spec.TryGetValue(eventKey, out var sp) ? sp.Category : "";

        public GuSysDirector(Action<string>? log = null)
        {
            _log = log;
            Build();
        }

        // ------------------------------------------------------------------
        // 事件表：eventKey 与 gu_system_voice.json 的 eventMap 同名，改一处必须改两处
        // ------------------------------------------------------------------

        private void Build()
        {
            // 绑定与开场：这一批是「玩家第一次听见它」的地方，prio 最高
            // 叮的冷却 3 拍：允许"叮——绑定完成"这种连续两声，但不允许每拍都叮
            Add("sys.ding", "sys.ding", 3, 92, false, 1);
            Add("sys.bind", "bind", 0, 90, true, 1);

            // 任务
            Add("sys.task.issue", "sys.task.issue", 2, 74, true, 1);
            // needsArgs=true：模板是「结算：{0}，{1} 道痕。」，一个参数都没有时说出口就是半截话（E-848）
            Add("sys.task.settle", "sys.task.settle", 3, 72, true, 2);

            // 成就与播报
            Add("sys.achieve", "sys.achieve", 4, 80, true, 1);
            Add("sys.rank", "sys.rank", 4, 66, true, 1);
            Add("sys.streak", "sys.streak", 3, 60, true, 1);

            // 宿主档案（面板打开时读账）
            Add("sys.profile", "sys.profile", 3, 52, true, 3);

            // 压迫与沉默：系统的「在场感」不靠说话，靠它在不说话
            Add("sys.pressure", "sys.pressure", 5, 64, false, 0);
            Add("sys.silence", "sys.silence", 8, 40, false, 0);

            // 预告与交易
            Add("sys.trap", "sys.trap", 4, 70, false, 0);
            Add("sys.deal", "sys.deal", 3, 50, false, 0);

            // 生死与存档
            Add("sys.death", "death", 0, 99, false, 0);
            Add("sys.save", "sys.save", 2, 48, false, 0);

            // 流水小结
            Add("sys.recap", "sys.recap", 6, 38, true, 1);

            // 意志层（R970）：系统对宿主的评价。这四键由 GuWill 的结论驱动，
            // 参数都是「数字或称号」，没有就别说——needsArgs 一律 true。
            Add("sys.will.tendency", "sys.will.tendency", 8, 56, true, 4);
            Add("sys.will.refuse", "sys.will.refuse", 2, 58, true, 1);
            Add("sys.will.cold", "sys.will.cold", 10, 44, true, 1);
            Add("sys.will.respect", "sys.will.respect", 6, 62, true, 1);

            // 天机判定层（R971）：玩家主动摇的那一卦。
            // ask/good/bad 一定带点名（两枚：中文、英文），中文句只引 {0}、英文句只引 {1}；
            // even/decline 的句子没有占位符，所以 needsArgs=false——给了也会被 Select 忽略。
            Add("sys.fate.ask", "sys.fate.ask", 2, 76, true, 2);
            Add("sys.fate.good", "sys.fate.good", 2, 78, true, 2);
            Add("sys.fate.even", "sys.fate.even", 3, 60, false, 0);
            Add("sys.fate.bad", "sys.fate.bad", 2, 80, true, 2);
            Add("sys.fate.decline", "sys.fate.decline", 4, 56, false, 0);

            // 盘账层（R973）：一段结束时报这一段的真实计数。
            // 四类都带 4 枚实参（标签中、值、标签英、值），中文句只引 {0}{1}、英文句只引 {2}{3}。
            // close 是「没命中」时的兜底句——空手走也得有人说话。
            Add("sys.ledger.high", "sys.ledger.high", 6, 70, true, 4);
            Add("sys.ledger.low", "sys.ledger.low", 6, 68, true, 4);
            Add("sys.ledger.odd", "sys.ledger.odd", 8, 72, true, 4);
            Add("sys.ledger.close", "sys.ledger.close", 4, 52, true, 4);
        }

        private void Add(string key, string cat, int cool, int prio, bool needsArgs, int maxArgs)
            => _spec[key] = new Spec(cat, cool, prio, needsArgs, maxArgs);

        /// <summary>推进一拍（每次房间切换或每次战斗回合调一次）。</summary>
        public void Beat()
        {
            _beat++;
            if (_pending.Count == 0) _quietBeats++;
        }

        /// <summary>
        /// 抛一个模组自有事件。args 不够就静默（不产出半截句子）。
        /// </summary>
        public void Fire(string eventKey, params string[] args)
        {
            if (!_spec.TryGetValue(eventKey, out var sp))
            {
                _log?.Invoke("[Director] 未登记事件键：" + eventKey);
                return;
            }

            int got = args?.Length ?? 0;
            if (sp.NeedsArgs && got == 0)
            {
                Suppressed++;
                _log?.Invoke("[Director] 缺参跳过：" + eventKey);
                return;
            }
            if (sp.MaxArgs > 0 && got > sp.MaxArgs)
            {
                var cut = new string[sp.MaxArgs];
                Array.Copy(args!, cut, sp.MaxArgs);
                args = cut;
            }

            if (_lastBeat.TryGetValue(sp.Category, out int last) && _beat - last < sp.Cool)
            {
                Suppressed++;
                _log?.Invoke("[Director] 冷却跳过：" + eventKey);
                return;
            }

            _pending.Add(new SayReq(sp.Category, sp.Prio, args ?? Array.Empty<string>()));
            _log?.Invoke("[Director] " + eventKey + " → " + sp.Category);
        }

        /// <summary>取走本拍待说的台词（已去重、按优先级截断）。取完清空。</summary>
        public List<SayReq> Drain()
        {
            if (_pending.Count == 0) return new List<SayReq>(0);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var dedup = new List<SayReq>(_pending.Count);
            foreach (var p in _pending)
                if (seen.Add(p.Category)) dedup.Add(p);

            dedup.Sort((a, b) => b.Priority != a.Priority ? b.Priority.CompareTo(a.Priority) : 0);
            if (dedup.Count > MaxPerBeat)
            {
                Suppressed += dedup.Count - MaxPerBeat;
                dedup.RemoveRange(MaxPerBeat, dedup.Count - MaxPerBeat);
            }

            foreach (var p in dedup)
            {
                _lastBeat[p.Category] = _beat;
                Emitted++;
                _quietBeats = 0;
            }
            _pending.Clear();
            return dedup;
        }

        // ------------------------------------------------------------------
        // 便捷入口：主树调用点直接调这些，不用记 eventKey 字符串
        // ------------------------------------------------------------------

        public void Ding() => Fire("sys.ding");
        public void Bind(string hostName) => Fire("sys.bind", hostName);
        public void TaskNew(string taskName) => Fire("sys.task.issue", taskName);
        public void TaskDone(string taskName, int scars) => Fire("sys.task.settle", taskName, scars.ToString());

        public void Achieve(string name) => Fire("sys.achieve", name);
        public void Rank(string rankName) => Fire("sys.rank", rankName);
        public void Profile(string hostName, int steps, int balance)
            => Fire("sys.profile", hostName, steps.ToString(), balance.ToString());

        public void Pressure() => Fire("sys.pressure");
        public void Trap() => Fire("sys.trap");
        public void Deal() => Fire("sys.deal");
        public void Death() => Fire("sys.death");
        public void Save(string mark) => Fire("sys.save", mark);

        /// <summary>记一笔击杀，连到第 3 个时播连击（之后每 3 个一次）。</summary>
        public void NoteKill()
        {
            _streak++;
            if (_streak >= 3 && _streak % 3 == 0) Fire("sys.streak", _streak.ToString());
        }

        /// <summary>宿主受伤/受挫，连击清零。</summary>
        public void NoteHurt() => _streak = 0;

        /// <summary>记一条流水（GuVoice 每说一句都会调一次），每满 10 条回一句小结。</summary>
        public void NoteRecord(int totalRecords)
        {
            _records = totalRecords;
            if (_records - _lastRecapAt >= 10)
            {
                _lastRecapAt = _records;
                Fire("sys.recap", _records.ToString());
            }
        }

        /// <summary>沉默检测：连静 N 拍就问一句「你还在吗」，只问一次。</summary>
        public void CheckSilence(int quietThreshold = 6)
        {
            if (_quietBeats >= quietThreshold && _quietBeats % quietThreshold == 0)
                Fire("sys.silence");
        }

        // ── 意志层入口（R970）：由 GuWill 出结论，这里只负责把它变成一句话 ──

        /// <summary>
        /// 报画像。四参必须给全（空串也算给了）：
        /// 中文句用前两枚，英文句用后两枚；少给会让英文句露出 {3} 这种空洞。
        /// </summary>
        public void WillTendency(string titleZh, string axisZh, string titleEn = "", string axisEn = "")
            => Fire("sys.will.tendency", titleZh, axisZh, titleEn, axisEn);

        /// <summary>宿主拒了一桩活。</summary>
        public void WillRefuse(int refusals) => Fire("sys.will.refuse", refusals.ToString());

        /// <summary>冷下来了（拒活够数），不再主动搭话。</summary>
        public void WillCold(int refusals) => Fire("sys.will.cold", refusals.ToString());

        /// <summary>连着杀够数，系统高看你一眼。</summary>
        public void WillRespect(int streak) => Fire("sys.will.respect", streak.ToString());

        // ── 天机判定入口（R971）：问 → 摇 → 落档，四步各有各的话 ──

        /// <summary>到点了先问一句「摇一卦？」——不问就是强制播报，玩家没有参与感。</summary>
        public void FateAsk(string pointZh, string pointEn) => Fire("sys.fate.ask", pointZh, pointEn);

        /// <summary>吉/凶都要点名（中英各一枚，按 GuFateRoll.Args 的顺序）。</summary>
        public void FateGood(string pointZh, string pointEn) => Fire("sys.fate.good", pointZh, pointEn);

        public void FateBad(string pointZh, string pointEn) => Fire("sys.fate.bad", pointZh, pointEn);

        public void FateEven() => Fire("sys.fate.even");

        /// <summary>没摇也回一句：沉默本身也是一种回答，但那太省事了。</summary>
        public void FateDecline() => Fire("sys.fate.decline");

        // ── 盘账入口（R973）：命中就用 hit 的类别键说，没命中就让上层调 LedgerClose 兜底 ──

        /// <summary>
        /// 报一条盘账命中。eventKey 取 GuLedgerHit.Cat（sys.ledger.high/low/odd）；
        /// 四参必须是 GuLedgerHit.Args() 的顺序（标签中、值、标签英、值）。
        /// 语义判断在 GuLedger 的表里，导演层只负责开口。
        /// </summary>
        public void LedgerSay(string eventKey, string labelZh, string value, string labelEn)
            => Fire(eventKey, labelZh, value, labelEn, value);

        /// <summary>一段没命中时的兜底：只说「这一段记了几笔」。</summary>
        public void LedgerClose(string segZh, string count, string segEn)
            => Fire("sys.ledger.close", segZh, count, segEn, count);

        public void ResetRun()
        {
            _streak = 0;
            _quietBeats = 0;
            _records = 0;
            _lastRecapAt = 0;
            _lastBeat.Clear();
            _pending.Clear();
        }
    }
}
