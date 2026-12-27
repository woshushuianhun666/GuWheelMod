using System;
using System.Collections.Generic;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>排着队等说的一句。</summary>
    public sealed class GuSayItem
    {
        public string Category = "";
        public string Text = "";
        public int Priority;
        public float EnqueuedAt;
        public float GapAtEnqueue;   // 入队那一刻已经等了多久（给「等太久了」判定用）

        public override string ToString() => $"{Category}/{Priority} {Text}";
    }

    /// <summary>
    /// 系统播报台：把「同时想说的一堆话」排成一句一句说。
    ///
    /// 为什么要有它（R1011 的病根）：日记、战报、选择、手记四路都直接调
    /// <see cref="GuBubbleLayer.SayText"/>，一仗打完的那一帧可能同时冒出「战报」
    /// 「手记末句」「奖励选择」三条，MaxLive=3 就变成三行同时打字、互相抢眼，
    /// 玩家读到的是噪声而不是有人在旁边说话。系统的「人味」恰恰来自节奏：
    /// 一次只说一句，重要的话先插队，说完留半秒空。
    ///
    /// 全部判断都在这里（纯 C#，没有 Godot），所以能被探针断言：
    /// 去重窗、插队、串行间隔、战斗里只留重话、积压裁剪、清队。
    /// </summary>
    public sealed class GuSayQueue
    {
        /// <summary>排着的上限。再多说明系统太吵，留最重的几句就够。</summary>
        public const int MaxPending = 6;

        /// <summary>两句话之间的空当（秒）。普通旁白留够呼吸。</summary>
        public const float GapNormal = 0.55f;

        /// <summary>重话（&gt;= UrgentPrio）可以快一点接上，但仍然不叠屏。</summary>
        public const float GapUrgent = 0.22f;

        /// <summary>同一句（同类别同文本）在这个窗口内不重复说。</summary>
        public const float DedupWindow = 90f;

        /// <summary>到这个优先级算「重话」：可插队、战斗里也放。</summary>
        public const int UrgentPrio = 70;

        /// <summary>战斗中低于这个优先级的攒着不如不说（玩家在看牌）。</summary>
        public const int CombatFloor = 40;

        /// <summary>排在队里超过这么久还没轮到，普通旁白直接作废（过时的话不如不说）。</summary>
        public const float StaleSeconds = 6f;

        private readonly List<GuSayItem> _pending = new();
        private readonly Dictionary<string, float> _saidAt = new();
        private float _clock;
        private float _sinceLast = 999f;

        public int PendingCount => _pending.Count;
        public int SaidCount { get; private set; }
        public int DroppedCount { get; private set; }
        public int DedupedCount { get; private set; }
        public int StaleCount { get; private set; }

        public float Clock => _clock;

        private static string KeyOf(string cat, string text) => (cat ?? "") + "\u0001" + (text ?? "");

        /// <summary>
        /// 想说话。返回 true = 收下了（不代表立刻说，等 Pump 放行）。
        /// 丢掉的理由分三种，各自计数，方便以后看日志判断是不是话太多：
        /// 去重（同句太近）、过吵（队列满了且这句最轻）、战斗中不值一说。
        /// </summary>
        public bool Enqueue(string category, string text, int priority, bool inCombat = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string cat = category ?? "";

            // 1) 同句去重：已经在说的、已经在排的、刚说过的，都不再进。
            string key = KeyOf(cat, text);
            if (_saidAt.TryGetValue(key, out float at) && _clock - at < DedupWindow)
            {
                DedupedCount++;
                return false;
            }
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Category == cat && _pending[i].Text == text)
                {
                    DedupedCount++;
                    return false;
                }
            }

            // 2) 战斗限流：轻话进战斗就作废（攒着出战斗再说已经过时了）。
            if (inCombat && priority < CombatFloor)
            {
                DroppedCount++;
                return false;
            }

            var item = new GuSayItem
            {
                Category = cat,
                Text = text,
                Priority = priority,
                EnqueuedAt = _clock,
            };

            // 3) 队列满：新来的比队里最轻的还轻 → 拒；否则挤掉最轻的。
            if (_pending.Count >= MaxPending)
            {
                int weakest = WeakestIndex();
                if (weakest < 0 || priority <= _pending[weakest].Priority)
                {
                    DroppedCount++;
                    return false;
                }
                _pending.RemoveAt(weakest);
                DroppedCount++;
            }

            Insert(item);
            return true;
        }

        /// <summary>
        /// 插队规则：重话（&gt;= UrgentPrio）放最前面 ——「你死了」不该排在「今天走了三房」后面；
        /// 其余按优先级降序、同级保持先后（同级的先来先说，才像一个人按顺序讲话）。
        /// </summary>
        private void Insert(GuSayItem item)
        {
            int at = _pending.Count;
            for (int i = 0; i < _pending.Count; i++)
            {
                if (item.Priority > _pending[i].Priority)
                {
                    at = i;
                    break;
                }
            }
            _pending.Insert(at, item);
        }

        private int WeakestIndex()
        {
            if (_pending.Count == 0) return -1;
            int idx = 0;
            for (int i = 1; i < _pending.Count; i++)
                if (_pending[i].Priority < _pending[idx].Priority) idx = i;
            return idx;
        }

        /// <summary>
        /// 推进时间，最多放一句出来。返回 null = 这帧不说。
        /// 一次只放一条是核心：叠着说就是噪声，串着说才像有人在旁边。
        /// </summary>
        public GuSayItem? Pump(float dt)
        {
            _clock += dt;
            _sinceLast += dt;

            // 过时的普通旁白先清掉（重话不过期：死讯、里程碑值得等）。
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                if (p.Priority < UrgentPrio && _clock - p.EnqueuedAt > StaleSeconds)
                {
                    _pending.RemoveAt(i);
                    StaleCount++;
                }
            }

            if (_pending.Count == 0) return null;

            var head = _pending[0];
            float gap = head.Priority >= UrgentPrio ? GapUrgent : GapNormal;
            if (_sinceLast < gap) return null;

            _pending.RemoveAt(0);
            _sinceLast = 0f;
            SaidCount++;
            _saidAt[KeyOf(head.Category, head.Text)] = _clock;

            // 去重表按窗口自然过期，顺手清旧的，免得更长一局越攒越大。
            if (_saidAt.Count > 256) PruneSaid();
            return head;
        }

        private void PruneSaid()
        {
            var dead = new List<string>();
            foreach (var kv in _saidAt)
                if (_clock - kv.Value >= DedupWindow) dead.Add(kv.Key);
            foreach (var k in dead) _saidAt.Remove(k);
        }

        /// <summary>进战斗：把排着的轻话全撤了，别在最需要安静的界面继续旁白。</summary>
        public int DropBelow(int priority)
        {
            int n = 0;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Priority < priority) { _pending.RemoveAt(i); n++; DroppedCount++; }
            }
            return n;
        }

        /// <summary>开面板 / 切幕 / 死亡结算：整队清空。</summary>
        public void Clear()
        {
            _pending.Clear();
            _sinceLast = 999f;
        }

        /// <summary>只读快照，给探针与调试用。</summary>
        public List<GuSayItem> Peek()
        {
            var copy = new List<GuSayItem>(_pending.Count);
            foreach (var p in _pending) copy.Add(p);
            return copy;
        }
    }
}
