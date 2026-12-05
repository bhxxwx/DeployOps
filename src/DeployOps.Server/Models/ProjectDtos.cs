namespace DeployOps.Server.Models;

public sealed record ExcludeRuleDto(
    string Pattern,
    bool Enabled,
    bool IsDefault = false);

public sealed record ProjectDto(
    int Id,
    int HostId,
    string HostName,
    string Name,
    string LocalPublishDir,
    string RemoteWorkDir,
    string? BoundServiceUnit,
    IReadOnlyList<ExcludeRuleDto> ExcludeRules,
    bool CleanRemoteExtraFiles,
    bool BackupBeforeDeploy,
    string? BackupDir,
    bool BuildEnabled,
    bool CleanPublishDirBeforeBuild,
    string? BuildWorkingDir,
    string? BuildCommand,
    string? PreDeployHook,
    string? PostDeployHook,
    IReadOnlyList<string> ExecutablePaths,
    string? HealthCheckUrl,
    int HealthCheckTimeoutSec,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DeploymentRunSummaryDto? LastDeployment);

public sealed record SaveProjectRequest(
    int HostId,
    string Name,
    string LocalPublishDir,
    string RemoteWorkDir,
    string? BoundServiceUnit,
    IReadOnlyList<ExcludeRuleDto> ExcludeRules,
    bool CleanRemoteExtraFiles,
    bool BackupBeforeDeploy,
    string? BackupDir,
    bool BuildEnabled,
    string? BuildWorkingDir,
    string? BuildCommand,
    string? PreDeployHook,
    string? PostDeployHook,
    IReadOnlyList<string>? ExecutablePaths,
    string? HealthCheckUrl,
    int HealthCheckTimeoutSec,
    bool CleanPublishDirBeforeBuild = false);
