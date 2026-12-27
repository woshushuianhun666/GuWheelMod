// GuHookRouter —— 把「游戏里发生的事」翻译成「系统要说的那句话」。
//
// 为什么单独一层：
//   台词表（gu_system_voice.json）只管怎么说，不管什么时候说；
//   主树（398 个 .cs）里到处撒 Notify("shop.buy") 会变成散布在几十个文件里的字符串，
//   既没法测、也没法保证每个事件都被接上。所以中间加这一层：
//     引擎事实（Hook 点 + 少量标量） → HookSignal → Router → SayReq（类别 + 参数）
//   Router 是纯 C#、零引擎依赖，可以在 04_工具 的探针里离线跑，把「50 个事件键是否都有来源」
//   变成一条可执行断言，而不是靠人肉核对。
//
// 两类来源：
//   Engine —— 本体 Hook 点（进房间、开战、杀人、买东西、锻造、回血、加金币、掉血…）
//   System —— 模组自己的系统事件（点亮点、接任务、封印、面板开关、重开一局…）
//
// 纪律（与 GuVoice 一致）：
//   · 宁可沉默也不硬凑：条件不满足就不产生请求，Router 不负责兜底造句。
//   · 同一拍不刷屏：一拍最多 MaxPerBeat 条，同类台词有最小间隔。
//   · 带占位符的类别必须有参数：参数不足时整条规则这次不成立（跳过），绝不露出「差  道痕」。
//   · 每条规则必须绑死「信号点」——早期版本只判"在哪个房间"，结果 combat.start 在每个战斗拍
//     都被选中、21 拍里说了 8 次。房间只用来细分（精英/BOSS），点才是触发条件。

using System;
using System.Collections.Generic;

namespace GuTianJi.Route
{
    /// <summary>玩家所在的房间类型。Engine 侧从 AbstractRoom.RoomType 映射而来。</summary>
    public enum RoomKind
    {
        Other = 0,
        Combat,
        Elite,
        Boss,
        Shop,
        Rest,
        Event,
        Chest,
        Victory,
    }

    /// <summary>信号来源：本体引擎 / 模组内部系统。</summary>
    public enum SignalSource
    {
        Engine = 0,
        System,
    }

    /// <summary>
    /// 一次「发生了什么」。故意做成扁平结构：所有字段都是标量，
    /// 这样引擎侧 patch 里只做取数、不做判断，逻辑全在 Router 里可测。
    /// </summary>
    public sealed class HookSignal
    {
        public SignalSource Source = SignalSource.Engine;

        /// <summary>信号点名，例如 "BeforeRoomEntered" / "PanelLit"。规则靠它触发。</summary>
        public string Point = "";

        public RoomKind Room = RoomKind.Other;

        /// <summary>信号主体是不是玩家自己（玩家的死亡/掉血/加钱才算玩家的）。</summary>
        public bool IsPlayer;

        public bool Alive = true;

        /// <summary>玩家当前血量比 0~1。</summary>
        public double HpRatio = 1.0;

        public int Floor;
        public int Act = 1;
        public int Gold;
        public int Cost;         // 本次花费/差值（买不起时是差价）
        public int Value;        // 本次获得/损失量
        public int CardCost;     // 打出的牌的费用
        public int CurseCount;   // 卡组里的诅咒/状态数
        public int DeckSize;
        public int Energy;
        public int PanelPoints;  // 未花的天机点
        public int Level;        // 通用等级/次数（封印层数、音量档位等）

        /// <summary>附加标签：奖励类型 relic/card、任务标识、debuff 标记等。</summary>
        public string Tag = "";

        public HookSignal Clone() => (HookSignal)MemberwiseClone();
    }

    /// <summary>一条「请说出来」的请求：类别 + 参数。</summary>
    public readonly struct SayReq
    {
        public readonly string Category;
        public readonly string[] Args;
        /// <summary>越高越优先，同一拍超限时先丢低的。</summary>
        public readonly int Priority;

        public SayReq(string category, int priority, params string[] args)
        {
            Category = category;
            Args = args ?? Array.Empty<string>();
            Priority = priority;
        }

        public override string ToString() =>
            Category + (Args.Length == 0 ? "" : "(" + string.Join(",", Args) + ")");
    }

    /// <summary>一条规则：哪个信号点、什么条件、说什么、最小间隔几拍。</summary>
    internal sealed class Rule
    {
        public string EventKey = "";
        public string Point = "";
        public string Category = "";
        public int MinBeats = 1;
        public int Priority = 50;
        /// <summary>返回 null 表示参数不够，这次不说。</summary>
        public Func<HookSignal, string[]?>? Args;
        public Func<HookSignal, bool>? When;

        public bool Match(HookSignal s) =>
            string.Equals(s.Point, Point, StringComparison.Ordinal) && (When is null || When(s));
    }

    /// <summary>
    /// 事件 → 台词 的路由器。一次 Dispatch 最多产出一小串 SayReq，由调用方交给 GuNarrator。
    /// </summary>
    public sealed class GuHookRouter
    {
        private readonly Dictionary<string, Rule> _rules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _lastBeat = new(StringComparer.Ordinal);
        private int _beat;
        private readonly Action<string>? _log;

        /// <summary>同一拍最多说几条；多了会盖住画面，玩家会觉得吵。</summary>
        public int MaxPerBeat = 2;

        /// <summary>统计：每个类别被说出的次数（探针用来判覆盖与密度）。</summary>
        public readonly Dictionary<string, int> Hits = new(StringComparer.Ordinal);

        /// <summary>统计：被规则拦下的次数（条件不满足 / 冷却中 / 缺参数）。</summary>
        public int Suppressed;

        public GuHookRouter(Action<string>? log = null)
        {
            _log = log;
            BuildRules();
        }

        /// <summary>推进一拍（进房间、开战、开面板各算一拍），冷却按拍算。</summary>
        public void Beat() => _beat++;

        public int BeatIndex => _beat;

        /// <summary>已注册的全部事件键（对应 gu_system_voice.json 的 eventMap 键）。</summary>
        public IReadOnlyCollection<string> EventKeys => _rules.Keys;

        public string CategoryOf(string eventKey) =>
            _rules.TryGetValue(eventKey, out var r) ? r.Category : "";

        public string PointOf(string eventKey) =>
            _rules.TryGetValue(eventKey, out var r) ? r.Point : "";

        /// <summary>
        /// 派发一个信号，返回这一拍要说的台词（已按优先级截断到 MaxPerBeat）。
        /// </summary>
        public List<SayReq> Dispatch(HookSignal s)
        {
            var picked = new List<SayReq>(4);
            if (s is null) return picked;

            foreach (var kv in _rules)
            {
                var r = kv.Value;
                if (!r.Match(s)) continue;

                string[]? args = null;
                if (r.Args is not null)
                {
                    args = r.Args(s);
                    if (args is null) { Suppressed++; continue; }   // 参数不够 → 宁缺不错
                }

                if (_lastBeat.TryGetValue(r.Category, out int last) && _beat - last < r.MinBeats)
                {
                    Suppressed++;
                    continue;
                }

                picked.Add(new SayReq(r.Category, r.Priority, args ?? Array.Empty<string>()));
            }

            if (picked.Count == 0) return picked;

            // 同类只留一条（不同事件键可能映射到同一类别，比如 deck.curses 与 deck.curse）
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var dedup = new List<SayReq>(picked.Count);
            foreach (var p in picked)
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
                Hits.TryGetValue(p.Category, out int n);
                Hits[p.Category] = n + 1;
                _log?.Invoke("[Router] " + s.Point + " → " + p);
            }
            return dedup;
        }

        // =====================================================================
        // 规则表：每条都写明「本体哪里来的」和「凭什么说这句」
        // =====================================================================

        private void Add(string point, string eventKey, string category, int minBeats, int priority,
            Func<HookSignal, bool>? when = null, Func<HookSignal, string[]?>? args = null)
        {
            _rules[eventKey] = new Rule
            {
                EventKey = eventKey,
                Point = point,
                Category = category,
                MinBeats = minBeats,
                Priority = priority,
                When = when,
                Args = args,
            };
        }

        private static bool In(HookSignal s, RoomKind k) => s.Room == k;
        private static string I(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private void BuildRules()
        {
            // ---------- 进房间：系统的「预告」都挂在这里 ----------
            // Hook.BeforeRoomEntered(IRunState runState, AbstractRoom room)
            Add("BeforeRoomEntered", "room.shop", "shop.enter", 2, 60, s => In(s, RoomKind.Shop));
            Add("BeforeRoomEntered", "room.rest", "rest.enter", 2, 60, s => In(s, RoomKind.Rest));
            Add("BeforeRoomEntered", "event.enter", "event.enter", 1, 55, s => In(s, RoomKind.Event));
            Add("BeforeRoomEntered", "chest", "chest", 2, 55, s => In(s, RoomKind.Chest));

            // ---------- 开战：普通/精英/BOSS 一分为三 ----------
            // Hook.BeforeCombatStart(IRunState runState, ICombatState? combatState)
            Add("BeforeCombatStart", "combat.start", "combat.start", 1, 40, s => In(s, RoomKind.Combat));
            Add("BeforeCombatStart", "elite.warn", "elite.warn", 1, 85, s => In(s, RoomKind.Elite));
            Add("BeforeCombatStart", "boss.warn", "boss.warn", 1, 95, s => In(s, RoomKind.Boss));

            // ---------- 换幕 ----------
            // Hook.AfterActEntered(IRunState runState)；幕数当参数给台词
            Add("AfterActEntered", "act.enter", "act.enter", 3, 70, null,
                s => s.Act > 0 ? new[] { I(s.Act) } : null);

            // ---------- 死亡 ----------
            // Hook.AfterDeath(runState, combatState, creature, …)
            Add("AfterDeath", "death", "death", 1, 99, s => s.IsPlayer);
            Add("AfterDeath", "kill.boss", "kill.boss", 1, 90, s => !s.IsPlayer && In(s, RoomKind.Boss));
            Add("AfterDeath", "kill.elite", "kill.elite", 1, 80, s => !s.IsPlayer && In(s, RoomKind.Elite));
            Add("AfterDeath", "kill.any", "kill.any", 2, 30, s => !s.IsPlayer && In(s, RoomKind.Combat));

            // ---------- 血量 ----------
            // Hook.AfterCurrentHpChanged(runState, combatState, creature, delta) —— 只取宿主自己
            Add("AfterCurrentHpChanged", "damage.taken", "damage.taken", 2, 45,
                s => s.IsPlayer && s.Value > 0);
            Add("AfterCurrentHpChanged", "hp.low", "hp.low", 4, 88,
                s => s.IsPlayer && s.Alive && s.HpRatio <= 0.35);
            Add("AfterCurrentHpChanged", "hp.full", "hp.full", 6, 20,
                s => s.IsPlayer && s.Alive && s.HpRatio >= 0.999);

            // ---------- 出牌与能量（挂点由主树既有出牌钩子抛，不依赖本体 Hook） ----------
            Add("AfterCardPlayed", "card.play.big", "card.play.big", 3, 25, s => s.CardCost >= 2);
            Add("AfterEnergySpent", "energy.short", "energy.short", 4, 22, s => s.Energy <= 0);

            // ---------- 卡组 ----------
            Add("AfterCardAdded", "card.add", "card.add", 2, 35);
            Add("AfterCardAdded", "deck.thick", "deck.thick", 8, 18, s => s.DeckSize >= 30);

            // ---------- 商店 ----------
            // Hook.AfterItemPurchased(runState, player, entry, goldSpent)
            Add("AfterItemPurchased", "shop.buy", "shop.buy", 1, 40);
            // 买不起：本体没有 Hook，由商店点购买失败时抛（带差价做参数）
            Add("MerchantBuyFailed", "shop.poor", "shop.poor", 1, 40, null,
                s => s.Cost > 0 ? new[] { I(s.Cost) } : null);
            Add("MerchantCardRemoved", "shop.remove", "shop.remove", 1, 40);
            Add("MerchantLeft", "shop.leave", "shop.leave", 1, 30);

            // ---------- 火堆 ----------
            // Hook.AfterRestSiteHeal / AfterRestSiteSmith
            Add("AfterRestSiteHeal", "room.heal", "rest.heal", 1, 42);
            Add("AfterRestSiteSmith", "room.forge", "rest.forge", 1, 42);
            Add("AfterCardUpgraded", "card.upgrade", "card.upgrade", 1, 30);

            // ---------- 奖励与消耗品 ----------
            // Hook.AfterRewardTaken(runState, player, Reward)
            Add("AfterRewardTaken", "relic.gain", "relic.gain", 1, 38, s => s.Tag == "relic");
            // Hook.AfterPotionUsed(runState, combatState, potion, target)
            Add("AfterPotionUsed", "potion.use", "potion.use", 1, 35);

            // ---------- 金币与选路 ----------
            // Hook.AfterGoldGained(runState, player)
            Add("AfterGoldGained", "gold.rich", "gold.rich", 6, 16, s => s.Gold >= 300);
            Add("MapPointChosen", "map.choose", "map.choose", 1, 15);

            // ---------- 诅咒 / 状态 ----------
            // Hook.AfterPowerAmountChanged —— 玩家身上挂负面（Tag=debuff 由主树按 PowerModel 类型判）
            Add("AfterPowerAmountChanged", "deck.curses", "curse.gain", 3, 32,
                s => s.IsPlayer && s.Value > 0 && s.Tag == "debuff");
            Add("CurseAdded", "deck.curse", "curse.gain", 3, 32);

            // ---------- 模组内部系统事件（不是本体 Hook，由面板/任务/封印自己抛） ----------
            Add("PanelOpen", "panel.open", "panel.open", 1, 50);
            Add("PanelLit", "panel.lit", "node.lit", 1, 75);
            Add("NodeReady", "node.ready", "node.ready", 2, 60);
            Add("NodeDenied", "node.denied", "node.denied", 1, 45);
            Add("PanelOpen", "idle.points", "idle.points", 8, 12, s => s.PanelPoints > 0);
            Add("TaskNew", "task.new", "task.new", 1, 55);
            Add("TaskDone", "combat.playcards", "task.done", 1, 60, s => s.Tag == "cards");
            Add("TaskDone", "combat.noattack", "task.reverse", 1, 60, s => s.Tag == "noattack");
            Add("TaskDone", "combat.takenhp", "task.reverse", 1, 60, s => s.Tag == "takenhp");
            Add("TaskDone", "combat.nodamage", "combat.nodamage", 1, 70, s => s.Tag == "nodamage");
            Add("TaskDone", "act.clear.thindeck", "task.reverse", 1, 65, s => s.Tag == "thindeck");
            Add("RunRestart", "run.restart", "run.restart", 1, 90);
            Add("RunWin", "run.win", "win.run", 1, 99);
            Add("Seal", "seal", "seal", 1, 65, null, s => s.Level > 0 ? new[] { I(s.Level) } : null);
            Add("Unseal", "unseal", "unseal", 1, 65);
            Add("VolumeUp", "volume.up", "volume.up", 1, 8);
            Add("EventChoice", "event.choice", "event.choice", 1, 55);
            Add("EventDenied", "event.deny", "event.deny", 1, 55);
        }

        // =====================================================================
        // 自检：哪些事件键还没有规则？
        // =====================================================================

        /// <summary>返回没有任何规则认领的事件键。探针拿它当断言，空数组才算全通。</summary>
        public static string[] Missing(IEnumerable<string> expectedKeys)
        {
            var r = new GuHookRouter();
            var have = new HashSet<string>(r.EventKeys, StringComparer.Ordinal);
            var miss = new List<string>();
            foreach (var k in expectedKeys) if (!have.Contains(k)) miss.Add(k);
            return miss.ToArray();
        }
    }
}

