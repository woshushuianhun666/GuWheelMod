// 「一转杀道杀蛊」= **幽魂魔尊的初始卡**，开局一次给十张
// （2026-11-28 用户需求第一轮说"初始牌"，本轮明确："把这个一转杀道杀蛊加入到 Sts2CharForge.exe
//  中的幽魂魔尊初始卡牌上，他的初始卡牌是十张一转杀道杀蛊。这个也是我们模组的角色。"）
// ⇒ 只对幽魂魔尊这个角色生效，别的角色（含本体角色、别的模组角色）不会被塞牌。
//   同一补丁类以后要给别的角色配初始牌时，在这里按角色分支加名单，不要写成全角色通用。
//
// ── 注入点选择（为什么 patch Player.PopulateStartingDeck）──
// 本体开局建组的真身在 Player.cs:718 `private void PopulateStartingDeck()`：
//   foreach (var c in Character.StartingDeck) { var m = c.ToMutable(); m.FloorAddedToDeck = 1; list.Add(m); }
//   PopulateDeck(list);      // → Deck.AddInternal(card, -1, silent)
// Postfix 之后 Deck 里就多了我们这张，随后的时序全部由本体完成：
//   RunState.CreateShared（RunState.cs:335-345）遍历 player.Deck.Cards 逐个 runState.AddCard(card, player)
//   ⇒ 归属 Owner 由本体设（RunState.cs:439），**我们不需要也不应该自己设 Owner**
//     （CardModel.Owner setter 在已有归属时再赋值会抛 InvalidOperationException，CardModel.cs:405-408）。
//   RunState.CreateForNewRun（:296-299）再对每张牌调 card.AfterCreated() ⇒ 我们的卡也走本体初始化。
// 也就是说：只要把牌塞进 Deck，剩下的登记、存档、归属全部白拿，零额外 patch。
//
// ── 已核实的可用 API ──
//   · Player.Deck（Player.cs:197 public CardPile Deck { get; }）
//   · CardPile.AddInternal(CardModel, int index = -1, bool silent = false)（CardPile.cs:84 public）
//     - index=-1 追加到底部；Deck 不是战斗牌堆，所以不会碰 CombatManager 分支（CardPile.cs:99）。
//     - 第一行 card.AssertMutable() ⇒ 必须先 ToMutable()（CardModel.cs:1308 public）。
//   · CardModel.FloorAddedToDeck（:967 public 可写）⇒ 照本体初始牌一样设 1，牌组历史里显示"第1层获得"。
// 写法先例：东尼模组 AutoAnthony/Patches/PreparedStartingDeck.cs:38-49
//   （同样是 ToMutable + FloorAddedToDeck=1 + Deck.AddInternal(silent)），已验证这条路能跑。
//
// ⚠ 三条硬约束（写进代码，改的人注意）：
//   1) **只在新开局生效**：读档走 Player.LoadInventory → PopulateDeck（Player.cs:350-360），
//      不经过 PopulateStartingDeck ⇒ 天然不会重复加，不需要额外判版本。
//   2) **仍要按 Id 去重**：万一本体流程被别的模组重放一次，重复入组会让玩家开局白拿两张。
//   3) 用 silent:true 加牌 —— 此刻牌组刚建、UI 还没订阅，发事件反而可能让监听方看到半就绪状态。
//
// 未实机验证：开局牌组里这张卡的显示（卡面数值 5/6/6）、以及删掉它之后不会自动补回（预期不补）。
#nullable enable
using System;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 由 ModEntry 手动注册（被 patch 的方法是 private，走运行时反射定位最稳）。
/// </summary>
public static class GuStartingDeckPatch
{
    internal static void PatchConcrete(HarmonyLib.Harmony harmony)
    {
        try
        {
            Type? player = AccessTools.TypeByName("MegaCrit.Sts2.Core.Entities.Players.Player");
            if (player is null) { GD.PrintErr("[一转] 找不到 Player，初始牌不会加入开局牌组"); return; }

            MethodInfo? m = player.GetMethod("PopulateStartingDeck",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (m is null) { GD.PrintErr("[一转] 找不到 PopulateStartingDeck，初始牌不会加入开局牌组"); return; }

            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuStartingDeckPatch), nameof(Postfix)));
            GD.Print("[一转] 已把「一转杀道杀蛊」接入开局牌组");
        }
        catch (Exception e) { GD.PrintErr("[一转] 接入开局牌组失败: " + e.Message); }
    }

    /// <summary>幽魂魔尊的初始卡组里放几张此牌（2026-11-28 用户指定十张）。</summary>
    internal const int StartingCopies = 10;

    /// <summary>
    /// 「要吃这套初始牌改组」的角色类名名单（**独立一份，绝不与蛊界转盘的 GuWheelChars.Names 共用**）。
    ///
    /// ⚠⚠ 2026-11-28 第 7 轮纠偏（本轮实测，推翻第 5 轮的前提）：
    /// 制卡工具存档里 **wujimozun 是「无极魔尊」的 CharacterClass**，
    /// 「幽魂魔尊」那份 10 卡存档的 CharacterClass 是 <c>"You Hun Mo Zun"</c>（带空格）。
    /// 而第 5/6 轮这里用的是转盘那份默认名单 <c>{"wujimozun"}</c>
    /// ⇒ 「先清空自带初始牌 + 放十张」实际作用在**无极魔尊**身上，把它的初始卡组清了，
    ///   而用户要纯十张的是**幽魂魔尊**。属于误伤，本轮改掉。
    ///
    /// ⇒ 默认名单里**故意不含 wujimozun**：宁可对谁都不生效，也不能再清无极魔尊的牌组。
    ///   含空格不是合法 C# 标识符，工具会怎么清洗成类型名**未核实**，故一次列多个候选；
    ///   每次新开局都会打印当前角色真实类名（见 Postfix 日志），照它往
    ///   游戏存档目录 <c>user://gu_starting_deck_chars.json</c> 里写
    ///   <c>{"chars":["真实类名"]}</c> 即可校准，无需重新编译。
    /// </summary>
    private static readonly string[] DefaultChars =
    {
        "YouHunMoZun", "YouHunMozun", "YouHunMoZunCharacter", "You_hun_mo_zun",
    };

    private const string ConfigPath = "user://gu_starting_deck_chars.json";
    private static List<string>? _names;

    private static List<string> Names
    {
        get
        {
            if (_names is not null) return _names;
            _names = new List<string>(DefaultChars);
            try
            {
                if (FileAccess.FileExists(ConfigPath))
                {
                    using var f = FileAccess.Open(ConfigPath, FileAccess.ModeFlags.Read);
                    if (f is not null)
                    {
                        var parsed = Json.ParseString(f.GetAsText());
                        if (parsed.VariantType == Variant.Type.Dictionary &&
                            parsed.AsGodotDictionary().TryGetValue("chars", out var v) &&
                            v.VariantType == Variant.Type.Array)
                        {
                            var list = new List<string>();
                            foreach (var it in v.AsGodotArray())
                                if (it.VariantType == Variant.Type.String && ((string)it).Length > 0)
                                    list.Add((string)it);
                            // 外部名单**整份替换**默认候选（不是追加）：
                            // 用户填了就说明他校准过，不留默认候选可免误命中。
                            if (list.Count > 0) _names = list;
                        }
                    }
                }
            }
            catch (Exception e) { GD.PrintErr("[一转] 初始牌角色名单读取失败（用默认候选）: " + e.Message); }
            return _names;
        }
    }

    /// <summary>
    /// 这套初始卡组要不要作用在该角色身上。2026-11-29 第10轮起由模组设置开关
    /// <see cref="GuModSettings.StartingDeckScope"/> 控制（默认 default_list＝只认下面的内置名单，
    /// 与改开关前行为一字不变）。
    /// ⚠ 本补丁会**清空**命中角色自带的初始牌，所以档位越宽破坏性越大：
    ///   all_characters 会把本体角色的开局卡组也清空——设置页里已写明，仍由用户自行选择。
    /// </summary>
    private static bool IsTarget(MegaCrit.Sts2.Core.Entities.Players.Player? p)
    {
        var ch = p?.Character;
        string? n = ch?.GetType().Name;
        if (string.IsNullOrEmpty(n)) return false;
        Type t = ch!.GetType();

        string scope = GuModSettings.StartingDeckScope;
        if (string.Equals(scope, GuModSettings.ScopeNone, StringComparison.OrdinalIgnoreCase)) return false;
        if (GuModSettings.StartingDeckUseDefaultList)
        {
            foreach (string s in Names)
                if (string.Equals(n, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        return GuModSettings.MatchScope(scope, t, GuModSettings.IsOwnGujie(t));
    }

    /// <summary>
    /// ⚠ 形参类型必须与被 patch 方法逐字一致：本体是 <c>void PopulateStartingDeck()</c>，
    /// 无返回值 ⇒ 只用 <c>__instance</c>，不要声明 <c>__result</c>（声明了 Harmony 会匹配失败）。
    /// </summary>
    private static void Postfix(object __instance)
    {
        try
        {
            if (__instance is not MegaCrit.Sts2.Core.Entities.Players.Player p) return;

            // 只给名单里的角色（当前应为幽魂魔尊）。本函数只在新开局跑一次，日志量可控。
            if (!IsTarget(p))
            {
                // 一定打出来：这是校准入口。看到括号里的类名 = 真实类型名，
                // 把它写进 gu_starting_deck_chars.json 就能让这套初始牌生效。
                GD.Print("[一转] 当前角色不在初始牌改组名单（" +
                    (p.Character?.GetType().Name ?? "null") + "），跳过");
                return;
            }

            var deck = p.Deck;
            if (deck is null) return;

            // ── 1. 先清掉这个角色自带的初始牌（2026-11-28 用户确认"纯十张"）──
            // 本体侧幽魂魔尊自带 打击×5 + 防御×5 + 七式斩×1（制卡工具存档 InStartingDeck 共 11 张），
            // 不清的话开局是 11 + 10 = 21 张，不是用户要的"初始卡组就是十张"。
            // ⚠ 三条注意：
            //   a) 必须 ToArray() 再删：deck.Cards 是 IReadOnlyList 且直接包住内部 List（CardPile.cs:26），
            //      边 foreach 边 Remove 会抛 InvalidOperationException。
            //   b) 保留我们这张卡（按 Id 判），否则"先删后加"在流程被重放时会先把上一轮加的删掉、
            //      语义变成"替换"而不是"纯十张"，日志也会算错。
            //   c) silent:true —— 此刻牌组刚建、UI 还没订阅，发删除事件反而可能让监听方看到半就绪状态。
            CardModel canonical = ModelDb.Card<GuYiZhuanShaGu>();
            var own = deck.Cards.Where(c => c.Id != canonical.Id).ToArray();
            foreach (CardModel c in own) deck.RemoveInternal(c, silent: true);
            // RemoveInternal 只在 IsCombatPile 时才动 StateTracker（CardPile.cs:127-130），
            // Deck 不是战斗牌堆 ⇒ 此刻安全。
            if (own.Length > 0) GD.Print($"[一转] 幽魂魔尊已清空自带初始牌 {own.Length} 张");

            // ── 2. 再补足十张「一转杀道杀蛊」──
            // 去重（约束 2）：按 Id 数已有份数，凑满十张就收手，
            // 既防本体流程被别的模组重放导致翻倍，也允许玩家自己再拿到更多份。
            int have = deck.Cards.Count(c => c.Id == canonical.Id);
            int need = StartingCopies - have;
            if (need <= 0) return;

            for (int i = 0; i < need; i++)
            {
                // ⚠ 每份必须是独立实例：CardPile.AddInternal 对同一实例重复入堆会抛
                // InvalidOperationException（CardPile.cs:87-90）。
                CardModel card = canonical.ToMutable();
                card.FloorAddedToDeck = 1;
                deck.AddInternal(card, -1, silent: true);
            }
            GD.Print($"[一转] 幽魂魔尊开局牌组已加入 {need} 张「一转杀道杀蛊」（原有 {have} 张，现共 {deck.Cards.Count} 张）");
        }
        catch (Exception e) { GD.PrintErr("[一转] 加入开局牌组失败: " + e.Message); }
    }
}
