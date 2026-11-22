namespace DeployOps.Server.Security;

public class DeployOpsException(string code, string message, int statusCode = 400, object? details = null)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public object? Details { get; } = details;
}

public sealed class HostKeyMismatchException(
    int hostId,
    string hostName,
    string expectedFingerprint,
    string actualFingerprint)
    : DeployOpsException(
        "HOST_KEY_MISMATCH",
        $"服务器 [{hostName}] 主机公钥指纹发生变更！预期: {expectedFingerprint}，实际: {actualFingerprint}。请核实是否存在中间人攻击或服务器重装后确认更新指纹。",
        409,
        new { hostId, hostName, expectedFingerprint, actualFingerprint })
{
    public int HostId { get; } = hostId;
    public string ExpectedFingerprint { get; } = expectedFingerprint;
    public string ActualFingerprint { get; } = actualFingerprint;
}

public sealed class DeploymentConflictException(string message)
    : DeployOpsException("DEPLOYMENT_LOCKED", message, 409);
