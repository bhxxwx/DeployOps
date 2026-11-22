using DeployOps.Server.Data.Entities;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Renci.SshNet;

namespace DeployOps.Server.Services.Pipeline;

public sealed record HealthCheckOutcome(bool Healthy, string Summary);

public interface IHealthCheckService
{
    Task<HealthCheckOutcome> VerifyAsync(
        SshClient ssh,
        HostEntity host,
        string? boundServiceUnit,
        string? healthCheckUrl,
        int timeoutSeconds,
        Action<string, string> onLog,
        SecretScrubber scrubber,
        CancellationToken ct = default);
}

public sealed class HealthCheckService(IRemoteCommandExecutor executor) : IHealthCheckService
{
    public async Task<HealthCheckOutcome> VerifyAsync(
        SshClient ssh,
        HostEntity host,
        string? boundServiceUnit,
        string? healthCheckUrl,
        int timeoutSeconds,
        Action<string, string> onLog,
        SecretScrubber scrubber,
        CancellationToken ct = default)
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 300));
        var deadline = DateTimeOffset.UtcNow + timeout;

        if (!string.IsNullOrWhiteSpace(boundServiceUnit))
        {
            var validUnit = PosixShellEscaper.ValidateUnitName(boundServiceUnit);
            var escapedUnit = PosixShellEscaper.Escape(validUnit);
            var consecutiveHealthy = 0;

            onLog("Info", $"开始轮询 systemd 服务状态 ({validUnit})，超时阈值 {timeout.TotalSeconds:F0}s...");

            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();

                var res = await executor.ExecuteAsync(
                    ssh,
                    host,
                    $"systemctl show {escapedUnit} --no-pager -p ActiveState,SubState",
                    requiresSudo: false,
                    scrubber,
                    ct: ct);

                var active = ExtractProp(res.StandardOutput, "ActiveState");
                var sub = ExtractProp(res.StandardOutput, "SubState");

                if (active == "active" && sub == "running")
                {
                    consecutiveHealthy++;
                    if (consecutiveHealthy >= 2)
                    {
                        onLog("Info", $"systemd 状态探测稳定通过: {validUnit} -> {active} ({sub})");
                        break;
                    }
                }
                else
                {
                    consecutiveHealthy = 0;
                    if (active == "failed")
                    {
                        return new HealthCheckOutcome(false, $"服务 {validUnit} 已处于 failed ({sub}) 状态，请点击“查看 journalctl 日志”排查启动错误。");
                    }
                }

                await Task.Delay(1000, ct);
            }

            if (consecutiveHealthy < 2)
            {
                return new HealthCheckOutcome(false, $"服务 {validUnit} 在 {timeout.TotalSeconds:F0}s 内未能达到稳定的 active (running) 状态，请查看 journalctl 日志。");
            }
        }

        if (!string.IsNullOrWhiteSpace(healthCheckUrl))
        {
            var trimmedUrl = healthCheckUrl.Trim();
            var escapedUrl = PosixShellEscaper.Escape(trimmedUrl);
            onLog("Info", $"正在远端探活 HTTP 端点: {trimmedUrl}");

            var lastCode = "000";
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                var res = await executor.ExecuteAsync(
                    ssh,
                    host,
                    $"curl -sS -o /dev/null -w '%{{http_code}}' --max-time 5 {escapedUrl} || echo '000'",
                    requiresSudo: false,
                    scrubber,
                    ct: ct);

                lastCode = res.StandardOutput.Trim().Split('\n').LastOrDefault()?.Trim() ?? "000";
                if (int.TryParse(lastCode, out var code) && code >= 200 && code < 400)
                {
                    onLog("Info", $"HTTP 探活通过: {trimmedUrl} -> HTTP {code}");
                    return new HealthCheckOutcome(true, $"systemd 与 HTTP ({code}) 探活全部通过。");
                }

                await Task.Delay(1500, ct);
            }

            return new HealthCheckOutcome(false, $"HTTP 探活超时 ({trimmedUrl})，最后状态码: {lastCode}。");
        }

        return new HealthCheckOutcome(true, "服务健康探活通过。");
    }

    private static string ExtractProp(string output, string key)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0 && line[..idx].Trim().Equals(key, StringComparison.Ordinal))
            {
                return line[(idx + 1)..].Trim().TrimEnd('\r');
            }
        }
        return "unknown";
    }
}
