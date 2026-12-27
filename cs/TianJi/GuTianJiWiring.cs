using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;
using STS2RitsuLib.RunData;
using GuWheelMod.GuSystem;
using GuWheelMod.GuSystem.Ui;
using GuTianJi.Route;
// ⚠ 不 using GuZhenRenWujiGuzhenrenChar：那边的 GuVoice 与本层 GuVoice 同名，一并进来就 CS0104。
//   纪事只按全限定名取一次（见 BuildSysPanelData）。

namespace GuWheelMod.TianJi;

/// <summary>
/// 天机存档载荷。RitsuLib 用 JSON 存这个对象，所以属性必须 public。
/// 五段都是字符串：前两段是现成的 Export()，后两段是 ExportPairs() 拍平成 k=v;k=v。
/// </summary>
public sealed class GuTianJiSave
{
    public string Sys { get; set; } = "";
    public string Voice { get; set; } = "";
    public string Will { get; set; } = "";
    public string Fate { get; set; } = "";
    public string Ledger { get; set; } = "";
    /// <summary>三志层（R976）：冒险志/战志/系统志三通道的导出串。
    /// 分隔符是 \u0001/\u0002/\u0003，不含 ; 和 |，能安全并进主存档。</summary>
    public string Chron { get; set; } = "";
    /// <summary>日记层（R981）：系统亲手写的第一人称私账。
    /// 与 Chron 分开存：三志是编年史，日记是私账，容量与语义都不同，混一条串会互相挤掉。</summary>
    public string Diary { get; set; } = "";
    /// <summary>存档版本。3 = 起有日记段。读到 1/2 时 Diary 为空，按缺失走，不算错。</summary>
    public int Ver { get; set; } = 3;
    /// <summary>这一局的「它」是哪个种子派生的（R1076）。十进制 ulong 字符串，空 = 旧档没这段。
    /// 为什么存种子不存名字：FromSeed 是纯函数，同一个种子跨进程必然同名，
    ///   存名字反而会在词表改动后与复算结果对不上。</summary>
    public string SysSeed { get; set; } = "";
}

/// <summary>
/// 天机接线器：把 R957~R973 七层离线产物接进游戏运行时。
///
/// 为什么要有这一层：七层都是纯 C# + 表，离开游戏能跑探针，但玩家一局都看不见。
/// 这一层只做八件事，不做业务：
///   1 读五张表　2 构造九个运行时　3 接 GuNarrBridge 三根线　4 逐类挂 11 个 Postfix
///   5 懒挂 UI 三层到 /root　6 存档（RitsuLib RunSavedData）　7 开局仪式　8 失败只打日志
///
/// 纪律：
///   · 全程 try/catch 包死，任何一步失败只记 LastError，绝不把玩家卡在加载界面。
///   · patch 一律逐类 CreateClassProcessor().Patch()，不走 ModEntry 的 3 组白名单
///     （白名单会把不在 Group1/2/3 的类静默跳过，见 E-855）。
///   · 存档用 public 的 RunSavedDataStore.For(ModId).Register&lt;T&gt;(key)，
///     不用 internal 的 SavedAttachedStateRegistry（我们够不着）。
/// </summary>
public static class GuTianJiWiring
{
    public const string ModId = "GuWheelMod";
    public const string SlotKey = "tianji";
    public const string TableSubDir = "TianJi";

    /// <summary>接线是否已完成（表 + 运行时 + patch 都过了）。</summary>
    public static bool Attached { get; private set; }

    /// <summary>最近一次失败原文（空串表示没失败）。</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>最近一条人类可读的进展说明，给控制台 sys dump 用。</summary>
    public static string LastNote { get; private set; } = "";

    // ── 五张表 ──
    public static GuSystemTable? Table { get; private set; }
    public static GuVoiceTable? VoiceTable { get; private set; }
    public static GuWillTable? WillTable { get; private set; }
    public static GuFateTable? FateTable { get; private set; }
    public static GuLedgerTable? LedgerTable { get; private set; }
    /// <summary>三志表（R976）。可选：缺了只是没有三志，不影响其余七层。</summary>
    public static GuChronicleTable? ChronTable { get; private set; }
    /// <summary>日记表（R981）。同样可选：缺了只是系统不写日记。</summary>
    public static GuTianJi.Diary.GuDiaryTable? DiaryTable { get; private set; }
    /// <summary>当场开口表（R995）。null = 没配「这句怎么说」，日记照写、气泡不弹。</summary>
    public static GuTianJi.Diary.GuVoiceTable? LiveTable { get; private set; }
    /// <summary>前世账本（R998）。null = 没读上，等于系统不记得上辈子。</summary>
    public static GuTianJi.Diary.GuLegacy? Legacy { get; private set; }
    /// <summary>系统纪事（R999）：我自己的值班日志，跨局跨天落盘。null = 没读上，纪事静默。</summary>
    public static GuTianJi.Chron.GuSystemLog? SysLogBook { get; private set; }
    /// <summary>系统手记（R1005）：我写给我自己的日记，一天一篇、跨局累积。null = 没读上，手记静默。</summary>
    public static GuTianJi.Chron.GuSysJournal? Journal { get; private set; }
    private static bool _legacyOpened;
    /// <summary>「身份未派生、面板走兜底名」是否已报警过（R1076：防这条静默退化再藏半年）。</summary>
    private static bool _fallbackWarned;
    private static int _lastEchoAt = -99;

    // ── 九个运行时 ──
    public static GuSystemState? State { get; private set; }
    public static GuVoice? Voice { get; private set; }
    public static GuNarrator? Narrator { get; private set; }
    public static GuSystemPresenter? Presenter { get; private set; }
    public static GuHookRouter? Router { get; private set; }
    public static GuSysDirector? Director { get; private set; }
    public static GuWill? Will { get; private set; }
    public static GuFate? Fate { get; private set; }
    public static GuLedger? Ledger { get; private set; }
    /// <summary>三志（R976）。null = 表没载上，所有写入变成静默空操作。</summary>
    public static GuChronicle? Chron { get; private set; }
    /// <summary>日记（R981）。null = 表没载上，WriteDiary 变成静默空操作。</summary>
    public static GuTianJi.Diary.GuDiary? Diary { get; private set; }

    // ── UI 三层 ──
    public static GuBubbleLayer? Bubbles { get; private set; }
    public static GuRecordPanel? Records { get; private set; }
    public static GuCrossingRitual? Ritual { get; private set; }
    /// <summary>三志面板（R976）。常驻挂着但不显示，Open 才亮。</summary>
    public static GuChroniclePanel? Chronicle { get; private set; }
    /// <summary>日记本面板（R981）。Layer 162，压在三志之上。</summary>
    public static GuDiaryPanel? DiaryBook { get; private set; }
    /// <summary>纪事面板（R999）。Layer 163，最上面：它是「我」，总该最后说话。</summary>
    public static GuSysLogPanel? SysLogPanel { get; private set; }
    /// <summary>手记面板（R1005）。Layer 164，压在纪事之上：这是我私下写的东西，最后才翻给我看。</summary>
    public static GuSysNotePanel? NotePanel { get; private set; }
    /// <summary>系统面板（R1036）。Layer 165，最上面：它是「宿主证」，翻开就该独占屏幕。</summary>
    public static GuSysPanel? SysPanel { get; private set; }
    /// <summary>这一局绑的那个「它」（R1036）。null = 还没开局，名字等开局的种子来派生。</summary>
    public static GuSysIdentity? Identity => GuSysIdentity.Current;
    /// <summary>键盘入口（R999）。null = 没挂上，四个面板一个都翻不出来。</summary>
    public static GuTianJiHotkeys? Hotkeys { get; private set; }

    /// <summary>
    /// 何时该主动开口（R1013）。血线三档、闷太久、一天贪太多——三种「该说话」的时刻。
    /// 池子里 hurt/greed/idle 三类台词原本零调用者，靠它接上。
    /// </summary>
    public static readonly GuTalkWatch Talk = new GuTalkWatch();

    /// <summary>核心运行时都活着才算可用。</summary>
    public static bool Ready =>
        State is not null && Voice is not null && Narrator is not null &&
        Router is not null && Director is not null;

    private static RunSavedDataStore? _store;
    private static RunSavedData<GuTianJiSave>? _slot;
    private static bool _patchDone;
    private static int _patchOk;
    private static int _patchTotal;
    /// <summary>最近一次见到的 RunState。接线器不自己去全局捞，靠 SaveRun/LoadRun/OnRunStart 喂进来。</summary>
    private static IRunState? _lastRun;

    /// <summary>喂一个 RunState 进来。主树在进房间/存档时顺手调一次，三志就能自动带层数。</summary>
    public static void RememberRun(IRunState? rs)
    {
        if (rs is not null) _lastRun = rs;
    }

    /// <summary>当前层数。拿不到就是 0（三志抬头会写「第0层」，看得见问题比藏起来好）。</summary>
    public static int CurrentFloor()
    {
        var rs = _lastRun;
        if (rs is null) return 0;
        try { return rs.TotalFloor; } catch { return 0; }
    }

    // ═════════════════════════════════════════════════════════════
    // 入口：ModEntry.Initialize() 里加一行
    //     try { GuWheelMod.TianJi.GuTianJiWiring.Attach(harmony); }
    //     catch (Exception e) { /* 已有 ModEntry 的日志 */ }
    // ═════════════════════════════════════════════════════════════
    public static void Attach(HarmonyLib.Harmony harmony)
    {
        if (Attached) { Log("已接线，跳过重复 Attach"); return; }

        try
        {
            // ── 1 读五张表 ──
            string dir = TableDir();
            Log("表目录：" + dir);
            if (!Directory.Exists(dir))
            {
                Fail("表目录不存在：" + dir);
                return;
            }

            Table = ParseTable(dir, "gu_system_nodes.json", GuSystemTable.Parse, "系统表");
            VoiceTable = ParseTable(dir, "gu_system_voice.json", GuVoiceTable.Parse, "台词表");
            WillTable = ParseTable(dir, "gu_system_will.json", GuWillTable.Parse, "意志表");
            FateTable = ParseTable(dir, "gu_system_fate.json", GuFateTable.Parse, "天机表");
            LedgerTable = ParseTable(dir, "gu_system_ledger.json", GuLedgerTable.Parse, "盘账表");

            // 三志表是增强项，不是核心：读不到只等于没日志，绝不因为缺它拖停整条接线。
            ChronTable = ParseTable(dir, "gu_system_chronicle.json", GuChronicleTable.Parse, "三志表");
            // 日记表同上：缺了等于系统不写日记，不影响其余层。
            DiaryTable = ParseTable(dir, "gu_system_diary.json", GuTianJi.Diary.GuDiaryTable.FromJson, "日记表");
            // 当场表（R995）：日记写的是第三人称，气泡说的是第二人称，两套话差距在立场。
            // 缺它只等于「系统写日记但不吭声」，不该拦下整条接线。
            LiveTable = ParseTable(dir, "gu_diary_voice.json", GuTianJi.Diary.GuVoiceTable.FromJson, "当场表");
            // 前世账本（R998）：不是表，是一份会长的存档。读不到 = 第一世，不报错。
            try
            {
                string lp = Path.Combine(dir, "gu_tianji_lives.dat");
                Legacy = GuTianJi.Diary.GuLegacy.Import(File.Exists(lp) ? File.ReadAllText(lp) : "");
                Log("前世账本：" + Legacy.Describe());
            }
            catch (Exception le)
            {
                Legacy = new GuTianJi.Diary.GuLegacy();
                Log("前世账本读取失败（按第一世走）：" + le.Message);
            }

            // 系统纪事（R999）：真正落盘的一本值班日志。它和日记不同 —— 日记只活这一局，
            // 这本账跨局跨天累积，所以「第 N 次开机」「自某日起」都是真数出来的，不是文案。
            try
            {
                string sp = Path.Combine(dir, "gu_system_log.log");
                SysLogBook = GuTianJi.Chron.GuSystemLog.Import(File.Exists(sp) ? File.ReadAllText(sp) : "");
                // countRuns=false：Attach 每次开游戏都会跑（包括读档回主菜单再进），
                // 那样「第 N 次开机」会虚高。真正的开机计数放在 OnRunStart 里记。
                SysLogBook.Boot(GuTianJi.Chron.GuSystemLog.Today(), countRuns: false);
                Log(SysLogBook.Describe());
                Log("纪事账龄：" + SysLogBook.Age());
            }
            catch (Exception se)
            {
                SysLogBook = new GuTianJi.Chron.GuSystemLog();
                Log("系统纪事读取失败（按新账走）：" + se.Message);
            }

            // 系统手记（R1005）：我写给我自己的日记，一天一篇，跨局累积、会翻旧账。
            // 与纪事分工：纪事一行一条（陪了多久），手记一段一篇（我怎么看你）。
            try
            {
                string np = Path.Combine(dir, "gu_sys_note.log");
                Journal = GuTianJi.Chron.GuSysJournal.Import(File.Exists(np) ? File.ReadAllText(np) : "");
                Journal.Boot(GuTianJi.Chron.GuSysJournal.Today(), countRuns: false);
                Log(Journal.Describe());
                Log("手记账龄：" + Journal.Age());
            }
            catch (Exception je)
            {
                Journal = new GuTianJi.Chron.GuSysJournal();
                Log("系统手记读取失败（按新本走）：" + je.Message);
            }

            if (Table is null || VoiceTable is null || WillTable is null ||
                FateTable is null || LedgerTable is null)
            {
                Fail("五张表没载全，接线中止（缺哪张见上一条日志）");
                return;
            }

            // ── 2 构造九个运行时 ──
            State = new GuSystemState(Table, Log);
            Voice = new GuVoice(VoiceTable, Log);
            Narrator = new GuNarrator(Voice, Log);
            Presenter = new GuSystemPresenter(State, Narrator, Log);
            Router = new GuHookRouter(Log);
            Director = new GuSysDirector(Log);
            Will = new GuWill(WillTable, Log);
            Fate = new GuFate(FateTable, 0);
            Ledger = new GuLedger(LedgerTable);
            Chron = ChronTable is null ? null : new GuChronicle(ChronTable, Log);
            Diary = DiaryTable is null ? null : new GuTianJi.Diary.GuDiary(DiaryTable);

            // ── 3 接桥三根线 ──
            GuNarrBridge.Router = Router;
            GuNarrBridge.Say = OnSay;
            GuNarrBridge.OnFed = OnFed;
            // IsOurHost 留空：让桥走自己的 Host(IRunState) 默认判定，
            // 我们不硬塞 lambda，避免把敌方 Player 认成宿主。

            // ── 4 逐类挂 patch ──
            AttachPatches(harmony);

            // ── 5 UI 懒挂（此刻可能还没 SceneTree，失败不算错）──
            EnsureUi();

            // ── 6 存档槽先注册一次，确保 finalize 之前到位 ──
            try { _ = Slot(); }
            catch (Exception e) { Log("存档槽注册失败（不致命）：" + e.Message); }

            Attached = true;
            LastNote = string.Format(
                "接线完成：表 {0} / 运行时 {1} / 补丁 {2}/{3} / 台词 {4} 类 / 节点 {5} 个 / 三志 {6} / 日记 {7}",
                ChronTable is null ? 5 : 6,
                Chron is null ? 9 : 10,
                _patchOk, _patchTotal,
                VoiceTable.Categories?.Count ?? 0,
                Table.Nodes?.Count ?? 0,
                ChronTable is null ? "未载" : "3 通道",
                DiaryTable is null ? "未载" : (DiaryTable.Beats.Count + " 类"));
            Log(LastNote);
        }
        catch (Exception e)
        {
            Fail("接线异常：" + e);
        }
    }

    // ═════════════════════════════════════════════════════════════
    // 桥回调：路由给出一个 SayReq，我们喂给叙述者与导演
    // ═════════════════════════════════════════════════════════════
    private static void OnSay(SayReq req)
    {
        try
        {
            EnsureUi();
            string said = Narrator?.Speak(req.Category, req.Args) ?? "";
            Director?.Beat();
            // 说出来的那句原样抄进系统志。
            // 为什么抄：流水（GuVoice.Record）记「第几步发生了什么」，系统志记「系统当时说了什么」，
            // 两者并排看才是跑团记录；只留一个就是干巴巴的日志。
            // 静默时 Speak 返回空串，这里自然不抄，跟 silentDropSys 规则一致。
            if (said.Length > 0)
            {
                int floor = 0;
                try { floor = CurrentFloor(); } catch { }
                Chron?.SysByCategory(req.Category, said, floor);
            }
        }
        catch (Exception e)
        {
            Log("Say 失败（" + req.Category + "）：" + e.Message);
        }
    }

    // ═════════════════════════════════════════════════════════════
    // 三志写入：给主树的抛点一行调一个
    // ═════════════════════════════════════════════════════════════

    /// <summary>旁路观察者：GuiNarrBridge 每收到一个信号就给一份，不占气泡、不说话。
    /// 现在做三件：进房间 → 冒险志 + 推日子（日记/气泡/前世都靠这一推）+ 系统纪事。
    /// 战志已由 R1000 的计量器单独喂（回合/打/挨/倒四个数从本体 Hook 抠）。</summary>
    private static void OnFed(HookSignal sig)
    {
        try
        {
            switch (sig.Point)
            {
                case "BeforeRoomEntered":
                    // ★R1002：这里以前只写三志、不推日子 —— MarkRoom 全树零调用者，
                    // 于是 TickDay 一辈子不跑：日记永远停在第 1 日、当场气泡一个都不弹、
                    // 前世的「你不是第一世」也永远开不了口。改用 MarkRoom（Adv + TickDay 一体）。
                    MarkRoom(sig.Floor, RoomKeyOf(sig.Room));
                    // R999：同一件事记两本账 —— 三志记事实（第几层·什么房），纪事记态度（我又说了什么）。
                    SysFeed(VoiceKindOf(RoomKeyOf(sig.Room)), "", null, sig.Floor);
                    break;
                case "BeforeActEntered":
                    // 换大层：写一条「无名处」，抬头换成「第N层入口」，与普通房间区分开
                    Chron?.Adv(sig.Floor, "unknown", "第" + Math.Max(1, sig.Act) + "层入口");
                    break;
            }

            // 日记桥（R985）：与三志走同一条旁路——都不说话、只记账——但用独立 try。
            // 为什么分开：日记写坏了不该连坐冒险志，三志写坏了也不该让日记跟着哑掉。
            // 桥自己带门槛（血量 0.25、金币 150、花费 40）、一次性（首夜/首杀/终局）、跨日冷却，
            // 所以这里可以无条件喂，不会被高频信号刷成流水账。
            if (Diary is not null)
            {
                try { GuTianJi.Diary.GuDiaryBridge.Feed(Diary, sig); }
                catch (Exception e2) { Log("日记桥失败（" + sig.Point + "）：" + e2.Message); }
            }
        }
        catch (Exception e) { Log("三志旁路失败（" + sig.Point + "）：" + e.Message); }
    }

    /// <summary>进房间：写一条冒险志。roomKey 用 <see cref="RoomKeyOf"/> 从本体 RoomType 转。
    /// R981：同时推进日记的日子——每进一个房间算过一日，但日记只有「有事」才写（见 WriteDiary）。</summary>
    public static void MarkRoom(int floor, string roomKey, string? roomNameOverride = null)
    {
        try
        {
            Chron?.Adv(floor, roomKey, roomNameOverride);
            // R1005：手记也要知道「今天走过这一房」，否则数不出来。
            try { Journal?.ObserveRoom(roomKey, floor); } catch { }
            // R1013：连着好几房我一句没说 → 该自嘲一句（idle 池原本零调用者）。
            // 账上写哪句，嘴上就说哪句：不另写死一句，否则账和嘴对不上。
            try
            {
                if (Talk.RoomPassed())
                {
                    string quiet = SysFeed("idle", "", null, floor);
                    if (!string.IsNullOrEmpty(quiet))
                    {
                        GuBubbleLayer.Instance?.SayText("idle", quiet, 46);
                        Log("[天机] 沉默开口：" + quiet);
                    }
                }
            }
            catch (Exception ie) { Log("沉默判定失败：" + ie.Message); }
            TickDay(floor);
        }
        catch (Exception e) { Log("冒险志写入失败：" + e.Message); }
    }

    /// <summary>推进一日。日记的日子感全靠这一条：不推进，所有条目都会挤在「首日」。
    /// R986：顺手把宿主名字同步进日记，并让桥检查今天该不该「开口问他叫什么」。
    /// 名字来源是 Narrator.HostName（穿越仪式里玩家自己输入的），所以顺序是「先同步名字、再推进日、再看该不该问」。</summary>
    public static void TickDay(int floor)
    {
        try
        {
            if (Diary is not null)
            {
                try
                {
                    string hn = Narrator?.HostName;
                    if (!string.IsNullOrEmpty(hn) && Diary.HostName != hn) Diary.HostName = hn;
                }
                catch (Exception e2) { Log("日记同步宿主名失败：" + e2.Message); }

                // ★R997：当场开口。日记是「事后翻」，玩家不点开就等于白写；
                //   每进一房，就把它刚记下那一笔用第二人称说一句，盖在画面上。
                //   两套话立场不同（日记写「他」= 旁观记录，气泡说「你」= 同行者），
                //   所以这里只吃 beatId / toneId / 日子 / 页码，不读日记正文，结构上不可能复读。
                GuTianJi.Diary.GuDiaryVoice.Breathe();
                int before = Diary.Count;
                Diary.Tick(floor);
                GuTianJi.Diary.GuDiaryBridge.OnTick(Diary);
                // R1013：日子一换，「今天贪了几件」重新数（血线档位不动：命是一整局的事）。
                try { Talk.NewDay("d" + Diary.Day); } catch { }

                // R1005：日子一换，就把上一天压成一篇手记（数、吐槽、旧账引用都在里面）。
                SyncJournal(floor);

                if (Diary.Count > before && LiveTable is not null)
                {
                    var last = Diary.Entries[Diary.Count - 1];
                    string say = GuTianJi.Diary.GuDiaryVoice.Say(
                        LiveTable, last.BeatId, last.ToneId, Diary.HostName, last.Day, Diary.Count);
                    if (!string.IsNullOrEmpty(say))
                    {
                        try { GuBubbleLayer.Instance?.SayText("diary", say, 40); }
                        catch (Exception e4) { Log("日记气泡弹出失败：" + e4.Message); }
                        // 留一行运行证据：以后翻日志就能看到「第几日·哪一类·说了什么」，
                        // 不必再靠截图判断系统到底吭声没有。
                        Log(string.Format("[天机] 日记 第{0}日「{1}」→ 气泡：{2}",
                            last.Day, last.BeatZh, say));
                    }
                }

                // ── R998 前世：这一局第一次翻页之后，先交代「这不是第一次」──
                // 为什么放在第一页之后而不是之前：第一页必须是「叮，穿越」那一下，
                // 玩家得先落地，系统才好说「你又来了」。
                if (Legacy is not null && Legacy.Past > 0 && !_legacyOpened && Diary.Count > 0)
                {
                    _legacyOpened = true;
                    var page = Diary.Write("legacyOpen");
                    if (page is not null)
                    {
                        page.Body = Legacy.Fill(page.Body, Legacy.Newest);
                        page.Jab = Legacy.Fill(page.Jab, Legacy.Newest);
                        Log("[天机] 前世开口：" + page.Body + (page.Jab.Length > 0 ? " ／ " + page.Jab : ""));
                        // R1013：前世这一声也要落在账上（legacy 池原本零调用者），
                        // 否则翻账时「这一世」像凭空开始的。
                        try { SysFeed("legacy", "past" + Legacy.Past, null, page.Floor); } catch { }
                        try
                        {
                            if (LiveTable is not null)
                            {
                                string lv = GuTianJi.Diary.GuDiaryVoice.Say(
                                    LiveTable, "legacyOpen", page.ToneId, Diary.HostName, page.Day, Diary.Count);
                                if (!string.IsNullOrEmpty(lv))
                                {
                                    GuBubbleLayer.Instance?.SayText("legacy", lv, 42);
                                    Log("[天机] 前世气泡：" + lv);
                                }
                            }
                        }
                        catch (Exception e5) { Log("前世气泡失败：" + e5.Message); }
                    }
                }
                // 隔一阵再拿上一世刺一句。全套只六个场合，且至少隔 6 页，防成祥林嫂。
                else if (Legacy is not null && Legacy.Past > 0 && Diary.Count - _lastEchoAt >= 6
                         && (Diary.Count * 13 + Diary.Day * 7) % 4 == 0)
                {
                    var page2 = Diary.Write("legacyEcho");
                    if (page2 is not null)
                    {
                        _lastEchoAt = Diary.Count;
                        page2.Body = Legacy.Fill(page2.Body, Legacy.Newest);
                        page2.Jab = Legacy.Fill(page2.Jab, Legacy.Newest);
                        Log("[天机] 前世回声：" + page2.Body);
                    }
                }

                // ── R998 记一世：死在这里 / 走完了，都要留档，下一世才有得提 ──
                if (Diary.Count > 0)
                {
                    var tail = Diary.Entries[Diary.Count - 1];
                    if (tail.BeatId == "deathFinal" || tail.BeatId == "winFinal")
                    {
                        if (Legacy is null) Legacy = new GuTianJi.Diary.GuLegacy();
                        string cause = tail.BeatId == "winFinal" ? "win" : "die";
                        Legacy.Remember(tail.Day, tail.Floor, cause, tail.Body);
                        // R1005：生死这一夜的手记必须当天写完，且要用红墨那种语气。
                        try
                        {
                            if (cause == "win") Journal?.ObserveWin(); else Journal?.ObserveDeath();
                            Journal?.ObserveHp(HpRatio());
                            FlushJournalNow(cause == "win" ? "通关" : "身死");
                        }
                        catch (Exception je) { Log("生死手记失败：" + je.Message); }
                        // R999：生死两笔在纪事里必须留痕——这是账本上唯一两行加粗的字。
                        SysFeed(cause == "win" ? "win" : "death", "", null, tail.Floor);
                        // R1013：这一世完结，血线档位归零；下一世从头数，别让第二局一开局就「已在濒死」。
                        try { Talk.ResetRun(); } catch { }
                        try
                        {
                            string lp = Path.Combine(TableDir(), "gu_tianji_lives.dat");
                            System.IO.File.WriteAllText(lp, Legacy.Export());
                            Log("[天机] 已记一世：" + Legacy.Describe());
                        }
                        catch (Exception e6) { Log("前世存档写入失败：" + e6.Message); }
                    }
                }
            }
        }
        catch (Exception e) { Log("日记日子推进失败：" + e.Message); }
    }

    /// <summary>系统动手写一条日记。beatId 取日记表 beats 的键；不存在的类静默不写（记 LastError）。</summary>
    public static GuTianJi.Diary.GuDiaryEntry? WriteDiary(string beatId, string? weatherId = null, string? toneId = null)
    {
        try { return Diary?.Write(beatId, weatherId, toneId); }
        catch (Exception e) { Log("日记写入失败（" + beatId + "）：" + e.Message); return null; }
    }

    // ── 日记桥的三个手工入口（R985）────────────────────────────────
    // 本体 Hook 类（MegaCrit.Sts2.Core.Hooks.Hook）没有通关钩子、没有事件选项钩子、没有选路钩子，
    // 这三件事拿不到引擎信号，只能由主树在对应位置各调一行。调不调都不会崩：Diary 未载时返回 null。
    // 其余 13 类全部由 OnFed 旁路自动接，主树一行都不用动。

    /// <summary>玩家在三选一的事件里点完选项后调。tag 可填选项标识，只进诊断，不影响日记文本。</summary>
    public static GuTianJi.Diary.GuDiaryEntry? DiaryChoice(string tag = "")
    {
        try { return Diary is null ? null : GuTianJi.Diary.GuDiaryBridge.OnChoice(Diary, tag); }
        catch (Exception e) { Log("日记「他选了」失败：" + e.Message); return null; }
    }

    /// <summary>玩家在地图上选完下一个点后调。</summary>
    public static GuTianJi.Diary.GuDiaryEntry? DiaryMapPick(string tag = "")
    {
        try { return Diary is null ? null : GuTianJi.Diary.GuDiaryBridge.OnMapPick(Diary, tag); }
        catch (Exception e) { Log("日记「挑路」失败：" + e.Message); return null; }
    }

    /// <summary>通关结算页调一次。整局只记一次，重复调返回 null。</summary>
    public static GuTianJi.Diary.GuDiaryEntry? DiaryWin()
    {
        try { return Diary is null ? null : GuTianJi.Diary.GuDiaryBridge.OnRunWin(Diary); }
        catch (Exception e) { Log("日记「终」失败：" + e.Message); return null; }
    }

    /// <summary>一场仗打完：写一条战志。verdict 取 high/low/odd。</summary>
    public static void MarkCombat(int floor, int turns, int dealt, int taken, int kills, string verdict = "odd")    {
        try { Chron?.Cmb(floor, turns, dealt, taken, kills, verdict); }
        catch (Exception e) { Log("战志写入失败：" + e.Message); }
    }

    /// <summary>系统说了句没走 GuVoice 的话（模组自己的抛点）：直接写系统志。</summary>
    public static void MarkSys(string labelZh, string text, int floor = 0)
    {
        try { Chron?.Sys(labelZh, text, floor); }
        catch (Exception e) { Log("系统志写入失败：" + e.Message); }
    }

    /// <summary>本体 RoomType → 三志表的房间键。传 object 是为了探针不引枚举也能测。</summary>
    public static string RoomKeyOf(object? roomType)
    {
        switch (roomType?.ToString() ?? "")
        {
            case "Monster": return "monster";
            case "Elite": return "elite";
            case "Boss": return "boss";
            case "Shop": return "shop";
            case "RestSite": return "rest";
            case "Treasure": return "treasure";
            case "Event": return "event";
            default: return "unknown";
        }
    }

    /// <summary>路由层 RoomKind → 三志表的房间键（信号里带的是这个枚举，不是本体 RoomType）。</summary>
    public static string RoomKeyOf(RoomKind kind)
    {
        switch (kind)
        {
            case RoomKind.Combat: return "monster";
            case RoomKind.Elite: return "elite";
            case RoomKind.Boss: return "boss";
            case RoomKind.Shop: return "shop";
            case RoomKind.Rest: return "rest";
            case RoomKind.Chest: return "treasure";
            case RoomKind.Event: return "event";
            default: return "unknown";
        }
    }

    // ═════════════════════════════════════════════════════════════
    // patch 挂载
    // ═════════════════════════════════════════════════════════════
    private static void AttachPatches(HarmonyLib.Harmony harmony)
    {
        if (_patchDone) return;
        _patchDone = true;

        // R1013：新一局重开，血线三档重新数（否则第二局永远不报「你半血了」）。
        try { Talk.ResetRun(); } catch { }

        var types = new[]
        {
            typeof(GuNarrRoomEnterPatch),
            typeof(GuNarrCombatStartPatch),
            typeof(GuNarrDeathPatch),
            typeof(GuNarrHpPatch),
            typeof(GuNarrShopPatch),
            typeof(GuNarrRestHealPatch),
            typeof(GuNarrRestSmithPatch),
            typeof(GuNarrRewardPatch),
            typeof(GuNarrPotionPatch),
            typeof(GuNarrGoldPatch),
            typeof(GuNarrActPatch),
            // R1000 战报计量：三志的战志通道从 R976 起就没人喂，这四个数只能从本体 Hook 抠
            typeof(GuMeterCombatStartPatch),
            typeof(GuMeterTurnPatch),
            typeof(GuMeterHpPatch),
            typeof(GuMeterKillPatch),
            typeof(GuMeterCombatEndPatch),
            // R1001 选择参与：拿奖励/嗑药/换幕，系统都要有话说（以前这三个 Hook 没人接）
            typeof(GuChoiceRewardPatch),
            typeof(GuChoicePotionPatch),
            typeof(GuChoiceMapPatch),
            // R1015 商店与收获：花钱和捡瓶子也是选择，别让系统在这个场合哑掉
            typeof(GuShopBuyPatch),
            typeof(GuShopPotionPatch),
            // R1076 开局绑定：OnRunStart 从 R997 起零调用者，身份层从未派生 ⇒ 每局同名。
            //   两个落点各管一端：新局（任意角色）与读档（进程重启后复原同一个「它」）。
            typeof(GuTianJiNewRunPatch),
            typeof(GuTianJiLoadRunPatch),
        };
        _patchTotal = types.Length;

        foreach (var t in types)
        {
            try
            {
                harmony.CreateClassProcessor(t).Patch();
                _patchOk++;
            }
            catch (Exception e)
            {
                Log("补丁 " + t.Name + " 挂载失败：" + e.Message);
            }
        }
        Log("补丁挂载 " + _patchOk + "/" + _patchTotal);
    }

    // ═════════════════════════════════════════════════════════════
    // UI 三层：挂 /root，幂等
    // ═════════════════════════════════════════════════════════════
    public static void EnsureUi()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null) return;

            if (Bubbles is null || !GodotObject.IsInstanceValid(Bubbles))
            {
                Bubbles = new GuBubbleLayer { Name = "GuTianJiBubbles", Layer = 95 };
                tree.Root.AddChild(Bubbles, false, Node.InternalMode.Disabled);
                GuBubbleLayer.Instance = Bubbles;
            }
            if (Records is null || !GodotObject.IsInstanceValid(Records))
            {
                Records = new GuRecordPanel { Name = "GuTianJiRecords", Layer = 94 };
                tree.Root.AddChild(Records, false, Node.InternalMode.Disabled);
                GuRecordPanel.Instance = Records;
            }
            if (Ritual is null || !GodotObject.IsInstanceValid(Ritual))
            {
                Ritual = new GuCrossingRitual { Name = "GuTianJiRitual", Layer = 96 };
                tree.Root.AddChild(Ritual, false, Node.InternalMode.Disabled);
                GuCrossingRitual.Instance = Ritual;
            }
            if (Chronicle is null || !GodotObject.IsInstanceValid(Chronicle))
            {
                Chronicle = new GuChroniclePanel { Name = "GuTianJiChronicle", Layer = 97 };
                tree.Root.AddChild(Chronicle, false, Node.InternalMode.Disabled);
                GuChroniclePanel.Instance = Chronicle;
            }
            // 日记本压在三志之上：玩家若同时开两本，日记在前（它更私密，也更该被先看到）
            if (DiaryBook is null || !GodotObject.IsInstanceValid(DiaryBook))
            {
                DiaryBook = new GuDiaryPanel { Name = "GuTianJiDiary", Layer = 98 };
                tree.Root.AddChild(DiaryBook, false, Node.InternalMode.Disabled);
                GuDiaryPanel.Instance = DiaryBook;
            }
            // 纪事（R999）：系统自己的值班日志。它不在这局里算账，只记「我陪了多久」。
            if (SysLogPanel is null || !GodotObject.IsInstanceValid(SysLogPanel))
            {
                SysLogPanel = new GuSysLogPanel { Name = "GuTianJiSysLog", Layer = 99 };
                tree.Root.AddChild(SysLogPanel, false, Node.InternalMode.Disabled);
                GuSysLogPanel.Instance = SysLogPanel;
            }
            // 手记（R1005）：我写给我自己的日记。压在纪事之上，因为它更私。
            if (NotePanel is null || !GodotObject.IsInstanceValid(NotePanel))
            {
                NotePanel = new GuSysNotePanel { Name = "GuTianJiSysNote", Layer = 100 };
                tree.Root.AddChild(NotePanel, false, Node.InternalMode.Disabled);
                GuSysNotePanel.Instance = NotePanel;
            }
            // 系统面板（R1036）：玩家第一次能看清「绑的是谁」——名字/编号/代次/脾气/在岗天数/最近三笔。
            if (SysPanel is null || !GodotObject.IsInstanceValid(SysPanel))
            {
                SysPanel = new GuSysPanel { Name = "GuTianJiSysPanel", Layer = 165 };
                tree.Root.AddChild(SysPanel, false, Node.InternalMode.Disabled);
                GuSysPanel.Instance = SysPanel;
            }
            // 键盘入口（R999）：不挂这一层，上面几个面板全都翻不出来（以前正是这样）。
            // ★R1085 修：这个 if 曾被一行注释挤到同一行 → 整句被当成注释，热键节点每次
            //   EnsureUi() 都新建一个（实测一局日志里「热键已挂」打 9 次 = 9 个节点抢 F1~F6）。
            //   注释必须独占一行，条件语句另起一行，这条以后随手改格式时别再挤回去。
            if (Hotkeys is null || !GodotObject.IsInstanceValid(Hotkeys))
            {
                Hotkeys = new GuTianJiHotkeys();
                tree.Root.AddChild(Hotkeys, false, Node.InternalMode.Disabled);
            }
        }
        catch (Exception e)
        {
            Log("UI 挂载失败（下次再试）：" + e.Message);
        }
    }

    /// <summary>玩家按开账本时调（R968 的 Open 要七个参数）。</summary>
    public static void OpenRecords(int steps, int balance, int lit, int total, int volume, float hpRatio)
    {
        try
        {
            EnsureUi();
            if (Records is null || Voice is null || Narrator is null) return;
            Records.Open(Voice, Narrator, steps, balance, lit, total, volume, hpRatio);
        }
        catch (Exception e) { Log("开账本失败：" + e.Message); }
    }

    /// <summary>玩家按开志时调：翻这一局的三志。startChannel 0=冒险志 1=战志 2=系统志。</summary>
    public static void OpenChronicle(int startChannel = 0)
    {
        try
        {
            EnsureUi();
            if (Chronicle is null) return;
            Chronicle.Open(Chron, startChannel);
        }
        catch (Exception e) { Log("开三志失败：" + e.Message); }
    }

    /// <summary>玩家按开日记时调：翻万象写的这本私账。startPage 0 = 最新页。</summary>
    public static void OpenDiary(int startPage = 0)
    {
        try
        {
            EnsureUi();
            if (DiaryBook is null) return;
            DiaryBook.Open(Diary, startPage);
        }
        catch (Exception e) { Log("开日记失败：" + e.Message); }
    }

    // ═════════════════════════════════════════════════════════════
    // R999 系统纪事：我自己的值班日志
    // ═════════════════════════════════════════════════════════════

    /// <summary>打开纪事面板。</summary>
    public static void OpenSysLog(int startPage = 0)
    {
        try
        {
            EnsureUi();
            if (SysLogPanel is null) return;
            SysLogPanel.Open(SysLogBook, Narrator?.HostName ?? "", HpRatio(), startPage);
        }
        catch (Exception e) { Log("开纪事失败：" + e.Message); }
    }

    // ═════════════════════════════════════════════════════════════
    // R1036 系统面板：它是谁
    // ═════════════════════════════════════════════════════════════

    private static int _panelSalt;

    /// <summary>F6：翻开系统面板。数据全部现读五本账，不新造一个数字。</summary>
    public static void OpenSysPanel()
    {
        try
        {
            EnsureUi();
            if (SysPanel is null) return;
            _panelSalt++;
            SysPanel.Open(BuildSysPanelData(_panelSalt), Identity);
        }
        catch (Exception e) { Log("开系统面板失败：" + e.Message); }
    }

    /// <summary>
    /// 面板要显示的六段。取数原则：
    ///   · 名字只问 <see cref="Identity"/>（一个事实只许一个来源）；
    ///   · 数字只读现成计数器（三志/流水/盘账/决断），不在这里另算一遍；
    ///   · 「最近三笔」直接抄纪事末三条——那是它自己写下的原话，不是重新润色过的。
    /// </summary>
    public static SysPanelData BuildSysPanelData(int salt = 0)
    {
        var id = Identity ?? GuSysIdentity.CurrentOrFallback();
        if (Identity is null && !_fallbackWarned)
        {
            _fallbackWarned = true;
            Log("[天机] 系统身份未派生：面板显示 0 号兜底名 " + id.Signature +
                "（若多局同名，先查 GuTianJiNewRunPatch 有没有挂上、开局 seed 是不是空）");
        }

        string host = Narrator?.HostName ?? "";
        int day = Diary?.Day ?? 1;
        int floor = CurrentFloor();
        int hp = (int)Math.Round(HpRatio() * 100f);

        string hostLine = string.Format(
            "{0}　·　蛊历 第{1}日　·　第{2}层　·　气血 {3}%",
            string.IsNullOrWhiteSpace(host) ? "无名宿主" : host, day, floor, hp);

        string age = SysLogBook?.Age() ?? "账还没开张";
        string ageLine = string.Format("{0}　·　第{1}局　·　已记 {2} 笔",
            age, SysLogBook?.Runs ?? 1, SysLogBook?.Count ?? 0);

        string statLine = string.Format(
            "三志 {0} 条　·　流水 {1} 条　·　盘账 {2} 命中　·　决断 {3} 次",
            Chron?.Total ?? 0, Voice?.RecordCount ?? 0, Ledger?.Hits ?? 0, Will?.Ticks ?? 0);

        var recent = new List<string>();
        try
        {
            var all = SysLogBook?.Entries;
            if (all is not null)
                for (int i = all.Count - 1; i >= 0 && recent.Count < 3; i--)
                {
                    var e = all[i];
                    if (e is null || string.IsNullOrWhiteSpace(e.Text)) continue;
                    recent.Add(e.Stamp + "　" + e.Text);
                }
        }
        catch (Exception e) { Log("面板取纪事失败：" + e.Message); }

        // ── R1038：蛊界纪事那本账（冒险日志遗物记的）——
        //    它记的是「逐幕逐节点的事实」，五本账记的是「系统怎么想」。两本账并列，
        //    面板上一眼能看出：同一支笔，一边写事，一边写话。 ──
        string journalLine = "";
        var journal = new List<string>();
        try
        {
            int total = GuZhenRenWujiGuzhenrenChar.GuJournal.Count;
            var all = GuZhenRenWujiGuzhenrenChar.GuJournal.Recent(80);
            int jMaxFloor = 0, jCombats = 0, jChoices = 0;
            var items = new List<SysJournalItem>(all.Count);
            foreach (var e in all)
            {
                if (e.Floor > jMaxFloor) jMaxFloor = e.Floor;
                if (string.Equals(e.Kind, "combat", StringComparison.Ordinal)) jCombats++;
                if (GuSysJournalView.IsChoice(e.Kind)) jChoices++;
                items.Add(new SysJournalItem(e.Floor, e.Turn, e.Kind, e.Text));
            }
            journalLine = GuSysJournalView.Digest(total, jMaxFloor, jCombats, jChoices);
            journal.AddRange(GuSysJournalView.RecentLines(items, 3, 38));
        }
        catch (Exception e) { Log("面板取蛊界纪事失败（不影响面板）: " + e.Message); }

        return SysPanelData.FromIdentity(id, hostLine, ageLine, statLine, recent, salt, journalLine, journal);
    }

    /// <summary>
    /// 记一笔。kind 取 <see cref="GuTianJi.Chron.GuSysLogVoice"/> 的键；
    /// text 传空 = 用台词池现挑一句（同一局同一处永远是同一句，seed 固定）。
    /// 返回真正落进账里的那句话（空 = 没记）。R1013 起用它：账上写的话，
    /// 必须就是当场念给宿主听的那句，否则「我记着我说的」就成了谎。
    /// </summary>
    public static string SysFeed(string kind, string where = "", string? text = null, int floorHint = -1)
    {
        try
        {
            if (SysLogBook is null) return "";
            int floor = floorHint >= 0 ? floorHint : CurrentFloor();
            int day = Diary?.Day ?? 0;
            int seed = (Diary?.Count ?? 0) * 31 + floor * 7 + day;
            string t = text;
            if (string.IsNullOrEmpty(t))
            {
                // R1013：血线那几句要说出真实读数（「{血}」不能填成「—」）——
                // 系统最能刺人的地方就是它报的数一个不差。
                int hpPct = -1;
                try { if (kind == "hurt") hpPct = (int)Math.Round(HpRatio() * 100f); } catch { }
                t = GuTianJi.Chron.GuSysLogVoice.Pick(kind, seed, Narrator?.HostName ?? "", day, floor,
                    where, SysLogBook.Runs, hpPct);
            }
            if (string.IsNullOrEmpty(t)) return "";

            var e = new GuTianJi.Chron.GuSysLogEntry
            {
                Date = GuTianJi.Chron.GuSystemLog.Today(),
                Clock = GuTianJi.Chron.GuSystemLog.Now(),
                Runs = SysLogBook.Runs,
                Day = day,
                Floor = floor,
                Kind = kind,
                Text = t,
                Where = where,
            };
            if (!SysLogBook.Append(e)) return "";   // 去重挡下，不算错

            // R1013：只要不是「进门」和「开机」，都算我开过口——沉默计数清零。
            if (kind != "room" && kind != "boot") Talk.Talked();

            SaveSysLog();
            Log("[天机] 纪事 " + e.Stamp + " ·" + kind + "· " + t);
            try { SysLogPanel?.Refresh(SysLogBook, Narrator?.HostName ?? "", HpRatio()); }
            catch { }
            return t;
        }
        catch (Exception e) { Log("纪事写入失败：" + e.Message); return ""; }
    }

    /// <summary>
    /// R1013：宿主掉血了（补丁在 AfterCurrentHpChanged 里调）。跌破半血/三成/一成五各报一次。
    /// 为什么放在计量 patch 里而不是自己再挂一个 Hook：那里已经拿到了 runState 和 delta，
    /// 而且已经判过「掉的是我们的宿主」—— 同一个事实只该被数一次。
    /// </summary>
    public static void OnHostHurt(IRunState? runState = null)
    {
        try
        {
            // 比例优先从「这一帧的 runState」读：计量补丁里手上就有一个，
            // 比走 _lastRun 少一帧落后（血线差一帧就可能把「一成五」报成「三成」）。
            float ratio = HpRatio();
            try
            {
                var p = GuNarrBridge.Host(runState ?? _lastRun);
                if (p is not null) ratio = (float)GuNarrBridge.Ratio(p.Creature);
            }
            catch { }

            int tier = Talk.CrossHp(ratio);
            if (tier <= 0) return;
            string said = SysFeed("hurt", "hp" + tier, null, CurrentFloor());
            if (string.IsNullOrEmpty(said)) return;
            try { GuBubbleLayer.Instance?.SayText("hurt", said, 66); } catch { }
            Log("[天机] 血线开口（第" + tier + "档 " + (ratio * 100f).ToString("0") + "%）：" + said);
            // 手记也要知道这一天最低到什么程度（R1005 的 MinHpPct 只认真实读数）。
            try { Journal?.ObserveHp(ratio); } catch { }
        }
        catch (Exception e) { Log("血线开口失败：" + e.Message); }
    }

    /// <summary>
    /// 一场仗打完（R1000 从 AfterCombatEnd 回调进来）。
    /// 同一场仗写两处：战志通道（事实：回合/打了/挨了/倒了）+ 纪事（态度：我又说了什么）。
    /// </summary>
    public static void OnCombatEnded(int turns, int dealt, int taken, int kills, int floor, string verdict)
    {
        try
        {
            int f = floor > 0 ? floor : CurrentFloor();
            var line = Chron?.Cmb(f, turns, dealt, taken, kills, verdict);
            Log(string.Format("[天机] 战报：第{0}层 {1}回合 打{2} 挨{3} 倒{4} → {5}{6}",
                f, turns, dealt, taken, kills, verdict,
                line is null ? "（战志通道未写：表里没这个判词档或 cmb 通道缺失）" : ""));

            SysFeed("combat", "", null, f);
            // R1005：手记的数只认这一场真实战报——打出去/挨回来/倒了几个，一个都不猜。
            try
            {
                Journal?.ObserveCombat(dealt, taken, kills, f);
                Journal?.ObserveHp(HpRatio());
            }
            catch (Exception je) { Log("手记战报累计失败：" + je.Message); }

            // 只在两种极端上当场吭声：压着打、或者惨胜。平常仗不值得打断玩家。
            if (verdict == "high" || verdict == "low")
            {
                string say = verdict == "high"
                    ? "这一场你没让它们碰着。记下了。"
                    : "赢了，但你看一眼自己血。这不叫赢，叫没死。";
                try { GuBubbleLayer.Instance?.SayText("combat", say, 38); }
                catch (Exception be) { Log("战报气泡失败：" + be.Message); }
                Log("[天机] 战报开口：" + say);
            }
        }
        catch (Exception e) { Log("战报写入失败：" + e.Message); }
    }

    /// <summary>
    /// 玩家做了一次「选择」（R1001 从 AfterRewardTaken / AfterPotionUsed 回调进来）。
    /// 一次选择写两处：日记桥的 choiceMade（事后能翻到自己当时选了什么）+ 纪事（我当场说了什么）。
    /// what 只放类型名（Reward / RelicReward / PotionModel 之类），不猜中文名 —— 猜错比不写更坏。
    /// </summary>
    public static void OnChoiceTaken(string kind, string what)
    {
        try
        {
            string tag = kind + (string.IsNullOrEmpty(what) ? "" : ":" + what);
            try
            {
                if (Diary is not null) GuTianJi.Diary.GuDiaryBridge.OnChoice(Diary, tag);
            }
            catch (Exception de) { Log("选择写日记失败：" + de.Message); }

            SysFeed(kind == "potion" ? "potion" : "choice", what, null, CurrentFloor());
            // R1013：一天里拿东西拿到第三件、第五件，我该开口了（greed 池原本零调用者）。
            // 药水不算贪：那是救命，不是收藏。
            try
            {
                int g = Talk.OnPicked(kind == "potion");
                if (g > 0)
                {
                    string gs = SysFeed("greed", "g" + g, null, CurrentFloor());
                    if (!string.IsNullOrEmpty(gs))
                    {
                        GuBubbleLayer.Instance?.SayText("greed", gs, 52);
                        Log("[天机] 贪婪开口（第" + g + "件）：" + gs);
                    }
                }
            }
            catch (Exception ge) { Log("贪婪判定失败：" + ge.Message); }
            // R1005：嗑药/拿东西都进手记的当日账（药瓶数是玩家最容易不认账的一项）。
            try
            {
                if (kind == "potion") Journal?.ObservePotion(); else Journal?.ObserveChoice();
            }
            catch { }

            // R1006：让「每一个选择」当场吭一声。纪事是账（事后翻），气泡才是陪伴（当下在场）。
            // 不能每次都开口，否则变成报幕机：用固定 seed 做确定性抽样（读档同一次选同一句）。
            try
            {
                int day = Diary?.Day ?? 0;
                int seed = day * 17 + (Chron?.Total ?? 0) * 5 + (what?.Length ?? 0);
                string[] pool = kind == "potion" ? PotionSay : ChoiceSay;
                bool speak = kind == "potion" ? ((seed & 1) == 0) : ((seed % 5) < 2);
                if (speak && pool.Length > 0)
                {
                    string say = pool[((seed & 0x7FFFFFFF) % pool.Length)];
                    GuBubbleLayer.Instance?.SayText(kind == "potion" ? "potion" : "choice", say, 34);
                    Log("[天机] 选择开口（" + kind + "）：" + say);
                }
            }
            catch (Exception be) { Log("选择气泡失败：" + be.Message); }
        }
        catch (Exception e) { Log("选择记账失败：" + e.Message); }
    }

    /// <summary>拿奖励/选牌时当场说的话。两句以内，别抢玩家的眼。</summary>
    private static readonly string[] ChoiceSay =
    {
        "拿了。这张牌我看过，能用。",
        "你选它的时候犹豫了一下。我记着。",
        "收好。别回头跟我说没牌打。",
        "行，你选你负责，账我记。",
        "这一手有点贪。贪死的人我见过不少。",
    };

    /// <summary>嗑药时说的话。</summary>
    private static readonly string[] PotionSay =
    {
        "喝了。早该喝。",
        "这瓶下去，命续了半截。",
        "瓶子空了，我记得你还有几瓶。",
        "疼就喝，不丢人。",
    };

    // ═════════════════════════════════════════════════════════════
    // R1015 商店与收获：花出去的钱、捡进来的瓶子，都要有人应声
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// 在店里买了一样东西（补丁在 AfterItemPurchased 里调）。
    /// 一笔买 = 三件事：写日记（事后翻得到）、进纪事（当值的账）、当场吭一声（陪伴）。
    /// why：商店是玩家性格最藏不住的地方——舍得/舍不得/咬牙买，系统不记就白瞎了这个场合。
    /// </summary>
    public static void OnPurchase(string what, int goldSpent)
    {
        try
        {
            int g = goldSpent < 0 ? 0 : goldSpent;
            string tag = "buy:" + what + ":" + g;
            try
            {
                if (Diary is not null) GuTianJi.Diary.GuDiaryBridge.OnChoice(Diary, tag);
            }
            catch (Exception de) { Log("购物写日记失败：" + de.Message); }

            SysFeed("choice", tag, null, CurrentFloor());
            try { Journal?.ObserveChoice(); } catch { }

            // 买也算「今天手里多了一件」，贪婪门槛照旧（药水通过另一个人口进，不算贪）。
            try
            {
                int gd = Talk.OnPicked(false);
                if (gd > 0)
                {
                    string gs = SysFeed("greed", "g" + gd, null, CurrentFloor());
                    if (!string.IsNullOrEmpty(gs))
                    {
                        GuBubbleLayer.Instance?.SayText("greed", gs, 52);
                        Log("[天机] 贪婪开口（第" + gd + "件）：" + gs);
                    }
                }
            }
            catch (Exception ge) { Log("购物贪婪判定失败：" + ge.Message); }

            // 贵的一定吭声（玩家在等值不值），便宜的三分之一抽样——读档同一笔同一句。
            int seed = (Diary?.Day ?? 0) * 19 + (Chron?.Total ?? 0) * 7 + g;
            bool speak = g >= 60 || ((seed & 0x7FFFFFFF) % 3) == 0;
            if (speak && BuySay.Length > 0)
            {
                string say = BuySay[(seed & 0x7FFFFFFF) % BuySay.Length]
                    .Replace("{N}", g.ToString());
                try { GuBubbleLayer.Instance?.SayText("shop.buy", say, 44); } catch { }
                Log("[天机] 购买开口（" + g + " 枚）：" + say);
            }
        }
        catch (Exception e) { Log("购买记账失败：" + e.Message); }
    }

    /// <summary>手里多了一瓶药水（买的/捡的/事件给的）。收获比花钱轻，只说一半。</summary>
    public static void OnPotionGot(string what)
    {
        try
        {
            string tag = "potionget:" + what;
            try
            {
                if (Diary is not null) GuTianJi.Diary.GuDiaryBridge.OnChoice(Diary, tag);
            }
            catch (Exception de) { Log("得药写日记失败：" + de.Message); }

            SysFeed("potion", tag, null, CurrentFloor());

            int seed = (Diary?.Day ?? 0) * 23 + (Chron?.Total ?? 0) * 5 + (what?.Length ?? 0);
            if ((seed & 1) == 0 && GotSay.Length > 0)
            {
                string say = GotSay[(seed & 0x7FFFFFFF) % GotSay.Length];
                try { GuBubbleLayer.Instance?.SayText("potion", say, 36); } catch { }
                Log("[天机] 得药开口：" + say);
            }
        }
        catch (Exception e) { Log("得药记账失败：" + e.Message); }
    }

    /// <summary>买东西时说的话（{N} = 花了几枚）。</summary>
    private static readonly string[] BuySay =
    {
        "花了 {N} 枚。你不是舍不得钱的人，我记着。",
        "{N} 枚。值不值，等它救你一次再说。",
        "买吧。钱是拿来换命的，不是拿来数的。",
        "{N} 枚出去了。这一笔我记在今天的账上。",
        "你在柜台前站了一会儿。那几秒我看见了。",
    };

    /// <summary>捡到瓶子时说的话。</summary>
    private static readonly string[] GotSay =
    {
        "多了瓶东西。别舍不得，死了它也是别人的。",
        "收着。真到那天，你会想起它。",
        "瓶盖别拧太紧，命比它脆。",
        "这一瓶，算你运气。",
        "我记下了：你手里有存货。",
    };

    /// <summary>换幕：新图生成（R1001 从 AfterMapGenerated 回调）。里程碑，不是选择。</summary>
    public static void OnActMap(int act)
    {
        try
        {
            int a = act <= 0 ? 1 : act;
            // E-88x：这里原先硬传 floorHint=0，实机账上写成「第0层」，等于把「不知道」
            // 当成事实记了。换幕时 CurrentFloor() 已经可用（RememberRun 在进图前喂过），
            // 就用真层数；真拿不到时它自己也是 0，但那是「确实没数」，不是「我写死 0」。
            int f = CurrentFloor();
            string text = "第" + a + "层的路铺好了。往下走，我看着。";
            SysFeed("room", "act" + a, text, f);
            // R1011：换幕是里程碑，值得当场说一句（重话，会插到队列最前）。
            try { GuBubbleLayer.Instance?.SayText("milestone", text, 72); }
            catch (Exception be) { Log("换幕气泡失败：" + be.Message); }
        }
        catch (Exception e) { Log("换幕记账失败：" + e.Message); }
    }

    /// <summary>落盘。1200 条满账约 120 KB，每次都写也不疼；写不进去只记日志，不拖停游戏。</summary>
    public static void SaveSysLog()
    {
        try
        {
            if (SysLogBook is null) return;
            string p = Path.Combine(TableDir(), "gu_system_log.log");
            File.WriteAllText(p, SysLogBook.Export());
        }
        catch (Exception e) { Log("纪事落盘失败：" + e.Message); }
    }

    // ═════════════════════════════════════════════════════════════
    // R1005 系统手记：我写给我自己的日记
    // ═════════════════════════════════════════════════════════════

    /// <summary>打开手记面板。</summary>
    public static void OpenSysNote(int startPage = 0)
    {
        try
        {
            EnsureUi();
            if (NotePanel is null) return;
            NotePanel.Open(Journal, Narrator?.HostName ?? "");
        }
        catch (Exception e) { Log("开手记失败：" + e.Message); }
    }

    /// <summary>
    /// 汇总一天：把观察袋压成一篇手记，入库落盘，并当场念末句给宿主听。
    /// 日子由日记的 Day 推（同一根轴），所以手记的「蛊历第几日」和日记本永远对得上。
    /// </summary>
    private static void SyncJournal(int floor)
    {
        try
        {
            if (Journal is null || Diary is null) return;
            int day = Diary.Day;
            if (day <= 0) return;

            if (Journal.CurDay <= 0)
            {
                Journal.BeginDay(day, floor);
                return;
            }
            if (Journal.CurDay == day) return;   // 同一天，继续攒

            var note = Journal.FlushDay(DateTime.Now, Narrator?.HostName ?? "");
            if (note is null) { Journal.BeginDay(day, floor); return; }

            SaveSysNote();
            // R1013：「我今天写了一篇」这件事本身，也该留在当值的账上（diary 池原本零调用者）。
            try { SysFeed("diary", note.Title, null, floor); } catch { }
            Log("[天机] 手记 " + note.Title + " ／ " + note.Body);
            try { NotePanel?.Refresh(Journal, Narrator?.HostName ?? ""); } catch { }
            if (note.Tail.Length > 0)
            {
                try { GuBubbleLayer.Instance?.SayText("diary", note.Tail, 42); }
                catch (Exception be) { Log("手记气泡失败：" + be.Message); }
                Log("[天机] 手记开口：" + note.Tail);
            }
            Journal.BeginDay(day, floor);
        }
        catch (Exception e) { Log("手记汇总失败：" + e.Message); }
    }

    /// <summary>生死两笔要当天写完，不能等下一日（死了就没有下一日了）。</summary>
    private static void FlushJournalNow(string why)
    {
        try
        {
            if (Journal is null) return;
            var note = Journal.FlushDay(DateTime.Now, Narrator?.HostName ?? "", force: true);
            if (note is null) return;
            SaveSysNote();
            Log("[天机] 手记（" + why + "）" + note.Title + " ／ " + note.Body);
            try { NotePanel?.Refresh(Journal, Narrator?.HostName ?? ""); } catch { }
            if (note.Tail.Length > 0)
            {
                try { GuBubbleLayer.Instance?.SayText("diary", note.Tail, 44); }
                catch { }
                Log("[天机] 手记开口：" + note.Tail);
            }
        }
        catch (Exception e) { Log("手记急写失败：" + e.Message); }
    }

    public static void SaveSysNote()
    {
        try
        {
            if (Journal is null) return;
            string p = Path.Combine(TableDir(), "gu_sys_note.log");
            File.WriteAllText(p, Journal.Export());
        }
        catch (Exception e) { Log("手记落盘失败：" + e.Message); }
    }

    /// <summary>真开一局时调一次：第 N 次开机是有意义的数字，只在这里加。</summary>
    public static void CountBoot(string reason = "")
    {
        try
        {
            if (SysLogBook is null) return;
            SysLogBook.Boot(GuTianJi.Chron.GuSystemLog.Today(), countRuns: true);
            SysFeed("boot", "", null, 0);
            Log("[天机] 开机计数 " + SysLogBook.Runs + " 次" + (reason.Length > 0 ? "（" + reason + "）" : ""));
        }
        catch (Exception e) { Log("开机计数失败：" + e.Message); }
    }

    /// <summary>房间键 → 台词池键。monster 与 unknown 都归 room（都是「进去了」）。</summary>
    public static string VoiceKindOf(string roomKey)
    {
        switch (roomKey)
        {
            case "elite": return "elite";
            case "boss": return "boss";
            case "shop": return "shop";
            case "rest": return "rest";
            case "treasure": return "chest";
            case "event": return "event";
            default: return "room";
        }
    }

    /// <summary>当前血量比。拿不到就 1（面板页脚语气会软一点，不影响记账）。
    /// 口径复用引擎补丁层的 Host/Ratio：那边已经处理了「不是我们的角色就返回 null」。</summary>
    public static float HpRatio()
    {
        try
        {
            var p = GuNarrBridge.Host(_lastRun);
            if (p is null) return 1f;
            return (float)GuNarrBridge.Ratio(p.Creature);
        }
        catch { return 1f; }
    }

    /// <summary>四个键的总入口。返回 true = 键被吃掉（调用方 SetInputAsHandled）。</summary>
    public static bool Hotkey(int which)
    {
        try
        {
            EnsureUi();
            switch (which)
            {
                case 0:
                    if (Records is not null && Records.IsOpen) { Records.Close(); return true; }
                    OpenRecords(Chron?.Total ?? 0, State?.Balance ?? 0, State?.LitCount ?? 0,
                        0, State?.VolumeUnlocked ?? 1, HpRatio());
                    return true;
                case 1:
                    if (Chronicle is not null && Chronicle.IsOpen) { Chronicle.Close(); return true; }
                    OpenChronicle(0);
                    return true;
                case 2:
                    if (DiaryBook is not null && DiaryBook.IsOpen) { DiaryBook.Close(); return true; }
                    OpenDiary(0);
                    return true;
                case 3:
                    if (SysLogPanel is not null && SysLogPanel.IsOpen) { SysLogPanel.Close(); return true; }
                    OpenSysLog(0);
                    return true;
                case 4:
                    if (NotePanel is not null && NotePanel.IsOpen) { NotePanel.Close(); return true; }
                    OpenSysNote(0);
                    return true;
                case 5:
                    if (SysPanel is not null && SysPanel.IsOpen) { SysPanel.Close(); return true; }
                    OpenSysPanel();
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception e) { Log("热键处理失败（" + which + "）：" + e.Message); return false; }
    }

    /// <summary>开局仪式（穿越那一下）。</summary>
    public static void BeginCrossing()
    {
        try
        {
            EnsureUi();
            // R1085b 打点：仪式到底有没有被叫起来。之前 12:03 那局「开机计数 +1、却零仪式痕迹」，
            //   分不清是「没调用」还是「调用了但早退/被吞」，所以三态各留一行。
            if (Ritual is null || Narrator is null || Director is null)
            {
                Log("[天机] 穿越仪式：跳过（Ritual=" + (Ritual is null ? "空" : "在") +
                    " / Narrator=" + (Narrator is null ? "空" : "在") +
                    " / Director=" + (Director is null ? "空" : "在") + "）");
                return;
            }
            Log("[天机] 穿越仪式：开演（宿主=" + (Narrator.HostName ?? "未签") + "）");
            Ritual.Begin(Narrator, Director);
        }
        catch (Exception e) { Log("开局仪式失败：" + e.Message); }
    }

    // ═════════════════════════════════════════════════════════════
    // 存档：RitsuLib RunSavedData（public API）
    // ═════════════════════════════════════════════════════════════
    private static RunSavedData<GuTianJiSave> Slot()
    {
        _store ??= RunSavedDataStore.For(ModId);
        _slot ??= _store.Register<GuTianJiSave>(SlotKey);
        return _slot!;
    }

    /// <summary>把九个运行时的当前状态压进这一局的存档槽。</summary>
    public static void SaveRun(IRunState? rs)
    {
        RememberRun(rs);
        if (rs is not RunState run)
        {
            LastNote = "存档跳过：拿不到 RunState（传进来的是 " + (rs?.GetType().Name ?? "null") + "）";
            return;
        }
        try
        {
            Slot().Modify(run, p =>
            {
                p.Sys = State?.Export() ?? p.Sys;
                p.Voice = Voice?.ExportRecord() ?? p.Voice;
                p.Will = Will?.Export() ?? p.Will;
                p.Fate = Pack(Fate?.ExportPairs());
                p.Ledger = Pack(Ledger?.ExportPairs());
                p.Chron = Chron?.Export() ?? p.Chron;
                p.Diary = Diary?.Export() ?? p.Diary;
                // R1076：身份种子也要进档。只派生一次、重启进程 _current 就空的旧实现，
                //   会让面板退回 0 号种子（全服固定名）。存种子 = 读档能复算出同一个"它"。
                if (GuSysIdentity.Current is { } sidNow)
                    p.SysSeed = sidNow.Seed.ToString(CultureInfo.InvariantCulture);
                p.Ver = 3;
            });
            int hits = Ledger?.Hits ?? 0;
            LastNote = "存档已写：系统 " + (State?.Export()?.Length ?? 0) + " B / 流水 " +
                       (Voice?.RecordCount ?? 0) + " 条 / 盘账 " + hits + " 命中 / 三志 " +
                       (Chron?.Total ?? 0) + " 条 / 日记 " + (Diary?.Count ?? 0) + " 条";
        }
        catch (Exception e)
        {
            LastNote = "存档失败：" + e.Message;
            Log(LastNote);
        }
    }

    /// <summary>读回这一局的存档；没有就是新局，不算错。</summary>
    public static void LoadRun(IRunState? rs)
    {
        RememberRun(rs);
        if (rs is not RunState run) return;
        try
        {
            if (!Slot().TryGet(run, out var p) || p is null)
            {
                LastNote = "存档无天机段（新局或清档）";
                return;
            }

            // R1076：读档先把「它」复原。存档里有种子就复算（纯函数，同名同号同代），
            //   没有（旧档）才让调用方按本局 Rng 种子补派生——两条路都能落到同一个名字。
            if (GuSysIdentity.Current is null && !string.IsNullOrEmpty(p.SysSeed)
                && ulong.TryParse(p.SysSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var savedSeed)
                && savedSeed != 0UL)
            {
                var idn = GuSysIdentity.Ensure(savedSeed);
                LastNote = "系统身份（存档复原）：" + idn.Describe();
                Log("[天机] 系统身份复原 " + idn.Describe());
                try { GuZhenRenWujiGuzhenrenChar.GuTianJiRelic.RefreshLoc(); } catch { }
            }

            int ok = 0, bad = 0;
            if (!string.IsNullOrEmpty(p.Sys) && State is not null)
            {
                if (State.Import(p.Sys, out var e1)) ok++; else { bad++; Log("系统段导入失败：" + e1); }
            }
            if (!string.IsNullOrEmpty(p.Voice) && Voice is not null)
            {
                if (Voice.ImportRecord(p.Voice, out var e2)) ok++; else { bad++; Log("流水导入失败：" + e2); }
            }
            if (!string.IsNullOrEmpty(p.Will) && Will is not null)
            {
                if (Will.Import(p.Will, out var e3)) ok++; else { bad++; Log("意志导入失败：" + e3); }
            }
            if (!string.IsNullOrEmpty(p.Fate) && Fate is not null)
            {
                if (Fate.Import(Unpack(p.Fate), out var e4)) ok++; else { bad++; Log("天机导入失败：" + e4); }
            }
            if (!string.IsNullOrEmpty(p.Ledger) && Ledger is not null)
            {
                if (Ledger.Import(Unpack(p.Ledger), out var e5)) ok++; else { bad++; Log("盘账导入失败：" + e5); }
            }
            if (!string.IsNullOrEmpty(p.Chron) && Chron is not null)
            {
                int before = Chron.Total;
                if (Chron.Import(p.Chron, out var e6)) ok++;
                else { bad++; Log("三志导入失败：" + e6 + "（保持原 " + before + " 条，不清空）"); }
            }
            if (!string.IsNullOrEmpty(p.Diary) && Diary is not null)
            {
                int before = Diary.Count;
                if (Diary.Import(p.Diary, out var e7)) ok++;
                else { bad++; Log("日记导入失败：" + e7 + "（保持原 " + before + " 条，不清空）"); }
            }
            LastNote = "存档已读：" + ok + " 段成功 / " + bad + " 段失败（ver " + p.Ver + "）";
        }
        catch (Exception e)
        {
            LastNote = "读档失败：" + e.Message;
            Log(LastNote);
        }
    }

    /// <summary>
    /// 新一局开始：清运行时、派生身份、读存档、放穿越音。
    /// R1076 起本方法才第一次有真正的调用者（GuTianJiNewRunPatch / GuTianJiLoadRunPatch）。
    /// R997~R1067 期间它一个调用者都没有：身份层从未派生，_current 恒 null，
    /// 面板/遗物/开场全走 FromSeed(0) —— 这就是「每局名字都一样」的根因。
    /// </summary>
    public static void OnRunStart(IRunState? rs) => BootRun(rs, fresh: true, seedText: null);

    /// <summary>新局（NGame.StartNewSingleplayerRun 的 Postfix 喂进来）。seed 是本体给的字符串种子。</summary>
    public static void BootNewRun(string? seedText) => BootRun(null, fresh: true, seedText: seedText);

    /// <summary>
    /// 读档 / 补绑（RunManager.SetUpSavedSingleplayer、进房间兜底）。
    /// 只在「还没绑身份」或「绑的种子与本局不符」时才重算，所以可以无脑多调：不会重置账本。
    /// </summary>
    public static void BootResume(IRunState? rs)
    {
        ulong want = SeedOf(null, rs);
        if (want != 0UL && GuSysIdentity.Current is { } cur && cur.Seed == want) return;
        BootRun(rs, fresh: false, seedText: null);
    }

    /// <summary>
    /// 本局种子 → ulong。优先本体给的字符串种子（跨进程稳定），其次 Rng.Seed。
    /// 两者都取不到返回 0：调用方应当保留现有身份，而不是退回 0 号兜底（0 号 = 所有局同名）。
    /// </summary>
    public static ulong SeedOf(string? seedText, IRunState? rs)
    {
        try
        {
            string s = seedText ?? "";
            if (s.Length == 0) { try { s = rs?.Rng?.StringSeed ?? ""; } catch { s = ""; } }
            if (s.Length > 0) return HashSeed(s);
        }
        catch { }
        try
        {
            if (rs is not null)
            {
                ulong raw = rs.Rng.Seed;
                if (raw != 0UL) return raw;
            }
        }
        catch { }
        return 0UL;
    }

    /// <summary>FNV-1a 64：把本体种子串折成派生用的 ulong。跨进程、跨平台、跨语言一致。</summary>
    public static ulong HashSeed(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
        return h == 0UL ? 1UL : h;
    }

    private static void BootRun(IRunState? rs, bool fresh, string? seedText)
    {
        try
        {
            if (rs is not null) RememberRun(rs);
            if (fresh)
            {
                State?.ResetCombatFree();
                Will?.ResetRun();
                Fate?.ResetRun();
                Ledger?.ResetRun();
                Chron?.ResetRun();
                Diary?.ResetRun();
                // 桥的一次性集合必须跟着清：不清的话第二局永远不会写「第一夜」。
                GuTianJi.Diary.GuDiaryBridge.Reset();
            }
            // R1036：先给这一局派生「它」的名字，再读档、再开局仪式——
            //   顺序不能反：穿越那一声「叮」里报的就是这个名字，晚一步就只剩兜底名。
            try
            {
                ulong idSeed = SeedOf(seedText, rs);
                string from = seedText is { Length: > 0 } ? "本体 seed 串"
                            : idSeed > 0UL ? "Rng.Seed" : "（取不到）";
                if (idSeed == 0UL && GuSysIdentity.Current is not null)
                {
                    // 拿不到本局种子：宁可用现有的「它」，也不退回 0 号（那会让所有局同名）。
                    Log("[天机] 系统身份保留：本局种子取不到（rs " + (rs?.GetType().Name ?? "null") +
                        " / seedText " + (seedText ?? "null") + "）→ 沿用 " + GuSysIdentity.Current.Signature);
                }
                else
                {
                    var idn = GuSysIdentity.Ensure(idSeed);
                    LastNote = "系统身份：" + idn.Describe();
                    Log("[天机] 系统身份 " + idn.Describe() + " ｜ 种子 " + idSeed + " ｜ 来源 " + from);
                    // R1059：名字刚派生出来，立刻写进「本命系统」遗物的卡面——
                    //   晚一步，玩家在遗物栏里看到的就是兜底名「万象系统」，与开场那声「叮」对不上。
                    try { GuZhenRenWujiGuzhenrenChar.GuTianJiRelic.RefreshLoc(); } catch { }
                }
            }
            catch (Exception ie) { Log("系统身份派生失败：" + ie.Message); }
            if (rs is not null) LoadRun(rs);
            if (!fresh) return;
            // R999：真开局才计一次开机。这句是账龄的分子，别乱加分号。
            CountBoot("OnRunStart");
            BeginCrossing();
        }
        catch (Exception e) { Log("开局处理失败：" + e.Message); }
    }

    // ═════════════════════════════════════════════════════════════
    // 工具
    // ═════════════════════════════════════════════════════════════
    private static string TableDir()
    {
        try
        {
            var loc = typeof(GuTianJiWiring).Assembly?.Location;
            if (!string.IsNullOrEmpty(loc))
            {
                var d = Path.GetDirectoryName(loc);
                if (!string.IsNullOrEmpty(d)) return Path.Combine(d, TableSubDir);
            }
        }
        catch { }
        return Path.Combine(AppContext.BaseDirectory, TableSubDir);
    }

    private static T? ParseTable<T>(string dir, string file, Func<string, T> parse, string label)
        where T : class
    {
        try
        {
            string p = Path.Combine(dir, file);
            if (!File.Exists(p)) { Log(label + "缺失：" + p); return null; }
            string json = File.ReadAllText(p);
            if (string.IsNullOrWhiteSpace(json)) { Log(label + "是空文件：" + p); return null; }
            T t = parse(json);
            Log(label + "已载入：" + file + "（" + json.Length + " B）");
            return t;
        }
        catch (Exception e)
        {
            Log(label + "解析失败（" + file + "）：" + e.Message);
            return null;
        }
    }

    private static string Pack(List<KeyValuePair<string, string>>? pairs)
    {
        if (pairs is null || pairs.Count == 0) return "";
        return string.Join(";", pairs.Select(kv => kv.Key + "=" + kv.Value));
    }

    private static Dictionary<string, string> Unpack(string? blob)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(blob)) return d;
        foreach (var seg in blob!.Split(';'))
        {
            int i = seg.IndexOf('=');
            if (i <= 0 || i >= seg.Length - 1) continue;
            d[seg.Substring(0, i)] = seg.Substring(i + 1);
        }
        return d;
    }

    private static void Fail(string msg)
    {
        LastError = msg;
        Log(msg);
    }

    private static void Log(string s)
    {
        try { GD.Print("[天机] " + s); } catch { }
    }

    /// <summary>诊断用：一行说清现在什么状态（控制台 sys dump 调它）。</summary>
    public static string Describe()
    {
        return string.Format(
            "接线={0} 就绪={1} 补丁={2}/{3} 表={4} UI={5} 存档={6}\n  三志={7}　层数={8}\n  日记={9}\n  桥={12}\n  最近：{10}\n  错误：{11}",
            Attached ? "是" : "否",
            Ready ? "是" : "否",
            _patchOk, _patchTotal,
            DiaryTable is null ? (ChronTable is null ? "5 张" : "6 张") : "7 张",
            Bubbles is null ? "未挂" : "已挂",
            _slot is null ? "未注册" : "已注册",
            Chron is null ? "未载" : Chron.Describe(),
            CurrentFloor(),
            Diary is null ? "未载" : Diary.Describe(),
            LastNote,
            string.IsNullOrEmpty(LastError) ? "无" : LastError,
            Diary is null ? "未载（日记没载，桥静默）" : GuTianJi.Diary.GuDiaryBridge.Describe());
    }
}
