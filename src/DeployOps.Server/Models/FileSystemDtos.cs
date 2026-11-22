namespace DeployOps.Server.Models;

public sealed record FileSystemEntryDto(
    string Name,
    string FullPath,
    bool IsDirectory,
    bool HasSubdirectories);

public sealed record FileSystemBrowseResponseDto(
    string? CurrentPath,
    string? ParentPath,
    IReadOnlyList<FileSystemEntryDto> Entries);

public sealed record ValidateLocalPathRequest(string Path);

public sealed record ValidateLocalPathResponseDto(
    bool Exists,
    bool IsDirectory,
    int FileCountHint,
    string? Message);
