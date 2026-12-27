// 蛊界万象 · 天机系统 —— 引擎只认这一层（纯 C#）
// 把「账本/节点/任务」（GuSystemState）和「嘴/气泡/记录」（GuNarrator）缝在一起：
// 引擎侧只需要调这里的几个方法，不用管台词从哪来、气泡几时消失、卷阶何时播报。
#nullable enable
using System;
using System.Text;

namespace GuWheelMod.GuSystem
{
    public sealed class GuSystemPresenter
    {
        private readonly GuSystemState _s;
        private readonly GuNarrator _n;
        private readonly Action<string>? _log;
        private int _lastVolume;
        private int _beatsSinceBuy;
        private int _buys;
        private int _denied;
        private int _reminded;

        public GuSystemPresenter(GuSystemState state, GuNarrator narrator, Action<string>? log = null)
        {
            _s = state ?? throw new ArgumentNullException(nameof(state));
            _n = narrator ?? throw new ArgumentNullException(nameof(narrator));
            _log = log;
            _lastVolume = state.VolumeUnlocked;
        }

        public GuSystemState State => _s;
        public GuNarrator Narrator => _n;
        public int Buys => _buys;
        public int Denied => _denied;

        /// <summary>点开面板：系统先开口，再把账本摆在眼前。</summary>
        public string OpenPanel()
        {
            _n.Voice.Beat();
            string line = _n.Speak("panel.open");
            var sb = new StringBuilder();
            if (line.Length > 0) sb.AppendLine(line);
            sb.Append(Hud());
            sb.Append(" ｜ 已点 ").Append(_s.LitCount).Append("/").Append(_s.Table.NodeCount);
            sb.Append(" ｜ 下一卷还差 ").Append(_s.LitToNextVolume).Append(" 个");
            if (_s.Balance == 0) sb.Append(" ｜ 道痕 0，去打");
            return sb.ToString();
        }

        /// <summary>加点（花道痕）。成功/失败都给一句人话，失败原因原样带上。</summary>
        public bool TryBuy(string id, out string msg, out string bubble)
        {
            bubble = "";
            var node = _s.Table.Find(id);
            if (node == null) { msg = "没有这个节点：" + id; return false; }
            int volBefore = _s.VolumeUnlocked;
            if (_s.Buy(id, out msg))
            {
                _buys++;
                _beatsSinceBuy = 0;
                bubble = _n.Notify("panel.lit", node.NameZh);
                bubble = Join(bubble, VolumeCheer(volBefore));
                _log?.Invoke("[GuPresenter] buy " + id + " lv=" + _s.LevelOf(id) + " bal=" + _s.Balance);
                return true;
            }
            _denied++;
            bubble = _n.Speak("node.denied", msg);
            _log?.Invoke("[GuPresenter] denied " + id + " reason=" + msg);
            return false;
        }

        /// <summary>每场一次的免道痕加点：生命代价照付，系统会点明这一点。</summary>
        public bool TryBuyFree(string id, out string msg, out string bubble)
        {
            bubble = "";
            var node = _s.Table.Find(id);
            if (node == null) { msg = "没有这个节点：" + id; return false; }
            int volBefore = _s.VolumeUnlocked;
            if (_s.BuyFree(id, out msg))
            {
                _buys++;
                _beatsSinceBuy = 0;
                bubble = Join(_n.Speak("gift"), VolumeCheer(volBefore));
                if (node.HpCost > 0) _n.Show("生命上限 -" + node.HpCost + "（不退）", 6);
                return true;
            }
            _denied++;
            bubble = _n.Speak("node.denied", msg);
            return false;
        }

        /// <summary>房间结算：给道痕并报一句。</summary>
        public int GainForRoom(string roomKind)
        {
            int n = _s.GainForRoom(roomKind);
            if (n > 0) _n.Show("道痕 +" + n, 5, 2.8f);
            return n;
        }

        /// <summary>任务推进。达成时系统报任务名，不达成只更新账。</summary>
        public bool ProgressTask(string taskId, int delta, out string msg)
        {
            bool ok = _s.ProgressTask(taskId, delta, out msg);
            if (ok)
            {
                var task = _s.Table.Tasks.Find(t => t.Id == taskId);
                string title = task != null ? task.TitleZh : taskId;
                _n.Speak("task.done", title);
            }
            return ok;
        }

        /// <summary>离开房间时调一次：攒着不花，系统会阴阳你一句。</summary>
        public string AfterRoom()
        {
            _n.Voice.Beat();
            _beatsSinceBuy++;
            if (_s.Balance <= 0 || _beatsSinceBuy < 3) return "";
            _reminded++;
            return _n.Speak("idle.points", _s.Balance.ToString());
        }

        public void Seal(string id)
        {
            _s.Seal(id);
            _n.Speak("seal");
        }

        public void Unseal(string id)
        {
            _s.Unseal(id);
            _n.Speak("unseal");
        }

        /// <summary>战斗开始前：系统上线后才说话，别抢开场流程的戏。</summary>
        public string OnCombatStart(string enemyName)
        {
            _n.Voice.Beat();
            if (!_n.Bound) return "";
            return _n.Notify("combat.start", enemyName);
        }

        public string Hud()
            => _n.Hud(_s.Balance, _s.Balance);

        public string Record()
            => _n.Voice.RecordText();

        private string VolumeCheer(int volBefore)
        {
            int now = _s.VolumeUnlocked;
            if (now <= volBefore) return "";
            _lastVolume = now;
            return _n.Speak("volume.up");
        }

        private static string Join(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? "";
            if (string.IsNullOrEmpty(b)) return a;
            return a + " / " + b;
        }

        // ───────── 存档：账本 + 系统自己的状态（宿主名 / 开场进度 / 推演记录） ─────────
        // 追加两段，state.Import 会忽略不认识的键，所以老的 v1 存档照样能读。
        // |s=宿主,开场步数,是否上线  |r=推演记录的 base64（URL-safe，无填充）

        public string ExportSave()
        {
            var sb = new StringBuilder(_s.Export());
            sb.Append("|s=").Append(Uri.EscapeDataString(_n.HostName)).Append(',')
              .Append(_n.BindingStep).Append(',').Append(_n.Bound ? 1 : 0);
            // 推演记录只带最近 40 条：存档是单行文本，240 条 base64 会膨胀到几十 KB，读写都肉疼
            var rec = _n.Voice.ExportRecord().Split('\n');
            int from = rec.Length > RecordPersist ? rec.Length - RecordPersist : 0;
            string tail = string.Join("\n", rec, from, rec.Length - from);
            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(tail))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
            sb.Append("|r=").Append(b64);
            return sb.ToString();
        }

        /// <summary>存档里保留的推演记录条数上限。</summary>
        public const int RecordPersist = 40;

        public bool ImportSave(string blob, out string err)
        {
            err = "";
            if (!_s.Import(blob, out err)) return false;

            string host = "";
            int step = 0;
            bool bound = false;
            string recB64 = "";

            foreach (var seg in blob.Split('|'))
            {
                int eq = seg.IndexOf('=');
                if (eq <= 0) continue;
                string head = seg.Substring(0, eq);
                string body = seg.Substring(eq + 1);
                if (head == "s")
                {
                    var parts = body.Split(',');
                    if (parts.Length >= 3)
                    {
                        host = Uri.UnescapeDataString(parts[0]);
                        int.TryParse(parts[1], out step);
                        bound = parts[2] == "1";
                    }
                }
                else if (head == "r") recB64 = body;
            }

            if (step > 0 || host.Length > 0 || bound)
            {
                if (!_n.RestoreBinding(host, step, bound, out string berr)) { err = berr; return false; }
            }
            if (recB64.Length > 0)
            {
                try
                {
                    string pad = recB64.Replace('-', '+').Replace('_', '/');
                    switch (pad.Length % 4) { case 2: pad += "=="; break; case 3: pad += "="; break; }
                    string text = Encoding.UTF8.GetString(Convert.FromBase64String(pad));
                    if (!_n.Voice.ImportRecord(text, out string rerr)) { err = rerr; return false; }
                }
                catch (Exception e) { err = "推演记录解不开：" + e.Message; return false; }
            }
            return true;
        }
    }
}
