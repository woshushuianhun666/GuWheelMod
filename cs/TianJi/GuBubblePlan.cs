using System;
using System.Collections.Generic;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>一条气泡该怎么长、放哪儿、留多久 —— 纯数据，可离线单测。</summary>
    public sealed class BubbleSpec
    {
        public string Category = "";
        public string Text = "";
        public int Priority;
        public int Slot;            // 0 最上
        public float AnchorX;       // 0..1，相对屏幕宽
        public float AnchorY;       // 0..1，相对屏幕高
        public int FontSize = 20;
        public string ColorHex = "C8D2DA";
        public float FadeIn = 0.15f;
        public float Hold = 2.0f;
        public float FadeOut = 0.25f;
        public float TypeSeconds = 0.012f;

        public override string ToString()
            => $"{Category}@{Slot} {FontSize}px {ColorHex} hold={Hold:0.0}s";
    }

    /// <summary>
    /// 气泡摆放与配色的全部决策。Godot 那一层只负责照着摆放，不做判断
    /// —— 这样"气泡会不会盖住手牌""重要的话会不会一秒就没""警示色有没有给到"
    /// 这些都能在没有游戏的环境里断言。
    /// </summary>
    public static class GuBubblePlan
    {
        public const int MaxLive = 3;

        // 手牌区：屏幕下沿 28% 不许放东西，否则玩家看不清牌
        private const float HandZoneTop = 0.72f;
        // 顶栏区：reward/金币那一条，也不许压
        private const float TopBarBottom = 0.095f;

        public static string ColorOf(string category)
        {
            if (string.IsNullOrEmpty(category)) return "C8D2DA";
            if (category.StartsWith("sys.", StringComparison.Ordinal))
            {
                if (category is "sys.death" or "sys.pressure") return "E06C5A";
                if (category is "sys.task.issue" or "sys.task.settle" or "sys.achieve") return "E8C86A";
                if (category is "sys.streak") return "7FD1A6";
                return "D8E6F0";
            }
            if (category is "death" or "hp.low" or "elite.warn" or "boss.warn" or "damage.taken"
                or "curse.gain" or "event.deny" or "energy.short")
                return "E06C5A";
            if (category is "volume.up" or "node.lit" or "node.ready" or "task.new" or "task.done"
                or "task.reverse")
                return "E8C86A";
            if (category is "gift" or "shop.buy" or "relic.gain" or "kill.any" or "kill.elite"
                or "kill.boss" or "potion.use" or "card.upgrade" or "rest.heal" or "rest.forge")
                return "7FD1A6";
            // R1011：换幕里程碑给一点金，比旁白亮、比警告软。
            if (category is "milestone" or "act")
                return "E8C86A";
            return "C8D2DA";
        }

        public static int FontOf(int priority)
            => priority >= 90 ? 26 : priority >= 70 ? 22 : priority >= 50 ? 20 : 18;

        public static float TypeSpeedOf(int priority)
            => priority >= 90 ? 0.026f : 0.012f;

        /// <summary>按字数算停留：1.6s 起，每字 0.11s，封顶 4.2s；重要的话再补 1.2s。</summary>
        public static float HoldOf(string text, int priority)
        {
            int n = string.IsNullOrEmpty(text) ? 0 : text.Length;
            float hold = 1.6f + 0.11f * n;
            if (hold > 4.2f) hold = 4.2f;
            if (priority >= 90) hold += 1.2f;
            return hold;
        }

        /// <summary>
        /// 排一个气泡。liveCount 是当前还在屏幕上的条数。
        /// 战斗中锁右上（手牌和牌堆在下方，右上最空），非战斗居中偏上。
        /// </summary>
        public static BubbleSpec Place(string category, string text, int priority,
            bool inCombat, int liveCount, float screenH)
        {
            if (liveCount < 0) liveCount = 0;

            var sp = new BubbleSpec
            {
                Category = category ?? "",
                Text = text ?? "",
                Priority = priority,
                FontSize = FontOf(priority),
                ColorHex = ColorOf(category),
                FadeIn = priority >= 90 ? 0.10f : 0.15f,
                FadeOut = 0.25f,
                TypeSeconds = TypeSpeedOf(priority),
            };
            sp.Hold = HoldOf(sp.Text, priority);

            int slot = liveCount % MaxLive;
            sp.Slot = slot;

            if (inCombat)
            {
                sp.AnchorX = 0.62f;                       // 右上偏中
                sp.AnchorY = TopBarBottom + 0.02f + slot * 0.072f;
            }
            else
            {
                sp.AnchorX = 0.30f;                       // 居中偏左，像旁白
                sp.AnchorY = 0.20f + slot * 0.062f;
            }

            // 兜底：无论怎么算，都不许落到手牌区
            if (sp.AnchorY > HandZoneTop)
            {
                sp.AnchorY = HandZoneTop - 0.02f;
                sp.Slot = 0;
            }
            return sp;
        }

        /// <summary>来了新的，要不要挤掉旧的。返回应被挤掉的槽位，-1 表示不挤。</summary>
        public static int ShouldPreempt(int incomingPriority, IReadOnlyList<BubbleSpec> live)
        {
            if (live is null || live.Count < MaxLive) return -1;
            int weakest = -1, weakestPrio = int.MaxValue;
            for (int i = 0; i < live.Count; i++)
                if (live[i].Priority < weakestPrio) { weakestPrio = live[i].Priority; weakest = i; }
            return incomingPriority > weakestPrio + 15 ? weakest : -1;
        }
    }
}
