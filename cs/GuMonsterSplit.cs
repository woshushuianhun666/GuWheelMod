// ─────────────────────────────────────────────────────────────────────────────
//  怪物分裂 / 复活的共用支撑（2026-12-11，用户两条需求）
//    ① 怪物死亡没分裂成两个 → 照本体官方范式 InfestedPower 真做分裂（在 GuTianDao.cs）
//    ② 分裂或复活时喊「三气归来！！！」＋播音频 → 本文件的 GuSplitShout
//
//  分成两块，都是"绝不抛异常"的支撑件：
//    · GuSplitShout   —— 气泡台词 + 语音，任何一步失败都只是"这次没喊"，不影响战斗；
//    · GuSplitTracker —— 每场战斗的分裂次数封顶，防"无限分裂"把战场撑爆。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 分裂／复活的喊话：红色气泡「三气归来！！！」＋语音。
///
/// ★台词文案走 powers.json 的 <c>GU_TIAN_DAO_POWER.speech</c>（挂在天道那个已存在的模型条目下）。
///   不能凭空造一个新键：本体 <c>LocString</c> 缺键会**抛异常**（记忆 project_gujie_mod 第17轮实证），
///   所以复用已注册的模型条目最稳。
/// ★语音走 GuVoice（DLL 旁 Voice 文件夹的裸 wav）——它只吃 8/16bit PCM wav，
///   且**换音频不用重导 pck**，与修为台词 monster_rank.wav 同一条路。
/// </summary>
internal static class GuSplitShout
{
    /// <summary>语音文件名（放 mods/GuWheelMod/Voice/ 下，改名不用重导包）。</summary>
    internal const string VoiceName = "san_qi_gui_lai";

    private const string SpeechKey = "GU_TIAN_DAO_POWER.speech";

    /// <summary>喊话：气泡 + 语音。<c>onlyMonster=true</c> 时只对怪物喊（玩家复活不喊）。</summary>
    internal static void Shout(MegaCrit.Sts2.Core.Entities.Creatures.Creature? who, string tag, bool onlyMonster = true)
    {
        try
        {
            if (who is null) return;
            if (onlyMonster)
            {
                bool isMonster = false;
                try { isMonster = who.IsMonster && !who.IsPet; } catch { }
                if (!isMonster) return;
            }

            // ① 气泡
            try
            {
                var line = new MegaCrit.Sts2.Core.Localization.LocString("powers", SpeechKey);
                MegaCrit.Sts2.Core.Commands.TalkCmd.Play(line, who,
                    MegaCrit.Sts2.Core.Nodes.Vfx.VfxColor.Red);
            }
            catch (Exception e) { GD.PrintErr("[蛊界喊话] 气泡失败: " + e.Message); }

            // ② 语音（文件缺失 GuVoice 内部会静默跳过）
            try { GuVoice.Play(VoiceName); }
            catch (Exception e) { GD.PrintErr("[蛊界喊话] 语音失败: " + e.Message); }

            string name = "?";
            try { name = who.Name ?? "?"; } catch { }
            GD.Print("[蛊界喊话] " + name + " " + tag + "：三气归来！！！");
        }
        catch { }
    }
}

/// <summary>
/// 每场战斗的分裂次数台账。防两件事故：
///   ① 无限分裂——母体分裂出子体、子体再分裂 ⇒ 战场被同一只怪撑满；
///   ② 收尾期加怪——见 GuTianDao 的 SplitAsync，那里另有一道 GuCombatEndGate 闸。
/// 子体本身不再拿天道（ArmAll 只在战斗开始挂，中途加进来的怪拿不到），
/// 本封顶是第二道保险（万一以后有人把挂 BUFF 改成"每回合补挂"，这里还能兜住）。
/// </summary>
internal static class GuSplitTracker
{
    /// <summary>每场战斗最多分裂几次（可由配置键覆盖，见 Allow）。</summary>
    internal const int DefaultMaxPerCombat = 6;

    private static int _used;

    internal static int Used => _used;

    internal static int MaxPerCombat
    {
        get
        {
            // ★GuModSettings 只有 GetBool/GetValue，**没有 GetInt**（别凭直觉写）。
            try
            {
                string? v = GuModSettings.GetValue(Key);
                if (!string.IsNullOrWhiteSpace(v) && int.TryParse(v.Trim(), out int n) && n >= 0)
                    return n;
            }
            catch { }
            return DefaultMaxPerCombat;
        }
    }

    /// <summary>配置键（与 GuModSettings 其它键同一套）。</summary>
    internal const string Key = "tiandao_split_max";

    /// <summary>本场还能不能再分裂。</summary>
    internal static bool Allow()
    {
        try { return _used < MaxPerCombat; }
        catch { return false; }
    }

    /// <summary>记一次成功分裂。</summary>
    internal static void Noted() => _used++;

    /// <summary>战斗开始/结束都要清账（不跨战斗）。</summary>
    internal static void ResetCombat() => _used = 0;
}
