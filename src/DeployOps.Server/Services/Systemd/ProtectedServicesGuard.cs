using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Systemd;

public static class ProtectedServicesGuard
{
    private static readonly HashSet<string> ExactProtected = new(StringComparer.OrdinalIgnoreCase)
    {
        "ssh",
        "sshd",
        "dbus",
        "dbus-broker",
        "networking",
        "networkmanager",
        "ufw",
        "polkit",
        "cron",
        "rsyslog",
        "containerd",
        "docker"
    };

    private static readonly string[] ProtectedPrefixes =
    [
        "systemd-",
        "getty@",
        "serial-getty@",
        "user@"
    ];

    public static bool IsProtected(string unitName)
    {
        var baseName = StripSuffix(unitName);
        if (ExactProtected.Contains(baseName))
        {
            return true;
        }

        return ProtectedPrefixes.Any(prefix => baseName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public static void EnsureActionAllowed(string unitName, string action, string? confirmServiceName)
    {
        var normalizedAction = action.Trim().ToLowerInvariant();
        if (normalizedAction is not ("stop" or "disable"))
        {
            return;
        }

        if (!IsProtected(unitName))
        {
            return;
        }

        var expected = PosixShellEscaper.ValidateUnitName(unitName);
        var expectedBare = StripSuffix(expected);
        var provided = confirmServiceName?.Trim();

        if (!string.Equals(provided, expected, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(provided, expectedBare, StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException(
                "PROTECTED_SERVICE_CONFIRMATION_REQUIRED",
                $"[{expected}] 属于关键系统服务！执行 {normalizedAction} 操作存在断连或系统故障风险，请手动输入服务名称确认。",
                409,
                new { unitName = expected, action = normalizedAction });
        }
    }

    public static void EnsureDeleteAllowed(string unitName)
    {
        var expected = PosixShellEscaper.ValidateUnitName(unitName);
        if (IsProtected(expected))
        {
            throw new DeployOpsException(
                "PROTECTED_SERVICE_DELETE_FORBIDDEN",
                $"[{expected}] 属于受保护的核心系统服务，禁止删除。",
                403,
                new { unitName = expected });
        }
    }

    private static string StripSuffix(string unitName)
    {
        var trimmed = unitName.Trim();
        return trimmed.EndsWith(".service", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^".service".Length]
            : trimmed;
    }
}
