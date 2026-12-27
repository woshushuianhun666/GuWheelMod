// 蛊界万象 · 天机系统 —— 系统的"存在感"层（纯 C#，不依赖 Godot / RitsuLib）
// 干三件事：①开场绑定流程按步推进（叮→穿越→绑定→命名→礼包）②事件/选择即时出气泡并留痕 ③顶栏一行 HUD。
// 这一层不碰任何数值，只负责让玩家"感觉有个人在跟他说话、在记账"。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GuWheelMod.GuSystem
{
    public sealed class GuBubble
    {
        public string Text = "";
        public string En = "";
        public string Kind = "sys";   // sys | record
        public int Prio;
        public float Life;            // 剩余秒
        public float Total;           // 总时长（做淡出用）
        public string Tag = "";       // 触发来源，便于调试
    }

    public sealed class GuNarrator
    {
        private readonly GuVoice _voice;
        private readonly Action<string>? _log;
        private readonly List<GuBubble> _live = new List<GuBubble>();
        private int _step;
        private string _host = "";
        private bool _bound;
        private int _dropped;

        public const int MaxLive = 3;
        public const float DefaultLife = 4.2f;

        public GuNarrator(GuVoice voice, Action<string>? log = null)
        {
            _voice = voice ?? throw new ArgumentNullException(nameof(voice));
            _log = log;
        }

        public bool Bound => _bound;
        public string HostName => _host;
        public int BindingStep => _step;
        public int BindingStepCount => _voice.Intro().Count;
        public int Dropped => _dropped;
        public int LiveCount => _live.Count;
        public GuVoice Voice => _voice;

        /// <summary>读档：恢复宿主名与开场进度，别让玩家每次读档都再被「叮」一次。</summary>
        public bool RestoreBinding(string host, int step, bool bound, out string err)
        {
            err = "";
            int max = _voice.Intro().Count;
            if (step < 0 || step > max) { err = "开场进度越界：" + step + "/" + max; return false; }
            if (bound && step < max) { err = "已上线但开场步数不足：" + step; return false; }
            _host = (host ?? "").Trim();
            _step = step;
            _bound = bound;
            return true;
        }

        /// <summary>推进一步开场。返回这一步的台词；走完返回空串并把系统标记为已上线。</summary>
        public string AdvanceBinding(out bool finished)
        {
            finished = false;
            var steps = _voice.Intro();
            if (_step >= steps.Count) { finished = _bound; return ""; }
            var s = steps[_step];
            _step++;
            if (_step >= steps.Count) { _bound = true; finished = true; }
            Push(s.Zh, s.En, "sys", 9 + s.Step, DefaultLife + 0.6f, "intro." + s.Step);
            return s.Zh;
        }

        /// <summary>宿主填名字。只能填一次，空名会被拒。</summary>
        public bool BindHost(string name, out string line)
        {
            line = "";
            if (_host.Length > 0) return false;
            string n = (name ?? "").Trim();
            if (n.Length == 0) return false;
            if (n.Length > 12) n = n.Substring(0, 12);
            _host = n;
            line = _voice.Say("bind", n);
            if (line.Length > 0) Push(line, _voice.LastEn, "sys", 9, DefaultLife + 1f, "bind");
            _log?.Invoke("[GuNarrator] host=" + n);
            return line.Length > 0;
        }

        /// <summary>触发一个事件（key 见台词表 eventMap）。系统没上线之前一律不吭声。</summary>
        public string Notify(string trigger, params string[] args)
        {
            if (!_bound) return "";
            string cat = _voice.Table.EventMap.TryGetValue(trigger ?? "", out var c) ? c : "";
            if (cat.Length == 0)
            {
                _log?.Invoke("[GuNarrator] 未映射的触发 " + trigger);
                return "";
            }
            string text = _voice.Say(cat, args);
            if (text.Length == 0) return "";
            int prio = trigger != null && (trigger.StartsWith("kill.boss", StringComparison.Ordinal)
                || trigger.StartsWith("combat.nodamage", StringComparison.Ordinal)) ? 8 : 5;
            Push(text, _voice.LastEn, "sys", prio, DefaultLife, trigger!);
            return text;
        }

        /// <summary>玩家做了一次选择：先留痕（账不能断），再让系统接一句（它可以沉默）。</summary>
        public string OnChoice(string label, string detail = "")
        {
            if (!_bound) return "";
            string clean = (label ?? "").Trim();
            if (clean.Length == 0) return "";
            string d = (detail ?? "").Trim();
            _voice.Note("选择：" + clean + (d.Length > 0 ? "（" + d + "）" : ""));
            Push("· 你选了：" + clean, "", "record", 3, DefaultLife - 1.2f, "choice.detail");
            string text = _voice.Say("event.choice", clean);
            if (text.Length == 0) return "";
            Push(text, _voice.LastEn, "record", 4, DefaultLife - 0.7f, "choice");
            return text;
        }

        /// <summary>直接让系统说某类台词（不走 eventMap，给"面板/卷阶/空闲"这类非战斗场景用）。</summary>
        public string Speak(string category, params string[] args)
        {
            if (!_bound) return "";
            string text = _voice.Say(category, args);
            if (text.Length == 0) return "";
            Push(text, _voice.LastEn, "sys", 7, DefaultLife, category);
            return text;
        }

        /// <summary>不走台词表、直接上一句短提示（如「道痕 +1」）。</summary>
        public void Show(string text, int prio = 4, float life = 3.4f)
        {
            if (!_bound) return;
            Push(text, "", "sys", prio, life, "raw");
        }

        /// <summary>推进时间（秒）。气泡到期自动消失，返回本帧消失的条数。</summary>
        public int Tick(float dt)
        {
            if (dt <= 0f) return 0;
            int gone = 0;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                _live[i].Life -= dt;
                if (_live[i].Life <= 0f) { _live.RemoveAt(i); gone++; }
            }
            return gone;
        }

        private void Push(string text, string en, string kind, int prio, float life, string tag)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (_live.Count >= MaxLive)
            {
                int lowIdx = -1;
                for (int i = 0; i < _live.Count; i++)
                    if (lowIdx < 0 || _live[i].Prio < _live[lowIdx].Prio) lowIdx = i;
                if (lowIdx >= 0 && _live[lowIdx].Prio <= prio) { _live.RemoveAt(lowIdx); _dropped++; }
                else { _dropped++; _log?.Invoke("[GuNarrator] 丢弃气泡 " + tag); return; }
            }
            _live.Add(new GuBubble { Text = text, En = en ?? "", Kind = kind, Prio = prio, Life = life, Total = life, Tag = tag });
        }

        public IReadOnlyList<GuBubble> Live => _live;

        /// <summary>顶栏一行：系统名 + 宿主 + 道痕。做"它一直在那儿"的锚点。</summary>
        public string Hud(int balance, int unspent)
        {
            string host = _host.Length > 0 ? _host : "未命名宿主";
            var sb = new StringBuilder();
            sb.Append("【").Append(_voice.PersonaName).Append("】");
            sb.Append(host);
            sb.Append(" ｜ 道痕 ").Append(balance.ToString(CultureInfo.InvariantCulture));
            if (unspent > 0) sb.Append("（未用 ").Append(unspent.ToString(CultureInfo.InvariantCulture)).Append("）");
            return sb.ToString();
        }

        /// <summary>整段可上屏的开场脚本：每步一行，带系统名。</summary>
        public string Script()
        {
            var sb = new StringBuilder();
            int i = 0;
            foreach (var s in _voice.Intro())
            {
                i++;
                sb.Append("[").Append(i.ToString(CultureInfo.InvariantCulture)).Append("/")
                  .Append(_voice.Intro().Count.ToString(CultureInfo.InvariantCulture)).Append("] ");
                sb.Append("【").Append(_voice.PersonaName).Append("】").AppendLine(s.Zh);
            }
            return sb.ToString();
        }
    }
}
