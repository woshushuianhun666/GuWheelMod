// 蛊界万象 · 天机系统 —— 对外唯一入口（纯 C#，反射友好）
// 为什么要有这一层：GuWanxiang 控制台是**另一支模组**，它只能看见 public static、
// 参数/返回都是 string/int/bool 的方法。所有跨模组调用一律走这里，别让控制台反射私货。
#nullable enable
using System;
using System.Text;

namespace GuWheelMod.GuSystem
{
    public static class GuSystemApi
    {
        public static GuSystemTable? Table { get; private set; }
        public static GuSystemState? State { get; private set; }

        /// <summary>主树把 GD.Print 挂进来；探针里挂 Console.WriteLine。</summary>
        public static Action<string>? Log;

        public static bool Ready => State != null;

        /// <summary>用节点表 JSON 初始化。可重复调用（重复初始化会重建状态，先导出再导回即可保档）。</summary>
        public static bool Init(string json, out string err)
        {
            err = "";
            try
            {
                string keep = State != null ? State.Export() : "";
                Table = GuSystemTable.Parse(json);
                State = new GuSystemState(Table, msg => Log?.Invoke(msg));
                if (keep.Length > 0 && !State.Import(keep, out string why))
                    Log?.Invoke("[GuSys] 保档失败（按新档继续）：" + why);
                Log?.Invoke("[GuSys] init nodes=" + Table.NodeCount + " tasks=" + Table.TaskCount
                            + " totalCost=" + Table.TotalCostAll() + " currency=" + Table.CurrencyZh);
                return true;
            }
            catch (Exception e)
            {
                err = e.Message;
                State = null;
                Log?.Invoke("[GuSys] init 失败：" + e.Message);
                return false;
            }
        }

        // ── 账本 ──
        public static int Balance => State?.Balance ?? 0;
        public static int Earned => State?.Earned ?? 0;
        public static int Spent => State?.Spent ?? 0;
        public static string CurrencyName => Table?.CurrencyZh ?? "道痕";

        public static bool TryGain(int amount, string reason, out string msg)
        {
            msg = "";
            if (State == null) { msg = "面板未初始化"; return false; }
            State.Gain(amount, reason ?? "api");
            msg = "获得" + CurrencyName + " " + amount + "，现有 " + State.Balance;
            return true;
        }

        /// <summary>战斗结算入口：房型传 normal/elite/boss。</summary>
        public static int GainForRoom(string roomKind)
            => State?.GainForRoom(roomKind) ?? 0;

        // ── 节点 ──
        public static int LevelOf(string id) => State?.LevelOf(id) ?? 0;
        public static bool IsActive(string id) => State?.IsActive(id) ?? false;
        public static int LitCount => State?.LitCount ?? 0;
        public static int VolumeUnlocked => State?.VolumeUnlocked ?? 1;

        public static bool CanBuy(string id, out string reason)
        {
            if (State == null) { reason = "面板未初始化"; return false; }
            return State.CanBuy(id, out reason);
        }

        public static bool Buy(string id, out string msg)
        {
            if (State == null) { msg = "面板未初始化"; return false; }
            return State.Buy(id, out msg);
        }

        // ── 免道痕加点（本心岔：每场一次） ──
        public static bool BuyFree(string id, out string msg)
        {
            if (State == null) { msg = "面板未初始化"; return false; }
            return State.BuyFree(id, out msg);
        }

        public static void ResetCombatFree() => State?.ResetCombatFree();
        public static bool FreeUsedThisCombat => State?.FreeUsedThisCombat ?? false;
        public static int HpPaid => State?.HpPaid ?? 0;

        // ── 任务 ──
        public static bool ProgressTask(string taskId, int delta, out string msg)
        {
            if (State == null) { msg = "面板未初始化"; return false; }
            return State.ProgressTask(taskId, delta, out msg);
        }

        // ── 封印 ──
        public static void Seal(string id) => State?.Seal(id);
        public static void Unseal(string id) => State?.Unseal(id);
        public static void ClearSeals() => State?.ClearSeals();
        public static int SealedCount => State?.SealedCount ?? 0;

        // ── 效果 ──
        public static double Effect(string kind) => State?.Effect(kind) ?? 0d;
        public static bool Has(string kind) => State?.Has(kind) ?? false;

        // ── 显示 ──
        public static string Snapshot() => State?.Snapshot() ?? "(天机未开)";
        public static string TaskLines() => State?.TaskLines() ?? "(天机未开)";

        /// <summary>给控制台逐行打印节点用：id \t 名称 \t 等级 \t 单价 \t 是否生效。</summary>
        public static string NodeLines()
        {
            if (State == null || Table == null) return "(天机未开)";
            var sb = new StringBuilder();
            foreach (var n in Table.Nodes)
            {
                int lv = State.LevelOf(n.Id);
                sb.AppendLine(n.Id + "\t" + n.NameZh + "\t" + lv + "/" + n.MaxLevel
                              + "\t" + (lv >= n.MaxLevel ? "-" : State.NextCostOf(n.Id).ToString())
                              + "\t" + (State.IsActive(n.Id) ? "生效" : (lv > 0 ? "封印" : "未点亮")));
            }
            return sb.ToString();
        }

        // ── 存档 ──
        public static string Export() => State?.Export() ?? "";
        public static bool Import(string blob, out string err)
        {
            if (State == null) { err = "面板未初始化"; return false; }
            return State.Import(blob, out err);
        }
        public static bool AuditOk => State?.AuditOk ?? true;
    }
}
