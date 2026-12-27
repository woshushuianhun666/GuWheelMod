// R995 · 当场层：把「日记」变成「当场说的话」
//
// 为什么要有这一层（这是本文件存在的全部理由）：
//   日记是系统写给自己的，用第三人称写「他」——它不需要宿主听见。
//   气泡是系统当场说给宿主听的，用第二人称说「你」——它必须被听见。
//   同一件事两套话，不是重复，是因为**看的人不同**：
//     日记里写「他把钱数了三遍。数完还是那些。」（冷静、抽离、记账）
//     气泡里说「钱揣好。蛊界认钱不认人。」（当场、有态度、像有人在旁边）
//   只有日记没有气泡，玩家是「事后翻档案」；只有气泡没有日记，玩家是「被人唠叨」。
//   两层同时存在，玩家才会觉得：**身边真有个东西在跟着我，而且它在偷偷写我。**
//
// 硬约束（都是踩过的坑）：
//   1. 气泡必须短。maxZh 默认 30 字，超了砍到最后一个句号。气泡是要盖在战斗画面上的，
//      超过两行玩家根本不读，等于没做。
//   2. 不许复读日记正文的首句。同一个 beat 如果气泡和日记用同一句，玩家立刻觉得是模板复读。
//      本层只吃 beatId + toneId + day，**不读日记正文**，从结构上杜绝复读。
//   3. 同类不连发。同一个 beat 连着来两次（比如连续两个房间都掉血），第二次闭嘴——
//      每回合都弹的提示音，玩家三分钟就会去关掉。
//   4. 不紧邻重复。同一 beat 上一次说过的那句不再说，换下一句；取数仍走 LCG，确定性不变。
//   5. 重场合不加前缀。「叮。」用在「打完了」很合适，用在「你死了」就是侮辱。
//
// 依赖：只吃字符串与整数，**不引用 GuDiary / Godot 任何类型**，
//       所以本文件可以单独编译、单独探针，也不会把 R990 的回归带坏。

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace GuTianJi.Diary
{
    /// <summary>一个 beat 的当场台词组。</summary>
    public sealed class GuVoiceBeat
    {
        public string Id = "";
        /// <summary>平常说的三句（第二人称，对宿主说）。</summary>
        public List<string> Say = new List<string>();
        /// <summary>按口气覆盖（可选）。key = toneId，value = 该口气下说的话。没配就回落到 Say。</summary>
        public Dictionary<string, List<string>> Tone = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        /// <summary>重场合：不加「叮。」这类前缀，说完不接话。</summary>
        public bool Hard;
        /// <summary>永不说话（真死那一笔之类，留白比说话狠）。</summary>
        public bool Mute;
        /// <summary>同一 beat 是否允许连发（默认不允许）。</summary>
        public bool Repeat = false;
    }

    /// <summary>当场层台词表。json 在 mods\ExampleMod\TianJi\gu_diary_voice.json。</summary>
    public sealed class GuVoiceTable
    {
        public int MaxZh = 30;
        public string HostFallback = "你";
        /// <summary>前缀池。只打在非 Hard 的句子上，概率 1/PrefixChance。</summary>
        public List<string> Prefix = new List<string>();
        public int PrefixChance = 5;
        /// <summary>全局开关。关掉 = 这一层完全不出声，日记照写。</summary>
        public bool SpeakOn = true;
        public Dictionary<string, GuVoiceBeat> Beats = new Dictionary<string, GuVoiceBeat>(StringComparer.Ordinal);

        public GuVoiceBeat Beat(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            Beats.TryGetValue(id, out var b);
            return b;
        }

        /// <summary>给接线器的 ParseTable&lt;T&gt;(Func&lt;string,T&gt;) 用。</summary>
        public static GuVoiceTable FromJson(string json)
        {
            var t = new GuVoiceTable();
            t.Parse(json);
            return t;
        }

        public void Parse(string json)
        {
            try { Parse(JsonDocument.Parse(json)); }
            catch (Exception e) { Console.WriteLine("[GuDiaryVoice] 表解析失败：" + e.Message); }
        }

        public void Parse(JsonDocument doc)
        {
            var r = doc.RootElement;
            if (r.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Object)
            {
                if (rules.TryGetProperty("maxZh", out var v) && v.ValueKind == JsonValueKind.Number) MaxZh = v.GetInt32();
                if (rules.TryGetProperty("hostFallback", out v) && v.ValueKind == JsonValueKind.String) HostFallback = v.GetString();
                if (rules.TryGetProperty("prefixChance", out v) && v.ValueKind == JsonValueKind.Number) PrefixChance = Math.Max(0, v.GetInt32());
                if (rules.TryGetProperty("speakOn", out v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)) SpeakOn = v.GetBoolean();
                if (rules.TryGetProperty("prefix", out var pa) && pa.ValueKind == JsonValueKind.Array) Prefix = ReadArray(pa);
            }
            if (!r.TryGetProperty("beats", out var bs) || bs.ValueKind != JsonValueKind.Object) return;
            foreach (var kv in bs.EnumerateObject())
            {
                if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                var b = new GuVoiceBeat { Id = kv.Name };
                if (kv.Value.TryGetProperty("say", out var say) && say.ValueKind == JsonValueKind.Array) b.Say = ReadArray(say);
                if (kv.Value.TryGetProperty("hard", out var h) && h.ValueKind == JsonValueKind.True) b.Hard = true;
                if (kv.Value.TryGetProperty("mute", out var m) && m.ValueKind == JsonValueKind.True) b.Mute = true;
                if (kv.Value.TryGetProperty("repeat", out var rp) && rp.ValueKind == JsonValueKind.True) b.Repeat = true;
                if (kv.Value.TryGetProperty("tone", out var tn) && tn.ValueKind == JsonValueKind.Object)
                {
                    foreach (var tk in tn.EnumerateObject())
                        if (tk.Value.ValueKind == JsonValueKind.Array)
                            b.Tone[tk.Name] = ReadArray(tk.Value);
                }
                Beats[b.Id] = b;
            }
        }

        private static List<string> ReadArray(JsonElement arr)
        {
            var list = new List<string>();
            foreach (var e in arr.EnumerateArray())
                if (e.ValueKind == JsonValueKind.String)
                {
                    var s = e.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
                }
            return list;
        }
    }

    /// <summary>当场层：把「刚写下的那一笔」压成一句当场说的话。空串 = 这句话不说。</summary>
    public static class GuDiaryVoice
    {
        /// <summary>同一 beat 上一次说的是第几句（防紧邻重复）。</summary>
        private static readonly Dictionary<string, int> LastPick = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>上一次开口的 beat（防同类连发）。</summary>
        private static string _lastBeat = "";

        public static int Spoken { get; private set; }
        public static int Muted { get; private set; }
        public static int Unmapped { get; private set; }

        /// <summary>只清「上一次同类」而不清计数——用在两次不相干的事件之间（比如两回合之间）。</summary>
        public static void Breathe() { _lastBeat = ""; }

        public static void Reset()
        {
            LastPick.Clear();
            _lastBeat = "";
            Spoken = 0; Muted = 0; Unmapped = 0;
        }

        /// <summary>这一笔该不该出声（不消耗任何状态，可先问后说）。</summary>
        public static bool WouldSpeak(GuVoiceTable t, string beatId, string toneId)
        {
            if (t == null || !t.SpeakOn) return false;
            var b = t.Beat(beatId);
            if (b == null || b.Mute) return false;
            if (!b.Repeat && _lastBeat == beatId && !string.IsNullOrEmpty(_lastBeat)) return false;
            var pool = PoolOf(b, toneId);
            return pool != null && pool.Count > 0;
        }

        /// <summary>
        /// 说一句话。返回空串表示这次不出声（调用方据此不弹气泡）。
        /// </summary>
        /// <param name="beatId">日记那一笔的 beat id（firstNight / nearDeath / idleDay …）</param>
        /// <param name="toneId">那一笔的口气（cold/tired/keen/sour/heavy/dry），可空</param>
        /// <param name="hostName">宿主名。空则用 hostFallback（「你」）</param>
        /// <param name="day">第几日。用于 {日} 占位与 seed</param>
        /// <param name="salt">同一天同一 beat 再要一句时的区分量（比如层数），保证不重</param>
        public static string Say(GuVoiceTable t, string beatId, string toneId, string hostName, int day, int salt = 0)
        {
            if (!WouldSpeak(t, beatId, toneId))
            {
                if (t == null || !t.SpeakOn) return "";
                var bb = t.Beat(beatId);
                if (bb == null) { Unmapped++; return ""; }
                Muted++;
                return "";
            }

            var b = t.Beat(beatId);
            var pool = PoolOf(b, toneId);
            int seed = Mix(day * 131 + salt * 17 + StableHash(beatId) + StableHash(toneId ?? ""));
            int idx = PickNoRepeat(beatId, pool.Count, seed);

            string line = pool[idx];
            line = Subst(line, hostName, day, t.HostFallback);

            // 前缀：只给非重场合，且概率命中。重场合加「叮。」是侮辱。
            // 注意 (seed >> 3) % count 会出负数（seed 是溢出过的 int，右移保留符号位），
            // 负数取模在 C# 里是负的 —— 直接当下标必崩。先抹掉符号位。
            if (!b.Hard && t.Prefix.Count > 0 && t.PrefixChance > 0 && Next(seed ^ 0x5A5A) % t.PrefixChance == 0)
                line = t.Prefix[((seed >> 3) & 0x7FFFFFFF) % t.Prefix.Count] + line;

            line = Clip(line, t.MaxZh);

            _lastBeat = beatId;
            Spoken++;
            return line;
        }

        private static List<string> PoolOf(GuVoiceBeat b, string toneId)
        {
            if (b == null) return null;
            if (!string.IsNullOrEmpty(toneId) && b.Tone.TryGetValue(toneId, out var tp) && tp != null && tp.Count > 0) return tp;
            return b.Say;
        }

        /// <summary>同 beat 不紧邻重复：抽到上次那句就顺延一句。确定性不变（只依赖上一次的选择）。</summary>
        private static int PickNoRepeat(string key, int len, int seed)
        {
            if (len <= 1) return 0;
            int want = Next(seed) % len;
            if (LastPick.TryGetValue(key, out int last) && want == last)
                want = (want + 1) % len;
            LastPick[key] = want;
            return want;
        }

        /// <summary>占位符：{名} 宿主名（无名回落「你」）｜{日} 第几日。</summary>
        private static string Subst(string s, string hostName, int day, string fallback)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf('{') < 0) return s;
            var name = string.IsNullOrWhiteSpace(hostName) ? (fallback ?? "你") : hostName.Trim();
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '{' && i + 1 < s.Length)
                {
                    int close = s.IndexOf('}', i + 1);
                    if (close > i)
                    {
                        string key = s.Substring(i + 1, close - i - 1);
                        if (key == "名") { sb.Append(name); i = close; continue; }
                        if (key == "日") { sb.Append(day); i = close; continue; }
                    }
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>超长就砍到最后一个句号；没有句号就硬砍 + 「…」。</summary>
        private static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || max <= 0 || s.Length <= max) return s;
            int cut = -1;
            for (int i = Math.Min(max, s.Length - 1); i >= 0; i--)
                if (s[i] == '。' || s[i] == '！' || s[i] == '？') { cut = i; break; }
            if (cut >= 4) return s.Substring(0, cut + 1);
            return s.Substring(0, Math.Max(1, max - 1)) + "…";
        }

        private static int Next(int seed)
        {
            uint x = (uint)seed;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            return (int)(x & 0x7FFFFFFF);
        }

        private static int Mix(int v) => (int)((uint)v * 2654435761u);

        private static int StableHash(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int h = 17;
            for (int i = 0; i < s.Length; i++) h = h * 31 + s[i];
            return h & 0x7FFFFFFF;
        }

        /// <summary>调试用：一句话说明这层现在的状态。</summary>
        public static string Describe(GuVoiceTable t)
        {
            if (t == null) return "当场=未载";
            return $"当场={(t.SpeakOn ? "开" : "关")} 类={t.Beats.Count} 前缀={t.Prefix.Count} 说={Spoken} 咽={Muted} 无此类={Unmapped} 上限={t.MaxZh}字";
        }
    }
}
