// 三国杀活动场台词池（第165轮，2026-12-15，用户需求：
//   「除了最后的导航和官阶语音不用做，其他对应文本气泡框和语音都做，可以分配给所有怪物」）
//
// ── 与 GuBossVoice 的分工 ──
//   GuBossVoice：十大尊者的专属池（吕布/虎牢关系列，固定映射，164 轮已 54 句全有声）。
//   GuSgVoice  ：三国杀 20 条活动场视频里抠出来的 BOSS 台词池（虎牢/十殿阎罗/官渡/驱鬼/年兽/戚宦/
//                千里走单骑/西游/魁拔/仲夜观星…），**任何怪物**都能用。
//
// ── 人设怎么定（本文件的关键设计）──
//   · TypeMap 里精调过的怪物 → 用它指定的系列（例：吕布类 → 虎牢关）；
//   · 其余按 `RuntimeHelpers.GetHashCode(creature)` 取模选系列 ⇒ 同一只怪整场只说同一个 BOSS 的话，
//     不会"上句阎罗、下句曹操"串味；换一场战斗重新摇。
//   · 阵亡时清掉人设，字典不会随场次无限增长。
//
// ── 台词来源 ──
//   20 条视频的屏幕字幕经 video-ocr 取字，【技能名】剥出来单独存，气泡只显示台词本体，**文本一字未改**。
//   【阵亡】类单独进 death 池（阵亡时只从阵亡句里挑）；其余进通用池（出招 / 被指向共用）。
//
// ── 开关（user://gu_settings.json）──
//   "sg_pool_all_monsters": 默认 true；关掉则只有尊者喊（回到 164 轮行为）
//   "boss_voice_volume"   : 沿用尊者的音量百分比
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>三国杀活动场台词池：任何怪物按「人设」取系列，冒泡 + 原声。</summary>
internal static class GuSgVoice
{
    internal const string AllMonsterKey = "sg_pool_all_monsters";

    private sealed class Pool
    {
        internal readonly List<GuBossVoice.Line> Lines = new();
        internal readonly List<GuBossVoice.Line> Death = new();
    }

    private sealed class State
    {
        internal long LastMs;
        internal int LastIndex = -1;
        internal readonly List<long> TargetTimes = new();
        internal string? Series;
    }

    private static readonly Dictionary<ulong, State> States = new();
    private static Dictionary<string, Pool>? _pools;
    private static Dictionary<string, Pool>? _nmPools;

    /// <summary>无名杀池占多少比例（0～100）。0 = 只用三国杀；100 = 只用无名杀。</summary>
    internal const string NmShareKey = "nm_pool_share";

    /// <summary>按怪物类型精调系列（可选）。键用 Type，避免 Id.Entry 字符串随版本漂移。</summary>
    private static readonly Dictionary<Type, string> TypeMap = new()
    {
        // 例：[typeof(某怪物类)] = "虎牢关",
    };

    private static Dictionary<string, Pool> Pools()
    {
        if (_pools is not null) return _pools;
        var d = new Dictionary<string, Pool>(StringComparer.OrdinalIgnoreCase);
        int sg = Load(d, GuSgPools.Rows);
        _pools = d;
        GD.Print("[蛊界语音] 已载入系列 " + d.Count + " 套，共 " + sg + " 句（活动场语音）");
        return d;
    }

    /// <summary>无名杀全量池（运行期读 Voice\_nm_pool.tsv，第 197 轮）。</summary>
    private static Dictionary<string, Pool> NmPools()
    {
        if (_nmPools is not null) return _nmPools;
        var d = new Dictionary<string, Pool>(StringComparer.OrdinalIgnoreCase);
        int n = Load(d, GuNmPools.All());
        _nmPools = d;
        GD.Print("[无名杀语音] 已载入系列 " + d.Count + " 套，共 " + n + " 句");
        return d;
    }

    /// <summary>把一份行数据并进池，返回并入条数。</summary>
    private static int Load(Dictionary<string, Pool> d, IEnumerable<GuSgPools.Row> rows)
    {
        int n = 0;
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.Text)) continue;
            if (!d.TryGetValue(r.Series, out var pool))
            {
                pool = new Pool();
                d[r.Series] = pool;
            }
            var line = new GuBossVoice.Line(r.Text, r.Voice);
            if (string.Equals(r.Kind, "DEATH", StringComparison.OrdinalIgnoreCase)) pool.Death.Add(line);
            else pool.Lines.Add(line);
            n++;
        }
        return n;
    }

    /// <summary>触发一次（判定 / 限流 / 选系列 / 选句 / 气泡 / 播放）。永不抛异常。</summary>
    internal static void Fire(Creature? speaker, string eventKey)
    {
        try
        {
            if (speaker is null || speaker.IsDead) return;
            if (string.IsNullOrEmpty(eventKey)) return;

            var pools = Pools();
            var nmPool = NmPools();
            if (pools.Count == 0 && nmPool.Count == 0) return;
            // 两池都有时按 nm_pool_share 摇一次来源，避免 8000 条无名杀把 415 条三国杀淹掉
            if (pools.Count > 0 && nmPool.Count > 0)
            {
                int share = 50;
                try { share = Math.Clamp(GuModSettings.GetInt(NmShareKey, 50), 0, 100); } catch { }
                pools = Random.Shared.Next(100) < share ? nmPool : pools;
            }
            else if (pools.Count == 0) pools = nmPool;

            long now = (long)Time.GetTicksMsec();
            State st = GetState(speaker);

            bool isMove = eventKey.StartsWith("MOVE", StringComparison.OrdinalIgnoreCase);
            bool isDeath = eventKey.Equals("DEATH", StringComparison.OrdinalIgnoreCase);

            // 限流：出招 1.2s 一次；被指向 3.2s 一次、8 秒窗最多 2 次；阵亡不限
            if (!isDeath)
            {
                double gap = isMove ? 1.2 : 3.2;
                if (st.LastMs > 0 && now - st.LastMs < (long)(gap * 1000)) return;
            }
            if (!isMove && !isDeath)
            {
                st.TargetTimes.RemoveAll(t => now - t > 8000);
                if (st.TargetTimes.Count >= 2) return;
                st.TargetTimes.Add(now);
            }

            // 概率闸：不让每只怪每回合都开口（阵亡必喊）
            if (!isDeath)
            {
                int chance = isMove ? 55 : 75;
                if (Random.Shared.Next(100) >= chance) return;
            }

            string series = ResolveSeries(speaker, st, pools);
            if (!pools.TryGetValue(series, out var pool) || pool is null)
            {
                foreach (var kv in pools) { series = kv.Key; pool = kv.Value; break; }
                if (pool is null) return;
            }

            List<GuBossVoice.Line> list = isDeath && pool.Death.Count > 0 ? pool.Death : pool.Lines;
            if (list.Count == 0) list = pool.Death;          // 极端：只有阵亡句
            if (list.Count == 0) return;

            int idx = PickIndex(list.Count, st.LastIndex);
            if (isDeath) States.Remove(Key(speaker));
            else { st.LastMs = now; st.LastIndex = idx; }

            var line = list[idx];
            ShowBubble(speaker, line.Text);
            if (!string.IsNullOrEmpty(line.Voice)) GuVoice.Play(line.Voice!, Volume());
            GD.Print("[蛊界语音] " + eventKey + " / " + series + " → " + line.Text + " (" + (line.Voice ?? "无音频") + ")");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界语音] 触发失败（已忽略，不影响战斗）: " + e.Message);
        }
    }

    // ───────────────────────── 人设 ─────────────────────────

    private static string ResolveSeries(Creature speaker, State st, Dictionary<string, Pool> pools)
    {
        if (!string.IsNullOrEmpty(st.Series) && pools.ContainsKey(st.Series!)) return st.Series!;

        var t = speaker.Monster?.GetType();
        for (int depth = 0; t is not null && depth < 4; depth++, t = t.BaseType)
        {
            if (t is not null && TypeMap.TryGetValue(t, out var mapped) && pools.ContainsKey(mapped))
            {
                st.Series = mapped;
                return mapped;
            }
        }

        var keys = new List<string>(pools.Keys);
        keys.Sort(StringComparer.Ordinal);              // 顺序稳定，避免哈希随插入序变化
        ulong h = (ulong)RuntimeHelpers.GetHashCode(speaker);
        string picked = keys[(int)(h % (ulong)keys.Count)];
        st.Series = picked;
        return picked;
    }

    private static ulong Key(Creature c) => (ulong)RuntimeHelpers.GetHashCode(c);

    private static State GetState(Creature c)
    {
        ulong id = Key(c);
        if (!States.TryGetValue(id, out var st))
        {
            st = new State();
            States[id] = st;
            if (States.Count > 96) States.Clear();
        }
        return st;
    }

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
            double seconds = Math.Clamp(0.9 + 0.13 * text.Length, 1.4, 4.0);
            NSpeechBubbleVfx? vfx = NSpeechBubbleVfx.Create(text, speaker, seconds, VfxColor.Gold);
            if (vfx is null) return;
            Node? host = speaker.GetVfxContainer();
            if (host is not null && GodotObject.IsInstanceValid(host))
            {
                host.AddChild(vfx, false, Node.InternalMode.Disabled);
                return;
            }
            var tree = Engine.GetMainLoop() as SceneTree;
            tree?.Root?.AddChild(vfx, false, Node.InternalMode.Disabled);
        }
        catch (Exception e) { GD.PrintErr("[蛊界语音] 气泡失败（已忽略）: " + e.Message); }
    }

    private static float Volume()
    {
        try
        {
            int percent = GuModSettings.GetInt(GuBossVoice.VolumeKey, 100);
            if (percent <= 0) percent = 100;
            if (percent > 200) percent = 200;
            return percent / 100f;
        }
        catch { return 1f; }
    }
}
