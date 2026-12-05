namespace DeployOps.Server.Data.Entities;

public sealed class ProjectEntity
{
    public int Id { get; set; }
    public int HostId { get; set; }
    public HostEntity? Host { get; set; }

    public string Name { get; set; } = string.Empty;
    public string LocalPublishDir { get; set; } = string.Empty;
    public string RemoteWorkDir { get; set; } = string.Empty;
    public string? BoundServiceUnit { get; set; }

    /// <summary>
    /// JSON array of ExcludeRuleDto: [{ pattern: "*.db", enabled: true, isDefault: true }]
    /// </summary>
    public string ExcludeRulesJson { get; set; } = "[]";

    public bool CleanRemoteExtraFiles { get; set; }
    public bool BackupBeforeDeploy { get; set; }
    public string? BackupDir { get; set; }

    public bool BuildEnabled { get; set; }
    public bool CleanPublishDirBeforeBuild { get; set; }
    public string? BuildWorkingDir { get; set; }
    public string? BuildCommand { get; set; }

    public string? PreDeployHook { get; set; }
    public string? PostDeployHook { get; set; }

    /// <summary>
    /// JSON array of relative executable paths requiring chmod +x in addition to detected ELF binaries.
    /// </summary>
    public string ExecutablePathsJson { get; set; } = "[]";

    public string? HealthCheckUrl { get; set; }
    public int HealthCheckTimeoutSec { get; set; } = 30;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<DeploymentRunEntity> DeploymentRuns { get; set; } = new List<DeploymentRunEntity>();
}
