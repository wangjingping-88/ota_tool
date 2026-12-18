using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace OtaTool.Core.Models;

public sealed record McuAppImage(ushort Version, string? DeviceId, ushort? HardwareRevision,
    uint LinkAddress, uint ImageCrc32, uint PackageCrc32, byte[] AppBytes, bool UsesVersion16 = false)
{
    public static string FormatVersion16(ushort version) => $"v{version >> 12}.{(version >> 8) & 0xF}.{version & 0xFF}";

    public static bool TryGetGatewayVersion(string? version, out ushort value)
    {
        value = 0;
        var text = version?.Trim();
        if (text?.StartsWith('v') == true) text = text[1..];
        if (text?.Split('.') is not [var majorText, var minorText, var revisionText] ||
            !byte.TryParse(majorText, NumberStyles.None, CultureInfo.InvariantCulture, out var major) || major > 15 ||
            !byte.TryParse(minorText, NumberStyles.None, CultureInfo.InvariantCulture, out var minor) || minor > 15 ||
            !byte.TryParse(revisionText, NumberStyles.None, CultureInfo.InvariantCulture, out var revision))
            return false;

        value = (ushort)((major << 12) | (minor << 8) | revision);
        return value != 0;
    }
}

/// <summary>读取并校验含 UBoot 的 IPM MCU 完整固件。</summary>
public static class McuAppImageReader
{
    public const int UbootSize = 0x8000;
    public const int HeaderSize = 64;
    public const int VectorOffset = 0x200;
    public const string DeviceId = "IPM_GD32L233";
    private const int Version16AppOffset = 0x4000;
    private const int SegmentHeaderOffset = 0x10;
    private const int SegmentCrcOffset = 0x1C;
    private const int SegmentMinSize = 0x100;
    internal const int Version16ProbeLength = Version16AppOffset + SegmentHeaderOffset + 4;

    internal static bool HasVersion16Marker(ReadOnlySpan<byte> image) =>
        (image.Length >= SegmentHeaderOffset + 4 &&
         (image[SegmentHeaderOffset..].StartsWith("IPMU"u8) || image[SegmentHeaderOffset..].StartsWith("IPMA"u8))) ||
        (image.Length >= Version16ProbeLength && image[(Version16AppOffset + SegmentHeaderOffset)..].StartsWith("IPMA"u8));

    public static McuAppImage Read(string path)
    {
        if (!Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("MCU 仅接受 .bin 镜像。");
        if (new FileInfo(path).Length > PatchCapacityPolicy.McuImageLimit)
            throw new InvalidDataException("MCU 完整固件不能超过 256 KiB。");
        return Parse(File.ReadAllBytes(path));
    }

    public static McuAppImage Parse(ReadOnlySpan<byte> source)
    {
        if (HasVersion16Marker(source)) return ParseVersion16Image(source);

        if (source.Length is < 0xA000 or > (int)PatchCapacityPolicy.McuImageLimit)
            throw new InvalidDataException("MCU 完整固件长度必须为 40960～262144 字节。");
        var identity = IpmImageIdentity.Parse(source);
        if (identity.DeviceTypeCode != IpmImageIdentity.Mcu)
            throw new InvalidDataException("MCU 完整固件的 IPM 类型必须为 3。");
        if (source.Length is < UbootSize + VectorOffset + 8 or > (int)PatchCapacityPolicy.McuImageLimit ||
            !source[UbootSize..].StartsWith("IPMAPP01"u8))
            throw new InvalidDataException("MCU 需要包含 UBoot 的完整固件，APP 信息头必须位于文件偏移 0x8000。");
        ValidateVectors(source, IpmPackageMetadata.FirmwareAddress, 0, UbootSize);
        var app = source[UbootSize..];
        if (app.Length is < VectorOffset + 8 or > (int)PatchCapacityPolicy.McuAppImageLimit)
            throw new InvalidDataException("MCU APP 长度必须为 520～229376 字节（224 KiB）。");
        if (U16(app, 8) != 1 || U16(app, 10) != HeaderSize)
            throw new InvalidDataException("MCU 信息头格式或长度不受支持。");
        if (Crc32(app[..60]) != U32(app, 60))
            throw new InvalidDataException("MCU 信息头 CRC32 校验失败。");
        var version = U32(app, 12);
        if (version is < 1 or > 254)
            throw new InvalidDataException("MCU 内嵌软件版本必须为 1～254。");
        if (version != identity.Version)
            throw new InvalidDataException("MCU 统一标识版本与 APP 信息头版本不一致。");
        Span<byte> expectedId = stackalloc byte[16];
        expectedId.Clear();
        Encoding.ASCII.GetBytes(DeviceId, expectedId);
        if (!app.Slice(16, 16).SequenceEqual(expectedId) || U16(app, 48) != 1)
            throw new InvalidDataException("MCU 设备标识或硬件版本不匹配，要求 IPM_GD32L233 / 硬件版本 1。");
        if (U32(app, 32) != IpmPackageMetadata.AppAddress || U32(app, 36) != VectorOffset)
            throw new InvalidDataException("MCU APP 地址必须为 0x08008000，向量偏移必须为 0x200。");
        if (U32(app, 40) != app.Length)
            throw new InvalidDataException("MCU 信息头中的镜像长度与 APP 文件长度不一致。");
        if (U16(app, 50) is < 1 or > 2 || U32(app, 52) != 0 || U32(app, 56) != 0)
            throw new InvalidDataException("MCU 引导接口版本或保留字段不受支持。");
        if (app.Slice(HeaderSize, VectorOffset - HeaderSize).IndexOfAnyExcept((byte)0xFF) >= 0)
            throw new InvalidDataException("MCU 信息头后的预留区域必须填充 0xFF。");
        var crc = U32(app, 44);
        if (Crc32(app[HeaderSize..]) != crc)
            throw new InvalidDataException("MCU APP CRC32 校验失败。");
        ValidateVectors(app, IpmPackageMetadata.AppAddress, VectorOffset, app.Length);
        return new McuAppImage((byte)version, DeviceId, 1, IpmPackageMetadata.FirmwareAddress,
            crc, Crc32(source), app.ToArray());
    }

    private static McuAppImage ParseVersion16Image(ReadOnlySpan<byte> source)
    {
        if (source.Length is < Version16AppOffset + SegmentMinSize or > (int)PatchCapacityPolicy.McuImageLimit ||
            !source[SegmentHeaderOffset..].StartsWith("IPMU"u8))
            throw new InvalidDataException("请导入含 UBoot 和 APP 的 MCU 完整包 mcu.bin。");

        var boot = source[..Version16AppOffset];
        var app = source[Version16AppOffset..];
        var bootLength = ValidateSegment(boot, "IPMU"u8, "UBoot", IpmPackageMetadata.FirmwareAddress);
        var appLength = ValidateSegment(app, "IPMA"u8, "APP", IpmPackageMetadata.FirmwareAddress + Version16AppOffset);
        if (appLength != app.Length || boot[bootLength..].IndexOfAnyExcept((byte)0xFF) >= 0)
            throw new InvalidDataException("MCU 完整包的 APP 长度或 UBoot 填充区与镜像格式不一致。");
        if (U32(boot, 0x20) != 0xFFFFFFFE)
            throw new InvalidDataException("MCU 完整包的引导搬运状态必须为待安装（0xFFFFFFFE）。");

        return new McuAppImage((ushort)U32(app, 0x14), null, null, IpmPackageMetadata.FirmwareAddress,
            U32(app, SegmentCrcOffset), Crc32(source), app.ToArray(), UsesVersion16: true);
    }

    private static int ValidateSegment(ReadOnlySpan<byte> segment, ReadOnlySpan<byte> magic, string name, uint address)
    {
        if (!segment[SegmentHeaderOffset..].StartsWith(magic))
            throw new InvalidDataException($"MCU {name} 段缺少镜像信息头。");
        var length = U32(segment, 0x18);
        if (length < SegmentMinSize || length > segment.Length || U32(segment, 0x14) > ushort.MaxValue)
            throw new InvalidDataException($"MCU {name} 段的声明长度或 16 位版本无效。");
        if (Crc32(segment[..(int)length], zeroSegmentCrc: true) != U32(segment, SegmentCrcOffset))
            throw new InvalidDataException($"MCU {name} 段 CRC32 校验失败。");
        ValidateVectors(segment, address, 0, (int)length, SegmentMinSize);
        return (int)length;
    }

    private static void ValidateVectors(ReadOnlySpan<byte> image, uint address, int vectorOffset, int length, int entryMinOffset = 0)
    {
        var stack = U32(image, vectorOffset);
        var reset = U32(image, vectorOffset + 4);
        if (stack <= 0x20000000 || stack > 0x20008000 || (stack & 7) != 0 || (reset & 1) == 0 ||
            (reset & ~1U) < address + vectorOffset + entryMinOffset || (reset & ~1U) >= address + length)
            throw new InvalidDataException("MCU 镜像向量无效，请核对 SRAM 栈地址、Thumb 入口与链接范围。");
    }

    private static ushort U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

    private static uint Crc32(ReadOnlySpan<byte> bytes, bool zeroSegmentCrc = false)
    {
        uint crc = 0xFFFFFFFF;
        for (var i = 0; i < bytes.Length; i++)
        {
            crc ^= zeroSegmentCrc && i is >= SegmentCrcOffset and < SegmentCrcOffset + 4 ? 0U : bytes[i];
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320U);
        }
        return crc ^ 0xFFFFFFFF;
    }
}
