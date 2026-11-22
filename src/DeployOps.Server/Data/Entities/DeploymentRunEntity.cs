namespace DeployOps.Server.Data.Entities;

public sealed class DeploymentRunEntity
{
    public string Id { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public ProjectEntity? Project { get; set; }

    public string TriggerType { get; set; } = "Manual";
    public string Status { get; set; } = "Pending"; // Running, Succeeded, Warning, Failed, Cancelled
    public string CurrentStage { get; set; } = "Pending";

    public bool IncludedLocalBuild { get; set; }
    public bool CleanedExtraFiles { get; set; }
    public string? BackupArchivePath { get; set; }

    public int AddedCount { get; set; }
    public int ModifiedCount { get; set; }
    public int DeletedCount { get; set; }
    public int UnchangedCount { get; set; }
    public int SkippedProtectedCount { get; set; }
    public long TransferredBytes { get; set; }

    public string? LogFilePath { get; set; }
    public string? SummaryLog { get; set; }
    public string? ErrorMessage { get; set; }

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }

    public ICollection<DeploymentFileChangeEntity> FileChanges { get; set; } = new List<DeploymentFileChangeEntity>();
}
