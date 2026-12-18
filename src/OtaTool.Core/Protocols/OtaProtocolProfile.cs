using OtaTool.Core.Models;

namespace OtaTool.Core.Protocols;

public interface IOtaProtocolProfile
{
    OtaMode Mode { get; }

    IReadOnlySet<DeviceType> SupportedDeviceTypes { get; }

    bool SupportsGatewayStatusPolling { get; }

    bool SupportsStartAck => Mode == OtaMode.EcoLink;

    bool SupportsBroadcastTime { get; }

    bool SupportsLogAnalysis { get; }

    Task<OtaTaskResult> StartAsync(OtaTask task, CancellationToken cancellationToken);
}

public abstract class OtaProtocolProfile : IOtaProtocolProfile
{
    public abstract OtaMode Mode { get; }

    public abstract IReadOnlySet<DeviceType> SupportedDeviceTypes { get; }

    public abstract bool SupportsGatewayStatusPolling { get; }

    public virtual bool SupportsStartAck => Mode == OtaMode.EcoLink;

    public abstract bool SupportsBroadcastTime { get; }

    public abstract bool SupportsLogAnalysis { get; }

    public virtual Task<OtaTaskResult> StartAsync(OtaTask task, CancellationToken cancellationToken)
    {
        var validation = OtaTaskValidator.Validate(task, this);
        if (!validation.IsValid)
        {
            return Task.FromResult(new OtaTaskResult(OtaTaskState.Failed, validation.Message, DateTimeOffset.Now));
        }

        return Task.FromResult(new OtaTaskResult(
            OtaTaskState.Ready,
            "任务参数已验证，等待 MQTT 协议适配器发送升级请求。",
            DateTimeOffset.Now));
    }
}

public sealed class TraditionalProtocolProfile : OtaProtocolProfile
{
    private static readonly IReadOnlySet<DeviceType> DeviceTypes = new HashSet<DeviceType>
    {
        DeviceType.Gateway,
        DeviceType.Sync,
    };

    public override OtaMode Mode => OtaMode.Traditional;

    public override IReadOnlySet<DeviceType> SupportedDeviceTypes => DeviceTypes;

    public override bool SupportsGatewayStatusPolling => false;

    public override bool SupportsBroadcastTime => false;

    public override bool SupportsLogAnalysis => false;
}

public sealed class EcoLinkProtocolProfile : OtaProtocolProfile
{
    private static readonly IReadOnlySet<DeviceType> DeviceTypes = new HashSet<DeviceType>
    {
        DeviceType.Gateway,
        DeviceType.Sync,
        DeviceType.Async,
        DeviceType.Node,
    };

    public override OtaMode Mode => OtaMode.EcoLink;

    public override IReadOnlySet<DeviceType> SupportedDeviceTypes => DeviceTypes;

    public override bool SupportsGatewayStatusPolling => true;

    public override bool SupportsBroadcastTime => true;

    public override bool SupportsLogAnalysis => true;
}

public sealed record OtaTaskValidationResult(bool IsValid, string Message)
{
    public static OtaTaskValidationResult Success() => new(true, "任务参数合法。");

    public static OtaTaskValidationResult Failure(string message) => new(false, message);
}

public static class OtaTaskValidator
{
    // MCU 全包的版本为 4/4/8 位编码。其他设备保留单字节版本，0 和 255 不可用。
    internal static bool AreVersionsInRange(bool isMcuFullImage, ushort oldVersion, ushort newVersion) =>
        isMcuFullImage
            ? newVersion > 0
            : oldVersion is >= 1 and <= 254 && newVersion is >= 1 and <= 254;

    internal static bool TryGetVersions(OtaTask task, out ushort oldVersion, out ushort newVersion)
    {
        newVersion = 0;
        return ushort.TryParse(task.OldVersion, out oldVersion) &&
               ushort.TryParse(task.NewVersion, out newVersion) &&
               AreVersionsInRange(IpmProtocolProfile.IsMcuFullImage(task), oldVersion, newVersion);
    }

    public static OtaTaskValidationResult Validate(OtaTask task, IOtaProtocolProfile profile)
    {
        if (OtaProtocolProfiles.ValidateIpmContract(task) is { } contractError)
            return OtaTaskValidationResult.Failure(contractError);
        if (task.Mode != profile.Mode)
        {
            return OtaTaskValidationResult.Failure("任务模式与协议适配器不一致。");
        }

        if (!profile.SupportedDeviceTypes.Contains(task.DeviceType))
        {
            return OtaTaskValidationResult.Failure($"{profile.Mode} 模式不支持 {task.DeviceType} 升级。");
        }

        if (!TryGetVersions(task, out var oldVersion, out var newVersion))
        {
            return OtaTaskValidationResult.Failure(IpmProtocolProfile.IsMcuFullImage(task)
                ? "MCU 全包的目标版本必须为非零的 16 位版本。"
                : "旧版本和新版本必须为 1～254 的整数。");
        }

        if (oldVersion == newVersion)
        {
            return OtaTaskValidationResult.Failure("旧版本和新版本不能相同。");
        }

        if (task.Timeout <= TimeSpan.Zero)
        {
            return OtaTaskValidationResult.Failure("超时时间必须大于 0。");
        }

        if (task.Target.Scope == TargetScope.SpecifiedIds && task.Target.DeviceIds.Count == 0)
        {
            return OtaTaskValidationResult.Failure("定向升级必须填写至少一个目标 ID。");
        }

        if (task.Target.Scope == TargetScope.Broadcast && task.Target.DeviceIds.Count != 0)
        {
            return OtaTaskValidationResult.Failure("广播升级不得填写目标 ID。");
        }

        if (task.Mode == OtaMode.EcoLink && task.DeviceType == DeviceType.Async
            && task.Target.Scope != TargetScope.SpecifiedIds)
        {
            return OtaTaskValidationResult.Failure("EcoLink 拓展器-异步升级必须填写目标 ID，不支持广播。");
        }

        if (task.DeviceType is DeviceType.Sync or DeviceType.Async
            && task.Target.Scope == TargetScope.SpecifiedIds
            && task.Target.DeviceIds.Count > 16)
        {
            return OtaTaskValidationResult.Failure("Sync / Async 定向升级最多允许 16 个 Extender ID。");
        }

        if (task.DeviceType == DeviceType.Node)
        {
            if (task.Mode != OtaMode.EcoLink)
            {
                return OtaTaskValidationResult.Failure("传统模式不支持节点升级。");
            }
            if (task.NodeType is not (>= 4 and <= 63))
            {
                return OtaTaskValidationResult.Failure("Node OTA 必须填写 4～63 的 node_type。");
            }
            if (task.NodeRetryCount is not (0 or 1))
            {
                return OtaTaskValidationResult.Failure("Node OTA 重试次数只能是数字 0 或 1。");
            }
            if (task.ExtenderTargets.Count is < 1 or > 16)
            {
                return OtaTaskValidationResult.Failure("Node OTA 必须配置 1～16 个 Extender 目标。");
            }
            var extenderIds = new HashSet<uint>();
            var totalNodeCount = 0;
            foreach (var target in task.ExtenderTargets)
            {
                if (!uint.TryParse(target.ExtenderId, out var extenderId) ||
                    extenderId == 0 ||
                    !extenderIds.Add(extenderId))
                {
                    return OtaTaskValidationResult.Failure("Node OTA 的 Extender ID 必须为唯一正整数。");
                }
                if (target.NodeIds.Count == 0)
                {
                    return OtaTaskValidationResult.Failure("每个 Node OTA Extender 必须至少配置一个 Node ID。");
                }
                var nodeIds = new HashSet<ushort>();
                foreach (var nodeId in target.NodeIds)
                {
                    if (!ushort.TryParse(nodeId, out var numericNodeId) || numericNodeId == 0 || !nodeIds.Add(numericNodeId))
                    {
                        return OtaTaskValidationResult.Failure("Node ID 必须为 1～65535 的唯一整数。");
                    }
                }
                totalNodeCount += nodeIds.Count;
            }
            if (totalNodeCount > 256)
            {
                return OtaTaskValidationResult.Failure("单个 Node OTA 任务最多允许 256 个 Node。");
            }
        }
        else if (task.NodeRetryCount != 0)
        {
            return OtaTaskValidationResult.Failure("非 Node 任务不能启用 Node 失败隔离重试。");
        }

        if (string.IsNullOrWhiteSpace(task.PatchPath) || !File.Exists(task.PatchPath))
        {
            return OtaTaskValidationResult.Failure("未选择有效 Patch 文件。");
        }

        if (!string.IsNullOrWhiteSpace(task.PatchUrl)
            && OtaMessageCodec.ValidateGatewayPatchUrl(task.PatchUrl) is { } patchUrlError)
        {
            return OtaTaskValidationResult.Failure(patchUrlError);
        }

        if (task.Mode == OtaMode.IPM)
        {
            try
            {
                var package = task.PackageKind == PackageKind.FullImage
                    ? IpmPackageMetadata.ValidateForCatalog(task.PatchPath)
                    : IpmPackageMetadata.Validate(task.PatchPath, task.DeviceType, task.PackageKind, newVersion);
                if (package.DeviceType != task.DeviceType || package.PackageKind != task.PackageKind ||
                    task.PackageMetadata is null ||
                    !task.PackageMetadata.Sha256.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                    return OtaTaskValidationResult.Failure("任务包记录与当前导入文件不一致。");
                if (task.DeviceType == DeviceType.Mcu && (!package.UsesMcuVersion16 || package.Version != newVersion))
                    return OtaTaskValidationResult.Failure("当前 MCU 空口升级要求 16 KiB UBoot 的完整 mcu.bin，且 IPMA 版本与任务目标一致。");
                if (task.DeviceType == DeviceType.Sync && package.Length > PatchCapacityPolicy.IpmSyncPatchLimit)
                    return OtaTaskValidationResult.Failure("IPM 同步差分包超过 44 KiB，将覆盖 MCU 升级日志区。");
                if (!package.Md5.Equals(task.PatchMd5, StringComparison.OrdinalIgnoreCase) ||
                    !package.Sha256.Equals(task.PatchSha256, StringComparison.OrdinalIgnoreCase))
                    return OtaTaskValidationResult.Failure("任务哈希与 IPM 包清单不一致。");
            }
            catch (Exception exception) { return OtaTaskValidationResult.Failure(exception.Message); }
        }
        var patchLength = new FileInfo(task.PatchPath).Length;
        var capacity = PatchCapacityPolicy.Check(task.DeviceType, patchLength, task.CapacityLimits, task.NodeType);
        return capacity.IsAllowed ? OtaTaskValidationResult.Success() : OtaTaskValidationResult.Failure(capacity.Message);
    }
}
