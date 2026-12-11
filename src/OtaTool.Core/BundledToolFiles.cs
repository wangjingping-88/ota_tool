using System.Security.Cryptography;

namespace OtaTool.Core;

public static class BundledToolFiles
{
    private static readonly Lazy<string> Generator = new(() => Extract("bsdiff_cmd.exe"));
    private static readonly Lazy<string> Verifier = new(() => Extract("partition_patch_verify.exe"));
    private static readonly Lazy<string> Analyzer = new(() => Extract("analyze_ota_logs.py"));

    public static string PatchGenerator => Generator.Value;
    public static string PatchVerifier => Verifier.Value;
    public static string LogAnalyzer => Analyzer.Value;

    private static string Extract(string name)
    {
        var assembly = typeof(BundledToolFiles).Assembly;
        using var resource = assembly.GetManifestResourceStream($"OtaTool.Tools.{name}")
            ?? throw new InvalidOperationException($"发布文件缺少内置组件 {name}。");
        var hash = Convert.ToHexString(SHA256.HashData(resource));
        var directory = Path.Combine(Path.GetTempPath(),
            "OtaTool", "bundled-tools", hash);
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, name);
        if (name == "partition_patch_verify.exe")
        {
            using var notices = assembly.GetManifestResourceStream("OtaTool.Tools.partition_patch_verify.md")
                ?? throw new InvalidOperationException("发布文件缺少验证工具许可。");
            WriteResource(notices, Path.Combine(directory, "partition_patch_verify.md"));
        }
        WriteResource(resource, destination, hash);
        return destination;
    }

    private static void WriteResource(Stream resource, string destination, string? hash = null)
    {
        resource.Position = 0;
        hash ??= Convert.ToHexString(SHA256.HashData(resource));
        if (File.Exists(destination))
        {
            using var existing = File.OpenRead(destination);
            if (Convert.ToHexString(SHA256.HashData(existing)) == hash) return;
        }
        var tempPath = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            resource.Position = 0;
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                resource.CopyTo(output);
            try
            {
                File.Move(tempPath, destination, overwrite: true);
            }
            catch (IOException) when (File.Exists(destination))
            {
                using var existing = File.OpenRead(destination);
                if (Convert.ToHexString(SHA256.HashData(existing)) != hash) throw;
            }
        }
        finally
        {
            File.Delete(tempPath);
        }
    }
}
