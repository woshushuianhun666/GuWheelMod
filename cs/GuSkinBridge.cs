// R648（2026-12-22）皮肤包桥：把 SkinSwitcher 的皮肤选择接进本模组设置页。
// R1116（2026-12-27）扩到「SkinSwitcher 面板全功能」：角色清单（本体 + 所有模组角色）、
//   逐皮肤启用、优先级顺序、身体/卡面分离、卡面包、实体贴图类别、预设、pck 挂载顺序、
//   逐帧微调（全局 + 按皮肤专属）、跨角色套用 —— 全部写它自己的 skin_choices.json。
//
// ── 为什么不引用 SkinSwitcher.dll ──
//   那是另一个模组（mods\SkinSwitcher\SkinSwitcher.dll），引用它就把两个模组的版本绑死，
//   它一改签名我们就编不过。所以这里走**文件级协同**：直接读它的皮肤目录、直接写它自己的
//   配置文件 skin_choices.json（裸键＝角色 target，_ 前缀＝元数据槽）。
//   它启动时 Load 这份文件，读到什么就用什么。
//
// ── 生效时机（诚实说明）──
//   写入立刻落盘，但 SkinSwitcher 只在启动期加载 → **改完要重启游戏**才换皮。
//
// ── 路径真值 ──
//   <游戏 exe 目录>/mods/SkinSwitcher/data/skins/<皮肤目录>/skin.json
//   <游戏 exe 目录>/mods/SkinSwitcher/data/SkinSwitcher/skin_choices.json
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一个皮肤包（读自 SkinSwitcher 的 skin.json）。</summary>
internal sealed class GuSkinInfo
{
    internal string Id = "";
    internal string Name = "";
    internal string Target = "";
    internal string Kind = "";
    internal string Category = "";
}

/// <summary>SkinSwitcher 皮肤目录 + skin_choices.json 的读写桥（全功能版）。</summary>
internal static class GuSkinBridge
{
    // ── 路径 ─────────────────────────────────────────────────
    internal static string DataDir
    {
        get
        {
            try
            {
                string exe = OS.GetExecutablePath();
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    string? dir = Path.GetDirectoryName(exe);
                    if (!string.IsNullOrWhiteSpace(dir))
                        return Path.Combine(dir!, "mods", "SkinSwitcher", "data");
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[皮肤桥] 取 exe 目录失败：" + e.Message);
            }
            return "";
        }
    }

    internal static string ChoicesPath
    {
        get
        {
            string d = DataDir;
            return d.Length == 0 ? "" : Path.Combine(d, "SkinSwitcher", "skin_choices.json");
        }
    }

    // ── 皮肤库扫描 ────────────────────────────────────────────
    private static Dictionary<string, List<GuSkinInfo>>? _byTarget;
    private static List<GuSkinInfo>? _all;

    /// <summary>全部皮肤包（不分 target）。</summary>
    internal static List<GuSkinInfo> AllSkins => _all ??= ByTarget.Values.SelectMany(v => v).ToList();

    /// <summary>target（角色键）→ 该角色的皮肤列表。首次访问扫盘，之后走缓存。</summary>
    internal static Dictionary<string, List<GuSkinInfo>> ByTarget => _byTarget ??= Scan();

    private static Dictionary<string, List<GuSkinInfo>> Scan()
    {
        var map = new Dictionary<string, List<GuSkinInfo>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string d = DataDir;
            if (d.Length == 0) return map;
            string root = Path.Combine(d, "skins");
            if (!Directory.Exists(root)) return map;

            foreach (string dir in Directory.GetDirectories(root))
            {
                string json = Path.Combine(dir, "skin.json");
                if (!File.Exists(json)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(json));
                    JsonElement r = doc.RootElement;
                    string target = Str(r, "target");
                    string id = Str(r, "id");
                    if (id.Length == 0) id = Path.GetFileName(dir);
                    string name = Str(r, "name");
                    if (name.Length == 0) name = id;
                    string kind = Str(r, "kind").ToLowerInvariant();
                    string cat = Str(r, "category").ToLowerInvariant();
                    if (kind.Length == 0) kind = "spine";
                    // 卡面包：kind=cards 或目录里有 cards.json
                    if (kind != "cards" && File.Exists(Path.Combine(dir, "cards.json"))) kind = "cards";
                    if (kind == "cards" && cat.Length == 0) cat = "cards";

                    if (target.Length == 0) target = "*";
                    if (!map.TryGetValue(target, out List<GuSkinInfo>? list))
                        map[target] = list = new List<GuSkinInfo>();
                    list.Add(new GuSkinInfo { Id = id, Name = name, Target = target, Kind = kind, Category = cat });
                }
                catch { /* 单个坏包跳过，不影响其它 */ }
            }

            foreach (List<GuSkinInfo> list in map.Values)
                list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

            GD.Print("[皮肤桥] 扫到 " + map.Count + " 个角色 / "
                     + map.Values.Sum(v => v.Count) + " 个皮肤：" + root);
        }
        catch (Exception e)
        {
            GD.PrintErr("[皮肤桥] 扫描皮肤目录失败：" + e.Message);
        }
        return map;
    }

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? "")
            : "";

    /// <summary>某角色的皮肤列表（没有则空表）。</summary>
    internal static List<GuSkinInfo> SkinsOf(string target) =>
        ByTarget.TryGetValue(target, out List<GuSkinInfo>? l) ? l : new List<GuSkinInfo>();

    // ── 角色清单（本体 + 任意模组角色，反射 ModelDb）───────────────
    private sealed class GuCharRow
    {
        internal string Key = "";
        internal string Name = "";
        internal string From = "";
    }

    private static List<GuCharRow>? _chars;

    /// <summary>角色键归一：小写、连字符转下划线、去 _character 后缀（与 SkinSwitcher 一致）。</summary>
    internal static string NormChar(string? raw)
    {
        string s = (raw ?? "").Trim().ToLowerInvariant().Replace('-', '_');
        if (s.EndsWith("_character", StringComparison.Ordinal))
            s = s[..^"_character".Length];
        return s;
    }

    /// <summary>全部可换肤角色（key, 显示名）。反射失败也至少有皮肤库 target 与已存配置。</summary>
    internal static List<KeyValuePair<string, string>> AllCharacters()
    {
        if (_chars == null) _chars = BuildCharacters();
        var list = new List<KeyValuePair<string, string>>();
        foreach (GuCharRow r in _chars) list.Add(new(r.Key, r.Name));
        return list;
    }

    private static List<GuCharRow> BuildCharacters()
    {
        var map = new Dictionary<string, GuCharRow>(StringComparer.OrdinalIgnoreCase);

        try
        {
            Type? db = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { db = asm.GetType("MegaCrit.Sts2.Core.Models.ModelDb", false, false); } catch { }
                if (db != null) break;
            }
            PropertyInfo? prop = db?.GetProperty("AllCharacters", BindingFlags.Public | BindingFlags.Static);
            if (prop?.GetValue(null) is IEnumerable seq)
            {
                foreach (object? m in seq)
                {
                    if (m == null) continue;
                    string raw = ReadId(m);
                    if (raw.Length == 0) continue;
                    string key = NormChar(raw);
                    if (key.Length == 0) continue;
                    map[key] = new GuCharRow { Key = key, Name = ReadTitle(m) ?? key, From = "modeldb" };
                }
            }
            else GD.Print("[皮肤桥] ModelDb.AllCharacters 反射未命中，改用皮肤库 + 已存配置兜底");
        }
        catch (Exception e)
        {
            GD.PrintErr("[皮肤桥] 枚举角色失败：" + e.Message);
        }

        foreach (KeyValuePair<string, List<GuSkinInfo>> kv in ByTarget)
        {
            string key = NormChar(kv.Key);
            if (key.Length == 0 || key == "*") continue;
            if (!map.ContainsKey(key))
                map[key] = new GuCharRow { Key = key, Name = key, From = "skin" };
        }
        foreach (string key in Choices().Keys)
        {
            string k = NormChar(key);
            if (k.Length == 0 || k == "*" || map.ContainsKey(k)) continue;
            map[k] = new GuCharRow { Key = k, Name = k, From = "config" };
        }

        List<GuCharRow> rows = map.Values.ToList();
        rows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        GD.Print("[皮肤桥] 角色清单 " + rows.Count + " 个（本体 + 模组角色 + 皮肤库 target + 已存配置）");
        return rows;
    }

    private static string ReadId(object model)
    {
        try
        {
            object? id = model.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.Instance)?.GetValue(model);
            if (id == null) return "";
            object? entry = id.GetType().GetProperty("Entry", BindingFlags.Public | BindingFlags.Instance)?.GetValue(id);
            return entry?.ToString() ?? id.ToString() ?? "";
        }
        catch { return ""; }
    }

    private static string? ReadTitle(object model)
    {
        foreach (string p in new[] { "Title", "DisplayName", "Name" })
        {
            try
            {
                string? s = model.GetType().GetProperty(p, BindingFlags.Public | BindingFlags.Instance)?.GetValue(model)?.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
            catch { }
        }
        return null;
    }

    // ── skin_choices.json 读写（裸键＝角色，_ 前缀＝元数据）──────────
    private static JsonObject LoadRoot()
    {
        try
        {
            string p = ChoicesPath;
            if (p.Length == 0 || !File.Exists(p)) return new JsonObject();
            return JsonNode.Parse(File.ReadAllText(p)) as JsonObject ?? new JsonObject();
        }
        catch (Exception e)
        {
            GD.PrintErr("[皮肤桥] 读配置失败：" + e.Message);
            return new JsonObject();
        }
    }

    private static void StoreRoot(JsonObject root, string what)
    {
        try
        {
            string p = ChoicesPath;
            if (p.Length == 0)
            {
                GD.PrintErr("[皮肤桥] 找不到 SkinSwitcher 数据目录，写入跳过");
                return;
            }
            root["_savedAt"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            GD.Print("[皮肤桥] 已写入 " + what + "，重启游戏后生效");
        }
        catch (Exception e)
        {
            GD.PrintErr("[皮肤桥] 写配置失败：" + e.Message);
        }
    }

    /// <summary>读-改-写一体。</summary>
    internal static void Mutate(Action<JsonObject> edit, string what)
    {
        JsonObject root = LoadRoot();
        edit(root);
        StoreRoot(root, what);
    }

    internal static Dictionary<string, string> Choices()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        JsonObject root = LoadRoot();
        foreach ((string key, JsonNode? v) in root)
        {
            if (key.StartsWith('_') || v is not JsonObject o) continue;
            if (o["skinId"] is JsonValue sv) d[key] = sv.ToString();
        }
        return d;
    }

    internal static string GetSelected(string target)
    {
        try
        {
            JsonObject root = LoadRoot();
            if (root[NormKey(target)] is JsonObject ent && ent["skinId"] is JsonValue v) return v.ToString();
            // 兼容：SkinSwitcher 存的是原样键
            if (root[target] is JsonObject e2 && e2["skinId"] is JsonValue v2) return v2.ToString();
        }
        catch (Exception e) { GD.PrintErr("[皮肤桥] 读选择失败：" + e.Message); }
        return "";
    }

    private static string NormKey(string k) => k;

    /// <summary>写某角色的皮肤选择（空 id = 删掉该键，回到默认外观）。其它键原样保留。</summary>
    internal static void SetSelected(string target, string skinId) =>
        Mutate(root =>
        {
            string key = target;
            if (string.IsNullOrEmpty(skinId)) root.Remove(key);
            else root[key] = new JsonObject { ["skinId"] = skinId, ["userChosen"] = true };
        }, target + " = " + (string.IsNullOrEmpty(skinId) ? "(默认)" : skinId));

    // ── 元数据槽 ─────────────────────────────────────────────
    internal static string GetMeta(string key)
    {
        JsonObject root = LoadRoot();
        return root[key] is JsonValue v ? v.ToString() : "";
    }

    internal static bool GetFlag(string key, bool fallback)
    {
        JsonObject root = LoadRoot();
        if (root[key] is JsonValue v)
        {
            bool b = false;
            if (v.TryGetValue(out b)) return b;
        }
        return fallback;
    }

    internal static void SetMeta(string key, string value) =>
        Mutate(root =>
        {
            if (string.IsNullOrEmpty(value)) root.Remove(key);
            else root[key] = value;
        }, key + " = " + value);

    internal static void SetFlag(string key, bool value) =>
        Mutate(root => root[key] = value, key + " = " + value);

    // ── 逐项启用 / 优先级顺序 / 身体·卡面跟随（与 SkinSwitcher 同键）──
    private const char Sep = '|';

    internal static List<string> GetOrder(string ch)
    {
        var list = new List<string>();
        string raw = GetMeta("_order_" + ch);
        foreach (string part in raw.Split(Sep, StringSplitOptions.RemoveEmptyEntries))
        {
            string id = part.Trim();
            if (id.Length > 0 && !list.Contains(id)) list.Add(id);
        }
        return list;
    }

    internal static void SetOrder(string ch, IReadOnlyList<string> ids) =>
        SetMeta("_order_" + ch, string.Join(Sep, ids));

    internal static bool IsSkinEnabled(string ch, string skinId) =>
        !GetFlag("_off_" + ch + "_" + skinId, false);

    internal static void SetSkinEnabled(string ch, string skinId, bool on) =>
        SetFlag("_off_" + ch + "_" + skinId, !on);

    internal static bool BodyFollow(string ch) => GetFlag("_body_" + ch, true);
    internal static void SetBodyFollow(string ch, bool on) => SetFlag("_body_" + ch, on);
    internal static bool CardsFollow(string ch) => GetFlag("_cards_" + ch, true);
    internal static void SetCardsFollow(string ch, bool on) => SetFlag("_cards_" + ch, on);

    /// <summary>把某套皮肤在顺序表里上移/下移一位（-1 上移，+1 下移）。</summary>
    internal static void MoveOrder(string ch, string skinId, int delta)
    {
        List<GuSkinInfo> skins = SkinsOf(ch);
        var ids = new List<string>();
        foreach (string id in GetOrder(ch))
            if (skins.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))) ids.Add(id);
        foreach (GuSkinInfo s in skins)
            if (!ids.Contains(s.Id)) ids.Add(s.Id);

        int i = ids.FindIndex(x => string.Equals(x, skinId, StringComparison.OrdinalIgnoreCase));
        int j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        SetOrder(ch, ids);
    }

    // ── 卡面包（全局）───────────────────────────────────────────
    internal static List<GuSkinInfo> CardPacks() =>
        AllSkins.Where(s => s.Kind == "cards").ToList();

    internal static string ActiveCardPack() => GetMeta("_cardSkin");
    internal static void SetActiveCardPack(string id) => SetMeta("_cardSkin", id);
    internal static bool CardPackOn() => GetFlag("_cardSkinEnabled", false);
    internal static void SetCardPackOn(bool on) => SetFlag("_cardSkinEnabled", on);

    internal static bool IsCardPackEnabled(string id) => !GetFlag("_offCard_" + id, false);
    internal static void SetCardPackEnabled(string id, bool on) => SetFlag("_offCard_" + id, !on);

    internal static void MoveCardPack(string id, int delta)
    {
        var all = CardPacks().Select(s => s.Id).ToList();
        var ids = new List<string>();
        foreach (string x in GetMeta("_orderCard").Split(Sep, StringSplitOptions.RemoveEmptyEntries))
            if (all.Contains(x) && !ids.Contains(x)) ids.Add(x);
        foreach (string x in all) if (!ids.Contains(x)) ids.Add(x);
        int i = ids.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        int j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        SetMeta("_orderCard", string.Join(Sep, ids));
    }

    // ── 实体贴图类别（怪物/先古/商人/生物/事件/战斗背景/遗物/选人背景/选人立绘）──
    internal static readonly (string Key, string Zh, string En)[] EntityCats =
    {
        ("monster", "怪物", "Monsters"),
        ("ancient", "先古", "Ancients"),
        ("merchant", "商人", "Merchants"),
        ("creature", "生物", "Creatures"),
        ("event", "事件", "Events"),
        ("background", "战斗背景", "Combat backgrounds"),
        ("relic", "遗物", "Relics"),
        ("selectbg", "选人界面·背景大图", "Character-select background"),
        ("selectportrait", "选人界面·立绘", "Character-select portrait"),
    };

    internal static List<GuSkinInfo> EntitySkins(string cat) =>
        AllSkins.Where(s => s.Kind is "overlay" or "selectbg" or "selectportrait"
                            && string.Equals(s.Category, cat, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>实体类别当前选择（配置键 <c>#&lt;category&gt;</c>，与 SkinSwitcher 一致）。</summary>
    internal static string GetEntityChoice(string cat) => GetMeta("#" + cat);
    internal static void SetEntityChoice(string cat, string skinId) => SetMeta("#" + cat, skinId);

    // ── pck 挂载顺序（kind=pck）─────────────────────────────────
    internal static List<string> PckPacks() =>
        AllSkins.Where(s => s.Kind == "pck").Select(s => s.Id).Distinct().ToList();

    internal static void MoveMountOrder(string id, int delta)
    {
        var all = PckPacks();
        var ids = new List<string>();
        foreach (string x in GetMeta("_mountOrder").Split(Sep, StringSplitOptions.RemoveEmptyEntries))
            if (all.Contains(x) && !ids.Contains(x)) ids.Add(x);
        foreach (string x in all) if (!ids.Contains(x)) ids.Add(x);
        int i = ids.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        int j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        SetMeta("_mountOrder", string.Join(Sep, ids));
    }

    // ── 预设（_preset_<名字> 槽里放 JSON）──────────────────────────
    private const string PresetPrefix = "_preset_";

    internal static List<string> PresetNames()
    {
        var list = new List<string>();
        JsonObject root = LoadRoot();
        foreach ((string key, JsonNode? _) in root)
        {
            if (!key.StartsWith(PresetPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            string n = key[PresetPrefix.Length..];
            if (n.Length > 0) list.Add(n);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    internal static bool SavePreset(string name)
    {
        string n = (name ?? "").Trim().Replace(" ", "_");
        if (n.Length == 0) return false;
        Dictionary<string, string> choices = Choices();
        var o = new JsonObject();
        var chars = new JsonObject();
        foreach ((string k, string v) in choices)
            if (v.Length > 0) chars[k] = v;
        o["characters"] = chars;
        o["cardPack"] = ActiveCardPack();
        SetMeta(PresetPrefix + n, o.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
        GD.Print("[皮肤桥] 预设已保存「" + n + "」：" + chars.Count + " 个角色槽");
        return true;
    }

    internal static bool ApplyPreset(string name)
    {
        string raw = GetMeta(PresetPrefix + name);
        if (raw.Length == 0) return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            var snap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string cardPack = "";
            if (doc.RootElement.TryGetProperty("characters", out JsonElement ch) && ch.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty p in ch.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) snap[p.Name] = p.Value.GetString() ?? "";
            if (doc.RootElement.TryGetProperty("cardPack", out JsonElement cp) && cp.ValueKind == JsonValueKind.String)
                cardPack = cp.GetString() ?? "";

            Mutate(root =>
            {
                var keys = root.Where(kv => !kv.Key.StartsWith('_') && kv.Value is JsonObject).Select(kv => kv.Key).ToList();
                foreach (string k in keys) root.Remove(k);
                foreach ((string k, string v) in snap)
                    if (v.Length > 0) root[k] = new JsonObject { ["skinId"] = v, ["userChosen"] = true };
                if (cardPack.Length > 0)
                {
                    root["_cardSkin"] = cardPack;
                    root["_cardSkinEnabled"] = true;
                }
            }, "预设「" + name + "」套用");
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[皮肤桥] 套用预设失败：" + e.Message);
            return false;
        }
    }

    internal static bool DeletePreset(string name)
    {
        if (GetMeta(PresetPrefix + name).Length == 0) return false;
        SetMeta(PresetPrefix + name, "");
        return true;
    }

    /// <summary>预设名自增：预设1、预设2…（重名跳过）。</summary>
    internal static string NextPresetName()
    {
        List<string> names = PresetNames();
        for (int i = 1; i < 999; i++)
        {
            string n = "预设" + i;
            if (!names.Contains(n)) return n;
        }
        return "预设" + DateTime.Now.ToString("HHmmss");
    }

    // ── 逐帧皮肤微调（全局 + 按皮肤专属，与 SkinSwitcher 同键）──────
    internal static (float x, float y) FramesNudge()
    {
        string raw = GetMeta("_framesNudge");
        string[] p = raw.Split(',');
        float x = 0, y = 0;
        if (p.Length == 2)
        {
            float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
            float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
        }
        return (x, y);
    }

    internal static void SetFramesNudge(float x, float y) =>
        SetMeta("_framesNudge", MathF.Round(x).ToString(CultureInfo.InvariantCulture) + ","
                              + MathF.Round(y).ToString(CultureInfo.InvariantCulture));

    internal static float FramesZoom() => ReadFloat("_framesZoom", 1f, 0.3f, 3f);
    internal static void SetFramesZoom(float v) => SetMeta("_framesZoom", Clamp(v, 0.3f, 3f).ToString("0.###", CultureInfo.InvariantCulture));
    internal static float FramesFps() => ReadFloat("_framesFps", 1f, 0.25f, 3f);
    internal static void SetFramesFps(float v) => SetMeta("_framesFps", Clamp(v, 0.25f, 3f).ToString("0.##", CultureInfo.InvariantCulture));
    internal static float FramesFpsAbs() => ReadFloat("_framesFpsAbs", 0f, 0f, 240f);
    internal static void SetFramesFpsAbs(float v) => SetMeta("_framesFpsAbs", Clamp(v, 0f, 240f).ToString("0", CultureInfo.InvariantCulture));

    private static float ReadFloat(string key, float dflt, float lo, float hi)
    {
        string raw = GetMeta(key);
        if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0.0001f)
            return Clamp(v, lo, hi);
        return dflt;
    }

    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    /// <summary>按皮肤专属微调：_fx_&lt;skinId&gt; = "x,y,zoom,fps,abs"。</summary>
    internal static bool HasTuning(string? skinId) =>
        !string.IsNullOrWhiteSpace(skinId) && GetMeta("_fx_" + skinId!.Trim().ToLowerInvariant()).Length > 0;

    internal static void SaveTuning(string? skinId, float x, float y, float zoom, float fps, float abs)
    {
        if (string.IsNullOrWhiteSpace(skinId)) return;
        SetMeta("_fx_" + skinId!.Trim().ToLowerInvariant(),
            MathF.Round(x).ToString(CultureInfo.InvariantCulture) + ","
            + MathF.Round(y).ToString(CultureInfo.InvariantCulture) + ","
            + Clamp(zoom, 0.3f, 3f).ToString("0.###", CultureInfo.InvariantCulture) + ","
            + Clamp(fps, 0.25f, 3f).ToString("0.##", CultureInfo.InvariantCulture) + ","
            + Clamp(abs, 0f, 240f).ToString("0", CultureInfo.InvariantCulture));
    }

    internal static void ClearTuning(string? skinId)
    {
        if (string.IsNullOrWhiteSpace(skinId)) return;
        SetMeta("_fx_" + skinId!.Trim().ToLowerInvariant(), "");
    }

    // ── 界面语言（影响 SkinSwitcher 面板自身语言）───────────────
    internal static string LangOverride() => GetMeta("_uiLang");
    internal static void SetLangOverride(string v) => SetMeta("_uiLang", v);
}
