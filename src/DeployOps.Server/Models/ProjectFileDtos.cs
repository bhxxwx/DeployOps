namespace DeployOps.Server.Models;

public sealed record ProjectFileEntryDto(
    string Name,
    string RelativePath,
    bool IsDirectory,
    bool IsSymlink,
    long SizeBytes,
    long ModifiedAtUnix,
    string? Permissions,
    bool IsProtected);

public sealed record ProjectDirectoryListingDto(
    int ProjectId,
    string ProjectName,
    string RemoteRootDir,
    string CurrentRelativePath,
    bool RootExists,
    IReadOnlyList<ProjectFileEntryDto> Entries);

public sealed record ProjectFileContentDto(
    string RelativePath,
    string FileName,
    string FullPath,
    long SizeBytes,
    long ModifiedAtUnix,
    string? Permissions,
    bool IsProtected,
    bool IsBinary,
    bool IsTooLarge,
    bool IsEditable,
    string? NonEditableReason,
    string? Content);

public sealed record SaveProjectFileRequest(
    string RelativePath,
    string Content,
    bool RestartBoundService = false);

public sealed record SaveProjectFileResultDto(
    bool Success,
    string RelativePath,
    long SizeBytes,
    long ModifiedAtUnix,
    bool ServiceRestarted,
    string Message);

public sealed record CreateProjectFileEntryRequest(
    string? ParentRelativePath,
    string Name,
    bool IsDirectory,
    string? InitialContent = null);

public sealed record RenameProjectFileEntryRequest(
    string RelativePath,
    string NewName);

public sealed record ProjectFileActionResultDto(
    bool Success,
    string RelativePath,
    string Message);
