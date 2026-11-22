namespace DeployOps.Server.Models;

public sealed record DiffFileItemDto(
    string RelativePath,
    string ChangeType, // Added, Modified, Deleted, Unchanged, ExtraRemoteIgnored, ProtectedSkipped
    long LocalSize,
    long RemoteSize,
    bool IsExecutable);

public sealed record SyncDiffPreviewDto(
    int ProjectId,
    bool RemoteDirExists,
    bool CleanRemoteExtraFiles,
    int AddedCount,
    int ModifiedCount,
    int DeletedCount,
    int UnchangedCount,
    int ExtraRemoteIgnoredCount,
    int ProtectedSkippedCount,
    long TotalUploadRawBytes,
    IReadOnlyList<DiffFileItemDto> Added,
    IReadOnlyList<DiffFileItemDto> Modified,
    IReadOnlyList<DiffFileItemDto> Deleted,
    IReadOnlyList<DiffFileItemDto> ExtraRemoteIgnored,
    IReadOnlyList<DiffFileItemDto> ProtectedSkipped);

public sealed record StartDeployRequest(
    bool? RunLocalBuild = null,
    bool? CreateBackup = null,
    bool ConfirmCleanExtraFiles = false);

public sealed record StartDeployResponse(string RunId);

public sealed record DeploymentRunSummaryDto(
    string Id,
    int ProjectId,
    string ProjectName,
    int HostId,
    string HostName,
    string? BoundServiceUnit,
    string TriggerType,
    string Status,
    string CurrentStage,
    bool IncludedLocalBuild,
    bool CleanedExtraFiles,
    string? BackupArchivePath,
    int AddedCount,
    int ModifiedCount,
    int DeletedCount,
    int UnchangedCount,
    int SkippedProtectedCount,
    long TransferredBytes,
    string? ErrorMessage,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt);

public sealed record DeploymentFileChangeDto(
    long Id,
    string RelativePath,
    string ChangeType,
    long FileSize,
    string? Sha256);

public sealed record DeploymentRunDetailDto(
    DeploymentRunSummaryDto Run,
    string? SummaryLog,
    IReadOnlyList<DeploymentFileChangeDto> FileChanges);
