using System.Globalization;
using OtaTool.Core.Models;

namespace OtaTool.Core.Protocols;

public static class ProtocolVersionFormatter
{
    public static bool IsKnown(byte version) => version is >= 1 and <= 254;

    public static string Format(byte version)
        => IsKnown(version)
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{version / 10}.{version % 10}")
            : "未知";

    public static string FormatWithPrefix(byte version)
        => IsKnown(version) ? $"v{Format(version)}" : "未知版本";

    public static string FormatMcuDirection(OtaTask task)
    {
        static string FormatVersion(string value) =>
            ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                ? McuAppImage.FormatVersion16(version) : "未知版本";

        var source = task.OldVersion == "0" ? "不限" : FormatVersion(task.OldVersion);
        return $"{source} → {FormatVersion(task.NewVersion)}";
    }

    public static string FormatRaw(string? version)
        => byte.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric)
            ? Format(numeric)
            : "未知";
}
