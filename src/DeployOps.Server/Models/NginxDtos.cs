namespace DeployOps.Server.Models;

public sealed record NginxConfigFileItemDto(
    string RelativePath,
    string FullPath,
    string Name,
    string Directory,
    string Category,
    bool IsSymlink,
    string? SymlinkTarget,
    bool IsSiteAvailable,
    bool? IsSiteEnabled,
    bool IsProtected,
    long SizeBytes,
    long ModifiedAtUnix,
    IReadOnlyList<string> ServerNames);

public sealed record NginxOverviewDto(
    bool Installed,
    string? Version,
    string? BinaryPath,
    string ConfigRoot,
    string ActiveState,
    string SubState,
    string UnitFileState,
    int? MainPid,
    int WorkerCount,
    bool HasApt,
    bool HasSystemd,
    bool? ConfigValid,
    string? ConfigTestOutput,
    IReadOnlyList<NginxConfigFileItemDto> Files,
    IReadOnlyList<string> LogFiles);

public sealed record NginxFileContentDto(
    string RelativePath,
    string FullPath,
    string Content,
    long SizeBytes,
    long ModifiedAtUnix,
    bool IsProtected,
    bool IsSiteAvailable,
    bool? IsSiteEnabled,
    int BackupCount);

public sealed record SaveNginxFileRequest(
    string RelativePath,
    string Content,
    bool ValidateBeforeApply = true,
    bool ReloadAfterSave = false);

public sealed record SaveNginxFileResultDto(
    bool Success,
    string RelativePath,
    string? BackupId,
    bool RolledBack,
    bool Validated,
    bool Reloaded,
    string Output,
    string Message,
    int? ErrorLine = null);

public sealed record CreateNginxFileRequest(
    string RelativePath,
    string TemplateKey = "blank",
    string? Domain = null,
    int? UpstreamPort = null,
    string? RootPath = null,
    bool EnableSite = false,
    bool ValidateBeforeApply = true,
    bool ReloadAfterSave = false);

public sealed record RenameNginxFileRequest(
    string OldRelativePath,
    string NewRelativePath,
    bool ValidateBeforeApply = true,
    bool ReloadAfterSave = false);

public sealed record ToggleNginxSiteRequest(
    string RelativePath,
    bool Enabled,
    bool ValidateBeforeApply = true,
    bool ReloadAfterToggle = true);

public sealed record NginxServiceActionRequest(
    string Action,
    bool Confirm = false);

public sealed record NginxCommandResultDto(
    bool Success,
    string CommandSummary,
    string Output,
    NginxOverviewDto? UpdatedOverview = null);

public sealed record NginxBackupItemDto(
    string BackupId,
    string RelativePath,
    string CreatedAtUtc,
    long SizeBytes);

public sealed record NginxBackupContentDto(
    string BackupId,
    string RelativePath,
    string Content);

public sealed record RestoreNginxBackupRequest(
    string RelativePath,
    string BackupId,
    bool ValidateBeforeApply = true,
    bool ReloadAfterRestore = false);

public sealed record NginxLogsResponseDto(
    string FileName,
    string FullPath,
    int LinesRequested,
    string Content);

public sealed record NginxFullDumpResponseDto(
    bool Success,
    string Content);
