#nullable enable
// 仙元抽奖 GameAction（2026-11-28 第 2 轮）。
//
// 为什么改成 GameAction（用户明确要求）：
//   STS2 的 GameAction 是「包裹玩家输入的 async task」（见 GameAction.cs 类注释），
//   抽奖本质就是玩家点按钮产生的一次输入 → 天然属于这一类，不该像原来那样在 UI 回调里
//   直接跑逻辑。改成动作后有四个直接好处：
//     1. 多人可同步 —— 主机入队后广播，客户端按 NetId 还原同一个动作；
//     2. 可回放 —— RecordableToReplay 默认 true，抽奖会进 replay；
//     3. 可单测 —— 动作是纯逻辑对象，构造参数齐全，不依赖 Godot 节点；
//     4. 结算顺序有保证 —— 走 ActionQueueSynchronizer，与出牌/用药水同一套队列。
//
// 参照模板：本体 DiscardPotionGameAction.cs / NetDiscardPotionGameAction.cs（最小完整范例），
// 以及赛尔号 SeerBossShopSpinAction.cs / NetSeerBossShopSpinAction.cs（同为抽奖类动作）。
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 抽奖动作。<paramref name="TenPull"/>=true 为十连（付 10 抽 11）。
/// 奖励发放全部在 ExecuteAction 内 await 完成 —— 这样"抽完"的语义是"奖已落袋"，
/// UI 读 <see cref="GuXianLottery.LastResult"/> 时数据一定已经是最终态。
/// </summary>
public sealed class GuXianLotteryAction : GameAction
{
    private readonly Player _player;
    private readonly bool _ten;
    private readonly bool _wasEnqueuedInCombat;

    public override ulong OwnerId => _player.NetId;

    /// <summary>
    /// 战斗内走 CombatPlayPhaseOnly（跟出牌/用药水同档，避免敌人回合中途结算）；
    /// 战斗外走 NonCombat（休息处/福地面板抽奖的常态）。
    /// </summary>
    public override GameActionType ActionType
        => _wasEnqueuedInCombat ? GameActionType.CombatPlayPhaseOnly : GameActionType.NonCombat;

    public bool TenPull => _ten;

    /// <summary>本次动作的最终结果文本（执行完毕后可读）。</summary>
    public string Result { get; private set; } = "";

    public GuXianLotteryAction(Player player, bool ten, bool wasEnqueuedInCombat)
    {
        _player = player;
        _ten = ten;
        _wasEnqueuedInCombat = wasEnqueuedInCombat;
    }

    protected override async Task ExecuteAction()
    {
        if (_player is null)
        {
            Cancel();
            return;
        }

        if (_ten) Result = await GuXianLottery.TenPullAsync(_player);
        else Result = await GuXianLottery.PullAsync(_player) ?? "▸ 仙元石不足 1 枚";

        GuXianLottery.LastResult = Result;
    }

    public override INetAction ToNetAction() => new NetGuXianLotteryAction
    {
        ten = _ten,
        wasEnqueuedInCombat = _wasEnqueuedInCombat,
    };

    public override string ToString()
        => "GuXianLotteryAction player " + _player.NetId + " ten " + _ten + " inCombat " + _wasEnqueuedInCombat;
}

/// <summary>
/// 抽奖动作的网络镜像。字段刻意只放两个 bool：奖池结果由执行方自己掷骰，
/// 不跨端传具体档位 —— 主机执行、客户端还原动作后各自按同一 RNG 走，
/// 与赛尔号 NetSeerBossShopSpinAction 传参式做法的区别是：我们不传结果，只传意图。
/// </summary>
public struct NetGuXianLotteryAction : INetAction, IPacketSerializable
{
    public bool ten;
    public bool wasEnqueuedInCombat;

    public GameAction ToGameAction(Player player) => new GuXianLotteryAction(player, ten, wasEnqueuedInCombat);

    public void Serialize(PacketWriter writer)
    {
        writer.WriteBool(ten);
        writer.WriteBool(wasEnqueuedInCombat);
    }

    public void Deserialize(PacketReader reader)
    {
        ten = reader.ReadBool();
        wasEnqueuedInCombat = reader.ReadBool();
    }

    public override string ToString()
        => "NetGuXianLotteryAction ten " + ten + " inCombat " + wasEnqueuedInCombat;
}