// 蛊界万象 · 天机系统 —— 节点表（纯 C#，不依赖 Godot / RitsuLib）
// 数据唯一来源：gu_system_nodes.json（主树与 GuWanxiang 控制台各自读同一份）
// 纪律：本文件不引用任何引擎类型，便于在 04_工具 的探针工程里独立编译与自测。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace GuWheelMod.GuSystem
{
    /// <summary>一条面板效果。Kind 是引擎侧接线用的钩子名，Value/Aux 是数值。</summary>
    public sealed class GuEffect
    {
        public string Kind = "";
        public double Value;
        public double Aux;
        public string TextZh = "";
        public string TextEn = "";
    }

    /// <summary>一个面板节点（道纹）。Costs 长度必须等于 MaxLevel。</summary>
    public sealed class GuSystemNode
    {
        public string Id = "";
        public string Chain = "root";           // root / li / yu / yun / minor
        public int Volume = 1;
        public int MaxLevel = 1;
        /// <summary>生命上限代价：卷三节点必带（蛊纹刻在身上），不退。</summary>
        public int HpCost;
        public int[] Costs = Array.Empty<int>();
        public string[] Prereqs = Array.Empty<string>();
        public string NameZh = "";
        public string NameEn = "";
        public string[] DescZh = Array.Empty<string>();
        public string[] DescEn = Array.Empty<string>();
        public List<GuEffect> Effects = new List<GuEffect>();

        public int TotalCost
        {
            get
            {
                int s = 0;
                for (int i = 0; i < Costs.Length; i++) s += Costs[i];
                return s;
            }
        }

        /// <summary>第 level 级（0 基，指“升到第 level+1 级”）要花多少。</summary>
        public int CostAt(int level)
            => level < 0 || level >= Costs.Length ? 0 : Costs[level];

        public string DescAt(int level, bool zh)
        {
            var arr = zh ? DescZh : DescEn;
            if (arr.Length == 0) return "";
            int i = level < 0 ? 0 : (level >= arr.Length ? arr.Length - 1 : level);
            return arr[i];
        }

        public GuEffect? EffectAt(int level)
        {
            if (level < 0 || level >= Effects.Count) return null;
            return Effects[level];
        }
    }

    /// <summary>一条“系统任务”。type: main / daily / triggered / hidden / reverse。</summary>
    public sealed class GuSystemTask
    {
        public string Id = "";
        public int Volume = 1;
        public string Type = "main";
        public string TitleZh = "";
        public string TitleEn = "";
        public string DescZh = "";
        public string DescEn = "";
        public string Trigger = "";
        public int Goal = 1;
        public int Reward = 1;
        public bool Once = true;
        public string PenaltyZh = "";
        public string PenaltyEn = "";
    }

    public sealed class GuSystemVolume
    {
        public int Id;
        public string Zh = "";
        public string En = "";
        public int UnlockAfterLitNodes;
    }

    public sealed class GuEconomy
    {
        public int Starting;
        public int Normal = 1;
        public int Elite = 2;
        public int Boss = 3;
        public int Cap = 999;

        /// <summary>房型 → 道痕。跟妮可莉特那套 (roomType-1) switch 同口径。</summary>
        public int GainFor(string roomKind)
        {
            switch ((roomKind ?? "").Trim().ToLowerInvariant())
            {
                case "normal":
                case "monster": return Normal;
                case "elite": return Elite;
                case "boss": return Boss;
                default: return 0;
            }
        }
    }

    /// <summary>整张表。Parse 里做结构校验，错就抛，绝不带病运行。</summary>
    public sealed class GuSystemTable
    {
        public string Schema = "";
        public int SchemaVersion;
        public string ModId = "";
        public string CurrencyId = "daohen";
        public string CurrencyZh = "道痕";
        public string CurrencyEn = "Dao Scar";
        public GuEconomy Economy = new GuEconomy();
        public Dictionary<int, GuSystemVolume> Volumes = new Dictionary<int, GuSystemVolume>();
        public List<GuSystemNode> Nodes = new List<GuSystemNode>();
        public List<GuSystemTask> Tasks = new List<GuSystemTask>();

        private readonly Dictionary<string, GuSystemNode> _byId =
            new Dictionary<string, GuSystemNode>(StringComparer.Ordinal);

        public GuSystemNode? Find(string id)
            => id != null && _byId.TryGetValue(id, out var n) ? n : null;

        public IReadOnlyDictionary<string, GuSystemNode> ById => _byId;

        public int NodeCount => Nodes.Count;

        public int TotalCostAll()
        {
            int s = 0;
            for (int i = 0; i < Nodes.Count; i++) s += Nodes[i].TotalCost;
            return s;
        }

        public int TaskCount => Tasks.Count;

        // ─────────────────────────── 解析 + 校验 ───────────────────────────

        public static GuSystemTable Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new FormatException("节点表为空");

            var t = new GuSystemTable();
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                t.Schema = Str(root, "schema");
                t.SchemaVersion = Int(root, "schemaVersion");
                t.ModId = Str(root, "modId");

                if (root.TryGetProperty("currency", out var cur))
                {
                    t.CurrencyId = Str(cur, "id");
                    t.CurrencyZh = Str(cur, "zh");
                    t.CurrencyEn = Str(cur, "en");
                }

                if (root.TryGetProperty("economy", out var eco))
                {
                    t.Economy.Starting = Int(eco, "starting");
                    t.Economy.Cap = eco.TryGetProperty("cap", out _) ? Int(eco, "cap") : 999;
                    if (eco.TryGetProperty("gain", out var gain))
                    {
                        t.Economy.Normal = Int(gain, "normal");
                        t.Economy.Elite = Int(gain, "elite");
                        t.Economy.Boss = Int(gain, "boss");
                    }
                }

                if (root.TryGetProperty("volumes", out var vols))
                {
                    foreach (var v in vols.EnumerateArray())
                    {
                        var vol = new GuSystemVolume
                        {
                            Id = Int(v, "id"),
                            Zh = Str(v, "zh"),
                            En = Str(v, "en"),
                            UnlockAfterLitNodes = Int(v, "unlockAfterLitNodes")
                        };
                        t.Volumes[vol.Id] = vol;
                    }
                }

                if (root.TryGetProperty("nodes", out var nodes))
                {
                    foreach (var n in nodes.EnumerateArray())
                        t.Nodes.Add(ParseNode(n));
                }

                if (root.TryGetProperty("tasks", out var tasks))
                {
                    foreach (var k in tasks.EnumerateArray())
                    {
                        t.Tasks.Add(new GuSystemTask
                        {
                            Id = Str(k, "id"),
                            Volume = k.TryGetProperty("volume", out _) ? Int(k, "volume") : 1,
                            Type = Str(k, "type"),
                            TitleZh = Str(k, "titleZh"),
                            TitleEn = Str(k, "titleEn"),
                            DescZh = Str(k, "descZh"),
                            DescEn = Str(k, "descEn"),
                            Trigger = Str(k, "trigger"),
                            Goal = k.TryGetProperty("goal", out _) ? Int(k, "goal") : 1,
                            Reward = k.TryGetProperty("reward", out _) ? Int(k, "reward") : 1,
                            Once = !k.TryGetProperty("once", out var onceEl) || onceEl.GetBoolean(),
                            PenaltyZh = Str(k, "penaltyZh"),
                            PenaltyEn = Str(k, "penaltyEn")
                        });
                    }
                }
            }

            t.Validate();
            return t;
        }

        private static GuSystemNode ParseNode(JsonElement n)
        {
            var node = new GuSystemNode
            {
                Id = Str(n, "id"),
                Chain = n.TryGetProperty("chain", out _) ? Str(n, "chain") : "minor",
                Volume = Int(n, "volume"),
                MaxLevel = Int(n, "maxLevel"),
                NameZh = Str(n, "nameZh"),
                NameEn = Str(n, "nameEn"),
                HpCost = n.TryGetProperty("hpCost", out _) ? Int(n, "hpCost") : 0
            };

            node.Costs = IntArray(n, "costs");
            node.Prereqs = StrArray(n, "prereqs");
            node.DescZh = StrArray(n, "descZh");
            node.DescEn = StrArray(n, "descEn");

            if (n.TryGetProperty("effects", out var effs))
            {
                foreach (var e in effs.EnumerateArray())
                {
                    node.Effects.Add(new GuEffect
                    {
                        Kind = Str(e, "kind"),
                        Value = e.TryGetProperty("value", out var v) ? v.GetDouble() : 0d,
                        Aux = e.TryGetProperty("aux", out var a) ? a.GetDouble() : 0d,
                        TextZh = Str(e, "textZh"),
                        TextEn = Str(e, "textEn")
                    });
                }
            }
            return node;
        }

        private void Validate()
        {
            if (Nodes.Count == 0) throw new FormatException("节点表里没有 nodes");
            if (Volumes.Count == 0) throw new FormatException("节点表里没有 volumes");

            foreach (var n in Nodes)
            {
                if (string.IsNullOrEmpty(n.Id)) throw new FormatException("有节点缺 id");
                if (_byId.ContainsKey(n.Id)) throw new FormatException("节点 id 重复：" + n.Id);
                _byId[n.Id] = n;
            }

            int litForVol2 = Volumes.ContainsKey(2) ? Volumes[2].UnlockAfterLitNodes : int.MaxValue;
            int litForVol3 = Volumes.ContainsKey(3) ? Volumes[3].UnlockAfterLitNodes : int.MaxValue;
            if (litForVol3 <= litForVol2)
                throw new FormatException("卷三门槛必须高于卷二门槛");

            int litByVol1Plus2 = 0;
            foreach (var n in Nodes)
            {
                if (n.MaxLevel < 1) throw new FormatException(n.Id + ": maxLevel < 1");
                if (n.Costs.Length != n.MaxLevel)
                    throw new FormatException(n.Id + ": costs 长度 " + n.Costs.Length + " ≠ maxLevel " + n.MaxLevel);
                if (n.Effects.Count != n.MaxLevel)
                    throw new FormatException(n.Id + ": effects 条数 " + n.Effects.Count + " ≠ maxLevel " + n.MaxLevel);
                if (n.DescZh.Length != n.MaxLevel || n.DescEn.Length != n.MaxLevel)
                    throw new FormatException(n.Id + ": descZh/descEn 条数必须等于 maxLevel");
                if (!Volumes.ContainsKey(n.Volume))
                    throw new FormatException(n.Id + ": volume " + n.Volume + " 未定义");
                foreach (var c in n.Costs)
                    if (c <= 0) throw new FormatException(n.Id + ": 成本必须为正");
                foreach (var p in n.Prereqs)
                    if (!_byId.ContainsKey(p)) throw new FormatException(n.Id + ": 前置 " + p + " 不存在");
                if (string.IsNullOrEmpty(n.NameZh) || string.IsNullOrEmpty(n.NameEn))
                    throw new FormatException(n.Id + ": 中英名必填");
                // 卷三 = 刻在身上的蛊纹，必须带生命上限代价；卷一二不许带（避免数值随处漂）
                if (n.Volume >= 3 && n.HpCost <= 0)
                    throw new FormatException(n.Id + ": 卷三节点必须带 hpCost（生命上限代价）");
                if (n.Volume < 3 && n.HpCost != 0)
                    throw new FormatException(n.Id + ": 卷一二节点不许带 hpCost");
                if (HasCjk(n.NameEn))
                    throw new FormatException(n.Id + ": 英文名里混了中文：" + n.NameEn);
                foreach (var e in n.Effects)
                {
                    if (string.IsNullOrEmpty(e.Kind)) throw new FormatException(n.Id + ": effect 缺 kind");
                    if (string.IsNullOrEmpty(e.TextZh) || string.IsNullOrEmpty(e.TextEn))
                        throw new FormatException(n.Id + ": effect 中英文本必填");
                    if (HasCjk(e.TextEn)) throw new FormatException(n.Id + ": effect 英文文本里混了中文");
                }
                // 链内必须严格串成一条：第 k 个链节点的前置必须包含同链的第 k-1 个
                if (n.Chain == "li" || n.Chain == "yu" || n.Chain == "yun")
                {
                    if (!n.Id.StartsWith(n.Chain + "_", StringComparison.Ordinal))
                        throw new FormatException(n.Id + ": 链 " + n.Chain + " 的 id 前缀不符");
                }
                if (n.Volume <= 2) litByVol1Plus2++;
            }

            // 每条三阶链必须末阶在卷三、中间阶在卷二
            var chains = new[] { "li", "yu", "yun" };
            foreach (var ch in chains)
            {
                var seq = new List<GuSystemNode>();
                for (int k = 1; k <= 9; k++) { var f = Find(ch + "_" + k); if (f != null) seq.Add(f); }
                if (seq.Count != 4) throw new FormatException("链 " + ch + " 应为 4 阶，实际 " + seq.Count);
                for (int i = 1; i < seq.Count; i++)
                    if (Array.IndexOf(seq[i].Prereqs, seq[i - 1].Id) < 0)
                        throw new FormatException(seq[i].Id + ": 必须前置 " + seq[i - 1].Id);
                if (seq[0].Volume != 1 || seq[1].Volume != 1 || seq[2].Volume != 2 || seq[3].Volume != 3)
                    throw new FormatException("链 " + ch + " 的卷归属应为 1/1/2/3");
                if (seq[2].Costs[0] >= seq[3].Costs[0])
                    throw new FormatException("链 " + ch + " 成本未递增");
            }

            if (litByVol1Plus2 < (Volumes.ContainsKey(3) ? Volumes[3].UnlockAfterLitNodes : 0))
                throw new FormatException("卷三门槛 " + Volumes[3].UnlockAfterLitNodes
                    + " 高于卷一+卷二可点亮节点总数 " + litByVol1Plus2 + "，永远解锁不了");

            var taskIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var k in Tasks)
            {
                if (string.IsNullOrEmpty(k.Id)) throw new FormatException("有任务缺 id");
                if (!taskIds.Add(k.Id)) throw new FormatException("任务 id 重复：" + k.Id);
                if (k.Reward <= 0) throw new FormatException(k.Id + ": reward 必须为正");
                if (k.Goal <= 0) throw new FormatException(k.Id + ": goal 必须为正");
                if (!Volumes.ContainsKey(k.Volume)) throw new FormatException(k.Id + ": volume 未定义");
                if (HasCjk(k.TitleEn) || HasCjk(k.DescEn))
                    throw new FormatException(k.Id + ": 英文任务文本里混了中文");
            }
        }

        public static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= 0x4E00 && c <= 0x9FFF) return true;
                if (c >= 0x3000 && c <= 0x303F) return true;
                if (c >= 0xFF00 && c <= 0xFFEF) return true;
            }
            return false;
        }

        // ─────────────────────────── JSON 取值小工具 ───────────────────────────

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static int Int(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

        private static int[] IntArray(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return Array.Empty<int>();
            var list = new List<int>();
            foreach (var x in v.EnumerateArray()) list.Add(x.GetInt32());
            return list.ToArray();
        }

        private static string[] StrArray(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var list = new List<string>();
            foreach (var x in v.EnumerateArray()) list.Add(x.GetString() ?? "");
            return list.ToArray();
        }
    }
}
