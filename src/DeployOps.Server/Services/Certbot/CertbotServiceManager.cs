using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Services.Certbot;

public interface ICertbotServiceManager
{
    Task<CertbotOverviewDto> GetOverviewAsync(int hostId, CancellationToken ct = default);
    Task<CertbotCommandResultDto> IssueOrUpdateCertificateAsync(int hostId, IssueCertbotCertificateRequest request, CancellationToken ct = default);
    Task<CertbotCommandResultDto> InstallCertificateAsync(int hostId, string certName, InstallCertbotCertificateRequest request, CancellationToken ct = default);
    Task<CertbotCommandResultDto> DeleteCertificateAsync(int hostId, string certName, DeleteCertbotCertificateRequest request, CancellationToken ct = default);
    Task<CertbotCommandResultDto> RenewCertificatesAsync(int hostId, RenewCertbotRequest request, CancellationToken ct = default);
    Task<CertbotCommandResultDto> InstallCertbotAsync(int hostId, InstallCertbotRequest request, CancellationToken ct = default);
    Task<CertbotCommandResultDto> ConfigureAutoRenewAsync(int hostId, ConfigureCertbotAutoRenewRequest request, CancellationToken ct = default);
}

public sealed partial class CertbotServiceManager(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ILogger<CertbotServiceManager> logger) : ICertbotServiceManager
{
    private const string DefaultEmailSettingKey = "certbot.email.default";

    [GeneratedRegex(@"(\d+)\s+days?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DaysRemainingRegex();

    [GeneratedRegex(@"server_name\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NginxServerNameRegex();

    [GeneratedRegex(@"OnCalendar=([^;}\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TimersCalendarItemRegex();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(weeks?|w|days?|d|hours?|hr|h|minutes?|min|msec|ms|usec|us|seconds?|sec|s|m)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DurationTokenRegex();

    [GeneratedRegex(@"Could not automatically find a matching server block for\s+([^\s'""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MissingServerBlockRegex();

    [GeneratedRegex(@"certbot\s+install\s+--cert-name\s+([^\s'""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex InstallCertNameHintRegex();

    private const string ProbeScript = """
        echo "__CERTBOT_BIN__=$(command -v certbot 2>/dev/null || true)"
        if command -v certbot >/dev/null 2>&1; then
          echo "__CERTBOT_VER__=$(certbot --version 2>&1 | head -n 1 || true)"
        fi
        echo "__NGINX_BIN__=$(command -v nginx 2>/dev/null || true)"
        echo "__HAS_APT__=$(command -v apt-get >/dev/null 2>&1 && echo 1 || echo 0)"
        echo "__HAS_SNAP__=$(command -v snap >/dev/null 2>&1 && echo 1 || echo 0)"
        SYS_RUNNING=0
        if [ -d /run/systemd/system ]; then SYS_RUNNING=1; fi
        echo "__SYSTEMD_RUNNING__=$SYS_RUNNING"
        TIMER_UNIT=""
        for CANDIDATE in snap.certbot.renew.timer certbot.timer deployops-certbot-renew.timer; do
          LOAD_STATE=$(systemctl show "$CANDIDATE" -p LoadState --value 2>/dev/null || true)
          if [ -n "$LOAD_STATE" ] && [ "$LOAD_STATE" != "not-found" ]; then
            ACTIVE_TRY=$(systemctl is-active "$CANDIDATE" 2>/dev/null || true)
            if [ "$ACTIVE_TRY" = "active" ]; then
              TIMER_UNIT="$CANDIDATE"
              break
            fi
            if [ -z "$TIMER_UNIT" ]; then
              TIMER_UNIT="$CANDIDATE"
            fi
          fi
        done
        echo "__TIMER_UNIT__=$TIMER_UNIT"
        if [ -n "$TIMER_UNIT" ]; then
          echo "__TIMER_ACTIVE__=$(systemctl is-active "$TIMER_UNIT" 2>/dev/null || true)"
          echo "__TIMER_ENABLED__=$(systemctl is-enabled "$TIMER_UNIT" 2>/dev/null || true)"
          echo "__TIMER_NEXT__=$(systemctl show "$TIMER_UNIT" -p NextElapseUSecRealtime --value 2>/dev/null || true)"
          CAL_OVERRIDE=""
          if [ -f "/etc/systemd/system/${TIMER_UNIT}.d/deployops-override.conf" ]; then
            CAL_OVERRIDE=$(grep -E '^OnCalendar=' "/etc/systemd/system/${TIMER_UNIT}.d/deployops-override.conf" 2>/dev/null | grep -v '^OnCalendar=$' | tail -n 1 | cut -d'=' -f2- | tr '\n' ' ' || true)
          fi
          if [ -n "$CAL_OVERRIDE" ]; then
            echo "__TIMER_CALENDAR__=$CAL_OVERRIDE"
          else
            echo "__TIMER_CALENDAR__=$(systemctl show "$TIMER_UNIT" -p TimersCalendar --value 2>/dev/null | tr '\n' ' ' || true)"
          fi
          echo "__TIMER_DELAY__=$(systemctl show "$TIMER_UNIT" -p RandomizedDelayUSec --value 2>/dev/null || true)"
        else
          echo "__TIMER_ACTIVE__="
          echo "__TIMER_ENABLED__="
          echo "__TIMER_NEXT__="
          echo "__TIMER_CALENDAR__="
          echo "__TIMER_DELAY__="
        fi
        CRON_ACTIVE=0
        if [ -f /etc/cron.d/certbot ]; then
          if [ "$SYS_RUNNING" -eq 0 ] || ! grep -q '/run/systemd/system' /etc/cron.d/certbot 2>/dev/null; then
            CRON_ACTIVE=1
          fi
        fi
        echo "__CRON_EXISTS__=$CRON_ACTIVE"
        DEPLOY_HOOK=""
        if [ -f /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh ]; then
          DEPLOY_HOOK=$(grep -Ev '^[[:space:]]*(#|$)' /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh 2>/dev/null | head -n 1 || true)
        fi
        echo "__DEPLOY_HOOK__=$DEPLOY_HOOK"
        echo "__CERTS_START__"
        if command -v certbot >/dev/null 2>&1; then
          certbot certificates </dev/null 2>&1 || true
        fi
        echo "__CERTS_END__"
        echo "__NGINX_START__"
        if command -v nginx >/dev/null 2>&1; then
          nginx -T </dev/null 2>/dev/null | grep -E '^[[:space:]]*server_name[[:space:]]+' || true
        elif [ -d /etc/nginx ]; then
          grep -RhE '^[[:space:]]*server_name[[:space:]]+' /etc/nginx/sites-enabled /etc/nginx/conf.d 2>/dev/null || true
        fi
        echo "__NGINX_END__"
        """;

    public async Task<CertbotOverviewDto> GetOverviewAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var defaultEmail = await GetSavedEmailAsync(hostId, ct);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, ProbeScript, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            var errDetail = string.Join('\n', new[] { res.StandardError, res.StandardOutput }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
            logger.LogWarning("探测服务器 Certbot 环境失败 | HostId={HostId} Error={Error}", hostId, errDetail);
            throw new DeployOpsException("CERTBOT_PROBE_FAILED", $"探测服务器 Certbot 环境失败: {errDetail}", 502);
        }

        return ParseOverviewOutput(res.StandardOutput, defaultEmail);
    }

    public async Task<CertbotCommandResultDto> IssueOrUpdateCertificateAsync(
        int hostId,
        IssueCertbotCertificateRequest request,
        CancellationToken ct = default)
    {
        if (request.Domains is null || request.Domains.Count == 0)
        {
            throw new DeployOpsException("INVALID_DOMAIN", "请至少提供一个域名。");
        }

        var validDomains = request.Domains
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(PosixShellEscaper.ValidateDomainName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validDomains.Count == 0)
        {
            throw new DeployOpsException("INVALID_DOMAIN", "请至少提供一个有效域名。");
        }

        var mode = NormalizeMode(request.Mode);
        string? validWebroot = null;
        if (mode == "webroot")
        {
            validWebroot = PosixShellEscaper.ValidateRemoteDirectory(request.WebrootPath ?? string.Empty);
        }

        string? validCertName = string.IsNullOrWhiteSpace(request.CertName)
            ? null
            : PosixShellEscaper.ValidateCertName(request.CertName);

        string? validEmail = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : PosixShellEscaper.ValidateEmail(request.Email);

        var host = await LoadHostAsync(hostId, ct);

        if (!string.IsNullOrEmpty(validEmail))
        {
            await SaveEmailAsync(hostId, validEmail, ct);
        }

        var command = BuildIssueCommand(
            mode,
            validDomains,
            validCertName,
            validEmail,
            validWebroot,
            request.Staging,
            request.ExpandExisting,
            request.ForceRenewal);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            command,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(3),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;
        var certNameForAnalysis = validCertName ?? validDomains[0];

        bool certificateSaved = false;
        string? hint = null;
        string? suggestedInstallCertName = null;

        if (success)
        {
            logger.LogInformation(
                "Certbot 签发/更新成功 | HostId={HostId} Mode={Mode} CertName={CertName} Domains={Domains}",
                hostId, mode, certNameForAnalysis, string.Join(',', validDomains));
        }
        else
        {
            (certificateSaved, hint, suggestedInstallCertName) = AnalyzeIssueOrInstallOutput(output, certNameForAnalysis, isInstallOnly: false);
            if (certificateSaved)
            {
                logger.LogWarning(
                    "Certbot 证书已签发保存但自动安装到 Nginx 失败 | HostId={HostId} Mode={Mode} CertName={CertName} ExitCode={ExitCode} Output={Output}",
                    hostId, mode, suggestedInstallCertName ?? certNameForAnalysis, res.ExitCode, output);
            }
            else
            {
                logger.LogWarning(
                    "Certbot 签发/更新失败 | HostId={HostId} Mode={Mode} ExitCode={ExitCode} Output={Output}",
                    hostId, mode, res.ExitCode, output);
            }
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            command,
            string.IsNullOrWhiteSpace(output) ? (success ? "执行成功" : $"命令退出码: {res.ExitCode}") : output,
            updated,
            certificateSaved,
            hint,
            suggestedInstallCertName);
    }

    public async Task<CertbotCommandResultDto> InstallCertificateAsync(
        int hostId,
        string certName,
        InstallCertbotCertificateRequest request,
        CancellationToken ct = default)
    {
        var validCertName = PosixShellEscaper.ValidateCertName(certName);
        var installer = NormalizeInstaller(request.Installer);
        var host = await LoadHostAsync(hostId, ct);

        var command = BuildInstallCertificateCommand(validCertName, installer);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            command,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(2),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;
        string? hint = null;
        string? suggestedInstallCertName = null;

        if (success)
        {
            logger.LogInformation(
                "Certbot 安装证书到配置成功 | HostId={HostId} CertName={CertName} Installer={Installer}",
                hostId, validCertName, installer);
        }
        else
        {
            (_, hint, suggestedInstallCertName) = AnalyzeIssueOrInstallOutput(output, validCertName, isInstallOnly: true);
            logger.LogWarning(
                "Certbot 安装证书到配置失败 | HostId={HostId} CertName={CertName} Installer={Installer} ExitCode={ExitCode} Output={Output}",
                hostId, validCertName, installer, res.ExitCode, output);
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            command,
            string.IsNullOrWhiteSpace(output) ? (success ? $"已将证书 {validCertName} 安装到 {installer}" : $"命令退出码: {res.ExitCode}") : output,
            updated,
            false,
            hint,
            suggestedInstallCertName);
    }

    public async Task<CertbotCommandResultDto> DeleteCertificateAsync(
        int hostId,
        string certName,
        DeleteCertbotCertificateRequest request,
        CancellationToken ct = default)
    {
        var validCertName = PosixShellEscaper.ValidateCertName(certName);
        var host = await LoadHostAsync(hostId, ct);

        if (!string.Equals(request.ConfirmCertName?.Trim(), validCertName, StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException(
                "CONFIRMATION_REQUIRED",
                $"删除证书 [{validCertName}] 属于高危操作，请输入完整证书名 [{validCertName}] 以确认。",
                400);
        }

        var command = BuildDeleteCommand(validCertName, request.RevokeBeforeDelete);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            command,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(2),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;

        if (success)
        {
            logger.LogInformation(
                "Certbot 删除证书成功 | HostId={HostId} CertName={CertName} Revoke={Revoke}",
                hostId, validCertName, request.RevokeBeforeDelete);
        }
        else
        {
            logger.LogWarning(
                "Certbot 删除证书失败 | HostId={HostId} CertName={CertName} ExitCode={ExitCode} Output={Output}",
                hostId, validCertName, res.ExitCode, output);
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            command,
            string.IsNullOrWhiteSpace(output) ? (success ? $"已删除证书 {validCertName}" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    public async Task<CertbotCommandResultDto> RenewCertificatesAsync(
        int hostId,
        RenewCertbotRequest request,
        CancellationToken ct = default)
    {
        string? validCertName = string.IsNullOrWhiteSpace(request.CertName)
            ? null
            : PosixShellEscaper.ValidateCertName(request.CertName);

        var host = await LoadHostAsync(hostId, ct);
        var command = BuildRenewCommand(request.DryRun, validCertName);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            command,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(5),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;

        if (success)
        {
            logger.LogInformation(
                "Certbot 续期执行完成 | HostId={HostId} DryRun={DryRun} CertName={CertName}",
                hostId, request.DryRun, validCertName ?? "*");
        }
        else
        {
            logger.LogWarning(
                "Certbot 续期失败 | HostId={HostId} DryRun={DryRun} CertName={CertName} ExitCode={ExitCode}",
                hostId, request.DryRun, validCertName ?? "*", res.ExitCode);
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            command,
            string.IsNullOrWhiteSpace(output) ? (success ? "执行成功" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    public async Task<CertbotCommandResultDto> InstallCertbotAsync(
        int hostId,
        InstallCertbotRequest request,
        CancellationToken ct = default)
    {
        var method = NormalizeInstallMethod(request.Method);
        var host = await LoadHostAsync(hostId, ct);

        var (commandSummary, script) = BuildInstallScript(method, request.IncludeNginxPlugin, request.EnableAutoRenew);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            script,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(5),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;

        if (success)
        {
            logger.LogInformation(
                "Certbot 一键安装成功 | HostId={HostId} Method={Method} NginxPlugin={NginxPlugin} EnableAutoRenew={EnableAutoRenew}",
                hostId, method, request.IncludeNginxPlugin, request.EnableAutoRenew);
        }
        else
        {
            logger.LogWarning(
                "Certbot 一键安装失败 | HostId={HostId} Method={Method} ExitCode={ExitCode} Output={Output}",
                hostId, method, res.ExitCode, output);
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            commandSummary,
            string.IsNullOrWhiteSpace(output) ? (success ? "Certbot 安装成功" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    public async Task<CertbotCommandResultDto> ConfigureAutoRenewAsync(
        int hostId,
        ConfigureCertbotAutoRenewRequest request,
        CancellationToken ct = default)
    {
        string? onCalendar = null;
        string? validHook = null;
        var clampedDelay = Math.Clamp(request.RandomizedDelayMinutes, 0, 720);

        if (request.Enabled)
        {
            onCalendar = ResolveOnCalendar(request.SchedulePreset, request.CustomOnCalendar);
            if (!string.IsNullOrWhiteSpace(request.DeployHookCommand))
            {
                validHook = PosixShellEscaper.ValidateSingleLineHookCommand(request.DeployHookCommand);
            }
        }

        var host = await LoadHostAsync(hostId, ct);
        var (commandSummary, script) = BuildConfigureAutoRenewScript(
            request.Enabled,
            onCalendar,
            clampedDelay,
            validHook,
            request.RunDryRunAfterSave);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(
            ssh,
            host,
            script,
            requiresSudo: true,
            scrubber,
            commandTimeout: TimeSpan.FromMinutes(3),
            ct: ct);

        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;

        if (success)
        {
            logger.LogInformation(
                "Certbot 自动续期配置已更新 | HostId={HostId} Enabled={Enabled} Schedule={Schedule}",
                hostId, request.Enabled, onCalendar ?? "disabled");
        }
        else
        {
            logger.LogWarning(
                "Certbot 自动续期配置失败 | HostId={HostId} Enabled={Enabled} ExitCode={ExitCode} Output={Output}",
                hostId, request.Enabled, res.ExitCode, output);
        }

        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new CertbotCommandResultDto(
            success,
            commandSummary,
            string.IsNullOrWhiteSpace(output) ? (success ? "自动续期配置已更新" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    internal static string NormalizeInstallMethod(string? method)
    {
        var m = (method ?? "apt").Trim().ToLowerInvariant();
        return m switch
        {
            "apt" or "snap" => m,
            _ => throw new DeployOpsException("INVALID_INSTALL_METHOD", $"不支持的 Certbot 安装方式: {method}，仅支持 apt 或 snap。")
        };
    }

    internal static string ResolveOnCalendar(string? preset, string? customOnCalendar)
    {
        var p = (preset ?? "twice-daily").Trim().ToLowerInvariant();
        return p switch
        {
            "twice-daily" => "*-*-* 00,12:00:00",
            "daily" => "*-*-* 03:00:00",
            "weekly" => "Mon *-*-* 03:00:00",
            "custom" => PosixShellEscaper.ValidateSystemdCalendar(customOnCalendar ?? string.Empty),
            _ => throw new DeployOpsException("INVALID_SCHEDULE_PRESET", $"不支持的续期周期预设: {preset}")
        };
    }

    internal static (string Summary, string Script) BuildInstallScript(
        string method,
        bool includeNginxPlugin,
        bool enableAutoRenew)
    {
        var normalizedMethod = NormalizeInstallMethod(method);
        if (normalizedMethod == "apt")
        {
            var packages = includeNginxPlugin ? "certbot python3-certbot-nginx" : "certbot";
            var summary = enableAutoRenew
                ? $"apt-get update && apt-get install -y {packages} && systemctl enable --now certbot.timer"
                : $"apt-get update && apt-get install -y {packages}";

            var timerBlock = enableAutoRenew
                ? """
                  if [ -d /run/systemd/system ]; then
                    systemctl daemon-reload || true
                    if systemctl list-unit-files certbot.timer --no-legend 2>/dev/null | grep -q certbot.timer; then
                      systemctl enable --now certbot.timer || true
                    fi
                  fi
                  """
                : string.Empty;

            var script = $$"""
                set -e
                if ! command -v apt-get >/dev/null 2>&1; then
                  echo "当前服务器未检测到 apt-get，请尝试使用 Snap 方式安装。" >&2
                  exit 1
                fi
                export DEBIAN_FRONTEND=noninteractive
                apt-get update
                apt-get install -y {{packages}}
                {{timerBlock}}
                certbot --version
                """;

            return (summary, script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        }
        else
        {
            var summary = enableAutoRenew
                ? "snap install --classic certbot && ln -sf /snap/bin/certbot /usr/bin/certbot && systemctl enable --now snap.certbot.renew.timer"
                : "snap install --classic certbot && ln -sf /snap/bin/certbot /usr/bin/certbot";

            var timerBlock = enableAutoRenew
                ? """
                  if [ -d /run/systemd/system ]; then
                    systemctl daemon-reload || true
                    if systemctl list-unit-files snap.certbot.renew.timer --no-legend 2>/dev/null | grep -q snap.certbot.renew.timer; then
                      systemctl enable --now snap.certbot.renew.timer || true
                    fi
                  fi
                  """
                : string.Empty;

            var script = $$"""
                set -e
                if ! command -v snap >/dev/null 2>&1; then
                  echo "当前服务器未检测到 snap 命令，请使用 APT 方式安装。" >&2
                  exit 1
                fi
                snap install core || true
                snap refresh core || true
                snap install --classic certbot
                ln -sf /snap/bin/certbot /usr/bin/certbot
                {{timerBlock}}
                certbot --version
                """;

            return (summary, script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        }
    }

    internal static (string Summary, string Script) BuildConfigureAutoRenewScript(
        bool enabled,
        string? onCalendar,
        int delayMinutes,
        string? deployHookCommand,
        bool runDryRunAfterSave)
    {
        if (!enabled)
        {
            const string disableSummary = "systemctl disable --now snap.certbot.renew.timer certbot.timer deployops-certbot-renew.timer";
            const string disableScript = """
                set -e
                if [ ! -d /run/systemd/system ]; then
                  echo "当前环境未运行 systemd，无法通过 systemctl 管理定时器。" >&2
                  exit 1
                fi
                for U in snap.certbot.renew.timer certbot.timer deployops-certbot-renew.timer; do
                  LOAD_STATE=$(systemctl show "$U" -p LoadState --value 2>/dev/null || true)
                  if [ -n "$LOAD_STATE" ] && [ "$LOAD_STATE" != "not-found" ]; then
                    systemctl disable --now "$U" || true
                    echo "已停用定时器: $U"
                  fi
                done
                """;
            return (disableSummary, disableScript.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        }

        var validCalendar = PosixShellEscaper.ValidateSystemdCalendar(onCalendar ?? string.Empty);
        var escapedCalendar = PosixShellEscaper.Escape(validCalendar);
        var clampedDelay = Math.Clamp(delayMinutes, 0, 720);

        var overrideIni = $"""
            [Timer]
            OnCalendar=
            OnCalendar={validCalendar}
            RandomizedDelaySec={clampedDelay}m
            Persistent=true
            """.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') + "\n";
        var overrideB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(overrideIni));

        string hookCmdBlock;
        string? validHook = null;
        if (!string.IsNullOrWhiteSpace(deployHookCommand))
        {
            validHook = PosixShellEscaper.ValidateSingleLineHookCommand(deployHookCommand);
            var hookScript = $"#!/bin/sh\n# Managed by DeployOps\n{validHook}\n";
            var hookB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(hookScript));
            hookCmdBlock = $$"""
                mkdir -p /etc/letsencrypt/renewal-hooks/deploy
                printf '%s' '{{hookB64}}' | base64 -d > /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh
                chmod 0755 /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh
                """;
        }
        else
        {
            hookCmdBlock = "rm -f /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh";
        }

        var dryRunBlock = runDryRunAfterSave
            ? """
              echo "=== 开始执行续期演练 (certbot renew --dry-run) ==="
              certbot renew --non-interactive --dry-run </dev/null
              """
            : string.Empty;

        var summary = $"配置自动续期 (OnCalendar={validCalendar}, RandomizedDelaySec={clampedDelay}m" +
                      $"{(validHook is not null ? $", Hook={validHook}" : string.Empty)})" +
                      $"{(runDryRunAfterSave ? " + certbot renew --dry-run" : string.Empty)}";

        var script = $$"""
            set -e
            if [ ! -d /run/systemd/system ]; then
              echo "当前环境未运行 systemd，无法配置 systemd 自动续期定时器。" >&2
              exit 1
            fi
            if command -v systemd-analyze >/dev/null 2>&1; then
              systemd-analyze calendar {{escapedCalendar}} >/dev/null
            fi
            TARGET_TIMER=""
            for CANDIDATE in snap.certbot.renew.timer certbot.timer deployops-certbot-renew.timer; do
              LOAD_STATE=$(systemctl show "$CANDIDATE" -p LoadState --value 2>/dev/null || true)
              if [ -n "$LOAD_STATE" ] && [ "$LOAD_STATE" != "not-found" ]; then
                ACTIVE_TRY=$(systemctl is-active "$CANDIDATE" 2>/dev/null || true)
                if [ "$ACTIVE_TRY" = "active" ]; then
                  TARGET_TIMER="$CANDIDATE"
                  break
                fi
                if [ -z "$TARGET_TIMER" ]; then
                  TARGET_TIMER="$CANDIDATE"
                fi
              fi
            done
            if [ -z "$TARGET_TIMER" ]; then
              CERTBOT_BIN=$(command -v certbot 2>/dev/null || true)
              if [ -z "$CERTBOT_BIN" ]; then
                echo "未检测到 certbot 可执行文件，请先安装 Certbot。" >&2
                exit 1
              fi
              cat > /etc/systemd/system/deployops-certbot-renew.service <<EOF
            [Unit]
            Description=Certbot Automatic Renewal (Managed by DeployOps)
            After=network-online.target

            [Service]
            Type=oneshot
            ExecStart=$CERTBOT_BIN -q renew
            EOF
              cat > /etc/systemd/system/deployops-certbot-renew.timer <<'EOF'
            [Unit]
            Description=Run Certbot renewal twice daily (Managed by DeployOps)

            [Timer]
            OnCalendar=*-*-* 00,12:00:00
            RandomizedDelaySec=60m
            Persistent=true

            [Install]
            WantedBy=timers.target
            EOF
              TARGET_TIMER="deployops-certbot-renew.timer"
            fi
            mkdir -p "/etc/systemd/system/${TARGET_TIMER}.d"
            printf '%s' '{{overrideB64}}' | base64 -d > "/etc/systemd/system/${TARGET_TIMER}.d/deployops-override.conf"
            {{hookCmdBlock}}
            systemctl daemon-reload
            systemctl unmask "$TARGET_TIMER" 2>/dev/null || true
            systemctl enable --now "$TARGET_TIMER"
            systemctl restart "$TARGET_TIMER"
            echo "__CONFIGURED_TIMER__=$TARGET_TIMER"
            systemctl status "$TARGET_TIMER" --no-pager -l || true
            {{dryRunBlock}}
            """;

        return (summary, script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
    }

    internal static string NormalizeMode(string? mode)
    {
        var m = (mode ?? "nginx").Trim().ToLowerInvariant();
        return m switch
        {
            "nginx" or "nginx-certonly" or "webroot" or "standalone" => m,
            _ => throw new DeployOpsException("INVALID_CERTBOT_MODE", $"不支持的 Certbot 签发模式: {mode}，仅支持 nginx / nginx-certonly / webroot / standalone。")
        };
    }

    internal static string NormalizeInstaller(string? installer)
    {
        var normalized = (installer ?? "nginx").Trim().ToLowerInvariant();
        return normalized switch
        {
            "nginx" => normalized,
            _ => throw new DeployOpsException("INVALID_CERTBOT_INSTALLER", $"不支持的 Certbot 安装器: {installer}，仅支持 nginx。")
        };
    }

    internal static string BuildIssueCommand(
        string mode,
        IReadOnlyList<string> validDomains,
        string? validCertName,
        string? validEmail,
        string? validWebroot,
        bool staging,
        bool expandExisting,
        bool forceRenewal)
    {
        var args = new List<string> { "certbot" };

        switch (mode)
        {
            case "nginx":
                args.Add("--nginx");
                break;
            case "nginx-certonly":
                args.Add("certonly");
                args.Add("--nginx");
                break;
            case "webroot":
                args.Add("certonly");
                args.Add("--webroot");
                args.Add("-w");
                args.Add(PosixShellEscaper.Escape(validWebroot!));
                break;
            case "standalone":
                args.Add("certonly");
                args.Add("--standalone");
                break;
            default:
                throw new DeployOpsException("INVALID_CERTBOT_MODE", $"不支持的 Certbot 签发模式: {mode}");
        }

        args.Add("--non-interactive");
        args.Add("--agree-tos");

        if (!string.IsNullOrWhiteSpace(validEmail))
        {
            args.Add("--email");
            args.Add(PosixShellEscaper.Escape(validEmail));
        }
        else
        {
            args.Add("--register-unsafely-without-email");
        }

        if (!string.IsNullOrWhiteSpace(validCertName))
        {
            args.Add("--cert-name");
            args.Add(PosixShellEscaper.Escape(validCertName));
        }

        if (expandExisting)
        {
            args.Add("--expand");
        }

        if (staging)
        {
            args.Add("--staging");
        }

        if (forceRenewal)
        {
            args.Add("--force-renewal");
        }

        foreach (var domain in validDomains)
        {
            args.Add("-d");
            args.Add(PosixShellEscaper.Escape(domain));
        }

        return string.Join(' ', args);
    }

    internal static string BuildInstallCertificateCommand(string validCertName, string installer)
    {
        var normalizedInstaller = NormalizeInstaller(installer);
        return $"certbot install --non-interactive --installer {normalizedInstaller} --cert-name {PosixShellEscaper.Escape(validCertName)}";
    }

    internal static (bool CertificateSaved, string? Hint, string? SuggestedInstallCertName) AnalyzeIssueOrInstallOutput(
        string output,
        string? fallbackCertName,
        bool isInstallOnly = false)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return (false, null, null);
        }

        var missingDomains = MissingServerBlockRegex()
            .Matches(output)
            .Select(m => m.Groups[1].Value.Trim().TrimEnd('.', ',', ';', ':'))
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var certSaved = !isInstallOnly &&
                        (output.Contains("Successfully received certificate", StringComparison.OrdinalIgnoreCase) ||
                         output.Contains("Certificate is saved at:", StringComparison.OrdinalIgnoreCase));

        var installFailed = output.Contains("Could not install certificate", StringComparison.OrdinalIgnoreCase) ||
                            output.Contains("could not be installed", StringComparison.OrdinalIgnoreCase) ||
                            missingDomains.Count > 0;

        if (certSaved && installFailed)
        {
            string? suggestedCertName = null;
            var certNameMatch = InstallCertNameHintRegex().Match(output);
            if (certNameMatch.Success)
            {
                var candidate = certNameMatch.Groups[1].Value.Trim().TrimEnd('.', ',', ';', ':');
                try
                {
                    suggestedCertName = PosixShellEscaper.ValidateCertName(candidate);
                }
                catch (DeployOpsException)
                {
                    suggestedCertName = null;
                }
            }

            suggestedCertName ??= fallbackCertName;

            var hint = missingDomains.Count > 0
                ? $"证书已签发并保存（请勿重复签发以免触发 Let's Encrypt 限频），仅自动写入 Nginx 配置失败：未找到 {string.Join(", ", missingDomains)} 对应的 Nginx server_name。请先在 Nginx 管理页补齐对应 server 块，再点击「安装到 Nginx」，或直接手动配置 ssl_certificate 并重载 Nginx。"
                : "证书已签发并保存（请勿重复签发以免触发 Let's Encrypt 限频），但自动写入 Nginx 配置失败。请修复 Nginx 配置后点击「安装到 Nginx」，或手动配置证书路径。";

            return (true, hint, suggestedCertName);
        }

        if (!certSaved && missingDomains.Count > 0)
        {
            var hint = $"未在当前已启用的 Nginx 配置中找到 {string.Join(", ", missingDomains)} 对应的 server_name。请先在 Nginx 管理页添加并启用对应 server 块后重试。";
            return (false, hint, isInstallOnly ? fallbackCertName : null);
        }

        return (certSaved, null, null);
    }

    internal static string BuildDeleteCommand(string validCertName, bool revokeBeforeDelete)
    {
        var escapedCert = PosixShellEscaper.Escape(validCertName);
        return revokeBeforeDelete
            ? $"certbot revoke --non-interactive --cert-name {escapedCert} --delete-after-revoke"
            : $"certbot delete --non-interactive --cert-name {escapedCert}";
    }

    internal static string BuildRenewCommand(bool dryRun, string? validCertName)
    {
        var args = new List<string> { "certbot", "renew", "--non-interactive" };
        if (!string.IsNullOrWhiteSpace(validCertName))
        {
            args.Add("--cert-name");
            args.Add(PosixShellEscaper.Escape(validCertName));
        }

        if (dryRun)
        {
            args.Add("--dry-run");
        }

        return string.Join(' ', args);
    }

    internal static CertbotOverviewDto ParseOverviewOutput(string output, string? defaultEmail)
    {
        string certbotBin = string.Empty;
        string? certbotVer = null;
        string nginxBin = string.Empty;
        bool hasApt = false;
        bool hasSnap = false;
        string timerUnit = string.Empty;
        string timerActive = string.Empty;
        string timerEnabled = string.Empty;
        string timerNext = string.Empty;
        string timerCalendar = string.Empty;
        string timerDelay = string.Empty;
        string deployHook = string.Empty;
        bool cronExists = false;

        var certsLines = new List<string>();
        var nginxLines = new List<string>();
        var section = string.Empty;

        foreach (var rawLine in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine == "__CERTS_START__") { section = "certs"; continue; }
            if (rawLine == "__CERTS_END__") { section = string.Empty; continue; }
            if (rawLine == "__NGINX_START__") { section = "nginx"; continue; }
            if (rawLine == "__NGINX_END__") { section = string.Empty; continue; }

            if (section == "certs") { certsLines.Add(rawLine); continue; }
            if (section == "nginx") { nginxLines.Add(rawLine); continue; }

            if (rawLine.StartsWith("__CERTBOT_BIN__=", StringComparison.Ordinal))
                certbotBin = rawLine["__CERTBOT_BIN__=".Length..].Trim();
            else if (rawLine.StartsWith("__CERTBOT_VER__=", StringComparison.Ordinal))
                certbotVer = rawLine["__CERTBOT_VER__=".Length..].Trim();
            else if (rawLine.StartsWith("__NGINX_BIN__=", StringComparison.Ordinal))
                nginxBin = rawLine["__NGINX_BIN__=".Length..].Trim();
            else if (rawLine.StartsWith("__HAS_APT__=", StringComparison.Ordinal))
                hasApt = rawLine["__HAS_APT__=".Length..].Trim() == "1";
            else if (rawLine.StartsWith("__HAS_SNAP__=", StringComparison.Ordinal))
                hasSnap = rawLine["__HAS_SNAP__=".Length..].Trim() == "1";
            else if (rawLine.StartsWith("__TIMER_UNIT__=", StringComparison.Ordinal))
                timerUnit = rawLine["__TIMER_UNIT__=".Length..].Trim();
            else if (rawLine.StartsWith("__TIMER_ACTIVE__=", StringComparison.Ordinal))
                timerActive = rawLine["__TIMER_ACTIVE__=".Length..].Trim();
            else if (rawLine.StartsWith("__TIMER_ENABLED__=", StringComparison.Ordinal))
                timerEnabled = rawLine["__TIMER_ENABLED__=".Length..].Trim();
            else if (rawLine.StartsWith("__TIMER_NEXT__=", StringComparison.Ordinal))
                timerNext = rawLine["__TIMER_NEXT__=".Length..].Trim();
            else if (rawLine.StartsWith("__TIMER_CALENDAR__=", StringComparison.Ordinal))
                timerCalendar = rawLine["__TIMER_CALENDAR__=".Length..].Trim();
            else if (rawLine.StartsWith("__TIMER_DELAY__=", StringComparison.Ordinal))
                timerDelay = rawLine["__TIMER_DELAY__=".Length..].Trim();
            else if (rawLine.StartsWith("__DEPLOY_HOOK__=", StringComparison.Ordinal))
                deployHook = rawLine["__DEPLOY_HOOK__=".Length..].Trim();
            else if (rawLine.StartsWith("__CRON_EXISTS__=", StringComparison.Ordinal))
                cronExists = rawLine["__CRON_EXISTS__=".Length..].Trim() == "1";
        }

        var installed = !string.IsNullOrWhiteSpace(certbotBin);
        var nginxInstalled = !string.IsNullOrWhiteSpace(nginxBin);

        string? timerState = null;
        if (installed)
        {
            if (string.Equals(timerActive, "active", StringComparison.OrdinalIgnoreCase))
                timerState = "active";
            else if (cronExists)
                timerState = "cron";
            else if (!string.IsNullOrWhiteSpace(timerActive) &&
                     !string.Equals(timerActive, "inactive", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(timerActive, "unknown", StringComparison.OrdinalIgnoreCase))
                timerState = timerActive;
            else if (string.Equals(timerEnabled, "enabled", StringComparison.OrdinalIgnoreCase))
                timerState = "enabled";
            else
                timerState = "inactive";
        }

        var nextTrigger = installed && !string.IsNullOrWhiteSpace(timerNext) && !string.Equals(timerNext, "n/a", StringComparison.OrdinalIgnoreCase)
            ? timerNext
            : null;

        var parsedSchedule = installed ? ParseTimerCalendar(timerCalendar) : null;
        var parsedDelay = installed ? ParseDurationMinutes(timerDelay) : null;
        var resolvedUnit = installed && !string.IsNullOrWhiteSpace(timerUnit) ? timerUnit : null;
        var resolvedHook = installed && !string.IsNullOrWhiteSpace(deployHook) ? deployHook : null;

        var certsRaw = string.Join('\n', certsLines).Trim();
        var certificates = installed ? ParseCertificatesOutput(certsRaw) : [];
        var nginxDomains = ParseNginxServerNames(string.Join('\n', nginxLines));

        string? rawDiagnostic = null;
        if (installed && certificates.Count == 0 && !string.IsNullOrWhiteSpace(certsRaw) &&
            !certsRaw.Contains("No certificates found", StringComparison.OrdinalIgnoreCase))
        {
            rawDiagnostic = certsRaw;
        }

        return new CertbotOverviewDto(
            installed,
            string.IsNullOrWhiteSpace(certbotVer) ? null : certbotVer,
            nginxInstalled,
            timerState,
            nextTrigger,
            defaultEmail,
            nginxDomains,
            certificates,
            rawDiagnostic,
            resolvedUnit,
            parsedSchedule,
            parsedDelay,
            resolvedHook,
            hasApt,
            hasSnap);
    }

    internal static string? ParseTimerCalendar(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var matches = TimersCalendarItemRegex().Matches(raw);
        if (matches.Count > 0)
        {
            var items = matches
                .Select(m => m.Groups[1].Value.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return items.Count > 0 ? string.Join(", ", items) : null;
        }

        return raw.Trim();
    }

    internal static int? ParseDurationMinutes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed == "0")
        {
            return 0;
        }

        var matches = DurationTokenRegex().Matches(trimmed);
        if (matches.Count == 0)
        {
            return null;
        }

        double totalMinutes = 0;
        foreach (Match m in matches)
        {
            if (!double.TryParse(m.Groups[1].Value, out var value))
            {
                continue;
            }

            var unit = m.Groups[2].Value.ToLowerInvariant();
            totalMinutes += unit switch
            {
                "w" or "week" or "weeks" => value * 10080.0,
                "d" or "day" or "days" => value * 1440.0,
                "h" or "hr" or "hour" or "hours" => value * 60.0,
                "m" or "min" or "minute" or "minutes" => value,
                "s" or "sec" or "second" or "seconds" => value / 60.0,
                "ms" or "msec" => value / 60000.0,
                "us" or "usec" => value / 60000000.0,
                _ => 0.0
            };
        }

        return (int)Math.Round(totalMinutes, MidpointRounding.AwayFromZero);
    }

    internal static List<CertbotCertificateDto> ParseCertificatesOutput(string output)
    {
        var results = new List<CertbotCertificateDto>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return results;
        }

        string? certName = null;
        string? serialNumber = null;
        string? keyType = null;
        var domains = new List<string>();
        string? expiryDate = null;
        int? daysRemaining = null;
        var isValid = true;
        string? certPath = null;
        string? privKeyPath = null;

        void FlushCurrent()
        {
            if (string.IsNullOrWhiteSpace(certName)) return;
            results.Add(new CertbotCertificateDto(
                certName,
                domains,
                expiryDate,
                daysRemaining,
                isValid,
                keyType,
                certPath,
                privKeyPath,
                serialNumber));
        }

        foreach (var rawLine in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("Certificate Name:", StringComparison.OrdinalIgnoreCase))
            {
                FlushCurrent();
                certName = line["Certificate Name:".Length..].Trim();
                serialNumber = null;
                keyType = null;
                domains = [];
                expiryDate = null;
                daysRemaining = null;
                isValid = true;
                certPath = null;
                privKeyPath = null;
            }
            else if (certName is not null && line.StartsWith("Serial Number:", StringComparison.OrdinalIgnoreCase))
            {
                serialNumber = line["Serial Number:".Length..].Trim();
            }
            else if (certName is not null && line.StartsWith("Key Type:", StringComparison.OrdinalIgnoreCase))
            {
                keyType = line["Key Type:".Length..].Trim();
            }
            else if (certName is not null &&
                     (line.StartsWith("Domains:", StringComparison.OrdinalIgnoreCase) ||
                      line.StartsWith("Identifiers:", StringComparison.OrdinalIgnoreCase)))
            {
                var colonIdx = line.IndexOf(':');
                var rawDomains = line[(colonIdx + 1)..].Trim();
                domains = rawDomains
                    .Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else if (certName is not null && line.StartsWith("Expiry Date:", StringComparison.OrdinalIgnoreCase))
            {
                var rawExpiry = line["Expiry Date:".Length..].Trim();
                var parenIdx = rawExpiry.IndexOf('(');
                if (parenIdx >= 0)
                {
                    expiryDate = rawExpiry[..parenIdx].Trim();
                    var statusPart = rawExpiry[parenIdx..].Trim('(', ')', ' ');
                    isValid = !statusPart.Contains("INVALID", StringComparison.OrdinalIgnoreCase)
                              && !statusPart.Contains("EXPIRED", StringComparison.OrdinalIgnoreCase);

                    var match = DaysRemainingRegex().Match(statusPart);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var days))
                    {
                        daysRemaining = days;
                    }
                    else if (DateTimeOffset.TryParse(expiryDate, out var parsedExpiry))
                    {
                        daysRemaining = (int)Math.Floor((parsedExpiry.ToUniversalTime() - DateTimeOffset.UtcNow).TotalDays);
                    }
                }
                else
                {
                    expiryDate = rawExpiry;
                }
            }
            else if (certName is not null && line.StartsWith("Certificate Path:", StringComparison.OrdinalIgnoreCase))
            {
                certPath = line["Certificate Path:".Length..].Trim();
            }
            else if (certName is not null && line.StartsWith("Private Key Path:", StringComparison.OrdinalIgnoreCase))
            {
                privKeyPath = line["Private Key Path:".Length..].Trim();
            }
        }

        FlushCurrent();
        return results;
    }

    internal static List<string> ParseNginxServerNames(string nginxDump)
    {
        if (string.IsNullOrWhiteSpace(nginxDump))
        {
            return [];
        }

        var cleanedLines = nginxDump
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(line =>
            {
                var hashIdx = line.IndexOf('#');
                return hashIdx >= 0 ? line[..hashIdx] : line;
            });

        var cleaned = string.Join(' ', cleanedLines);
        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in NginxServerNameRegex().Matches(cleaned))
        {
            var tokens = match.Groups[1].Value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var rawToken in tokens)
            {
                var token = rawToken.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(token) ||
                    token == "_" ||
                    token == "localhost" ||
                    token.StartsWith('~') ||
                    token.StartsWith('*') ||
                    token.StartsWith('$') ||
                    IPAddress.TryParse(token, out _))
                {
                    continue;
                }

                try
                {
                    domains.Add(PosixShellEscaper.ValidateDomainName(token));
                }
                catch (DeployOpsException)
                {
                    // Skip non-standard server_name tokens such as internal aliases or malformed entries
                }
            }
        }

        return domains.OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<CertbotOverviewDto?> TryGetOverviewAsync(HostEntity host, int hostId, CancellationToken ct)
    {
        try
        {
            var defaultEmail = await GetSavedEmailAsync(hostId, ct);
            var scrubber = new SecretScrubber();
            using var session = sessionFactory.CreateSession(host, scrubber);
            using var ssh = await session.ConnectSshAsync(ct);
            var res = await executor.ExecuteAsync(ssh, host, ProbeScript, requiresSudo: true, scrubber, ct: ct);
            return res.ExitCode == 0 ? ParseOverviewOutput(res.StandardOutput, defaultEmail) : null;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "刷新 Certbot 状态概览失败 | HostId={HostId}", hostId);
            return null;
        }
    }

    private async Task<string?> GetSavedEmailAsync(int hostId, CancellationToken ct)
    {
        var hostKey = $"certbot.email.host.{hostId}";
        var settings = await db.AppSettings
            .AsNoTracking()
            .Where(s => s.Key == hostKey || s.Key == DefaultEmailSettingKey)
            .ToListAsync(ct);

        return settings.FirstOrDefault(s => s.Key == hostKey)?.Value
            ?? settings.FirstOrDefault(s => s.Key == DefaultEmailSettingKey)?.Value;
    }

    private async Task SaveEmailAsync(int hostId, string email, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var key in new[] { $"certbot.email.host.{hostId}", DefaultEmailSettingKey })
        {
            var existing = await db.AppSettings.FindAsync([key], ct);
            if (existing is null)
            {
                db.AppSettings.Add(new AppSettingEntity { Key = key, Value = email, UpdatedAt = now });
            }
            else
            {
                existing.Value = email;
                existing.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<HostEntity> LoadHostAsync(int hostId, CancellationToken ct)
        => await db.Hosts.FindAsync([hostId], ct)
           ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到服务器 #{hostId}。", 404);

    private static string CombineCommandOutput(RemoteCommandResult res)
        => string.Join('\n', new[] { res.StandardOutput, res.StandardError }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
}
