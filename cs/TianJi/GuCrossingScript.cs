using System;
using System.Collections.Generic;
using System.Globalization;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>开场的一个节拍。</summary>
    public sealed class CrossingBeat
    {
        public int Index;
        public string Kind = "line";   // black / ding / line / input / gift / badge
        public string Zh = "";
        public string En = "";
        public float Hold = 1.2f;
        public string Effect = "none"; // none / gain:N
        public bool WaitInput;

        public override string ToString() => $"{Index}:{Kind} {Zh} ({Hold:0.0}s)";
    }

    /// <summary>
    /// 「叮，恭喜宿主穿越蛊界」那段仪式的完整脚本。
    ///
    /// 台词本身来自 gu_system_voice.json 的 intro（不在这里重写，避免两份文案打架），
    /// 这里只决定：哪一步是黑幕、哪一步要大字、哪一步停下来等玩家报名字、
    /// 礼包在哪一步掉下来、顶栏徽标什么时候常驻。
    /// </summary>
    public static class GuCrossingScript
    {
        public const string FallbackHost = "无名宿主";

        /// <summary>开场前先黑屏多久（让玩家从主菜单的亮画面里沉下来）。</summary>
        public const float BlackSeconds = 0.6f;

        /// <summary>「叮」那一下留多久 —— 短了没感觉，长了矫情。</summary>
        public const float DingSeconds = 1.25f;

        /// <summary>
        /// 用 intro 的五步拼开场。intro 少于 3 步时直接用兜底三步，不让玩家看到空白仪式。
        /// </summary>
        public static List<CrossingBeat> Build(IReadOnlyList<(string zh, string en, string effect)> intro)
        {
            var beats = new List<CrossingBeat>();
            int idx = 0;

            beats.Add(new CrossingBeat { Index = idx++, Kind = "black", Hold = BlackSeconds });

            var steps = new List<(string zh, string en, string effect)>();
            if (intro is not null && intro.Count >= 3)
                foreach (var t in intro) steps.Add(t);
            else
            {
                steps.Add(("叮——", "Ding—", "none"));
                steps.Add(("恭喜宿主穿越蛊界。", "Congratulations, host. You have crossed into the Gu World.", "none"));
                steps.Add(("新手大礼包一份：道痕 ×1。别浪费。", "Starter pack: Dao Scar x1. Do not waste it.", "gain:1"));
            }

            // ── R1036：报名字。系统流小说的规矩——天上掉下来的东西，先报名，再办事 ──
            //   插在哪：玩家的「姓名单」那一步之前（那就是绑定完成的时刻）；
            //   找不到姓名单就插在礼包之前；再找不到就退到最后一步之前。绝不插在第一步「叮」前面。
            var id = GuSysIdentity.Current;
            if (id is not null)
            {
                int at = -1;
                for (int i = 0; i < steps.Count; i++)
                {
                    var zh0 = steps[i].zh ?? "";
                    if (zh0.Contains("姓名", StringComparison.Ordinal) || zh0.Contains("绑定完成", StringComparison.Ordinal))
                    { at = i; break; }
                }
                if (at < 0)
                    for (int i = 0; i < steps.Count; i++)
                        if ((steps[i].effect ?? "none").StartsWith("gain:", StringComparison.Ordinal)) { at = i; break; }
                if (at < 1) at = Math.Max(1, steps.Count - 1);

                steps.Insert(at, (
                    id.Signature + "认领。" + id.Code + "，" + id.GenZh + "。",
                    id.Name + " claims you. " + id.Code + ", " + id.GenEn + ".",
                    "name"));
            }

            for (int i = 0; i < steps.Count; i++)
            {
                var (zh, en, effect) = steps[i];
                bool isName = string.Equals(effect, "name", StringComparison.Ordinal);
                bool isDing = i == 0 && (zh.StartsWith("叮", StringComparison.Ordinal) || zh.StartsWith("Ding", StringComparison.Ordinal));
                bool isBindAsk = zh.Contains("姓名", StringComparison.Ordinal) || zh.Contains("name", StringComparison.OrdinalIgnoreCase);
                bool isGift = (effect ?? "none").StartsWith("gain:", StringComparison.Ordinal);

                string kind = isDing ? "ding" : isBindAsk ? "input" : isGift ? "gift" : "line";
                beats.Add(new CrossingBeat
                {
                    Index = idx++,
                    Kind = kind,
                    Zh = zh,
                    En = en,
                    Effect = effect ?? "none",
                    Hold = isDing ? DingSeconds : isBindAsk ? 0f : isGift ? 2.2f : isName ? 2.3f : 1.5f,
                    WaitInput = isBindAsk,
                });
            }

            // 绑名之后的第二声「叮」：告诉玩家系统正式上线了（R1036 起报的是它自己的名字）
            string onlineZh = id is null ? "叮。系统就位。" : "叮。" + id.Signature + "就位。";
            string onlineEn = id is null ? "Ding. System online." : "Ding. " + id.Name + " online.";
            beats.Add(new CrossingBeat
            {
                Index = idx++, Kind = "ding", Zh = onlineZh, En = onlineEn,
                Hold = 1.1f, Effect = "none",
            });

            // 顶栏徽标常驻之前，给玩家一句「去哪儿找我」（R1036：F6 = 系统面板；R1038：遗物 = 蛊界纪事）。
            //   放这里而不是开局后弹气泡：仪式黑幕盖着气泡（仪式 96 / 气泡 95），弹了也看不见。
            beats.Add(new CrossingBeat
            {
                Index = idx++, Kind = "line",
                Zh = id is null
                    ? "五本账在 F1~F5。想看清我是谁，按 F6，或点遗物栏那枚仙胎。"
                    : "翻我：F6，或点遗物栏那枚仙胎——名字、编号、脾气，全在上头。翻账：点那枚春秋蝉。",
                En = id is null
                    ? "Ledgers: F1-F5. To see who I am, press F6 or click the Xiantai relic."
                    : "Press F6 (or click the Xiantai relic) to see me. Click the Chunqiu Cicada relic to read the ledger.",
                Hold = 3.1f, Effect = "none",
            });

            // 顶栏徽标常驻：从这一刻起，玩家抬头就能看见「它」在
            //   写编号不写名字：顶栏窄，八个字的系统名会顶破；编号反而更像「内部编号」那味道。
            string badgeZh = id is null ? "万象 · 已绑定" : id.Code + " · 已绑定";
            string badgeEn = id is null ? "Wanxiang · bound" : id.Code + " · bound";
            beats.Add(new CrossingBeat
            {
                Index = idx, Kind = "badge", Zh = badgeZh, En = badgeEn,
                Hold = 0f, Effect = "none",
            });

            return beats;
        }

        /// <summary>玩家填的名字做一次收口：空白 → 无名宿主；太长截断（顶栏放不下）。</summary>
        public static string NormalizeHost(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return FallbackHost;
            var s = raw.Trim();
            // 去掉换行与控制字符，避免把顶栏撑破
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (var c in s)
            {
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            s = sb.ToString().Trim();
            if (s.Length == 0) return FallbackHost;
            return s.Length > 12 ? s.Substring(0, 12) : s;
        }

        /// <summary>总时长（不含等玩家输入与礼包停顿），用于跳过判定与进度条。</summary>
        public static float TotalSeconds(IReadOnlyList<CrossingBeat> beats)
        {
            float sum = 0f;
            foreach (var b in beats)
                if (b.Kind != "badge") sum += b.Hold;
            return sum;
        }

        public static string ProgressLine(int doneBeats, int totalBeats)
        {
            if (totalBeats <= 0) return "";
            int pct = (int)(100f * doneBeats / totalBeats);
            return string.Format(CultureInfo.InvariantCulture, "绑定进度 {0}%", Math.Min(100, Math.Max(0, pct)));
        }

        /// <summary>玩家中途按键跳过：返回该从哪个节拍直接落到「已绑定」状态。</summary>
        public static int SkipTo(IReadOnlyList<CrossingBeat> beats)
        {
            for (int i = 0; i < beats.Count; i++)
                if (beats[i].Kind == "input") return i;      // 跳过也必须让玩家报名字
            return beats.Count - 1;
        }
    }
}
