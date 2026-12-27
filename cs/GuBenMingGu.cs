// 本命蛊 · 开局自选（2026-12-27 第二版：全卡池自选 + 可搜索选卡界面）
//
// ── 需求演进 ──
//   第一版（同日凌晨）：按参考模组（工坊 3781723792 蛊真人）做法，第 1 层随机三选一，
//     候选 = 本角色 CardPool ∩ 本道。实机日志暴露硬事实：
//       [本命蛊] YouhunMoZunCharacter 的「魂道」在本角色牌池里一张都没有，本次不弹
//     根因（已反编译核实）：QiDao 的 11 位尊者共用 StarterPool（4 张：气之/闭气/吐纳/呼吸），
//     Character.CardPool 里根本没有本道卡 —— 拿角色牌池当候选源是错的。
//   第二版（用户当轮口径）：候选改成「该尊者正 + 奇两个道属的**全部**卡牌」，玩家自己挑一张；
//     挑选界面复刻「三国杀：一将成名」模组荀勖 / 爻袁术两个先古遗物那套「查询卡牌界面」
//     （NSimpleCardSelectScreen + 搜索/类型/道属筛选，见 GuBenMingGuSearch.cs）。
//
// ── 钩子 ──
//   RitsuLib 生命周期 RoomEnteredEvent（同参考模组，但只要求 TotalFloor <= 1，不强制事件房）。
//
// ── 候选池 ──
//   ModelDb.AllCards ∩ {正, 奇} 两道，过滤：ShouldShowInCardLibrary、非 Status/Curse、
//   CanBeGeneratedInCombat（逐张 try/catch，第三方怪卡抛异常就跳过）。
//   道属判定统一走 GuDaoHen.SchoolOf（dao-map.json 2948 条 + 前缀 + 标题文本）。
//
// ── 记账 ──
//   user://gu_ben_ming_gu.json（seed + 角色 + 道 + Entry + 标题），按 run seed 区分。
//   卡面标签走 GuBenMingGuLabelPatch（卡面追加「本命蛊 · X道」）。
//
// ── 硬约束 ──
//   · 候选为空 ⇒ 不弹、留日志、下个房间再试；绝不硬塞一张。
//   · 全流程 try/catch，任何异常只降级，不拖停房间进入。
//   · 本文件不涉及任何图片生成（用户 2026-12-25 生图禁令）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using STS2RitsuLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>本命蛊：开局让玩家从本尊者「正 + 奇」两道的全部卡牌里自选一张，直接进初始牌组。</summary>
internal static class GuBenMingGu
{
    internal const string Tag = "[本命蛊]";

    /// <summary>落盘位（记本局已选的本命蛊，重进存档不重复弹）。</summary>
    internal const string SavePath = "user://gu_ben_ming_gu.json";

    /// <summary>一键关闭开关（存在即不弹，便于排查）。</summary>
    private const string OffSwitch = "user://gu_ben_ming_gu_off.txt";

    internal static string LastNote = "未接线";

    private static readonly List<IDisposable> Subs = new();

    /// <summary>本局已弹过的玩家（按 NetId），防同一局重复弹。</summary>
    private static readonly HashSet<ulong> FiredThisRun = new();

    /// <summary>已经打过的「本次不弹」诊断键（每进程每条只打一次）。R1109 起取代旧的 _nonDaosLogged。</summary>
    private static readonly HashSet<string> _noteLogged = new(StringComparer.Ordinal);

    private static ulong _runSeed;

    /// <summary>本局已定的本命蛊：卡 Entry → 道。卡面标签与本局查重都读它。</summary>
    internal static readonly Dictionary<string, string> Marked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 尊者 → 道属。键 = 角色类名去掉 Character 后缀（OrdinalIgnoreCase）。
    /// 数据来源：用户 2026-12-27 给的权威表（正 = 主修·成尊，奇 = 辅修）；无极/红莲为专修，只有正。
    /// 幽魂另挂「杀道」：用户口述「幽魂就是魂道，杀道」，表里奇修写的是食道，两条都留。
    /// </summary>
    private static readonly (string Key, string[] Daos)[] Table =
    {
        ("YuanShiXianZun",  new[] { "气道",   "奴道" }),
        ("XingxiuXianZun",  new[] { "智道",   "星道" }),
        ("WujiMoZun",       new[] { "律道" }),
        ("KuangmanMoZun",   new[] { "变化道", "力道" }),
        ("HonglianMoZun",   new[] { "宙道" }),
        ("YuanlianXianZun", new[] { "木道",   "画道" }),
        ("DaotianMoZun",    new[] { "偷道",   "宇道" }),
        ("JuyangXianZun",   new[] { "运道",   "血道" }),
        ("YouhunMoZun",     new[] { "魂道",   "食道", "杀道" }),
        ("LetuXianZun",     new[] { "土道",   "天道" }),
        ("DaaiXianZun",     new[] { "炼道",   "天道" }),
    };

    // ===== 接线 =====

    internal static void Attach()
    {
        try
        {
            if (FileAccess.FileExists(OffSwitch))
            {
                LastNote = "已被 " + OffSwitch + " 关闭，不接线";
                GD.Print(Tag + " " + LastNote);
                return;
            }

            Subs.Add(RitsuLibFramework.SubscribeLifecycle<RoomEnteredEvent>(OnRoomEntered, false));
            LastNote = "已接线（RoomEnteredEvent 订阅，尊者 " + Table.Length + " 位，正+奇两道全卡池自选）";
            GD.Print(Tag + " " + LastNote);
        }
        catch (Exception e)
        {
            LastNote = "接线失败: " + e.Message;
            GD.PrintErr(Tag + " " + LastNote);
        }
    }

    /// <summary>角色类名 → 道属数组；不在表里（本体角色、别人的模组角色）返回 null。</summary>
    internal static string[]? DaosOfCharacter(string typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return null;
        string n = typeName.EndsWith("Character", StringComparison.OrdinalIgnoreCase)
            ? typeName.Substring(0, typeName.Length - "Character".Length)
            : typeName;
        foreach (var row in Table)
            if (string.Equals(row.Key, n, StringComparison.OrdinalIgnoreCase)) return row.Daos;
        return null;
    }

    // ===== R1109：受众分类（尊者 / 本体 / 模组）=====

    internal enum CharKind { Zunzhe, Vanilla, Mod }

    /// <summary>杀戮尖塔本体六角色（类名去 Character 后缀，OrdinalIgnoreCase）。</summary>
    private static readonly string[] VanillaKeys =
    {
        "Ironclad", "Silent", "Defect", "Regent", "Necrobinder", "Fool",
    };

    internal static CharKind KindOf(object? character)
    {
        if (character is null) return CharKind.Mod;
        Type t = character.GetType();
        if (DaosOfCharacter(t.Name) is { Length: > 0 }) return CharKind.Zunzhe;
        string n = t.Name.EndsWith("Character", StringComparison.OrdinalIgnoreCase)
            ? t.Name.Substring(0, t.Name.Length - "Character".Length)
            : t.Name;
        bool nameHit = false;
        foreach (string v in VanillaKeys)
            if (string.Equals(v, n, StringComparison.OrdinalIgnoreCase)) { nameHit = true; break; }
        // 只认「类名 + 本体命名空间」两个都命中：光类名对得上不算 —— 别的模组完全可以
        //   复用一个叫 IroncladCharacter 的类（修罗铠甲这类沿用 IRONCLAD ID 的角色就是这么来的），
        //   那种要归「模组角色」，归错了就会绕过 benminggu_mod 开关。
        bool baseNs = (t.Namespace ?? "").StartsWith("MegaCrit", StringComparison.Ordinal);
        return nameHit && baseNs ? CharKind.Vanilla : CharKind.Mod;
    }

    // ===== 钩子 =====

    private static void OnRoomEntered(RoomEnteredEvent evt)
    {
        try
        {
            var st = RunManager.Instance?.DebugOnlyGetState();
            if (st is null) return;

            Player? me = LocalContext.GetMe(st);
            if (me?.Character is null) return;

            SyncRun(st);

            string charName = me.Character.GetType().Name;
            string[]? daos = DaosOfCharacter(charName);
            CharKind kind = KindOf(me.Character);
            bool anyMode = daos is null || daos.Length == 0;

            // ★R1109 受众四开关（RitsuLib 设置页 / 蛊界配置台同键同默认）
            if (kind == CharKind.Zunzhe)
            {
                if (!Flag(() => GuModSettings.BenMingGuZunzhe, true))
                {
                    NoteOnce("off-zunzhe-" + charName, charName + " 是尊者角色，但「尊者角色本命蛊」开关关着，本次不弹");
                    return;
                }
            }
            else
            {
                if (!Flag(() => GuModSettings.BenMingGuAny, true))
                {
                    NoteOnce("off-any-" + charName, charName + " 不是 11 位尊者（" + kind + "），且「非尊者角色本命蛊」总闸关着，本次不弹");
                    return;
                }
                bool on = kind == CharKind.Vanilla
                    ? Flag(() => GuModSettings.BenMingGuVanilla, true)
                    : Flag(() => GuModSettings.BenMingGuMod, true);
                if (!on)
                {
                    NoteOnce("off-" + kind + "-" + charName,
                             charName + " 属「" + (kind == CharKind.Vanilla ? "本体角色" : "模组角色")
                             + "」，对应开关关着，本次不弹");
                    return;
                }
            }

            if (AlreadyChosen()) return;                    // 本局已经定过本命蛊

            int floor = 0;
            try { floor = st.TotalFloor; } catch { }
            if (floor > 1) return;                          // 首层才发

            if (!FiredThisRun.Add(me.NetId)) return;        // 同局只弹一次

            TaskHelper.RunSafely(SelectAsync(st, me, daos ?? Array.Empty<string>(), anyMode));
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 房间钩子异常（已跳过）: " + e);
        }
    }

    /// <summary>读一个开关；读配置抛异常时按默认值（绝不因为设置坏了不弹）。</summary>
    private static bool Flag(Func<bool> get, bool fallback)
    {
        try { return get(); } catch { return fallback; }
    }

    /// <summary>同一个原因只打一行（防每进一个房间刷一次）。</summary>
    private static void NoteOnce(string key, string msg)
    {
        if (_noteLogged.Add(key)) GD.Print(Tag + " " + msg);
    }

    // ===== 自选流程 =====

    private static async Task SelectAsync(IRunState st, Player me, string[] daos, bool anyMode)
    {
        try
        {
            // 等房间 UI 稳定一帧再叠选择屏（照参考实现）
            try
            {
                if (Engine.GetMainLoop() is SceneTree tree)
                {
                    var timer = tree.CreateTimer(0.25);
                    await tree.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
                }
            }
            catch { }

            var pool = anyMode ? BuildPoolForAnyone(me) : BuildPool(daos);
            string daoText = anyMode ? "你的牌库 + 已勾选流派卡包" : string.Join(" / ", daos);
            if (pool.Count == 0)
            {
                FiredThisRun.Remove(me.NetId);
                GD.Print(Tag + " " + (me.Character?.GetType().Name ?? "?") + " 的「"
                         + daoText + "」全部卡池里一张可用的都没有，本次不弹");
                return;
            }

            GD.Print(Tag + " " + (me.Character?.GetType().Name ?? "?") + " 开局本命蛊候选（"
                     + daoText + "，共 " + pool.Count + "）："
                     + string.Join(" / ", pool.Take(8).Select(SafeTitle)) + (pool.Count > 8 ? " …" : ""));

            // 屏里显示的是「可变副本」，Owner 必须先指给玩家（参考实现同做法）
            var display = new List<CardModel>(pool.Count);
            foreach (var c in pool)
            {
                try
                {
                    var m = c.ToMutable();
                    m.Owner = me;
                    display.Add(m);
                }
                catch { }
            }
            if (display.Count == 0)
            {
                FiredThisRun.Remove(me.NetId);
                GD.Print(Tag + " 候选可变副本一张都没造出来，本次不弹");
                return;
            }

            CardModel? chosen = null;
            bool prevEnabled = GuBenMingGuSearchPatch.Enabled;
            string prevPrompt = GuBenMingGuSearchPatch.PromptText;
            try
            {
                GuBenMingGuSearchPatch.DaoOptions.Clear();
                foreach (string d in DaoChips(pool, daos)) GuBenMingGuSearchPatch.DaoOptions.Add(d);
                GuBenMingGuSearchPatch.PromptText = anyMode
                    ? "本命蛊 · 从你的牌库 + 已勾选流派卡包（共 " + pool.Count + " 张）里挑一张（点卡片即选；上方可搜索、可按类型/道属筛选）"
                    : "本命蛊 · 从「" + string.Join(" / ", daos) + "」里挑一张（点卡片即选；上方可搜索、可按类型/道属筛选）";
                GuBenMingGuSearchPatch.Enabled = true;

                // prompt 必须用真实存在的本地化键（缺键 LocTable 抛 LocException）；
                // 顶部真正想显示的那句由 GuBenMingGuSearchPatch 直接改写 _infoLabel。
                var prefs = new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, 1, 1);
                var screen = NSimpleCardSelectScreen.Create(display, prefs);
                NOverlayStack.Instance.Push(screen);
                var picked = await screen.CardsSelected();
                chosen = picked?.FirstOrDefault();
            }
            catch (Exception e)
            {
                GD.PrintErr(Tag + " 选卡界面异常，退回候选第一张: " + e.Message);
                chosen = display[0];
            }
            finally
            {
                GuBenMingGuSearchPatch.Enabled = prevEnabled;
                GuBenMingGuSearchPatch.PromptText = prevPrompt;
            }

            if (chosen is null)
            {
                FiredThisRun.Remove(me.NetId);
                GD.Print(Tag + " 玩家没选（关屏），下个房间再问");
                return;
            }

            string dao = "";
            try { dao = GuDaoHen.SchoolOf(chosen) ?? ""; } catch { }
            if (dao.Length == 0 && daos.Length > 0) dao = daos[0];   // R1109：非尊者模式 daos 为空，交给 SchoolOf 兜底

            await AddToDeckAsync(st, me, chosen, dao);
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 自选流程异常（已跳过）: " + e);
        }
    }

    /// <summary>筛选条的道属候选：尊者模式＝两道；通用模式＝池子里实际出现过的道属（最多 30 个）。</summary>
    private static IEnumerable<string> DaoChips(List<CardModel> pool, string[] daos)
    {
        if (daos.Length > 0) return daos;
        var set = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in pool)
        {
            string? d = null;
            try { d = GuDaoHen.SchoolOf(c); } catch { }
            if (string.IsNullOrWhiteSpace(d)) continue;
            if (seen.Add(d!)) { set.Add(d!); if (set.Count >= 30) break; }
        }
        return set;
    }

    // ===== R1109：非尊者角色的候选池 = 自己的牌库 ∪ 已勾选的流派/角色卡包 =====

    /// <summary>通用池上限：选择屏一次铺太多会卡，超过就只留前 1200 张（按费用/标题排完再截）。</summary>
    private const int AnyPoolCap = 1200;

    private static List<CardModel> BuildPoolForAnyone(Player me)
    {
        var list = new List<CardModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int own = 0, pack = 0, rejected = 0;

        // ① 自己的牌库（角色 CardPool）——哪怕这个角色的包被关掉，自己的牌也能挑
        try
        {
            var cardPool = me.Character?.CardPool;
            if (cardPool is not null)
            {
                foreach (var c in cardPool.AllCards)
                {
                    if (c is null) continue;
                    if (TryTakeAny(c, seen, ref rejected)) { list.Add(c); own++; }
                }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + " 读角色牌库失败（只用卡包）: " + e.Message); }

        // ② 已勾选的流派/角色卡包（GuCardPack.Allow ＝「这张卡本局允不允许出现」）
        try
        {
            foreach (var c in ModelDb.AllCards)
            {
                if (c is null) continue;
                bool allowed;
                try { allowed = GuCardPack.Allow(c); } catch { allowed = false; }
                if (!allowed) continue;
                if (TryTakeAny(c, seen, ref rejected)) { list.Add(c); pack++; }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + " 枚举卡包卡表失败: " + e.Message); }

        list.Sort((a, b) =>
        {
            int ca = SafeCost(a), cb = SafeCost(b);
            if (ca != cb) return ca.CompareTo(cb);
            return string.Compare(SafeTitle(a), SafeTitle(b), StringComparison.Ordinal);
        });

        if (list.Count > AnyPoolCap)
        {
            GD.Print(Tag + " 通用本命蛊候选过多（" + list.Count + "），只留前 " + AnyPoolCap + " 张");
            list.RemoveRange(AnyPoolCap, list.Count - AnyPoolCap);
        }

        GD.Print(Tag + " 通用池（非尊者）：自己牌库 " + own + " 张 + 已勾选卡包 " + pack
                 + " 张，可用 " + list.Count + " 张（异常跳过 " + rejected + "）");
        return list;
    }

    /// <summary>通用池的逐卡筛：库可见、非状态/诅咒/None、战斗中可生成、按 Entry 去重。</summary>
    private static bool TryTakeAny(CardModel c, HashSet<string> seen, ref int rejected)
    {
        try
        {
            if (!c.ShouldShowInCardLibrary) return false;
            var t = c.Type;
            if (t == CardType.Status || t == CardType.Curse || t == CardType.None) return false;
            if (!c.CanBeGeneratedInCombat) return false;
            string e = SafeEntry(c);
            if (e.Length > 0 && !seen.Add(e)) return false;
            return true;
        }
        catch { rejected++; return false; }
    }

    /// <summary>
    /// 候选 = ModelDb.AllCards ∩ 该尊者正+奇两道。
    /// 不用 Character.CardPool：QiDao 11 位尊者共用 StarterPool（4 张起手牌），按角色牌池筛必然为空。
    /// </summary>
    private static List<CardModel> BuildPool(string[] daos)
    {
        var want = new HashSet<string>(daos.Where(d => !string.IsNullOrWhiteSpace(d)), StringComparer.Ordinal);
        var list = new List<CardModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int scanned = 0, bySchool = 0, rejected = 0;

        try
        {
            foreach (var c in ModelDb.AllCards)
            {
                if (c is null) continue;
                scanned++;
                try
                {
                    if (!c.ShouldShowInCardLibrary) continue;
                    var t = c.Type;
                    if (t == CardType.Status || t == CardType.Curse || t == CardType.None) continue;
                    if (!c.CanBeGeneratedInCombat) continue;

                    string? dao = GuDaoHen.SchoolOf(c);
                    if (dao is null || !want.Contains(dao)) continue;
                    bySchool++;

                    string e = SafeEntry(c);
                    if (e.Length > 0 && !seen.Add(e)) continue;
                    list.Add(c);
                }
                catch { rejected++; }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 枚举全卡表失败: " + e.Message);
        }

        GD.Print(Tag + " 卡表扫描 " + scanned + " 张，命中两道 " + bySchool + " 张，可用 "
                 + list.Count + " 张（异常跳过 " + rejected + "）");

        // 稳定排序：先按道（按传入顺序），再按费用，再按标题
        var daoOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < daos.Length; i++) if (!daoOrder.ContainsKey(daos[i])) daoOrder[daos[i]] = i;

        list.Sort((a, b) =>
        {
            int da = DaoRank(a, daoOrder), db = DaoRank(b, daoOrder);
            if (da != db) return da.CompareTo(db);
            int ca = SafeCost(a), cb = SafeCost(b);
            if (ca != cb) return ca.CompareTo(cb);
            return string.Compare(SafeTitle(a), SafeTitle(b), StringComparison.Ordinal);
        });

        return list;
    }

    private static int DaoRank(CardModel c, Dictionary<string, int> order)
    {
        try
        {
            var d = GuDaoHen.SchoolOf(c);
            if (d is not null && order.TryGetValue(d, out int r)) return r;
        }
        catch { }
        return 999;
    }

    private static int SafeCost(CardModel c)
    {
        try { return c.EnergyCost.Canonical; } catch { return 99; }
    }

    // ===== 入牌组 + 记账 =====

    private static async Task AddToDeckAsync(IRunState st, Player me, CardModel shown, string dao)
    {
        try
        {
            // 屏里那张是可变副本；按 Id 取回规范卡，再造带 owner 的实例进牌组。
            CardModel canonical = shown;
            try { canonical = ModelDb.GetById<CardModel>(shown.Id) ?? shown; } catch { }

            var inst = me.RunState.CreateCard(canonical, me);
            try { inst.FloorAddedToDeck = 1; } catch { }
            try { if (LocalContext.IsMe(me)) SaveManager.Instance.MarkCardAsSeen(inst); } catch { }
            try { if (!me.DiscoveredCards.Contains(inst.Id)) me.DiscoveredCards.Add(inst.Id); } catch { }

            var res = await CardPileCmd.Add(inst, PileType.Deck);
            if (!res.success)
            {
                GD.PrintErr(Tag + " 入牌组失败: " + SafeTitle(canonical));
                return;
            }

            string entry = SafeEntry(inst);
            Marked[entry] = dao;
            SaveMarker(st, me, inst, dao);
            GD.Print(Tag + " 本命蛊已定：" + (me.Character?.GetType().Name ?? "?") + " ← "
                     + SafeTitle(inst) + "（" + dao + "，Entry=" + entry + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 入牌组异常（已跳过）: " + e);
        }
    }

    private static void SaveMarker(IRunState st, Player me, CardModel card, string dao)
    {
        try
        {
            ulong seed = 0;
            try { seed = st.Rng.Seed; } catch { }
            var rec = new Dictionary<string, string>
            {
                ["seed"] = seed.ToString(),
                ["char"] = me.Character?.GetType().Name ?? "",
                ["dao"] = dao,
                ["entry"] = SafeEntry(card),
                ["title"] = SafeTitle(card),
            };
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
            if (f is null)
            {
                GD.PrintErr(Tag + " 记账文件打不开（本局仍记住，但重启游戏后可能重弹）");
                return;
            }
            f.StoreString(System.Text.Json.JsonSerializer.Serialize(rec));
            f.Close();
            GD.Print(Tag + " 记账已落盘 " + SavePath + "（seed=" + seed + " char=" + rec["char"] + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 记账落盘失败: " + e.Message);
        }
    }

    // ===== 每局同步 =====

    private static void SyncRun(IRunState st)
    {
        ulong seed = 0;
        try { seed = st.Rng.Seed; } catch { }
        if (seed == _runSeed) return;

        _runSeed = seed;
        FiredThisRun.Clear();
        Marked.Clear();

        try
        {
            if (!FileAccess.FileExists(SavePath)) return;
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            if (f is null) return;
            string txt = f.GetAsText();
            f.Close();
            using var doc = System.Text.Json.JsonDocument.Parse(txt);
            if (!doc.RootElement.TryGetProperty("seed", out var se)) return;
            if ((se.GetString() ?? "") != seed.ToString()) return;
            if (!doc.RootElement.TryGetProperty("entry", out var en)) return;
            string? entry = en.GetString();
            if (string.IsNullOrEmpty(entry)) return;
            string dao = "";
            if (doc.RootElement.TryGetProperty("dao", out var da)) dao = da.GetString() ?? "";
            Marked[entry!] = dao;
            GD.Print(Tag + " 读到本局已定的本命蛊：" + entry + "（" + dao + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 读记账失败（按未定处理）: " + e.Message);
        }
    }

    internal static bool AlreadyChosen() => Marked.Count > 0;

    internal static bool TryGetDao(string? entry, out string dao)
    {
        dao = "";
        if (string.IsNullOrEmpty(entry)) return false;
        return Marked.TryGetValue(entry!, out dao!) && dao.Length > 0;
    }

    // ===== 小工具 =====

    internal static string SafeEntry(CardModel? card)
    {
        if (card is null) return "";
        try
        {
            string e = card.Id.Entry;
            if (!string.IsNullOrWhiteSpace(e)) return e!;
        }
        catch { }
        try { return card.GetType().Name; } catch { return ""; }
    }

    internal static string SafeTitle(CardModel? card)
    {
        if (card is null) return "?";
        try
        {
            string t = card.Title;
            if (!string.IsNullOrWhiteSpace(t)) return t!.Trim();
        }
        catch { }
        return SafeEntry(card);
    }
}
