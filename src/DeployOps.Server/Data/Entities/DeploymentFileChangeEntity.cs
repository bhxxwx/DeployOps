namespace DeployOps.Server.Data.Entities;

public sealed class DeploymentFileChangeEntity
{
    public long Id { get; set; }
    public string RunId { get; set; } = string.Empty;
    public DeploymentRunEntity? Run { get; set; }

    public string RelativePath { get; set; } = string.Empty;
    public string ChangeType { get; set; } = string.Empty; // Added, Modified, Deleted
    public long FileSize { get; set; }
    public string? Sha256 { get; set; }
}
