using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using DeployOps.Server.Services.Systemd;

namespace DeployOps.Server.Services.Tmux;

public interface ITmuxMigrationService
{
    Task<IReadOnlyList<TmuxPaneDto>> ScanPanesAsync(int hostId, CancellationToken ct = default);
    Task<TmuxMigrateResultDto> MigrateAsync(int hostId, TmuxMigrateRequest request, CancellationToken ct = default);
}

public sealed class TmuxMigrationService(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ISystemdServiceManager systemdManager,
    ILogger<TmuxMigrationService> logger) : ITmuxMigrationService
{
    private const string ScanScript = """
        if ! command -v tmux >/dev/null 2>&1; then
          echo "[]"
          exit 0
        fi
        python3 - <<'PYEOF'
        import subprocess, os, json, pwd

        p = subprocess.run(
            ['tmux', 'list-panes', '-a', '-F', '#{session_name}\t#{window_index}\t#{window_name}\t#{pane_index}\t#{pane_pid}\t#{pane_current_path}\t#{pane_current_command}'],
            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True
        )
        if p.returncode != 0 or not p.stdout.strip():
            print("[]")
            sys.exit(0) if 'sys' in globals() else exit(0)

        ps_out = subprocess.run(['ps', '-eo', 'pid=,ppid=,comm='], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True).stdout
        children = {}
        comms = {}
        for line in ps_out.splitlines():
            parts = line.strip().split(None, 2)
            if len(parts) < 3: continue
            try:
                pid, ppid, comm = int(parts[0]), int(parts[1]), parts[2]
                children.setdefault(ppid, []).append(pid)
                comms[pid] = comm
            except ValueError:
                pass

        shells = {'bash', 'sh', 'zsh', 'fish', 'dash', 'tmux', 'sudo', 'su'}

        def find_leaf_app(root_pid):
            # BFS/DFS down child process tree preferring non-shell descendant
            queue = list(children.get(root_pid, []))
            best = root_pid
            visited = {root_pid}
            while queue:
                cur = queue.pop(0)
                if cur in visited: continue
                visited.add(cur)
                c_name = comms.get(cur, '')
                if c_name not in shells and c_name != 'ps' and c_name != 'python3':
                    best = cur
                elif best == root_pid:
                    best = cur
                queue.extend(children.get(cur, []))
            return best

        def read_cmdline(pid):
            try:
                with open(f'/proc/{pid}/cmdline', 'rb') as f:
                    raw = f.read().split(b'\x00')
                    parts = [x.decode('utf-8', 'replace') for x in raw if x]
                    return ' '.join(parts) if parts else None
            except OSError:
                return None

        def read_cwd(pid):
            try:
                return os.readlink(f'/proc/{pid}/cwd')
            except OSError:
                return None

        def read_user(pid):
            try:
                uid = os.stat(f'/proc/{pid}').st_uid
                return pwd.getpwuid(uid).pw_name
            except Exception:
                return None

        def read_env(pid):
            env = {}
            try:
                with open(f'/proc/{pid}/environ', 'rb') as f:
                    for item in f.read().split(b'\x00'):
                        if b'=' in item:
                            k, v = item.split(b'=', 1)
                            env[k.decode('utf-8', 'replace')] = v.decode('utf-8', 'replace')
            except OSError:
                pass
            return env

        res = []
        for line in p.stdout.splitlines():
            cols = line.split('\t')
            if len(cols) < 7: continue
            sess, widx, wname, pidx, ppid_s, ppath, pcmd = cols[:7]
            try:
                ppid = int(ppid_s)
            except ValueError:
                continue
            target_pid = find_leaf_app(ppid)
            res.append({
                'session': sess,
                'window_index': int(widx),
                'window_name': wname,
                'pane_index': int(pidx),
                'pane_pid': ppid,
                'pane_path': ppath,
                'pane_cmd': pcmd,
                'target_pid': target_pid,
                'resolved_cmd': read_cmdline(target_pid),
                'resolved_cwd': read_cwd(target_pid) or ppath,
                'proc_user': read_user(target_pid),
                'env': read_env(target_pid)
            })

        print(json.dumps(res, separators=(',', ':')))
        PYEOF
        """;

    public async Task<IReadOnlyList<TmuxPaneDto>> ScanPanesAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal) && host.UseSudo;
        var res = await executor.ExecuteAsync(ssh, host, ScanScript, requiresSudo: false, scrubber, ct: ct);

        // If panes belong to another user or /proc/<pid>/environ needs elevated read, optionally retry with sudo if empty or failed
        if (res.ExitCode != 0 && needsSudo)
        {
            res = await executor.ExecuteAsync(ssh, host, ScanScript, requiresSudo: true, scrubber, ct: ct);
        }

        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("TMUX_SCAN_FAILED", $"扫描远端 tmux 会话失败: {res.StandardError}");
        }

        var jsonLine = res.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "[]";
        return TmuxProcessTreeParser.ParsePayload(jsonLine);
    }

    public async Task<TmuxMigrateResultDto> MigrateAsync(int hostId, TmuxMigrateRequest request, CancellationToken ct = default)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(request.UnitName);
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();

        // 1. Verify and save the .service unit (without starting yet so old port holder doesn't collide)
        await systemdManager.SaveAndApplyAsync(
            hostId,
            validUnit,
            new SaveSystemdServiceRequest(request.RawContent, request.EnableOnBoot, RestartAfterSave: false),
            ct);

        bool killedOld = false;
        string? killMessage = null;

        // 2. Gracefully stop original tmux process if requested
        if (request.KillExistingTmuxProcess && request.TargetPid is > 1)
        {
            using var session = sessionFactory.CreateSession(host, scrubber);
            using var ssh = await session.ConnectSshAsync(ct);

            var pid = request.TargetPid.Value;
            var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal) && host.UseSudo;

            var killScript = $$"""
                if kill -0 {{pid}} 2>/dev/null; then
                  kill -INT {{pid}} 2>/dev/null || true
                  for i in $(seq 1 25); do
                    if ! kill -0 {{pid}} 2>/dev/null; then
                      echo "EXITED_CLEANLY"
                      exit 0
                    fi
                    sleep 0.2
                  done
                  echo "STILL_RUNNING"
                else
                  echo "ALREADY_EXITED"
                fi
                """;

            var killRes = await executor.ExecuteAsync(ssh, host, killScript, requiresSudo: needsSudo, scrubber, ct: ct);
            var statusTag = killRes.StandardOutput.Trim();
            if (statusTag is "EXITED_CLEANLY" or "ALREADY_EXITED")
            {
                killedOld = true;
                killMessage = statusTag == "EXITED_CLEANLY"
                    ? $"已向原进程 PID {pid} 发送 SIGINT 并确认退出释放端口。"
                    : $"原进程 PID {pid} 已退出。";
            }
            else
            {
                throw new DeployOpsException(
                    "TMUX_PROCESS_STILL_RUNNING",
                    $"向原进程 PID {pid} 发送 SIGINT 后 5 秒内未退出，为避免端口冲突已暂停启动新服务。请先在远端确认终止原进程后重试。",
                    409);
            }
        }

        // 3. Start and verify the systemd unit
        var activeState = "inactive";
        var subState = "dead";
        var output = "已写入 systemd 配置并完成 daemon-reload。";

        if (request.StartNow)
        {
            var startResult = await systemdManager.ExecuteActionAsync(
                hostId,
                validUnit,
                new SystemdActionRequest("start"),
                ct);

            activeState = startResult.UpdatedState?.ActiveState ?? "unknown";
            subState = startResult.UpdatedState?.SubState ?? "unknown";
            output = $"服务 {validUnit} 已启动，当前状态: {activeState} ({subState})";
        }

        logger.LogInformation(
            "完成 tmux 迁移 | HostId={HostId} Unit={Unit} KilledOld={KilledOld} ActiveState={ActiveState}",
            hostId, validUnit, killedOld, activeState);

        return new TmuxMigrateResultDto(
            validUnit,
            killedOld,
            killMessage,
            request.StartNow && activeState == "active",
            activeState,
            subState,
            output);
    }

    private async Task<HostEntity> LoadHostAsync(int hostId, CancellationToken ct)
        => await db.Hosts.FindAsync([hostId], ct)
           ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到服务器 #{hostId}。", 404);
}
