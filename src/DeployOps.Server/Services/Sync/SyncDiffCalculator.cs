namespace DeployOps.Server.Services.Sync;

public static class SyncDiffCalculator
{
    public static SyncDiffResult Compute(
        int projectId,
        LocalScanResult local,
        RemoteScanResult remote,
        bool cleanRemoteExtraFiles)
    {
        var remoteMap = remote.Files.ToDictionary(f => f.RelativePath, StringComparer.Ordinal);
        var localPaths = new HashSet<string>(StringComparer.Ordinal);

        var added = new List<LocalFileEntry>();
        var modified = new List<LocalFileEntry>();
        var unchanged = new List<LocalFileEntry>();

        foreach (var localFile in local.Files)
        {
            localPaths.Add(localFile.RelativePath);
            if (!remoteMap.TryGetValue(localFile.RelativePath, out var remoteFile))
            {
                added.Add(localFile);
            }
            else if (!string.Equals(localFile.Sha256, remoteFile.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                modified.Add(localFile);
            }
            else
            {
                unchanged.Add(localFile);
            }
        }

        var extraRemote = remote.Files
            .Where(r => !localPaths.Contains(r.RelativePath))
            .OrderBy(r => r.RelativePath, StringComparer.Ordinal)
            .ToList();

        var deleted = cleanRemoteExtraFiles ? extraRemote : [];
        var extraIgnored = cleanRemoteExtraFiles ? [] : extraRemote;

        var protectedSkipped = local.ProtectedSkipped
            .Concat(remote.ProtectedSkipped)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var totalRawBytes = added.Sum(x => x.Size) + modified.Sum(x => x.Size);

        return new SyncDiffResult(
            projectId,
            remote.RemoteDirExists,
            cleanRemoteExtraFiles,
            added,
            modified,
            unchanged,
            deleted,
            extraIgnored,
            protectedSkipped,
            totalRawBytes);
    }
}
