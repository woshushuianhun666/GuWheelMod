// 蛊界语音播放（2026-11-29 第37轮，用户需求：怪物台词「要有语音、要有声音」）。
//
// ── 为什么不用 GD.Load<AudioStream>(res://…wav) ──
//   Godot 的 wav 必须先被编辑器**导入**成 .sample 才能 Load。模组追加声音时用户不会开编辑器
//   重导，所以走「手写 RIFF 解析 + 裸 wav」这条路（照 Yjcm 模组已逆推并验证的 VoicePlayer 做法）：
//     ① 能播**没有 .import 的裸 wav**；
//     ② 从 **DLL 旁的普通文件夹**读（不是 res://）；
//     ③ 用户换语音/加语音**无需重打包 pck**。
//   ⚠ 只支持 8/16bit PCM 的 wav（不支持 ogg/mp3、24/32bit、float wav）。
//
// ── 目录约定 ──
//   <模组 DLL 所在目录>\Voice\<名字>.wav
//   例：E:\…\mods\GuWheelMod.disabled\Voice\monster_rank.wav
//
// ⚠ 语音文件是**可选**的：文件不存在就静默跳过，绝不抛异常、绝不影响气泡与战斗逻辑。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>裸 wav 播放器：手写 RIFF 解析，绕开 Godot 资源导入。</summary>
internal static class GuVoice
{
    private static string? _root;
    private static readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Voice 文件夹（DLL 旁）。取不到返回 null。</summary>
    internal static string? VoiceRoot()
    {
        if (_root is not null) return _root.Length == 0 ? null : _root;
        try
        {
            var loc = typeof(GuVoice).Assembly.Location;
            if (string.IsNullOrEmpty(loc)) { _root = ""; return null; }
            var dir = Path.GetDirectoryName(loc);
            if (string.IsNullOrEmpty(dir)) { _root = ""; return null; }
            _root = Path.Combine(dir!, "Voice");
            GD.Print("[蛊界语音] 语音目录: " + _root);
            return _root;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界语音] 解析语音目录失败: " + e.Message);
            _root = "";
            return null;
        }
    }

    /// <summary>播放 <c>Voice/&lt;name&gt;.wav</c>。文件缺失只提示一次，不报错。</summary>
    internal static void Play(string name, float volume = 1f)
    {
        try
        {
            var root = VoiceRoot();
            if (root is null) return;
            string key = name;
            if (_missing.Contains(key)) return;

            // 先找 wav（手写 RIFF），再找 mp3（AudioStreamMP3.Data 直接塞字节，同样不需要导入）
            string wavPath = Path.Combine(root, name + ".wav");
            if (File.Exists(wavPath))
            {
                var stream = LoadWav(wavPath);
                if (stream is not null) { PlayStream(stream, volume); return; }
            }
            string mp3Path = Path.Combine(root, name + ".mp3");
            if (File.Exists(mp3Path))
            {
                var mp3 = LoadMp3(mp3Path);
                if (mp3 is not null) { PlayStream(mp3, volume); return; }
            }
            _missing.Add(key);
            GD.Print("[蛊界语音] 缺少语音文件（已跳过，可放 wav/mp3 到该目录）: " + wavPath);
        }
        catch (Exception e) { GD.PrintErr("[蛊界语音] 播放失败: " + e.Message); }
    }

    /// <summary>裸 mp3 → AudioStreamMP3（Godot 内置 minimp3 解码，不经过资源导入）。</summary>
    private static AudioStreamMP3? LoadMp3(string path)
    {
        try
        {
            byte[] all = File.ReadAllBytes(path);
            if (all.Length < 128) return null;
            return new AudioStreamMP3 { Data = all, Loop = false };
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界语音] 读 mp3 失败: " + e.Message + " (" + path + ")");
            return null;
        }
    }

    /// <summary>手写 RIFF 解析 → AudioStreamWav。</summary>
    private static AudioStreamWav? LoadWav(string path)
    {
        byte[] all;
        try { all = File.ReadAllBytes(path); }
        catch (Exception e) { GD.PrintErr("[蛊界语音] 读文件失败: " + e.Message); return null; }
        if (all.Length < 44) return null;
        if (all[0] != 'R' || all[1] != 'I' || all[2] != 'F' || all[3] != 'F') return null;
        if (all[8] != 'W' || all[9] != 'A' || all[10] != 'V' || all[11] != 'E') return null;

        int pos = 12;
        int channels = 0, mixRate = 0, bits = 0;
        byte[]? pcm = null;

        while (pos + 8 <= all.Length)
        {
            string id = "" + (char)all[pos] + (char)all[pos + 1] + (char)all[pos + 2] + (char)all[pos + 3];
            int size = BitConverter.ToInt32(all, pos + 4);
            int body = pos + 8;
            if (size < 0 || body > all.Length) break;

            if (id == "fmt ")
            {
                if (body + 16 > all.Length) break;
                int audioFormat = BitConverter.ToInt16(all, body);
                channels = BitConverter.ToInt16(all, body + 2);
                mixRate = BitConverter.ToInt32(all, body + 4);
                bits = BitConverter.ToInt16(all, body + 14);
                // 1 = PCM；3 = IEEE float（不支持）
                if (audioFormat != 1)
                {
                    GD.PrintErr("[蛊界语音] 只支持 PCM wav（当前 format=" + audioFormat + "）: " + path);
                    return null;
                }
            }
            else if (id == "data")
            {
                int len = Math.Min(size, all.Length - body);
                pcm = new byte[len];
                Array.Copy(all, body, pcm, 0, len);
            }

            pos = body + size + (size % 2);   // 块按偶数字节对齐
        }

        if (pcm is null || pcm.Length == 0 || channels <= 0 || mixRate <= 0) return null;
        if (bits != 8 && bits != 16)
        {
            GD.PrintErr("[蛊界语音] 只支持 8/16bit PCM（当前 " + bits + "bit）: " + path);
            return null;
        }

        var wav = new AudioStreamWav
        {
            Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = mixRate,
            Stereo = channels >= 2,
            Data = pcm,
        };
        return wav;
    }

    private static void PlayStream(AudioStream s, float volume)
    {
        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree?.Root is null) return;
        var p = new AudioStreamPlayer { Bus = "Master", Stream = s, VolumeDb = Mathf.LinearToDb(Math.Max(0.001f, volume)) };
        tree.Root.AddChild(p, forceReadableName: false, Node.InternalMode.Disabled);
        p.Finished += () => { try { p.QueueFree(); } catch { } };   // ★播完自毁，防泄漏
        p.Play();
    }
}