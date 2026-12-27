// 路线 B · #195 联机快照消息契约（编译级骨架，未接 NetService 发送 / 注册处理器）。
//
// 取证（decomp R547，R560 复核）：
//   · 模组 INetMessage 子类经 ReflectionHelper.GetSubtypesInMods<INetMessage>() 自动进
//     MessageTypes 类型 ID 表，不依赖源生成器扫描模组程序集；ModTypes 来自
//     ModManager.GetLoadedMods().assemblies.GetTypes()。
//   · 反序列化 NetMessageBus.TryDeserializeMessage：首字节 id → MessageTypes.TryGetMessageType
//     → Activator.CreateInstance(type) 无参构造 → Deserialize。
//   · 约束：类型须非抽象、有无参可构造（record struct 默认满足）。
//
// 现状边界：本类只定义数据包结构。主机推送、随从 RegisterMessageHandler 处理器仍待
// 联机联调（NetService 句柄时机、两端同版本 schema 对齐），当前不写未接通的发送/注册代码。
#nullable enable
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>主机 → 随从 原子快照数据包（#195 骨架，未接通网络发送）。</summary>
public record struct GuAtomSnapshotMessage : INetMessage, IPacketSerializable
{
    /// <summary>仅主机回声；快照定向推送，不广播。</summary>
    public bool ShouldBroadcast => false;

    /// <summary>快照需可靠送达，不走不可靠通道。</summary>
    public NetTransferMode Mode => NetTransferMode.Reliable;

    public LogLevel LogLevel => LogLevel.VeryDebug;

    /// <summary>连接有效缓冲期内缓冲消息。</summary>
    public bool ShouldBuffer => true;

    /// <summary>主机本局 seed，随从侧快照闸门校验。</summary>
    public string RunSeed;

    /// <summary>目录版本，不符则丢弃包、回退确定性重放。</summary>
    public string CatalogVersion;

    /// <summary>绑定表序列化 JSON（遗物 → 原子组合 / 参数 / 原型 / 档位 / BP）。</summary>
    public string RelicsJson;

    public void Serialize(PacketWriter writer)
    {
        writer.WriteString(RunSeed ?? "");
        writer.WriteString(CatalogVersion ?? "");
        writer.WriteString(RelicsJson ?? "");
    }

    public void Deserialize(PacketReader reader)
    {
        RunSeed = reader.ReadString() ?? "";
        CatalogVersion = reader.ReadString() ?? "";
        RelicsJson = reader.ReadString() ?? "";
    }
}
