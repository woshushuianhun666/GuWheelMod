#nullable disable
// 阵评「算核」——网页 evaluate() 的纯 C# 移植（2026-12-22）。
// 为什么单独一个文件：面板要画、测试要跑。这里不引用任何 Godot 类型，
// 因此可以脱离引擎，在 D:\DoubaoMod\_tmp_array\evaltest 里与网页原函数逐例对表（见该目录 Program.cs）。
// 逐项对应网页（源：main.js → function evaluate）：
//   raw   = Σ L.pow * 0.84^i                 （外层受供给限制，收益递减）
//   syn   = SYNERGY 里成对命中的流派组合      conf = CONFLICT 同
//   nodes = Σ (1 + subs + glyphs)            （每轨 1 点 + 子轨 + 珠）
//   guPow/guSuc/guCap 来自 GU 表（阵心蛊等寄生工具蛊）
//   qPow/qSuc/qNodes 来自四元（阵基/阵眼/阵膜/遥感 各 0..3）
//   qmPow/godSuc 来自奇门八门八神（八门吉凶 ±、八神 suc/pow、风后 ×1.15 且 −8 成功率）
//   nodeFactor = 1 + min(0.32, log10(max(1,nodes)) * 0.12)
//   power = raw*(1+0.11*syn-0.10*conf)*nodeFactor*qPow*(1+guPow)*qmPow
//   success = 94 - 6*(n-1) - 9*confPen + 5*syn - max(0,nodes-(80+guCap))*0.18
//             - Σ(diff>=5?2:diff>=4?1:0) + qSuc + guSuc + godSuc + (2*good-2*bad) - (风后?8:0)
//   品阶：>=320 禁忌 / >=250 绝品 / >=170 上品 / >=90 中品 / 否则下品
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

public sealed class EvalLayerIn
{
    public string Name = "";
    public string[] Tags = Array.Empty<string>();
    public int Pow = 50, Diff = 3;
    public List<string> Gu = new();
}

public sealed class EvalIn
{
    public List<EvalLayerIn> Layers = new();
    public int Nodes;
    public int Ji, Yan, Mo, Yao;
    public bool QmOn;
    public string QmMode = "wuhou";
    public List<string> Doors = new();
    public List<string> Gods = new();
}

public sealed class EvalHint
{
    public string Kind = "";     // ok / warn / danger / ""（普通）
    public string Text = "";
    public EvalHint(string kind, string text) { Kind = kind; Text = text; }
}

public sealed class EvalOut
{
    public int N;
    public float Power;
    public int Success;
    public string Role = "尚未成阵";
    public string Tier = "—";
    public int Nodes, QNodes, GuSuc, GuCap;
    public readonly List<(string A, string B)> Syn = new();
    public readonly List<(string A, string B)> Conf = new();
    public readonly List<EvalHint> Hints = new();
}

public static class WorkshopEval
{
    private static int RoundHalfUp(double v) => (int)Math.Floor(v + 0.5);

    private static bool PairHit(string[][] table, string a, string b)
    {
        foreach (var p in table)
            if ((p[0] == a && p[1] == b) || (p[0] == b && p[1] == a)) return true;
        return false;
    }

    public static EvalOut Run(EvalIn i)
    {
        var r = new EvalOut { N = i.Layers.Count };
        if (i.Layers.Count == 0)
        {
            r.Hints.Add(new EvalHint("", "从「经典模板」勾选一座阵，或点「＋空阵层 / ＋核心层」起手"));
            return r;
        }

        var tagCount = new Dictionary<string, int>();
        double raw = 0;
        for (int k = 0; k < i.Layers.Count; k++)
        {
            var L = i.Layers[k];
            raw += L.Pow * Math.Pow(0.84, k);
            foreach (var t in L.Tags)
            {
                if (t == "未定" || t == "导入" || t == "自定") continue;
                tagCount[t] = tagCount.TryGetValue(t, out int c) ? c + 1 : 1;
            }
        }

        var tags = new List<string>(tagCount.Keys);
        for (int a = 0; a < tags.Count; a++)
            for (int b = a + 1; b < tags.Count; b++)
            {
                if (PairHit(WorkshopData.Synergy, tags[a], tags[b])) r.Syn.Add((tags[a], tags[b]));
                if (PairHit(WorkshopData.Conflict, tags[a], tags[b])) r.Conf.Add((tags[a], tags[b]));
            }

        r.Nodes = i.Nodes;

        var guList = new List<string>();
        foreach (var L in i.Layers) guList.AddRange(L.Gu);
        double guPow = 0; int guSuc = 0, guCap = 0;
        foreach (var g in guList)
            if (WorkshopData.Gu.TryGetValue(g, out var gg)) { guPow += gg.Pow; guSuc += gg.Suc; guCap += gg.Cap; }
        r.GuSuc = Math.Min(8, guSuc);
        r.GuCap = guCap;

        double qPow = 1 + 0.05 * i.Mo + 0.03 * i.Ji + 0.02 * i.Yao;
        int qSuc = 2 * i.Ji + 2 * i.Yan + i.Yao;
        int qNodes = 60 + 26 * i.Mo + 24 * i.Yao;
        r.QNodes = qNodes;

        int qmGood = 0, qmBad = 0, godSuc = 0;
        double godPow = 0;
        var godNames = new List<string>();
        if (i.QmOn)
        {
            foreach (var dn in i.Doors)
            {
                var d = WorkshopData.Doors.Find(x => x.Name == dn);
                if (d is null) continue;
                if (d.Good) qmGood++; else qmBad++;
            }
            foreach (var gn in i.Gods)
            {
                var g = WorkshopData.Gods.Find(x => x.Name == gn);
                if (g is null) continue;
                godNames.Add(g.Name);
                godPow += g.Pow;
                godSuc += g.Suc;
            }
        }
        bool fh = i.QmOn && i.QmMode == "fenghou";
        double qmPow = i.QmOn ? (1 + 0.02 * qmBad) * (1 + godPow) * (fh ? 1.15 : 1) : 1;

        double nodeFactor = 1 + Math.Min(0.32, Math.Log10(Math.Max(1, i.Nodes)) * 0.12);
        double power = raw * (1 + 0.11 * r.Syn.Count - 0.10 * r.Conf.Count) * nodeFactor * qPow * (1 + guPow) * qmPow;
        r.Power = RoundHalfUp(Math.Max(0, power));

        int confPen = Math.Max(0, r.Conf.Count - ((i.Yan >= 2 || guList.Contains("阵眼蛊")) ? 1 : 0));
        double success = 94 - 6 * (r.N - 1) - 9 * confPen + 5 * r.Syn.Count;
        success -= Math.Max(0, i.Nodes - (80 + guCap)) * 0.18;
        foreach (var L in i.Layers) success -= L.Diff >= 5 ? 2 : (L.Diff >= 4 ? 1 : 0);
        success += qSuc + r.GuSuc + godSuc + (i.QmOn ? (2 * qmGood - 2 * qmBad) : 0) - (fh ? 8 : 0);
        r.Success = Math.Max(4, Math.Min(99, RoundHalfUp(success)));

        var sorted = new List<string>(tagCount.Keys);
        sorted.Sort((a, b) => tagCount[b].CompareTo(tagCount[a]));
        string role = sorted.Count > 0 ? sorted[0] + "为主" : "未定";
        if (sorted.Count > 1) role += "，" + sorted[1] + "为辅";
        if (r.N >= 3) role = "层层复合：" + role;
        r.Role = role;

        r.Tier = r.Power >= 320 ? "禁忌" : r.Power >= 250 ? "绝品" : r.Power >= 170 ? "上品" : r.Power >= 90 ? "中品" : "下品";

        var h = r.Hints;
        if (r.N >= 2) h.Add(new EvalHint("", "已叠 " + r.N + " 层：内层锁敌、外层主杀，层层相扣"));
        if (r.N >= 4) h.Add(new EvalHint("", "四层以上调度繁重，每多一层成功率下滑"));
        for (int k = 0; k < Math.Min(2, r.Syn.Count); k++)
            h.Add(new EvalHint("ok", "协同：" + r.Syn[k].A + " 与 " + r.Syn[k].B + " 互补，威力提升"));
        foreach (var p in r.Conf) h.Add(new EvalHint("danger", "法则冲突：" + p.A + " 与 " + p.B + " 互斥，抽离真元"));
        if (i.Nodes > qNodes) h.Add(new EvalHint("warn", "节点 " + i.Nodes + " 个，超出四元承载（" + qNodes + "），需阵旗或阵灵辅助"));
        if (r.Power >= 250) h.Add(new EvalHint("warn", "威力已入尊者级，须仙元持续供给，凡阵撑不住"));
        if (r.Success < 45 && !guList.Contains("阵膜蛊")) h.Add(new EvalHint("danger", "成功率仅 " + r.Success + "%：阵基不稳，一旦被窥破必遭反噬"));
        if (guList.Count > 0) h.Add(new EvalHint("ok", "寄生阵蛊：" + string.Join("、", guList) + "（成功率 +" + r.GuSuc + "）"));
        if (i.QmOn && (qmGood > 0 || qmBad > 0))
            h.Add(new EvalHint("ok", "奇门局：吉门 " + qmGood + " · 凶门 " + qmBad + "，" + (qmBad >= 4 ? "凶门压宫，反噬难控" : "吉门护身，行炁顺畅")));
        if (godNames.Count > 0) h.Add(new EvalHint("ok", "八神加持：" + string.Join("、", godNames)));
        if (fh) h.Add(new EvalHint("warn", "风后拨盘：可破生克自由调门，但耗炁极重，中宫一散全盘皆溃"));
        int qSum = i.Ji + i.Yan + i.Mo + i.Yao;
        if (qSum >= 6)
        {
            var parts = new List<string>();
            parts.Add("阵基·" + WorkshopData.Quad[0].Lv[i.Ji]);
            parts.Add("阵眼·" + WorkshopData.Quad[1].Lv[i.Yan]);
            parts.Add("阵膜·" + WorkshopData.Quad[2].Lv[i.Mo]);
            parts.Add("遥感·" + WorkshopData.Quad[3].Lv[i.Yao]);
            h.Add(new EvalHint("ok", "四元已立：" + string.Join(" ", parts)));
        }
        else if (qSum == 0) h.Add(new EvalHint("", "四元未立，建议先补阵基与阵膜"));
        return r;
    }
}
