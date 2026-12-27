// 尊者语音气泡（第125轮，2026-12-14，用户需求：
//   「玩家用卡牌指定尊者就随机触发语音，尊者每次执行意图/招式也触发语音，
//     卡牌指向尊者 → 尊者冒出方框文字 + 对应语音」）。
//
// ── 设计口径（用户已确认「固定映射更好做」，这里做成「固定 + 池子」两头兼顾）──
//   触发点 → 候选池（Line[]）：
//     · 池长 1 ⇒ 就是固定句（招式/阵亡这类低频事件用它）
//     · 池长 3~5 ⇒ 轮转随机（被卡牌指向是高频事件，一回合能被指十几次，
//       同一句反复喊会非常吵，所以给 4 句 + 不重复上一条 + 每回合限流）
//   数据形态 `事件键 → [(文本, 语音名)]`，文本与语音同下标，绝不会错位。
//
// ── 三条挂载点（0.115 反编译实证）──
//   ① Hook.BeforeCardPlayed(ICombatState, CardPlay)  —— CardPlay.Target 即被指向的生物；
//      挂在「确认打出」这一刻，不是悬停/拖拽经过，避免刷屏。
//   ② MonsterModel.PerformMove() 的 Prefix —— 取 __instance.NextMove.Id 当事件键，
//      尊者的招式可以各自配专属台词（没配就退回通用 MOVE 池）。
//   ③ Hook.BeforeDeath(IRunState, ICombatState?, Creature) 的 Prefix —— 真正的死亡时刻。
//
// ── 气泡为什么不走本地化表 ──
//   LocString 缺键会抛异常（第 17 轮踩过），而 NSpeechBubbleVfx.Create(string,...) 是
//   public static、直接吃裸字符串 ⇒ 台词写在 C# 里，改台词只需重编译，不用重导 pck / 改 json。
//
// ── 语音为什么不进 pck ──
//   GuVoice 已跑通「DLL 旁 Voice\<名字>.wav + 手写 RIFF 解析」，用户换/加音频只丢文件即可。
//   ⚠ 只吃 8/16bit PCM wav；缺文件静默跳过（不抛异常，NativeAOT 下异常路径易 AV）。
//
// ── 开关（user://gu_settings.json，改完重启生效）──
//   "boss_voice_any_monster": "true"  → 任何怪物都喊（试点联调用，默认关，只认尊者）
//   "boss_voice_volume": "100"        → 语音音量百分比（默认 100）
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>尊者语音：触发点 → 候选池 → 气泡 + wav。</summary>
internal static class GuBossVoice
{
    internal const string AnyMonsterKey = "boss_voice_any_monster";
    internal const string VolumeKey = "boss_voice_volume";

    /// <summary>一句台词：文本与语音文件名同下标绑定。</summary>
    internal sealed class Line
    {
        internal readonly string Text;
        internal readonly string? Voice;
        internal Line(string text, string? voice) { Text = text; Voice = voice; }
    }

    /// <summary>
    /// 通用台词表（所有尊者共用）。键：
    ///   TARGETED  被玩家卡牌指向（17 句，轮转不重复，全部有声）
    ///   MOVE      出招（34 句，轮转不重复）
    ///   MOVE:&lt;招式Id&gt;  某招专属（可选，没配就退回 MOVE）
    ///   DEATH     阵亡（3 句）
    ///
    /// 台词全部来自三国杀吕布官方的虎牢关系列，用户指定：不自写、不改写。
    /// 两大来源：
    ///   ① 有音频：B 站《虎牢关神吕布台词&amp;专属BGM》→ ASR 打时间轴 → 按句剪成 wav（sg_*，22 条）
    ///   ② 只有文本：用户整理的【鏖战虎牢】2020 一/二形态、【修罗之怒】2021、【神威再临】2022-23 技能台词
    ///      —— 这些句子的原声还不在库里，Voice 传 null：只冒气泡、不播放（日志会写「无音频」）。
    ///      拿到对应视频后按同样方法剪出 wav，把 null 换成文件名即可，不用改逻辑。
    /// 换音只换同名 wav，不许改这里的文本与音频错位。
    /// </summary>
    private static readonly Dictionary<string, Line[]> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TARGETED"] = new[]
        {
            // ── 有音频（虎牢关 2020 实机语音）──
            new Line("谁能挡我？", "sg_point_5"),
            new Line("竟想赢我？痴人说梦。", "sg_point_1"),
            new Line("萤烛之火，也敢与日月争辉。", "sg_point_2"),
            new Line("鼠辈，螳臂当车。", "sg_point_3"),
            new Line("我不会输给任何人。", "sg_point_6"),
            new Line("我是不可战胜的。", "sg_point_7"),
            new Line("虎牢关，我一人镇守足矣。", "sg_point_8"),
            new Line("别心怀侥幸了，你们不可能赢。", "sg_point_4"),
            new Line("哈哈哈……破绽百出。", "sg_point_9"),
            new Line("蝼蚁，怎容逃生。", "sg_point_10"),
            // ── 2026-12-15 已补原声（B 站《征战虎牢吕布语音对比》按屏幕台词+包络对齐切出）──
            new Line("此天下！还有挡我者？", "sg_point_11"),                 // 无双（历代通用）
            new Line("破绽百出！安敢妄言？", "sg_point_12"),                 // 扬武
            new Line("金刚怒问竖子，何堪修罗之怒？", "sg_point_13"),          // 金刚
            new Line("竖子犯我天威，当坠炼狱，断百世轮回。", "sg_point_14"),  // 神躯
            new Line("威不可触，罪不可赦，生不可得。", "sg_point_15"),        // 神威
            new Line("汝皇天威安敢犯？我化修罗伏天魔。", "sg_point_16"),      // 伏魔
            new Line("临战无退，杀生无则。", "sg_point_17"),                // 神躯
        },
        ["MOVE"] = new[]
        {
            // ── 有音频（虎牢关 2020 实机语音）──
            new Line("神挡杀神，佛挡杀佛！", "sg_move_1"),
            new Line("杂鱼们，都去死吧！", "sg_move_4"),
            new Line("准备受死吧。", "sg_move_5"),
            new Line("今天就让你们感受一下真正的绝望！", "sg_move_6"),
            new Line("项上人头，待我来取！", "sg_move_7"),
            new Line("这么想死，那我就成全你。", "sg_move_8"),
            new Line("我要让这虎牢关下，血流成河！", "sg_move_9"),
            new Line("沉沦吧，载着无边的恐惧！", "sg_move_10"),
            new Line("风扫六合，威震八荒！", "sg_move_2"),
            new Line("千钧之势，力贯苍穹！", "sg_move_3"),
            // ── 已补原声：鏖战虎牢 2020 一形态 ──
            new Line("画戟扫沙场，无双立万世。", "sg_move_11"),            // 无双
            new Line("凭关镇敌，万夫莫开。", "sg_move_12"),                // 霸关
            new Line("雄霸虎牢，一将当关。", "sg_move_13"),                // 霸关
            new Line("战甲护体，金刚不坏。", "sg_move_14"),                // 战甲
            new Line("明光宝甲，护我神躯。", "sg_move_15"),                // 战甲
            new Line("力之所待，蓄势而发。", "sg_move_16"),                // 蓄力
            new Line("利刀缮甲，东山再起。", "sg_move_17"),                // 蓄力
            // ── 已补原声：鏖战虎牢 2020 二形态（戾火浮屠）──
            new Line("方天画戟，振我神威。", "sg_move_18"),                // 神戟
            new Line("神兵在手，天下无敌。", "sg_move_19"),                // 神戟
            new Line("兴战之铠，触之必伤。", "sg_move_20"),                // 战铠
            new Line("厌伤之胄，睚眦必报。", "sg_move_21"),                // 战铠
            new Line("方天戟下，百懈可击。", "sg_move_22"),                // 扬武
            // ── 已补原声：修罗之怒 2021 ──
            new Line("百战轮回锻神躯，我以修罗彰天魔。", "sg_move_23"),     // 修罗
            new Line("六道何须论因果，独霸炼狱斩阎罗。", "sg_move_24"),     // 修罗
            new Line("神锋出鞘，见血方还。", "sg_move_25"),                // 神剑
            new Line("剑锋所指，万军辟易。", "sg_move_26"),                // 神剑
            new Line("愤烈杵凿魂，叫尔等肝肠寸断。", "sg_move_27"),         // 烈杵
            new Line("断轮回六道，囚神佛，共淹黄泉。", "sg_move_28"),       // 烈杵
            new Line("锦袍失兮怅吾衣，才入魔兮再伏魔。", "sg_move_29"),     // 伏魔
            new Line("佛陀悯劝来者，莫渡弱水黄泉。", "sg_move_30"),         // 金刚
            new Line("断轮回，笑忘川，召旧部，战黄泉。", "sg_move_31"),     // 狂戟
            new Line("化修罗，修战矛，斩三尸，征九天。", "sg_move_32"),     // 狂戟
            // ── 已补原声：神威再临 2022-2023 ──
            new Line("神器在手，可傲四海之群英，可擒九天之鲲鹏。", "sg_move_33"), // 神武
            new Line("武极惊天下，佛魔任我行。", "sg_move_34"),                   // 神武
        },
        ["DEATH"] = new[]
        {
            new Line("虎牢关……失守了……", "sg_die_2"),            // 有音频
            new Line("你们的项上人头，我改日再取。", "sg_die_1"),   // 有音频
            new Line("战神不死，必将再起，其势更烈！！", "sg_die_3"),       // 历代通用阵亡
        },
    };

    /// <summary>
    /// 单个尊者的专属覆盖表。
    /// ⚠ 键用 **怪物类 Type**，不用 Id.Entry 字符串：
    ///   Id.Entry 是 `ModelDb.GetEntry(type)` = `StringHelper.Slugify(type.Name)`（0.115 实证），
    ///   具体 slug 规则（下划线/大小写）随本体版本可能变，写死字符串等于埋一个静默失效点。
    ///   用 Type 键则新增一位尊者只要加一行，且编译期就能查出类名写错。
    /// 没登记的尊者继续走上面的通用表。
    /// </summary>
    private static readonly Dictionary<Type, Dictionary<string, Line[]>> PerBoss = new()
    {
        // ── 空表：2026-12-14 按用户要求回退 ──
        //   幽魂那套自编台词（yh_*）已撤掉，全部尊者统一用上面三国杀原版那张表。
        //   结构保留：将来要给某位尊者单独一套，照下面格式加一行即可。
        //   [typeof(某尊者类)] = new(StringComparer.OrdinalIgnoreCase)
        //   {
        //       ["TARGETED"] = new[] { new Line("…", "xx_point_1"), … },
        //       ["MOVE"] = new[] { new Line("…", "xx_move_1"), … },
        //       ["DEATH"] = new[] { new Line("…", "xx_die_1") },
        //   },
    };

    private sealed class State
    {
        internal long LastMs;
        internal int LastIndex = -1;
        internal readonly List<long> TargetTimes = new();
    }

    private static readonly Dictionary<ulong, State> States = new();

    // ───────────────────────── 对外入口 ─────────────────────────

    /// <summary>触发一次语音（内部完成 判定 / 限流 / 选句 / 气泡 / 播放）。永不抛异常。</summary>
    internal static void Fire(Creature? speaker, string eventKey)
    {
        try
        {
            if (speaker is null || speaker.IsDead) return;
            if (string.IsNullOrEmpty(eventKey)) return;

            // 谁可以喊：尊者走本表；非尊者交给三国杀活动场池（GuSgVoice，第165轮）
            if (!GuZunzheGuard.IsZunzhe(speaker))
            {
                if (GuModSettings.GetBool(GuSgVoice.AllMonsterKey, true)) GuSgVoice.Fire(speaker, eventKey);
                return;
            }

            Line[]? lines = ResolveLines(speaker, eventKey);
            if (lines is null || lines.Length == 0) return;

            long now = (long)Time.GetTicksMsec();
            State st = GetState(speaker);

            // ── 限流 ──
            //   招式每 1.2s 最多一次（连击不至于叠音）；被指向 3.2s 一次、8 秒窗口内最多 2 次；
            //   阵亡不设限。
            bool isMove = eventKey.StartsWith("MOVE", StringComparison.OrdinalIgnoreCase);
            bool isDeath = eventKey.Equals("DEATH", StringComparison.OrdinalIgnoreCase);
            if (!isDeath)
            {
                double gapSec = isMove ? 1.2 : 3.2;
                if (st.LastMs > 0 && now - st.LastMs < (long)(gapSec * 1000)) return;
            }
            if (!isMove && !isDeath)
            {
                st.TargetTimes.RemoveAll(t => now - t > 8000);
                if (st.TargetTimes.Count >= 2) return;
                st.TargetTimes.Add(now);
            }

            int idx = PickIndex(lines.Length, st.LastIndex);

            if (isDeath) States.Remove(Key(speaker));
            else { st.LastMs = now; st.LastIndex = idx; }

            Line line = lines[idx];
            ShowBubble(speaker, line.Text);
            if (!string.IsNullOrEmpty(line.Voice)) GuVoice.Play(line.Voice!, Volume());
            GD.Print("[尊者语音] " + eventKey + " → " + line.Text + " (" + (line.Voice ?? "无音频") + ")");
        }
        catch (Exception e)
        {
            GD.PrintErr("[尊者语音] 触发失败（已忽略，不影响战斗）: " + e.Message);
        }
    }

    // ───────────────────────── 选表 ─────────────────────────

    private static Line[]? ResolveLines(Creature speaker, string eventKey)
    {
        try
        {
            // 表按 Type 查（含基类链：将来若给某位尊者再派生子类也认）
            var t = speaker.Monster?.GetType();
            for (int depth = 0; t is not null && depth < 4; depth++, t = t.BaseType)
            {
                if (!PerBoss.TryGetValue(t, out var bossTable)) continue;
                if (bossTable.TryGetValue(eventKey, out var bossLines) && bossLines.Length > 0) return bossLines;
                // 专属表里没有这个事件键（例如没配 MOVE:<Id>）⇒ 继续往下找通用池
                break;
            }

            if (Table.TryGetValue(eventKey, out var lines) && lines.Length > 0) return lines;

            // MOVE:<招式Id> 没配专属 ⇒ 退回通用出招池
            if (eventKey.StartsWith("MOVE:", StringComparison.OrdinalIgnoreCase)
                && Table.TryGetValue("MOVE", out var generic) && generic.Length > 0)
            {
                return generic;
            }
        }
        catch { }
        return null;
    }

    /// <summary>生物身份键（Creature 不是 GodotObject，没有 InstanceId）。</summary>
    private static ulong Key(Creature c) => (ulong)RuntimeHelpers.GetHashCode(c);

    private static State GetState(Creature c)
    {
        ulong id = Key(c);
        if (!States.TryGetValue(id, out var st))
        {
            st = new State();
            States[id] = st;
            // 防泄漏：字典只按「本场战斗里被触发的尊者」增长，一张战斗最多几个条目
            if (States.Count > 64) States.Clear();
        }
        return st;
    }

    /// <summary>随机取一句，但不重复上一条（只有 1 句时必然重复）。</summary>
    private static int PickIndex(int count, int lastIndex)
    {
        if (count <= 1) return 0;
        int idx = Random.Shared.Next(count);
        if (idx == lastIndex) idx = (idx + 1) % count;
        return idx;
    }

    // ───────────────────────── 气泡 / 音量 ─────────────────────────

    private static void ShowBubble(Creature speaker, string text)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            // 时长跟字数走：0.9s 打底 + 每字 0.13s，夹在 1.4~4.0s
            double seconds = Math.Clamp(0.9 + 0.13 * text.Length, 1.4, 4.0);

            NSpeechBubbleVfx? vfx = NSpeechBubbleVfx.Create(text, speaker, seconds, VfxColor.Gold);
            if (vfx is null) return;   // TestMode 下本体自身返回 null

            Node? host = speaker.GetVfxContainer();
            if (host is not null && GodotObject.IsInstanceValid(host))
            {
                host.AddChild(vfx, false, Node.InternalMode.Disabled);
                return;
            }

            // 兜底：挂到场景树根（极少发生，缺容器时不至于丢气泡）
            var tree = Engine.GetMainLoop() as SceneTree;
            tree?.Root?.AddChild(vfx, false, Node.InternalMode.Disabled);
        }
        catch (Exception e)
        {
            GD.PrintErr("[尊者语音] 气泡失败（已忽略）: " + e.Message);
        }
    }

    private static float Volume()
    {
        try
        {
            int percent = GuModSettings.GetInt(VolumeKey, 100);
            if (percent <= 0) percent = 100;
            if (percent > 200) percent = 200;
            return percent / 100f;
        }
        catch { return 1f; }
    }
}

// ───────────────────────── 挂载点 ─────────────────────────

/// <summary>① 玩家卡牌「确认打出」且目标是一位尊者 ⇒ 尊者冒泡 + 语音。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
internal static class GuBossVoiceCardPatch
{
    [HarmonyPrefix]
    internal static void Prefix(CardPlay cardPlay)
    {
        try
        {
            if (cardPlay is null) return;
            if (cardPlay.Target is Creature target) GuBossVoice.Fire(target, "TARGETED");
        }
        catch (Exception e) { GD.PrintErr("[尊者语音] 出牌触发失败: " + e.Message); }
    }
}

/// <summary>② 尊者出招起手 ⇒ 按招式 Id 喊（没配专属就退回通用出招池）。</summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class GuBossVoiceMovePatch
{
    [HarmonyPrefix]
    internal static void Prefix(MonsterModel __instance)
    {
        try
        {
            if (__instance is null) return;
            Creature? c = __instance.Creature;
            if (c is null) return;
            string moveId = "";
            try { moveId = __instance.NextMove?.Id ?? ""; } catch { }
            GuBossVoice.Fire(c, moveId.Length > 0 ? "MOVE:" + moveId : "MOVE");
        }
        catch (Exception e) { GD.PrintErr("[尊者语音] 出招触发失败: " + e.Message); }
    }
}

/// <summary>③ 尊者真正死亡 ⇒ 最后一句。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeDeath))]
internal static class GuBossVoiceDeathPatch
{
    [HarmonyPrefix]
    internal static void Prefix(Creature creature)
    {
        try { GuBossVoice.Fire(creature, "DEATH"); }
        catch (Exception e) { GD.PrintErr("[尊者语音] 阵亡触发失败: " + e.Message); }
    }
}