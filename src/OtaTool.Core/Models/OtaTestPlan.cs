using System.Text.Json.Serialization;
using OtaTool.Core.Execution;
using OtaTool.Core.Protocols;

namespace OtaTool.Core.Models;

public enum OtaTestPlanExecutionKind
{
    Forward,
    Reverse,
    Cycle,
}

public enum OtaTargetResolutionMode
{
    FixedIds,
    DynamicMatch,
}

public enum OtaTestPlanItemState
{
    NeedsReview,
    Preflighting,
    Ready,
    Running,
    Verifying,
    Succeeded,
    Failed,
    TimedOut,
    Cancelled,
    Skipped,
    PartiallySucceeded,
}

public enum OtaTestPlanState
{
    Draft,
    Preflighting,
    Ready,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

public sealed record OtaTestPlanTargetRule
{
    public TargetScope Scope { get; init; } = TargetScope.SpecifiedIds;

    public OtaTargetResolutionMode ResolutionMode { get; init; } = OtaTargetResolutionMode.FixedIds;

    /// <summary>Sync/Async 的固定目标，或动态匹配时允许使用的 Extender 范围。</summary>
    public IReadOnlyList<string> DeviceIds { get; init; } = [];

    /// <summary>Node 目标映射。新建动态任务保存已选 Node ID 作为候选范围；旧模板允许仅用 ExtenderId 表示全量动态范围。</summary>
    public IReadOnlyList<OtaExtenderTarget> ExtenderTargets { get; init; } = [];

    public int? NodeType { get; init; }
}

public sealed record OtaTestPlanPatchReference
{
    public string FilePath { get; init; } = string.Empty;

    public string Md5 { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;

    public byte? ManifestDeviceTypeCode { get; init; }

    public byte? ManifestOldVersion { get; init; }

    public byte? ManifestNewVersion { get; init; }

    /// <summary>Gateway 或 MCU 完整镜像内嵌的目标版本；预检仍校验实际镜像。</summary>
    public byte? FullImageTargetVersion { get; init; }
    public ushort? McuVersion16 { get; init; }
    public PackageKind PackageKind { get; init; }
    public DeviceType? PackageTarget { get; init; }

    public ushort? GetIpmFullImageVersion(DeviceType deviceType) => deviceType switch
    {
        DeviceType.Mcu when McuVersion16 is > 0 => McuVersion16,
        DeviceType.Gateway or DeviceType.Mcu when McuVersion16 is null && FullImageTargetVersion is >= 1 and <= 254 => FullImageTargetVersion,
        _ => null,
    };
}

public sealed record OtaTestPlanItemTemplate
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;

    public int Order { get; init; }

    public OtaMode Mode { get; init; }

    public string GatewayId { get; init; } = string.Empty;

    public DeviceType DeviceType { get; init; }

    public OtaTestPlanExecutionKind ExecutionKind { get; init; }

    public string OldVersion { get; init; } = string.Empty;

    public string NewVersion { get; init; } = string.Empty;

    public OtaTestPlanPatchReference ForwardPatch { get; init; } = new();

    public OtaTestPlanPatchReference? ReversePatch { get; init; }

    [JsonIgnore]
    public bool UsesMcuVersion16 => ForwardPatch.McuVersion16.HasValue || ReversePatch?.McuVersion16 is not null;

    [JsonIgnore]
    public bool UsesIpmFullImage => Mode == OtaMode.IPM && ForwardPatch.PackageKind == PackageKind.FullImage &&
        DeviceType is DeviceType.Mcu or DeviceType.Gateway;

    [JsonIgnore]
    public string OldVersionDisplay => UsesIpmFullImage && DeviceType == DeviceType.Mcu
        ? "不限"
        : ProtocolVersionFormatter.FormatRaw(OldVersion);

    [JsonIgnore]
    public string NewVersionDisplay => UsesMcuVersion16
        ? NewVersion
        : ProtocolVersionFormatter.FormatRaw(NewVersion);

    public OtaTestPlanTargetRule TargetRule { get; init; } = new();

    /// <summary>Node OTA 失败处理策略；旧历史缺少该字段时默认使用整批失败。</summary>
    public int NodeRetryCount { get; init; }

    public int CycleRounds { get; init; } = 1;

    public OtaCycleIntervalOptions? CycleInterval { get; init; }
}

public sealed record OtaTestPlanTemplate
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "未命名测试计划";

    public OtaMode Mode { get; init; }

    public string GatewayId { get; init; } = string.Empty;

    public bool ContinueOnFailure { get; init; }

    public int InterItemDelaySeconds { get; init; }

    public IReadOnlyList<OtaTestPlanItemTemplate> Items { get; init; } = [];
}

/// <summary>完成实时解析后固化的一项计划任务。</summary>
public sealed record OtaTestPlanPreparedItem(
    OtaTestPlanItemTemplate Template,
    OtaTask PrimaryTask,
    OtaTask? ReverseTask = null);
