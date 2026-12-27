// 蛊界经济·数据层：真元 / 元石 / 修为 的规则与持久化。
// 规则（用户 2026-11-25 口述）：
//   · 每回合开始 +1 真元；每打出 6 张牌 +1 元石；
//   · 3 真元自动转 1 能量（获得真元时即时转化）；
//   · 右键元石计数器：消耗 1 元石 → +10 真元（再走自动转能量）；
//   · 战斗结束：剩余真元按 10:1 折成元石；获得多少金币额外获得多少元石；
//   · 100 元石 = 1 修为（左键元石计数器兑换）；
//   · X 转修为：卡名转数 < X 的牌伤害 ×X；
//   · 元石 / 修为跨战斗保留（user:// JSON，按局种子回读）。
// 真元本体走「额外资源量（Stars）」通道，战斗内不跨场；元石/修为是模组自有跨场账本。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;

namespace GuZhenRenWujiGuzhenrenChar;

public static class GuEconomy
{
    // ---- 跨战斗账本 ----
    public static int YuanShi;                 // 元石
    public static long XianYuanShi;            // 仙元石（1 仙元石 = 1 亿元石）
    /// <summary>1 仙元石 = 1 亿元石（用户 2026-11-25 设定）。</summary>
    public const int YuanShiPerXian = 100_000_000;
    public static int XiuWei;                  // 修为（累计获得点数）
    public static int Rank = 1;                // 当前转数（空窍晋升结果，伤害倍率用它）
    public static int ShouYuan = 100;          // 寿元（年）：每前进一层 -1
    public static int ShouYuanCap = 100;       // 寿元上限（获得十绝体时永久 -33%）
    /// <summary>已结算「获得代价」的十绝体类名（永久记录、随存档；读档不重复扣、不恢复）。</summary>
    public static HashSet<string> BodyPaid = new(StringComparer.Ordinal);
    public static int LastFloor = -1;          // 已结算过的楼层（去重，同层重复触发不重复扣）
    public static bool RevivePending;          // 本次战死已复活，待战后自动推进下一层
    public static bool AutoAdvancePending;     // 复活完成，战斗结束后自动打开下一层地图
    public static string Seed = "";
    public static int PlayCounter;             // 出牌计数（每 6 张 +1 元石）

    /// <summary>账本变动事件（UI 刷新用）。</summary>
    public static event Action? Changed;
    internal static void Notify()
    {
        Changed?.Invoke();
        GuCurrencyRelics.RefreshAll();   // 2026-11-27：元石/仙元石遗物计数器随账本刷新
    }

    private const string Path = "user://gu_economy.json";

    public static void AddYuanShi(int n)
    {
        if (n <= 0) return;
        // 万金妙华体：获取元石 50% 概率翻倍（设计文档三）
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (GuBody.DoubleYuanShi(p))
            {
                n *= 2;
                GD.Print("[十绝体] 万金妙华体：元石翻倍 → +" + n);
            }
        }
        catch { }
        YuanShi += n;
        Save(); Notify();
    }

    /// <summary>左键兑换：100 元石 → 1 修为。不够返回 false。</summary>
    public static bool TryBuyXiuWei()
    {
        if (YuanShi < 100) return false;
        YuanShi -= 100; XiuWei += 1;
        Save(); Notify();
        return true;
    }

    /// <summary>
    /// 右键元石：消耗 **3 元石 → 1 能量**（用户 2026-11-26 改；原为 1元石→10真元）。
    /// 直加能量、不走 GainStars，避免触发「满3真元自动转能量」造成循环。
    /// </summary>
    public static bool TrySpendYuanShi(Player? p)
    {
        if (YuanShi < 3 || p?.PlayerCombatState is null) return false;
        try
        {
            YuanShi -= 3;
            Save(); Notify();
            p.PlayerCombatState.GainEnergy(1m);
            return true;
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 元石换能量失败: " + e.Message); return false; }
    }

    /// <summary>元石 → 仙元石：每 1 亿元石凝 1 仙元石。不够返回 false。</summary>
    public static bool TryCondenseXian()
    {
        if (YuanShi < YuanShiPerXian) return false;
        YuanShi -= YuanShiPerXian; XianYuanShi += 1;
        Save(); Notify();
        return true;
    }

    /// <summary>
    /// 直接发放仙元石（用户 2026-11-27）：
    ///   ① 福地每“月”产出多少颗仙元 → 就给多少枚仙元石
    ///   ② 战斗结束获得多少金币 → 就给多少枚仙元石
    /// </summary>
    internal static void AddXianYuanShi(long n, string reason)
    {
        if (n <= 0) return;
        XianYuanShi += n;
        GuCurrencyRelics.RefreshAll();
        Save(); Notify();
        GD.Print("[蛊界经济] " + reason + " → 仙元石 +" + n + "（现有 " + XianYuanShi + "）");
    }

    /// <summary>仙元石 → 元石：1 仙元石散作 1 亿元石。没有返回 false。</summary>
    public static bool TryBreakXian()
    {
        if (XianYuanShi < 1) return false;
        // 防溢出：元石是 int，散开后不能超过 int 上限
        if ((long)YuanShi + YuanShiPerXian > int.MaxValue) return false;
        XianYuanShi -= 1; YuanShi += YuanShiPerXian;
        Save(); Notify();
        return true;
    }

    /// <summary>右键真元遗物：消耗 3 真元 → +1 能量。真元不足返回 false。</summary>
    public static bool TrySpendZhenYuanForEnergy(Player? p)
    {
        if (p?.PlayerCombatState is null || p.PlayerCombatState.Stars < 3) return false;
        try
        {
            _ = PlayerCmd.LoseStars(3m, p);
            p.PlayerCombatState.GainEnergy(1m);   // 直加能量，不走 GainStars→自动转化，避免循环
            return true;
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 真元换能量失败: " + e.Message); return false; }
    }

    // ---- 持久化（按局种子；种子空=主菜单阶段，只存内存）----
    public static void Save()
    {
        if (Seed.Length == 0) return;
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["seed"] = Seed, ["yuanShi"] = YuanShi, ["xiuWei"] = XiuWei,
                ["shouYuan"] = ShouYuan, ["lastFloor"] = LastFloor,
                ["xianYuanShi"] = XianYuanShi, ["rank"] = Rank,
                ["shouYuanCap"] = ShouYuanCap,
                ["bodyPaid"] = string.Join(",", BodyPaid),
                ["daoHen"] = GuDaoHen.Total, ["fuDiCharges"] = GuFuDi.Charges,
                ["daAiTier"] = GuDaAi.Tier,
                // R192：升仙标志必须随账本存。它是内存标记，读档后原本恒 false，
                // 而链的 GuKongQiao5 外部门正是判这个标志才肯晋升 ⇒ 读一次档就又被锁回 5 转。
                ["ascended"] = GuAscension.Ascended,
                ["daoHenBook"] = GuDaoHen.Serialize()
            };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 账本保存失败: " + e.Message); }
    }

    public static void Load(string seed)
    {
        Seed = seed ?? "";
        if (Seed.Length == 0) return;
        try
        {
            if (!FileAccess.FileExists(Path)) return;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            if (((string?)d["seed"]) != Seed) return;
            YuanShi = (int)d["yuanShi"];
            XiuWei = (int)d["xiuWei"];
            // 旧存档没有这两个字段：给默认值，不让读档失败
            ShouYuan = d.ContainsKey("shouYuan") ? (int)d["shouYuan"] : 100;
            LastFloor = d.ContainsKey("lastFloor") ? (int)d["lastFloor"] : -1;
            XianYuanShi = d.ContainsKey("xianYuanShi") ? (long)d["xianYuanShi"] : 0L;
            Rank = d.ContainsKey("rank") ? (int)d["rank"] : 1;
            ShouYuanCap = d.ContainsKey("shouYuanCap") ? (int)d["shouYuanCap"] : 100;
            BodyPaid = new HashSet<string>(StringComparer.Ordinal);
            if (d.ContainsKey("bodyPaid"))
                foreach (var s in ((string?)d["bodyPaid"] ?? "").Split(','))
                    if (s.Length > 0) BodyPaid.Add(s);
            GuDaoHen.Deserialize(d.ContainsKey("daoHenBook") ? (string?)d["daoHenBook"] : null);
            GuFuDi.Charges = d.ContainsKey("fuDiCharges") ? (int)d["fuDiCharges"] : 0;
            // 大爱难度（2026-11-29 第44轮）：旧存档没有此字段 → 按 0 处理
            GuDaAi.LoadFrom(d.ContainsKey("daAiTier") ? (int)d["daAiTier"] : 0);
            // R192：读回升仙标志。旧账本没这个字段时按「六转必然经过升仙」推定
            // （同一等价口径已用于 GuEconomyPatch.cs:174、GuChengZunTribulation.cs:69 的注释）。
            GuAscension.Ascended = d.ContainsKey("ascended")
                ? (bool)d["ascended"]
                : Rank >= 6;
            Notify();
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 账本读档失败: " + e.Message); }
    }

    /// <summary>新局清账（元石/修为不跨局）。</summary>
    public static void ResetForNewRun(string seed)
    {
        YuanShi = 0; XiuWei = 0; PlayCounter = 0;
        ShouYuan = 100; LastFloor = -1; RevivePending = false;
        ShouYuanCap = 100; BodyPaid = new HashSet<string>(StringComparer.Ordinal);
        GuDaoHenBook.Reset(); GuFuDi.Reset(); GuDaAi.Reset();
        XianYuanShi = 0; Rank = 1; AutoAdvancePending = false;
        Seed = seed ?? "";
        Save(); Notify();
    }

    // ---- 卡名转数解析：「一转律道伤蛊」→1；无转数前缀→0 ----
    private static readonly Regex TurnRe = new("^([一二三四五六七八九十]+)转", RegexOptions.Compiled);
    private static readonly Dictionary<string, int> Cache = new();

    public static int CardTurn(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card is null) return 0;
        // ★R197c：升炼改的是「这张实例」的转数（不换卡），覆盖值优先于卡名解析。
        //   放在缓存之前，否则同名卡会互相串味（缓存按 Id.Entry 存，实例级数据不能进那张表）。
        int over = GuCardTurn.Get(card);
        if (over > 0) return over;
        string key = card.Id.Entry;
        if (Cache.TryGetValue(key, out int v)) return v;
        v = 0;
        try
        {
            string title = card.Title ?? "";
            var m = TurnRe.Match(title);
            if (m.Success) v = CnNum(m.Groups[1].Value);
        }
        catch { }
        Cache[key] = v;
        return v;
    }

    private static int CnNum(string s) => s switch
    {
        "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5,
        "六" => 6, "七" => 7, "八" => 8, "九" => 9, "十" => 10,
        _ => 0
    };
}
