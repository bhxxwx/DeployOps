namespace DeployOps.Server.Models;

public sealed record HostDto(
    int Id,
    string Name,
    string Address,
    int Port,
    string Username,
    string AuthType,
    bool HasPassword,
    bool HasPrivateKey,
    string? PrivateKeyPath,
    bool HasPassphrase,
    bool UseSudo,
    bool HasSudoPassword,
    string? HostKeyFingerprint,
    HostProbeResultDto? LastProbe,
    DateTimeOffset? LastProbedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SaveHostRequest(
    string Name,
    string Address,
    int Port,
    string Username,
    string AuthType,
    string? Password,
    bool ClearPassword,
    string? PrivateKeyText,
    bool ClearPrivateKey,
    string? PrivateKeyPath,
    string? Passphrase,
    bool ClearPassphrase,
    bool UseSudo,
    string? SudoPassword,
    bool ClearSudoPassword);

public sealed record HostProbeResultDto(
    bool SshConnected,
    bool SftpConnected,
    string? Fingerprint,
    string? OsPrettyName,
    string? KernelVersion,
    int? CpuCores,
    string? LoadAverage,
    long? MemoryTotalMb,
    long? MemoryUsedMb,
    string? DiskRootSummary,
    IReadOnlyList<string> DotnetRuntimes,
    bool HasPython3,
    bool HasTar,
    bool HasSystemctl,
    bool HasTmux,
    bool HasCurl,
    bool? SudoReady,
    string? SudoNote,
    DateTimeOffset ProbedAt);

public sealed record HostLiveMetricsDto(
    int HostId,
    double? CpuUsagePercent,
    int? CpuCores,
    string? LoadAverage,
    long? MemoryTotalBytes,
    long? MemoryUsedBytes,
    long? MemoryAvailableBytes,
    double? MemoryUsagePercent,
    long? SwapTotalBytes,
    long? SwapUsedBytes,
    double? SwapUsagePercent,
    DateTimeOffset CollectedAt);

public sealed record TrustFingerprintRequest(string Fingerprint);
