using System.Text;
using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Services.Systemd;

public interface ISystemdServiceManager
{
    Task<IReadOnlyList<SystemdServiceSummaryDto>> ListServicesAsync(int hostId, string scope = "custom", CancellationToken ct = default);
    Task<SystemdServiceSourceDto> GetServiceSourceAsync(int hostId, string unitName, CancellationToken ct = default);
    Task<SystemdVerifyResultDto> VerifyAsync(int hostId, string unitName, string rawContent, CancellationToken ct = default);
    Task<SystemdServiceSummaryDto> SaveAndApplyAsync(int hostId, string unitName, SaveSystemdServiceRequest request, CancellationToken ct = default);
    Task<SystemdActionResultDto> ExecuteActionAsync(int hostId, string unitName, SystemdActionRequest request, CancellationToken ct = default);
    Task<SystemdDeleteResultDto> DeleteServiceAsync(int hostId, string unitName, string? confirmUnitName = null, CancellationToken ct = default);
    Task<JournalLogsResponseDto> GetJournalLogsAsync(int hostId, string unitName, int lines = 200, bool errorsOnly = false, CancellationToken ct = default);
}

public sealed class SystemdServiceManager(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ILogger<SystemdServiceManager> logger) : ISystemdServiceManager
{
    private static readonly HashSet<string> AllowedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "start", "stop", "restart", "reload", "enable", "disable"
    };

    private sealed record RemoteServiceRaw(
        string unit,
        string? load,
        string? active,
        string? sub,
        string? enabled,
        string? desc,
        string? path,
        bool is_custom,
        int? pid,
        long? mem,
        string? workdir);

    public async Task<IReadOnlyList<SystemdServiceSummaryDto>> ListServicesAsync(int hostId, string scope = "custom", CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var boundProjects = await db.Projects
            .Where(p => p.HostId == hostId && p.BoundServiceUnit != null && p.BoundServiceUnit != "")
            .Select(p => new { p.Name, Unit = p.BoundServiceUnit! })
            .ToListAsync(ct);

        var boundMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in boundProjects)
        {
            string normalized;
            try { normalized = PosixShellEscaper.ValidateUnitName(item.Unit); }
            catch { normalized = item.Unit.Trim(); }

            if (!boundMap.TryGetValue(normalized, out var names))
            {
                names = [];
                boundMap[normalized] = names;
            }
            names.Add(item.Name);
        }

        var boundNormalized = boundMap.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boundB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(boundNormalized)));

        var script = $$"""
            python3 - "{{scope}}" "{{boundB64}}" <<'PYEOF'
            import sys, os, json, base64, subprocess, glob

            scope = sys.argv[1].lower()
            bound = set(json.loads(base64.b64decode(sys.argv[2]).decode('utf-8')))

            def run_cmd(args):
                p = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
                return p.stdout or ""

            custom_files = set(os.path.basename(f) for f in glob.glob('/etc/systemd/system/*.service') if os.path.isfile(f) and not os.path.islink(f))

            units = {}
            for line in run_cmd(['systemctl', 'list-units', '--type=service', '--all', '--no-pager', '--no-legend', '--plain']).splitlines():
                parts = line.split(None, 4)
                if len(parts) >= 4 and parts[0].endswith('.service'):
                    u = parts[0]
                    units[u] = {
                        'unit': u,
                        'load': parts[1],
                        'active': parts[2],
                        'sub': parts[3],
                        'desc': parts[4] if len(parts) > 4 else '',
                        'enabled': 'unknown',
                        'path': f'/etc/systemd/system/{u}' if u in custom_files else '',
                        'is_custom': u in custom_files,
                        'pid': None,
                        'mem': None,
                        'workdir': None
                    }

            for line in run_cmd(['systemctl', 'list-unit-files', '--type=service', '--no-pager', '--no-legend', '--plain']).splitlines():
                parts = line.split()
                if len(parts) >= 2 and parts[0].endswith('.service'):
                    u, state = parts[0], parts[1]
                    if '@' in u and u not in units:
                        continue
                    if u not in units:
                        units[u] = {
                            'unit': u, 'load': 'loaded', 'active': 'inactive', 'sub': 'dead',
                            'desc': '', 'enabled': state,
                            'path': f'/etc/systemd/system/{u}' if u in custom_files else '',
                            'is_custom': u in custom_files, 'pid': None, 'mem': None, 'workdir': None
                        }
                    else:
                        units[u]['enabled'] = state

            for u in custom_files:
                if u not in units:
                    units[u] = {
                        'unit': u, 'load': 'not-loaded', 'active': 'inactive', 'sub': 'dead',
                        'desc': '', 'enabled': 'disabled',
                        'path': f'/etc/systemd/system/{u}',
                        'is_custom': True, 'pid': None, 'mem': None, 'workdir': None
                    }

            candidates = list(units.keys()) if scope == 'all' else [u for u, info in units.items() if info['is_custom'] or u in bound]
            for u in candidates[:150]:
                show_out = run_cmd(['systemctl', 'show', u, '--no-pager', '-p', 'Description,FragmentPath,MainPID,MemoryCurrent,UnitFileState,LoadState,ActiveState,SubState,WorkingDirectory'])
                props = {}
                for l in show_out.splitlines():
                    if '=' in l:
                        k, v = l.split('=', 1)
                        props[k] = v
                info = units.get(u)
                if not info:
                    continue
                if props.get('Description'): info['desc'] = props['Description']
                if props.get('FragmentPath'):
                    info['path'] = props['FragmentPath']
                    info['is_custom'] = props['FragmentPath'].startswith('/etc/systemd/system/') and (u in custom_files)
                if props.get('UnitFileState'): info['enabled'] = props['UnitFileState']
                if props.get('LoadState'): info['load'] = props['LoadState']
                if props.get('ActiveState'): info['active'] = props['ActiveState']
                if props.get('SubState'): info['sub'] = props['SubState']
                if props.get('WorkingDirectory'): info['workdir'] = props['WorkingDirectory']
                try:
                    pid = int(props.get('MainPID', '0'))
                    info['pid'] = pid if pid > 0 else None
                except ValueError:
                    pass
                try:
                    mem = int(props.get('MemoryCurrent', ''))
                    info['mem'] = mem if mem < 1 << 62 else None
                except ValueError:
                    pass

            result = [units[u] for u in sorted(candidates) if u in units]
            print(json.dumps(result, separators=(',', ':')))
            PYEOF
            """;

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: false, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("SYSTEMD_LIST_FAILED", $"获取远端 systemd 服务列表失败: {res.StandardError}");
        }

        var jsonLine = res.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "[]";
        var rawItems = JsonSerializer.Deserialize<List<RemoteServiceRaw>>(jsonLine) ?? [];

        return rawItems.Select(r => new SystemdServiceSummaryDto(
            r.unit,
            r.load ?? "unknown",
            r.active ?? "unknown",
            r.sub ?? "unknown",
            r.enabled ?? "unknown",
            r.desc,
            r.path,
            r.is_custom,
            ProtectedServicesGuard.IsProtected(r.unit),
            boundMap.ContainsKey(r.unit),
            r.pid,
            r.mem,
            r.workdir,
            boundMap.TryGetValue(r.unit, out var names) ? names : null)).ToList();
    }

    public async Task<SystemdServiceSourceDto> GetServiceSourceAsync(int hostId, string unitName, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var host = await LoadHostAsync(hostId, ct);
        var isProtected = ProtectedServicesGuard.IsProtected(validUnit);
        var boundProjectNames = (await FindBoundProjectsAsync(db, hostId, validUnit, ct)).Select(p => p.Name).ToList();
        var scrubber = new SecretScrubber();

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var escapedUnit = PosixShellEscaper.Escape(validUnit);
        var findScript = $$"""
            TARGET="/etc/systemd/system/"{{escapedUnit}}
            FP=$(systemctl show {{escapedUnit}} -p FragmentPath --value 2>/dev/null || true)
            if [ -z "$FP" ] && [ -f "$TARGET" ] && [ ! -L "$TARGET" ]; then
              FP="$TARGET"
            fi
            IS_CUSTOM=0
            if [ -f "$TARGET" ] && [ ! -L "$TARGET" ] && { [ -z "$FP" ] || [ "$FP" = "$TARGET" ]; }; then
              IS_CUSTOM=1
            fi
            if [ -n "$FP" ] && [ -f "$FP" ]; then
              echo "__META__=$IS_CUSTOM|$FP"
              cat "$FP"
            else
              echo "__MISSING__"
            fi
            """;

        var res = await executor.ExecuteAsync(ssh, host, findScript, requiresSudo: false, scrubber, ct: ct);
        if (res.ExitCode != 0 && host.UseSudo)
        {
            res = await executor.ExecuteAsync(ssh, host, findScript, requiresSudo: true, scrubber, ct: ct);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || lines[0] == "__MISSING__")
        {
            var (templateModel, templateRaw) = ServiceUnitParser.CreateComprehensiveTemplate(validUnit);
            return new SystemdServiceSourceDto(
                validUnit,
                $"/etc/systemd/system/{validUnit}",
                false,
                templateRaw,
                templateModel,
                isProtected,
                false,
                boundProjectNames);
        }

        var isCustom = false;
        var fragmentPath = $"/etc/systemd/system/{validUnit}";
        if (lines[0].StartsWith("__META__=", StringComparison.Ordinal))
        {
            var meta = lines[0]["__META__=".Length..];
            var sepIdx = meta.IndexOf('|');
            if (sepIdx >= 0)
            {
                isCustom = meta[..sepIdx].Trim() == "1";
                var parsedPath = meta[(sepIdx + 1)..].Trim();
                if (!string.IsNullOrEmpty(parsedPath))
                {
                    fragmentPath = parsedPath;
                }
            }
        }
        else if (lines[0].StartsWith("__PATH__=", StringComparison.Ordinal))
        {
            fragmentPath = lines[0]["__PATH__=".Length..].Trim();
        }

        var rawContent = string.Join('\n', lines.Skip(1));
        var normalized = PosixShellEscaper.NormalizeToLf(rawContent);
        var parsed = ServiceUnitParser.Parse(validUnit, normalized);

        return new SystemdServiceSourceDto(
            validUnit,
            fragmentPath,
            true,
            normalized,
            parsed,
            isProtected,
            isCustom,
            boundProjectNames);
    }

    public async Task<SystemdVerifyResultDto> VerifyAsync(int hostId, string unitName, string rawContent, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        var lfContent = PosixShellEscaper.NormalizeToLf(rawContent);

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var tempPath = $"/tmp/deployops_verify_{Guid.NewGuid():N}_{validUnit}";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(lfContent));
        var escapedTemp = PosixShellEscaper.Escape(tempPath);

        var verifyCmd = $$"""
            trap 'rm -f {{escapedTemp}}' EXIT
            printf '%s' '{{b64}}' | base64 -d > {{escapedTemp}}
            if command -v systemd-analyze >/dev/null 2>&1; then
              systemd-analyze verify {{escapedTemp}} 2>&1
            else
              echo "systemd-analyze 不可用，已跳过远端语法校验。"
            fi
            """;

        var res = await executor.ExecuteAsync(ssh, host, verifyCmd, requiresSudo: false, scrubber, ct: ct);
        var combined = string.Join('\n', new[] { res.StandardOutput, res.StandardError }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        return new SystemdVerifyResultDto(res.ExitCode == 0, string.IsNullOrEmpty(combined) ? "语法校验通过 (systemd-analyze verify 无异常)。" : combined);
    }

    public async Task<SystemdServiceSummaryDto> SaveAndApplyAsync(int hostId, string unitName, SaveSystemdServiceRequest request, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        var lfContent = PosixShellEscaper.NormalizeToLf(request.RawContent);

        var verifyResult = await VerifyAsync(hostId, validUnit, lfContent, ct);
        if (!verifyResult.IsValid)
        {
            throw new DeployOpsException("SYSTEMD_VERIFY_FAILED", $"systemd 配置校验未通过:\n{verifyResult.Output}");
        }

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var targetPath = $"/etc/systemd/system/{validUnit}";
        var tempPath = $"/tmp/deployops_unit_{Guid.NewGuid():N}.service";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(lfContent));

        var escapedTemp = PosixShellEscaper.Escape(tempPath);
        var escapedTarget = PosixShellEscaper.Escape(targetPath);
        var escapedUnit = PosixShellEscaper.Escape(validUnit);

        // NOTE: Use explicit '\n' (not AppendLine) — on Windows AppendLine emits "\r\n",
        // and the trailing '\r' would become part of the unit name on the remote shell.
        var extraCommands = new StringBuilder();
        if (request.EnableOnBoot)
        {
            extraCommands.Append($"systemctl enable {escapedUnit}\n");
        }
        if (request.RestartAfterSave)
        {
            extraCommands.Append($"systemctl restart {escapedUnit}\n");
        }

        var applyScript = $$"""
            trap 'rm -f {{escapedTemp}}' EXIT
            printf '%s' '{{b64}}' | base64 -d > {{escapedTemp}}
            chmod 0644 {{escapedTemp}}
            mv -f {{escapedTemp}} {{escapedTarget}}
            systemctl daemon-reload
            {{extraCommands}}
            """;

        var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal);
        var res = await executor.ExecuteAsync(ssh, host, applyScript, requiresSudo: needsSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            logger.LogWarning("保存并应用 systemd 配置失败 | HostId={HostId} Unit={Unit} Error={Error}", hostId, validUnit, res.StandardError);
            throw new DeployOpsException("SYSTEMD_SAVE_FAILED", $"保存并应用 systemd 服务失败: {res.StandardError}");
        }

        logger.LogInformation("已保存并应用 systemd 服务 | HostId={HostId} Unit={Unit} Enable={Enable} Restart={Restart}",
            hostId, validUnit, request.EnableOnBoot, request.RestartAfterSave);

        return await FetchSingleServiceStateAsync(ssh, host, validUnit, scrubber, ct);
    }

    public async Task<SystemdActionResultDto> ExecuteActionAsync(int hostId, string unitName, SystemdActionRequest request, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var action = request.Action.Trim().ToLowerInvariant();
        if (!AllowedActions.Contains(action))
        {
            throw new DeployOpsException("INVALID_SYSTEMD_ACTION", $"不支持的 systemd 操作: {request.Action}");
        }

        ProtectedServicesGuard.EnsureActionAllowed(validUnit, action, request.ConfirmServiceName);

        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var escapedUnit = PosixShellEscaper.Escape(validUnit);
        var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal);
        var res = await executor.ExecuteAsync(ssh, host, $"systemctl {action} {escapedUnit}", requiresSudo: needsSudo, scrubber, ct: ct);

        if (res.ExitCode != 0)
        {
            logger.LogWarning("执行 systemd 操作失败 | HostId={HostId} Unit={Unit} Action={Action} Error={Error}", hostId, validUnit, action, res.StandardError);
            throw new DeployOpsException(
                "SYSTEMD_ACTION_FAILED",
                $"执行 systemctl {action} {validUnit} 失败: {res.StandardError}".Trim(),
                502);
        }

        logger.LogInformation("执行 systemd 操作成功 | HostId={HostId} Unit={Unit} Action={Action}", hostId, validUnit, action);

        var updated = await FetchSingleServiceStateAsync(ssh, host, validUnit, scrubber, ct);
        var output = string.Join('\n', new[] { res.StandardOutput, res.StandardError }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        return new SystemdActionResultDto(validUnit, action, true, string.IsNullOrEmpty(output) ? $"已成功执行 {action}" : output, updated);
    }

    public async Task<SystemdDeleteResultDto> DeleteServiceAsync(int hostId, string unitName, string? confirmUnitName = null, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        ProtectedServicesGuard.EnsureDeleteAllowed(validUnit);

        var host = await LoadHostAsync(hostId, ct);

        if (!string.Equals(confirmUnitName?.Trim(), validUnit, StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException(
                "CONFIRMATION_REQUIRED",
                $"删除服务 [{validUnit}] 属于高危操作，请输入完整服务名 [{validUnit}] 以确认。",
                400);
        }

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var script = BuildDeleteServiceScript(validUnit);
        var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal);
        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: needsSudo, scrubber, ct: ct);

        var outLines = res.StandardOutput
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (outLines.Any(l => l.StartsWith("__DELETE_REJECTED_NOT_CUSTOM__", StringComparison.Ordinal)))
        {
            throw new DeployOpsException(
                "SYSTEMD_DELETE_NOT_CUSTOM",
                $"[{validUnit}] 不是 /etc/systemd/system/ 下的自定义服务文件，禁止删除系统内置或软件包服务。",
                400);
        }

        if (res.ExitCode != 0 || !outLines.Contains("__DELETE_OK__", StringComparer.Ordinal))
        {
            var cleanOut = string.Join('\n', outLines.Where(l => !l.StartsWith("__DELETE_", StringComparison.Ordinal)));
            var detail = string.Join('\n', new[] { res.StandardError, cleanOut }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
            logger.LogWarning("停止并删除 systemd 服务失败 | HostId={HostId} Unit={Unit} Error={Error}", hostId, validUnit, detail);
            throw new DeployOpsException(
                "SYSTEMD_DELETE_FAILED",
                $"停止并删除 systemd 服务 [{validUnit}] 失败: {detail}".Trim(),
                502);
        }

        var unboundProjects = await UnbindProjectsAsync(db, hostId, validUnit, ct);
        logger.LogInformation("已停止并删除 systemd 服务 | HostId={HostId} Unit={Unit} UnboundProjects={Count}",
            hostId, validUnit, unboundProjects.Count);

        return new SystemdDeleteResultDto(validUnit, true, $"已停止并删除服务 {validUnit}", unboundProjects);
    }

    internal static async Task<List<ProjectEntity>> FindBoundProjectsAsync(
        DeployOpsDbContext db,
        int hostId,
        string validUnit,
        CancellationToken ct)
    {
        var candidates = await db.Projects
            .Where(p => p.HostId == hostId && p.BoundServiceUnit != null && p.BoundServiceUnit != "")
            .ToListAsync(ct);

        var matched = new List<ProjectEntity>();
        foreach (var project in candidates)
        {
            var rawUnit = project.BoundServiceUnit!;
            string normalized;
            try
            {
                normalized = PosixShellEscaper.ValidateUnitName(rawUnit);
            }
            catch
            {
                normalized = rawUnit.Trim();
            }

            if (string.Equals(normalized, validUnit, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(project);
            }
        }

        return matched;
    }

    internal static async Task<List<string>> UnbindProjectsAsync(
        DeployOpsDbContext db,
        int hostId,
        string validUnit,
        CancellationToken ct)
    {
        var matched = await FindBoundProjectsAsync(db, hostId, validUnit, ct);
        if (matched.Count == 0)
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var project in matched)
        {
            project.BoundServiceUnit = null;
            project.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return matched.Select(p => p.Name).ToList();
    }

    internal static string BuildDeleteServiceScript(string validUnit)
    {
        var escapedUnit = PosixShellEscaper.Escape(validUnit);
        var targetPath = $"/etc/systemd/system/{validUnit}";
        var dropInDir = $"/etc/systemd/system/{validUnit}.d";
        var escapedTarget = PosixShellEscaper.Escape(targetPath);
        var escapedDropInDir = PosixShellEscaper.Escape(dropInDir);

        var script = $$"""
            set -e
            TARGET={{escapedTarget}}
            DROPIN_DIR={{escapedDropInDir}}
            FP=$(systemctl show {{escapedUnit}} -p FragmentPath --value 2>/dev/null || true)
            if [ ! -f "$TARGET" ] || [ -L "$TARGET" ]; then
              echo "__DELETE_REJECTED_NOT_CUSTOM__:${FP:-missing}"
              exit 0
            fi
            if [ -n "$FP" ] && [ "$FP" != "$TARGET" ]; then
              echo "__DELETE_REJECTED_NOT_CUSTOM__:$FP"
              exit 0
            fi
            STOP_OUT=$(systemctl stop {{escapedUnit}} 2>&1) || {
              STATE=$(systemctl is-active {{escapedUnit}} 2>/dev/null || true)
              if [ "$STATE" = "active" ] || [ "$STATE" = "activating" ] || [ "$STATE" = "reloading" ]; then
                echo "$STOP_OUT" >&2
                exit 1
              fi
            }
            systemctl disable {{escapedUnit}} 2>&1 || true
            rm -f "$TARGET"
            if [ -d "$DROPIN_DIR" ]; then
              rm -rf "$DROPIN_DIR"
            fi
            systemctl daemon-reload
            systemctl reset-failed {{escapedUnit}} 2>/dev/null || true
            echo "__DELETE_OK__"
            """;

        return script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    public async Task<JournalLogsResponseDto> GetJournalLogsAsync(int hostId, string unitName, int lines = 200, bool errorsOnly = false, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var clampedLines = Math.Clamp(lines, 10, 5000);
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var escapedUnit = PosixShellEscaper.Escape(validUnit);
        var errFlag = errorsOnly ? " -p err" : string.Empty;
        var cmd = $"journalctl -u {escapedUnit} -n {clampedLines} --no-pager{errFlag}";

        var res = await executor.ExecuteAsync(ssh, host, cmd, requiresSudo: false, scrubber, ct: ct);
        if (res.ExitCode != 0 && host.UseSudo)
        {
            res = await executor.ExecuteAsync(ssh, host, cmd, requiresSudo: true, scrubber, ct: ct);
        }

        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("JOURNALCTL_FAILED", $"查询 journalctl 日志失败: {res.StandardError}", 502);
        }

        return new JournalLogsResponseDto(validUnit, clampedLines, res.StandardOutput);
    }

    internal async Task<SystemdServiceSummaryDto> FetchSingleServiceStateAsync(
        Renci.SshNet.SshClient ssh,
        HostEntity host,
        string validUnit,
        SecretScrubber? scrubber,
        CancellationToken ct)
    {
        var escapedUnit = PosixShellEscaper.Escape(validUnit);
        var cmd = $"systemctl show {escapedUnit} --no-pager -p LoadState,ActiveState,SubState,UnitFileState,Description,FragmentPath,MainPID,MemoryCurrent,WorkingDirectory";
        var res = await executor.ExecuteAsync(ssh, host, cmd, requiresSudo: false, scrubber, ct: ct);

        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in res.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0)
            {
                props[line[..idx].Trim()] = line[(idx + 1)..].TrimEnd('\r');
            }
        }

        var path = props.GetValueOrDefault("FragmentPath");
        int.TryParse(props.GetValueOrDefault("MainPID"), out var pid);
        long.TryParse(props.GetValueOrDefault("MemoryCurrent"), out var mem);
        var boundProjects = await FindBoundProjectsAsync(db, host.Id, validUnit, ct);

        return new SystemdServiceSummaryDto(
            validUnit,
            props.GetValueOrDefault("LoadState") ?? "unknown",
            props.GetValueOrDefault("ActiveState") ?? "unknown",
            props.GetValueOrDefault("SubState") ?? "unknown",
            props.GetValueOrDefault("UnitFileState") ?? "unknown",
            props.GetValueOrDefault("Description"),
            path,
            !string.IsNullOrEmpty(path) && path.StartsWith("/etc/systemd/system/", StringComparison.Ordinal),
            ProtectedServicesGuard.IsProtected(validUnit),
            boundProjects.Count > 0,
            pid > 0 ? pid : null,
            mem > 0 && mem < (1L << 62) ? mem : null,
            string.IsNullOrWhiteSpace(props.GetValueOrDefault("WorkingDirectory")) ? null : props["WorkingDirectory"],
            boundProjects.Count > 0 ? boundProjects.Select(p => p.Name).ToList() : null);
    }

    private async Task<HostEntity> LoadHostAsync(int hostId, CancellationToken ct)
        => await db.Hosts.FindAsync([hostId], ct)
           ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到服务器 #{hostId}。", 404);
}
