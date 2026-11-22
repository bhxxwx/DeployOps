using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Ssh;

public interface IHostProbeService
{
    Task<HostProbeResultDto> ProbeHostAsync(int hostId, CancellationToken ct = default);
}

public sealed class HostProbeService(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ILogger<HostProbeService> logger) : IHostProbeService
{
    private const string ProbeScript = """
        echo "__OS__=$(. /etc/os-release 2>/dev/null && printf '%s' "$PRETTY_NAME" || uname -s)"
        echo "__KERNEL__=$(uname -r)"
        echo "__CPU__=$(nproc 2>/dev/null || echo 0)"
        echo "__LOAD__=$(cut -d' ' -f1-3 /proc/loadavg 2>/dev/null || echo '')"
        echo "__MEM__=$(free -m 2>/dev/null | awk 'NR==2{print $2","$3}' || echo '0,0')"
        echo "__DISK__=$(df -h / 2>/dev/null | awk 'NR==2{print $3"/"$2" ("$5")"}' || echo '')"
        echo "__DOTNET_START__"
        (command -v dotnet >/dev/null 2>&1 && dotnet --list-runtimes 2>/dev/null) || true
        echo "__DOTNET_END__"
        echo "__TOOLS__=$(command -v python3 >/dev/null 2>&1 && echo 1 || echo 0),$(command -v tar >/dev/null 2>&1 && echo 1 || echo 0),$(command -v systemctl >/dev/null 2>&1 && echo 1 || echo 0),$(command -v tmux >/dev/null 2>&1 && echo 1 || echo 0),$(command -v curl >/dev/null 2>&1 && echo 1 || echo 0)"
        """;

    public async Task<HostProbeResultDto> ProbeHostAsync(int hostId, CancellationToken ct = default)
    {
        var host = await db.Hosts.FindAsync([hostId], ct)
            ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到服务器 #{hostId}。", 404);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber, TimeSpan.FromSeconds(15));

        bool sshConnected = false;
        bool sftpConnected = false;
        string? osPretty = null;
        string? kernel = null;
        int? cpuCores = null;
        string? loadAvg = null;
        long? memTotal = null;
        long? memUsed = null;
        string? diskSummary = null;
        var runtimes = new List<string>();
        bool hasPy3 = false, hasTar = false, hasSystemctl = false, hasTmux = false, hasCurl = false;
        bool? sudoReady = null;
        string? sudoNote = null;

        try
        {
            using (var ssh = await session.ConnectSshAsync(ct))
            {
                sshConnected = true;

                // Persist TOFU fingerprint immediately when observed for the first time
                if (session.FingerprintWasNew && !string.IsNullOrEmpty(session.ObservedFingerprint))
                {
                    host.HostKeyFingerprint = session.ObservedFingerprint;
                }

                var result = await executor.ExecuteAsync(ssh, host, ProbeScript, requiresSudo: false, scrubber, ct: ct);
                ParseProbeOutput(
                    result.StandardOutput,
                    out osPretty,
                    out kernel,
                    out cpuCores,
                    out loadAvg,
                    out memTotal,
                    out memUsed,
                    out diskSummary,
                    runtimes,
                    out hasPy3,
                    out hasTar,
                    out hasSystemctl,
                    out hasTmux,
                    out hasCurl);

                if (string.Equals(host.Username, "root", StringComparison.Ordinal))
                {
                    sudoReady = true;
                    sudoNote = "当前使用 root 直连";
                }
                else if (host.UseSudo)
                {
                    var sudoCheck = await executor.ExecuteAsync(ssh, host, "id -u", requiresSudo: true, scrubber, ct: ct);
                    sudoReady = sudoCheck.ExitCode == 0 && sudoCheck.StandardOutput.Trim() == "0";
                    sudoNote = sudoReady.Value
                        ? "sudo 提权验证通过"
                        : $"sudo 验证失败: {(string.IsNullOrWhiteSpace(sudoCheck.StandardError) ? "无法提权" : sudoCheck.StandardError.Trim())}";
                }
                else
                {
                    sudoReady = false;
                    sudoNote = "未启用 sudo 提权（部分 systemd 操作可能受限）";
                }
            }

            using (var sftp = await session.ConnectSftpAsync(ct))
            {
                sftpConnected = await sftp.ExistsAsync("/tmp", ct);
            }
        }
        catch (HostKeyMismatchException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var scrubbed = scrubber.Scrub(ex.Message);
            logger.LogWarning("探测服务器连接失败 | HostId={HostId} Host={HostName} Error={Error}", hostId, host.Name, scrubbed);
            throw new DeployOpsException("HOST_PROBE_FAILED", $"连接服务器 [{host.Name}] 失败: {scrubbed}", 502);
        }

        var now = DateTimeOffset.UtcNow;
        var probeDto = new HostProbeResultDto(
            sshConnected,
            sftpConnected,
            session.ObservedFingerprint ?? host.HostKeyFingerprint,
            osPretty,
            kernel,
            cpuCores,
            loadAvg,
            memTotal,
            memUsed,
            diskSummary,
            runtimes,
            hasPy3,
            hasTar,
            hasSystemctl,
            hasTmux,
            hasCurl,
            sudoReady,
            sudoNote,
            now);

        host.LastKnownOsInfo = JsonSerializer.Serialize(probeDto);
        host.LastProbedAt = now;
        host.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "服务器探测完成 | HostId={HostId} Host={HostName} Os={Os} Ssh={Ssh} Sftp={Sftp} Sudo={Sudo}",
            hostId, host.Name, osPretty, sshConnected, sftpConnected, sudoReady);

        return probeDto;
    }

    internal static void ParseProbeOutput(
        string output,
        out string? osPretty,
        out string? kernel,
        out int? cpuCores,
        out string? loadAvg,
        out long? memTotal,
        out long? memUsed,
        out string? diskSummary,
        List<string> runtimes,
        out bool hasPy3,
        out bool hasTar,
        out bool hasSystemctl,
        out bool hasTmux,
        out bool hasCurl)
    {
        osPretty = null;
        kernel = null;
        cpuCores = null;
        loadAvg = null;
        memTotal = null;
        memUsed = null;
        diskSummary = null;
        hasPy3 = hasTar = hasSystemctl = hasTmux = hasCurl = false;

        var inDotnet = false;
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.TrimEnd('\r');
            if (line == "__DOTNET_START__") { inDotnet = true; continue; }
            if (line == "__DOTNET_END__") { inDotnet = false; continue; }
            if (inDotnet)
            {
                var trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed)) runtimes.Add(trimmed);
                continue;
            }

            if (line.StartsWith("__OS__=", StringComparison.Ordinal))
                osPretty = line["__OS__=".Length..].Trim();
            else if (line.StartsWith("__KERNEL__=", StringComparison.Ordinal))
                kernel = line["__KERNEL__=".Length..].Trim();
            else if (line.StartsWith("__CPU__=", StringComparison.Ordinal) && int.TryParse(line["__CPU__=".Length..], out var cpus))
                cpuCores = cpus;
            else if (line.StartsWith("__LOAD__=", StringComparison.Ordinal))
                loadAvg = line["__LOAD__=".Length..].Trim();
            else if (line.StartsWith("__MEM__=", StringComparison.Ordinal))
            {
                var parts = line["__MEM__=".Length..].Split(',');
                if (parts.Length == 2 && long.TryParse(parts[0], out var tot) && long.TryParse(parts[1], out var used))
                {
                    memTotal = tot;
                    memUsed = used;
                }
            }
            else if (line.StartsWith("__DISK__=", StringComparison.Ordinal))
                diskSummary = line["__DISK__=".Length..].Trim();
            else if (line.StartsWith("__TOOLS__=", StringComparison.Ordinal))
            {
                var flags = line["__TOOLS__=".Length..].Split(',');
                if (flags.Length >= 5)
                {
                    hasPy3 = flags[0] == "1";
                    hasTar = flags[1] == "1";
                    hasSystemctl = flags[2] == "1";
                    hasTmux = flags[3] == "1";
                    hasCurl = flags[4] == "1";
                }
            }
        }
    }
}
