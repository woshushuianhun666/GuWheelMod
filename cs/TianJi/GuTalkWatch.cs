using System;

namespace GuWheelMod.TianJi
{
    /// <summary>
    /// 什么时候该主动开口（R1013）。
    ///
    /// 病根：纪事台词池里 18 类有 5 类（hurt / greed / idle / diary / legacy）**全树零调用者**
    /// ——写了 5 句好话，永远不会说。系统的「人味」不在话写得多好，而在**该说话的时候真的说了**：
    /// 血跌破一半他不吭声、你连着六个房间闷着走他也不吭声，那玩家只会觉得这是个记账插件。
    ///
    /// 这里只管「该不该说、说哪一档」，不管说什么（话在 GuSysLogVoice 池里）。
    /// 纯 C#、无 Godot，所以每条门槛都能被探针钉住。
    /// </summary>
    public sealed class GuTalkWatch
    {
        /// <summary>三档血线。跌破就报，一局每档只报一次（回血再掉不重复念，别当复读机）。</summary>
        public const float TierHalf = 0.50f;
        public const float TierLow = 0.30f;
        public const float TierEdge = 0.15f;

        /// <summary>连着走这么多个房间、一句非「进门」的话都没说 → 该自嘲一句了。</summary>
        public const int IdleRooms = 6;

        /// <summary>一天里拿东西到这个数 → 贪婪第一次提醒；到这个数 → 第二次（最后一次）。</summary>
        public const int GreedWarn = 3;
        public const int GreedHot = 5;

        private int _hpTier;
        private int _roomsSilent;
        private int _greedToday;
        private string _day = "";

        /// <summary>一局的血线档位（跨天不重置，跨局重置）。</summary>
        public int HpTier => _hpTier;

        /// <summary>连续没说话的房数（给面板/调试看）。</summary>
        public int RoomsSilent => _roomsSilent;

        /// <summary>今天拿了多少件东西。</summary>
        public int GreedToday => _greedToday;

        /// <summary>新开一局：血线档位重新数。</summary>
        public void ResetRun()
        {
            _hpTier = 0;
            _roomsSilent = 0;
            _greedToday = 0;
            _day = "";
        }

        /// <summary>日子换了：只清「今天贪了几件」，血线档位不动（命是一整局的事）。</summary>
        public void NewDay(string dayKey)
        {
            string k = dayKey ?? "";
            if (k == _day) return;
            _day = k;
            _greedToday = 0;
        }

        /// <summary>
        /// 血量比喂进来，返回这次「刚跌破第几档」（1=半血 2=三成 3=一成五），0=不用说话。
        /// 只认往下走：先跌破 3 档不会再把 1、2 档补报一遍（那是刷屏，不是关心）。
        /// </summary>
        public int CrossHp(float ratio)
        {
            if (float.IsNaN(ratio)) return 0;
            if (ratio < 0f) ratio = 0f;

            int t = ratio <= TierEdge ? 3
                  : ratio <= TierLow ? 2
                  : ratio <= TierHalf ? 1
                  : 0;
            if (t > _hpTier)
            {
                _hpTier = t;
                return t;
            }
            return 0;
        }

        /// <summary>过了一个房间。返回 true = 闷太久了，说一句。</summary>
        public bool RoomPassed()
        {
            _roomsSilent++;
            if (_roomsSilent < IdleRooms) return false;
            _roomsSilent = 0;
            return true;
        }

        /// <summary>刚刚说过话了（任何非「进门」的话都算），沉默计数清零。</summary>
        public void Talked()
        {
            _roomsSilent = 0;
        }

        /// <summary>
        /// 拿了一件东西 / 嗑了一瓶药。返回 GreedWarn 或 GreedHot 表示刚好踩到门槛，0 = 不用说。
        /// 药水不计入贪婪（救命不算贪）；同一天只在两个点各说一次。
        /// </summary>
        public int OnPicked(bool potion)
        {
            if (potion) return 0;
            _greedToday++;
            if (_greedToday == GreedHot) return GreedHot;
            if (_greedToday == GreedWarn) return GreedWarn;
            return 0;
        }
    }
}
