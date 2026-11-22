using DeployOps.Server.Models;

namespace DeployOps.Server.Services.Sync;

public sealed record LocalFileEntry(
    string RelativePath,
    string FullPath,
    long Size,
    string Sha256,
    bool IsExecutable);

public sealed record RemoteFileEntry(
    string RelativePath,
    long Size,
    string Sha256);

public sealed record LocalScanResult(
    IReadOnlyList<LocalFileEntry> Files,
    IReadOnlyList<string> ProtectedSkipped);

public sealed record RemoteScanResult(
    bool RemoteDirExists,
    IReadOnlyList<RemoteFileEntry> Files,
    IReadOnlyList<string> ProtectedSkipped);

public sealed record SyncDiffResult(
    int ProjectId,
    bool RemoteDirExists,
    bool CleanRemoteExtraFiles,
    IReadOnlyList<LocalFileEntry> Added,
    IReadOnlyList<LocalFileEntry> Modified,
    IReadOnlyList<LocalFileEntry> Unchanged,
    IReadOnlyList<RemoteFileEntry> Deleted,
    IReadOnlyList<RemoteFileEntry> ExtraRemoteIgnored,
    IReadOnlyList<string> ProtectedSkipped,
    long TotalUploadRawBytes)
{
    public SyncDiffPreviewDto ToPreviewDto()
    {
        var addedDtos = Added.Select(f => new DiffFileItemDto(f.RelativePath, "Added", f.Size, 0, f.IsExecutable)).ToList();
        var modifiedDtos = Modified.Select(f => new DiffFileItemDto(f.RelativePath, "Modified", f.Size, 0, f.IsExecutable)).ToList();
        var deletedDtos = Deleted.Select(f => new DiffFileItemDto(f.RelativePath, "Deleted", 0, f.Size, false)).ToList();
        var extraIgnoredDtos = ExtraRemoteIgnored.Select(f => new DiffFileItemDto(f.RelativePath, "ExtraRemoteIgnored", 0, f.Size, false)).ToList();
        var protectedDtos = ProtectedSkipped.Select(p => new DiffFileItemDto(p, "ProtectedSkipped", 0, 0, false)).ToList();

        return new SyncDiffPreviewDto(
            ProjectId,
            RemoteDirExists,
            CleanRemoteExtraFiles,
            addedDtos.Count,
            modifiedDtos.Count,
            deletedDtos.Count,
            Unchanged.Count,
            extraIgnoredDtos.Count,
            protectedDtos.Count,
            TotalUploadRawBytes,
            addedDtos,
            modifiedDtos,
            deletedDtos,
            extraIgnoredDtos,
            protectedDtos);
    }
}

public sealed record SyncTransferProgress(
    long UploadedBytes,
    long TotalArchiveBytes,
    double Percentage,
    double SpeedBytesPerSec);

public sealed record SyncExecutionResult(
    SyncDiffResult Diff,
    long ArchiveBytesTransferred,
    IReadOnlyList<string> ExecutablePathsSynced,
    IReadOnlyList<string> DeletedPaths);
