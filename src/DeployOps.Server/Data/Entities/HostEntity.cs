namespace DeployOps.Server.Data.Entities;

public static class HostAuthTypes
{
    public const string Password = "Password";
    public const string PrivateKeyText = "PrivateKeyText";
    public const string PrivateKeyFile = "PrivateKeyFile";
}

public sealed class HostEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public int Port { get; set; } = 22;
    public string Username { get; set; } = string.Empty;
    public string AuthType { get; set; } = HostAuthTypes.Password;

    public string? EncryptedPassword { get; set; }
    public string? EncryptedPrivateKey { get; set; }
    public string? PrivateKeyPath { get; set; }
    public string? EncryptedPassphrase { get; set; }

    public bool UseSudo { get; set; }
    public string? EncryptedSudoPassword { get; set; }

    public string? HostKeyFingerprint { get; set; }
    public string? LastKnownOsInfo { get; set; }
    public DateTimeOffset? LastProbedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ProjectEntity> Projects { get; set; } = new List<ProjectEntity>();
}
