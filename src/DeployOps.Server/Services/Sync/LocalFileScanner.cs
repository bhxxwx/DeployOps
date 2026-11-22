using System.Collections.Concurrent;
using System.Security.Cryptography;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Sync;

public interface ILocalFileScanner
{
    Task<LocalScanResult> ScanAsync(
        string localPublishDir,
        ExcludeRuleMatcher matcher,
        IReadOnlySet<string> explicitExecutables,
        CancellationToken ct = default);
}

public sealed class LocalFileScanner : ILocalFileScanner
{
    private static readonly byte[] ElfMagic = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    public async Task<LocalScanResult> ScanAsync(
        string localPublishDir,
        ExcludeRuleMatcher matcher,
        IReadOnlySet<string> explicitExecutables,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(localPublishDir) || !Directory.Exists(localPublishDir))
        {
            throw new DeployOpsException("LOCAL_DIR_NOT_FOUND", $"本地发布目录不存在: {localPublishDir}");
        }

        var rootFull = Path.GetFullPath(localPublishDir);
        var toHash = new List<(string RelativePath, string FullPath, long Size)>();
        var protectedSkipped = new List<string>();

        WalkDirectory(rootFull, rootFull, matcher, toHash, protectedSkipped, ct);

        var results = new ConcurrentBag<LocalFileEntry>();
        var degree = Math.Clamp(Environment.ProcessorCount, 2, 8);

        await Parallel.ForEachAsync(
            toHash,
            new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = ct },
            async (item, token) =>
            {
                var (sha, isElf) = await ComputeSha256AndDetectElfAsync(item.FullPath, token);
                var isExec = isElf
                    || item.RelativePath.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                    || explicitExecutables.Contains(item.RelativePath);

                results.Add(new LocalFileEntry(
                    item.RelativePath,
                    item.FullPath,
                    item.Size,
                    sha,
                    isExec));
            });

        return new LocalScanResult(
            results.OrderBy(f => f.RelativePath, StringComparer.Ordinal).ToList(),
            protectedSkipped.OrderBy(p => p, StringComparer.Ordinal).ToList());
    }

    private static void WalkDirectory(
        string rootDir,
        string currentDir,
        ExcludeRuleMatcher matcher,
        List<(string RelativePath, string FullPath, long Size)> toHash,
        List<string> protectedSkipped,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (var subDir in Directory.EnumerateDirectories(currentDir))
        {
            var relDir = Path.GetRelativePath(rootDir, subDir).Replace('\\', '/');
            if (matcher.IsDirectoryExcluded(relDir))
            {
                protectedSkipped.Add(relDir + "/");
                continue;
            }

            WalkDirectory(rootDir, subDir, matcher, toHash, protectedSkipped, ct);
        }

        foreach (var filePath in Directory.EnumerateFiles(currentDir))
        {
            var relFile = PosixShellEscaper.ValidateRelativePath(Path.GetRelativePath(rootDir, filePath));
            if (matcher.IsFileExcluded(relFile))
            {
                protectedSkipped.Add(relFile);
                continue;
            }

            var info = new FileInfo(filePath);
            toHash.Add((relFile, filePath, info.Length));
        }
    }

    private static async Task<(string Sha256, bool IsElf)> ComputeSha256AndDetectElfAsync(string filePath, CancellationToken ct)
    {
        try
        {
            await using var fs = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 65536,
                useAsync: true);

            var header = new byte[4];
            var readHeader = await fs.ReadAsync(header.AsMemory(0, 4), ct);
            var isElf = readHeader == 4 && header.AsSpan().SequenceEqual(ElfMagic);

            fs.Position = 0;
            var hashBytes = await SHA256.HashDataAsync(fs, ct);
            return (Convert.ToHexStringLower(hashBytes), isElf);
        }
        catch (IOException ex)
        {
            throw new DeployOpsException("LOCAL_FILE_LOCKED", $"读取本地文件失败（可能正被占用）: {filePath} - {ex.Message}");
        }
    }
}
