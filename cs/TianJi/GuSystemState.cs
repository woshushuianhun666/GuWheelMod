// 蛊界万象 · 天机系统 —— 状态机（纯 C#，不依赖 Godot / RitsuLib）
// 只做三件事：存道痕、记节点等级、给出「能不能买」的判定与可对账的收支。
// 效果结算不在这里：这里只输出「当前生效的数值」，由主树的钩子去 Apply。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GuWheelMod.GuSystem
{
    public sealed class GuSystemState
    {
        private readonly GuSystemTable _t;
        private readonly Action<string>? _log;

        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _claimedOnce = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _taskProgress = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _sealed = new HashSet<string>(StringComparer.Ordinal);

        private int _balance;
        private int _earned;
        private int _spent;
        private int _hpPaid;

        public GuSystemState(GuSystemTable table, Action<string>? log = null)
        {
            _t = table ?? throw new ArgumentNullException(nameof(table));
            _log = log;
            _balance = table.Economy.Starting;
            // 开局赠送也算进账：收支恒等式 earned - spent == bal 从第一秒就成立
            _earned = table.Economy.Starting;
            if (table.Economy.Starting > 0)
                _log?.Invoke("[GuSys] init gift=+" + table.Economy.Starting + " avail=" + _balance);
        }

        public GuSystemTable Table => _t;

        // ───────────────────────── 账本 ─────────────────────────

        public int Balance => _balance;
        public int Earned => _earned;
        public int Spent => _spent;
        /// <summary>已经付出去的生命上限（卷三节点），永不退。</summary>
        public int HpPaid => _hpPaid;

        /// <summary>收支对账：赚的减花的一定等于余额。任何时候都必须成立。</summary>
        public bool AuditOk => _earned - _spent == _balance;

        public void Gain(int amount, string reason)
        {
            if (amount <= 0) return;
            int before = _balance;
            _balance = Math.Min(_t.Economy.Cap, _balance + amount);
            int actual = _balance - before;          // 撞上限时只记真正到账的部分，否则对账会漂
            _earned += actual;
            _log?.Invoke("[GuSys] gain=+" + actual + (actual != amount ? "(封顶截断" + (amount - actual) + ")" : "")
                         + " reason=" + reason + " total=" + _earned + " avail=" + _balance);
        }

        /// <summary>结算：按房型给道痕。</summary>
        public int GainForRoom(string roomKind)
        {
            int n = _t.Economy.GainFor(roomKind);
            if (n > 0) Gain(n, "room." + roomKind);
            return n;
        }

        // ───────────────────────── 节点 ─────────────────────────

        public int LevelOf(string id)
            => id != null && _levels.TryGetValue(id, out var v) ? v : 0;

        public bool IsLit(string id) => LevelOf(id) > 0;

        /// <summary>生效 = 点亮 且 未被封印。封印只掐效果，不退道痕。</summary>
        public bool IsActive(string id) => IsLit(id) && !_sealed.Contains(id);

        public int LitCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _levels) if (kv.Value > 0) n++;
                return n;
            }
        }

        public int NextCostOf(string id)
        {
            var node = _t.Find(id);
            if (node == null) return 0;
            int lv = LevelOf(id);
            return lv >= node.MaxLevel ? 0 : node.CostAt(lv);
        }

        public bool IsVolumeOpen(int volume)
            => !_t.Volumes.TryGetValue(volume, out var v) || LitCount >= v.UnlockAfterLitNodes;

        /// <summary>当前解锁到第几卷。</summary>
        public int VolumeUnlocked
        {
            get
            {
                int best = 1;
                foreach (var kv in _t.Volumes)
                    if (LitCount >= kv.Value.UnlockAfterLitNodes && kv.Key > best) best = kv.Key;
                return best;
            }
        }

        public int LitToNextVolume
        {
            get
            {
                int nv = VolumeUnlocked + 1;
                if (!_t.Volumes.TryGetValue(nv, out var v)) return 0;
                int need = v.UnlockAfterLitNodes - LitCount;
                return need < 0 ? 0 : need;
            }
        }

        /// <summary>能不能点这个节点。失败给中文原因，直接拿去显示。</summary>
        public bool CanBuy(string id, out string reason)
        {
            if (!CheckBasic(id, out reason)) return false;
            var node = _t.Find(id)!;
            int cost = node.CostAt(LevelOf(id));
            if (_balance < cost)
            {
                reason = "道痕不足（需 " + cost + "，现有 " + _balance + "）";
                return false;
            }
            return true;
        }

        /// <summary>结构/前置/门槛/满级 四道闸，不含道痕。免单加点也要过这四道。</summary>
        private bool CheckBasic(string id, out string reason)
        {
            reason = "";
            var node = _t.Find(id);
            if (node == null) { reason = "没有这个节点"; return false; }

            int lv = LevelOf(id);
            if (lv >= node.MaxLevel) { reason = "已升至满级"; return false; }
            if (!IsVolumeOpen(node.Volume))
            {
                var v = _t.Volumes[node.Volume];
                reason = "【" + v.Zh + "】尚未开启（需点亮 " + v.UnlockAfterLitNodes + " 个节点，当前 " + LitCount + "）";
                return false;
            }
            foreach (var p in node.Prereqs)
            {
                if (LevelOf(p) <= 0)
                {
                    var pn = _t.Find(p);
                    reason = "前置未点亮：" + (pn != null ? pn.NameZh : p);
                    return false;
                }
            }
            return true;
        }

        /// <summary>点一级。成功扣道痕、升级、写日志；失败不动账。</summary>
        public bool Buy(string id, out string msg)
        {
            if (!CanBuy(id, out msg)) return false;

            var node = _t.Find(id)!;
            int lv = LevelOf(id);
            int cost = node.CostAt(lv);

            _balance -= cost;
            _spent += cost;
            _levels[id] = lv + 1;
            if (node.HpCost > 0) _hpPaid += node.HpCost;

            msg = "炼成【" + node.NameZh + "】第 " + (lv + 1) + " 级，耗道痕 " + cost + "，余 " + _balance
                  + (node.HpCost > 0 ? "，生命上限 -" + node.HpCost : "");
            _log?.Invoke("[GuSys] upgrade=" + id + " lv=" + (lv + 1) + " cost=" + cost
                         + " avail=" + _balance + " lit=" + LitCount
                         + (node.HpCost > 0 ? " hpCost=" + node.HpCost : ""));
            return true;
        }

        // ───────────────────── 免道痕加点（本心岔：每场一次） ─────────────────────

        /// <summary>每场战斗只能免单一次；进战斗/战斗结束由引擎调 ResetCombatFree。</summary>
        public bool FreeUsedThisCombat { get; private set; }

        public void ResetCombatFree()
        {
            FreeUsedThisCombat = false;
            _log?.Invoke("[GuSys] free-reset（本场免单次数已恢复）");
        }

        /// <summary>免道痕点亮一级：不看余额，但仍要过前置/卷门槛/满级，且**生命代价照付**。</summary>
        public bool BuyFree(string id, out string msg)
        {
            if (FreeUsedThisCombat) { msg = "本场已经用过一次免单，战斗结束后才恢复"; return false; }
            if (!CheckBasic(id, out msg)) return false;

            var node = _t.Find(id)!;
            int lv = LevelOf(id);
            _levels[id] = lv + 1;
            if (node.HpCost > 0) _hpPaid += node.HpCost;
            FreeUsedThisCombat = true;

            msg = "免道痕炼成【" + node.NameZh + "】第 " + (lv + 1) + " 级"
                  + (node.HpCost > 0 ? "，生命上限 -" + node.HpCost : "");
            _log?.Invoke("[GuSys] free=" + id + " lv=" + (lv + 1) + " avail=" + _balance
                         + " lit=" + LitCount + (node.HpCost > 0 ? " hpCost=" + node.HpCost : ""));
            return true;
        }

        // ───────────────────────── 任务 ─────────────────────────

        /// <summary>任务进度 +1（或 +n）。达成即发奖，一次性任务不会重复发。</summary>
        public bool ProgressTask(string taskId, int delta, out string msg)
        {
            msg = "";
            GuSystemTask? task = null;
            for (int i = 0; i < _t.Tasks.Count; i++)
                if (_t.Tasks[i].Id == taskId) { task = _t.Tasks[i]; break; }
            if (task == null) { msg = "没有这个任务"; return false; }
            if (task.Once && _claimedOnce.Contains(taskId)) { msg = "该任务已完成"; return false; }

            _taskProgress.TryGetValue(taskId, out int cur);
            cur += Math.Max(1, delta);
            _taskProgress[taskId] = cur;

            if (cur < task.Goal)
            {
                msg = "【" + task.TitleZh + "】" + cur + "/" + task.Goal;
                return false;
            }

            if (task.Once) _claimedOnce.Add(taskId);
            Gain(task.Reward, "task." + taskId);
            msg = "任务达成【" + task.TitleZh + "】+道痕 " + task.Reward;
            _log?.Invoke("[GuSys] task=" + taskId + " done reward=" + task.Reward + " avail=" + _balance);
            return true;
        }

        public bool IsTaskDone(string id) => _claimedOnce.Contains(id);

        public int TaskProgress(string id) => _taskProgress.TryGetValue(id, out var v) ? v : 0;

        // ───────────────────────── 封印 ─────────────────────────

        public void Seal(string id)
        {
            if (!IsLit(id)) return;
            _sealed.Add(id);
            _log?.Invoke("[GuSys] seal=" + id);
        }

        public void Unseal(string id)
        {
            if (_sealed.Remove(id)) _log?.Invoke("[GuSys] unseal=" + id);
        }

        public void ClearSeals()
        {
            if (_sealed.Count == 0) return;
            int n = _sealed.Count;
            _sealed.Clear();
            _log?.Invoke("[GuSys] unseal-all count=" + n);
        }

        public int SealedCount => _sealed.Count;

        // ───────────────────────── 效果查询 ─────────────────────────

        /// <summary>按钩子名取当前生效值（多条同 kind 相加）。引擎侧只认这一个入口。</summary>
        public double Effect(string kind)
        {
            double sum = 0;
            foreach (var node in _t.Nodes)
            {
                int lv = LevelOf(node.Id);
                if (lv <= 0 || _sealed.Contains(node.Id)) continue;
                for (int i = 0; i < lv; i++)
                {
                    var e = node.EffectAt(i);
                    if (e != null && e.Kind == kind) sum += e.Value;
                }
            }
            return sum;
        }

        /// <summary>该钩子在本级是否生效（判断“每场一次”类效果用）。</summary>
        public bool Has(string kind) => Effect(kind) > 0;

        // ───────────────────────── 文本输出（给控制台/面板显示） ─────────────────────────

        public string Snapshot()
        {
            var sb = new StringBuilder();
            var v = _t.Volumes.TryGetValue(VolumeUnlocked, out var vv) ? vv.Zh : "卷一";
            sb.AppendLine("— 蛊 界 · 天 机 —");
            sb.AppendLine(_t.CurrencyZh + "：" + _balance + "　（累计 " + _earned + "，已耗 " + _spent + "）");
            sb.AppendLine("已点蛊纹：" + LitCount + "/" + _t.NodeCount + "　当前：" + v);
            if (LitToNextVolume > 0) sb.AppendLine("再点亮 " + LitToNextVolume + " 个节点开启下一卷");
            foreach (var node in _t.Nodes)
            {
                int lv = LevelOf(node.Id);
                string mark = lv <= 0 ? "□" : (lv >= node.MaxLevel ? "★" : "◆");
                if (IsLit(node.Id) && !IsActive(node.Id)) mark = "◇";
                string cost = lv >= node.MaxLevel ? "满" : NextCostOf(node.Id).ToString(CultureInfo.InvariantCulture);
                sb.AppendLine(mark + " " + node.NameZh + " [" + lv + "/" + node.MaxLevel + "] 价 " + cost
                              + (IsLit(node.Id) ? "　" + node.DescAt(lv - 1, true) : ""));
            }
            if (SealedCount > 0) sb.AppendLine("【封印中 " + SealedCount + " 条·效果失效不退道痕】");
            if (_hpPaid > 0) sb.AppendLine("已付生命上限：-" + _hpPaid + "（刻在身上的蛊纹，不退）");
            if (FreeUsedThisCombat) sb.AppendLine("【本场免单已用·战后恢复】");
            return sb.ToString();
        }

        public string TaskLines()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _t.Tasks.Count; i++)
            {
                var k = _t.Tasks[i];
                string st = IsTaskDone(k.Id) ? "已完成" : (TaskProgress(k.Id) + "/" + k.Goal);
                sb.AppendLine("[" + k.Type + "] " + k.TitleZh + "　" + st + "　赏 " + k.Reward);
            }
            return sb.ToString();
        }

        // ───────────────────────── 存档（单行文本，反射友好） ─────────────────────────

        public string Export()
        {
            var sb = new StringBuilder();
            sb.Append("v1|bal=").Append(_balance).Append(";earned=").Append(_earned).Append(";spent=").Append(_spent)
              .Append(";hp=").Append(_hpPaid);
            sb.Append("|n=");
            bool first = true;
            foreach (var kv in _levels)
            {
                if (kv.Value <= 0) continue;
                if (!first) sb.Append(',');
                sb.Append(kv.Key).Append(':').Append(kv.Value);
                first = false;
            }
            sb.Append("|c=").Append(string.Join(",", _claimedOnce));
            sb.Append("|p=");
            first = true;
            foreach (var kv in _taskProgress)
            {
                if (!first) sb.Append(',');
                sb.Append(kv.Key).Append(':').Append(kv.Value);
                first = false;
            }
            return sb.ToString();
        }

        public bool Import(string blob, out string err)
        {
            err = "";
            try
            {
                if (string.IsNullOrWhiteSpace(blob)) { err = "空存档"; return false; }
                var parts = blob.Split('|');
                if (parts.Length < 2 || parts[0] != "v1") { err = "存档版本不认：" + parts[0]; return false; }

                // 段内用 ';' 分隔键值：v1|bal=..;earned=..;spent=..|n=li_1:1,..|c=..|p=..
                var pairs = new List<string>();
                foreach (var seg in parts)
                    foreach (var one in seg.Split(';', StringSplitOptions.RemoveEmptyEntries))
                        pairs.Add(one);

                foreach (var seg in pairs)
                {
                    int eq = seg.IndexOf('=');
                    if (eq < 0) continue;
                    string head = seg.Substring(0, eq);
                    string body = seg.Substring(eq + 1);
                    switch (head)
                    {
                        case "bal": _balance = int.Parse(body, CultureInfo.InvariantCulture); break;
                        case "earned": _earned = int.Parse(body, CultureInfo.InvariantCulture); break;
                        case "spent": _spent = int.Parse(body, CultureInfo.InvariantCulture); break;
                        case "hp": _hpPaid = int.Parse(body, CultureInfo.InvariantCulture); break;
                        case "n": ParseLevels(body); break;
                        case "c":
                            _claimedOnce.Clear();
                            foreach (var id in body.Split(',', StringSplitOptions.RemoveEmptyEntries)) _claimedOnce.Add(id);
                            break;
                        case "p":
                            _taskProgress.Clear();
                            foreach (var kv in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            {
                                var p = kv.Split(':');
                                if (p.Length == 2) _taskProgress[p[0]] = int.Parse(p[1], CultureInfo.InvariantCulture);
                            }
                            break;
                    }
                }
                if (!AuditOk) { err = "存档收支不自洽（earned-spent≠bal），已拒绝载入"; return false; }
                return true;
            }
            catch (Exception e) { err = "读档异常：" + e.Message; return false; }
        }

        private void ParseLevels(string body)
        {
            _levels.Clear();
            foreach (var kv in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = kv.Split(':');
                if (p.Length != 2) continue;
                int lv = int.Parse(p[1], CultureInfo.InvariantCulture);
                if (lv <= 0 || _t.Find(p[0]) == null) continue;
                _levels[p[0]] = lv;
            }
        }
    }
}
