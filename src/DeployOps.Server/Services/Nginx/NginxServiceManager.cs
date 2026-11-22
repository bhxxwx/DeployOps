using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;

namespace DeployOps.Server.Services.Nginx;

public interface INginxServiceManager
{
    Task<NginxOverviewDto> GetOverviewAsync(int hostId, CancellationToken ct = default);
    Task<NginxFileContentDto> GetFileContentAsync(int hostId, string relativePath, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> SaveFileAsync(int hostId, SaveNginxFileRequest request, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> CreateFileAsync(int hostId, CreateNginxFileRequest request, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> RenameFileAsync(int hostId, RenameNginxFileRequest request, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> DeleteFileAsync(int hostId, string relativePath, string? confirmRelativePath = null, bool validateBeforeApply = true, bool reloadAfterDelete = false, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> ToggleSiteAsync(int hostId, ToggleNginxSiteRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<NginxBackupItemDto>> ListBackupsAsync(int hostId, string relativePath, CancellationToken ct = default);
    Task<NginxBackupContentDto> GetBackupContentAsync(int hostId, string relativePath, string backupId, CancellationToken ct = default);
    Task<SaveNginxFileResultDto> RestoreBackupAsync(int hostId, RestoreNginxBackupRequest request, CancellationToken ct = default);
    Task<NginxCommandResultDto> ExecuteServiceActionAsync(int hostId, NginxServiceActionRequest request, CancellationToken ct = default);
    Task<NginxCommandResultDto> TestConfigAsync(int hostId, CancellationToken ct = default);
    Task<NginxFullDumpResponseDto> GetFullConfigDumpAsync(int hostId, CancellationToken ct = default);
    Task<NginxLogsResponseDto> GetLogTailAsync(int hostId, string fileName, int lines = 200, CancellationToken ct = default);
    Task<NginxCommandResultDto> InstallNginxAsync(int hostId, CancellationToken ct = default);
}

public sealed partial class NginxServiceManager(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ILogger<NginxServiceManager> logger) : INginxServiceManager
{
    public const string ConfigRoot = "/etc/nginx";
    public const string LogRoot = "/var/log/nginx";
    public const string BackupRoot = "/var/backups/deployops-nginx";
    private const int MaxEditableBytes = 2 * 1024 * 1024;
    private const int MaxBackupsPerFile = 20;

    private static readonly HashSet<string> AllowedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "start", "stop", "restart", "reload", "enable", "disable"
    };

    private static readonly HashSet<string> ProtectedRelativePaths = new(StringComparer.Ordinal)
    {
        "nginx.conf",
        "mime.types",
        "proxy_params",
        "fastcgi_params",
        "fastcgi.conf",
        "uwsgi_params",
        "scgi_params",
        "koi-utf",
        "koi-win",
        "win-utf"
    };

    private static readonly HashSet<string> ParamsRelativePaths = new(StringComparer.Ordinal)
    {
        "mime.types",
        "proxy_params",
        "fastcgi_params",
        "fastcgi.conf",
        "uwsgi_params",
        "scgi_params",
        "koi-utf",
        "koi-win",
        "win-utf"
    };

    [GeneratedRegex(@"in\s+([^\s:]+):(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NginxErrorLocationRegex();

    private sealed record RemoteNginxFileRaw(
        string rel,
        string name,
        string dir,
        bool is_symlink,
        string? symlink_target,
        bool is_site_avail,
        bool? is_site_enabled,
        long size,
        long mtime,
        List<string>? server_names);

    private const string ProbeScript = """
        NGINX_BIN=$(command -v nginx 2>/dev/null || true)
        if [ -z "$NGINX_BIN" ] && [ -x /usr/sbin/nginx ]; then NGINX_BIN=/usr/sbin/nginx; fi
        echo "__NGINX_BIN__=$NGINX_BIN"
        if [ -n "$NGINX_BIN" ]; then
          echo "__NGINX_VER__=$($NGINX_BIN -v 2>&1 | head -n 1 || true)"
        else
          echo "__NGINX_VER__="
        fi
        echo "__HAS_APT__=$(command -v apt-get >/dev/null 2>&1 && echo 1 || echo 0)"
        SYS_RUNNING=0
        if [ -d /run/systemd/system ]; then SYS_RUNNING=1; fi
        echo "__HAS_SYSTEMD__=$SYS_RUNNING"
        if [ "$SYS_RUNNING" -eq 1 ]; then
          echo "__ACTIVE_STATE__=$(systemctl show nginx.service -p ActiveState --value 2>/dev/null || echo unknown)"
          echo "__SUB_STATE__=$(systemctl show nginx.service -p SubState --value 2>/dev/null || echo unknown)"
          echo "__UNIT_FILE_STATE__=$(systemctl show nginx.service -p UnitFileState --value 2>/dev/null || echo unknown)"
          echo "__MAIN_PID__=$(systemctl show nginx.service -p MainPID --value 2>/dev/null || echo 0)"
        else
          echo "__ACTIVE_STATE__=unknown"
          echo "__SUB_STATE__=unknown"
          echo "__UNIT_FILE_STATE__=unknown"
          echo "__MAIN_PID__=0"
        fi
        echo "__WORKER_COUNT__=$(pgrep -f 'nginx: worker process' 2>/dev/null | wc -l | tr -d ' ' || echo 0)"
        if [ -n "$NGINX_BIN" ]; then
          set +e
          TEST_OUT=$($NGINX_BIN -t </dev/null 2>&1)
          TEST_EXIT=$?
          set -e
          echo "__TEST_EXIT__=$TEST_EXIT"
          echo "__TEST_START__"
          printf '%s\n' "$TEST_OUT"
          echo "__TEST_END__"
        else
          echo "__TEST_EXIT__=-1"
          echo "__TEST_START__"
          echo "__TEST_END__"
        fi
        echo "__LOGS_START__"
        if [ -d /var/log/nginx ]; then
          find /var/log/nginx -maxdepth 1 -type f -printf '%f\n' 2>/dev/null | sort || ls -1 /var/log/nginx 2>/dev/null || true
        fi
        echo "__LOGS_END__"
        if [ -d /etc/nginx ] && command -v python3 >/dev/null 2>&1; then
          python3 - <<'PYEOF'
        import os, json, re

        root = '/etc/nginx'
        enabled_dir = os.path.join(root, 'sites-enabled')
        enabled_targets = set()
        if os.path.isdir(enabled_dir):
            for entry in os.listdir(enabled_dir):
                ep = os.path.join(enabled_dir, entry)
                if os.path.islink(ep) or os.path.isfile(ep):
                    try:
                        enabled_targets.add(os.path.realpath(ep))
                    except OSError:
                        pass

        server_name_re = re.compile(r'server_name\s+([^;]+);', re.IGNORECASE)

        def extract_server_names(path):
            names = []
            seen = set()
            try:
                with open(path, 'r', encoding='utf-8', errors='replace') as f:
                    lines = []
                    for line in f:
                        idx = line.find('#')
                        lines.append(line[:idx] if idx >= 0 else line)
                    text = ' '.join(lines)
                for m in server_name_re.finditer(text):
                    for tok in m.group(1).split():
                        t = tok.strip().lower()
                        if not t or t in ('_', 'localhost') or t.startswith('~') or t.startswith('*') or t.startswith('$'):
                            continue
                        if t not in seen:
                            seen.add(t)
                            names.append(t)
                        if len(names) >= 10:
                            return names
            except OSError:
                pass
            return names

        items = []
        for dirpath, dirnames, filenames in os.walk(root):
            dirnames[:] = sorted([d for d in dirnames if not d.startswith('.')])
            for fn in sorted(filenames):
                if fn.startswith('.') or fn.endswith(('.swp', '.swo', '~', '.bak')) or fn.endswith('.so'):
                    continue
                fp = os.path.join(dirpath, fn)
                rel = os.path.relpath(fp, root).replace('\\', '/')
                is_link = os.path.islink(fp)
                link_target = None
                if is_link:
                    try:
                        link_target = os.readlink(fp)
                    except OSError:
                        link_target = None
                try:
                    st = os.lstat(fp) if is_link else os.stat(fp)
                except OSError:
                    continue
                if is_link:
                    try:
                        target_stat = os.stat(fp)
                        size = target_stat.st_size
                        mtime = int(target_stat.st_mtime)
                    except OSError:
                        size = st.st_size
                        mtime = int(st.st_mtime)
                else:
                    size = st.st_size
                    mtime = int(st.st_mtime)
                if size > 2 * 1024 * 1024:
                    continue
                if not is_link:
                    try:
                        with open(fp, 'rb') as bf:
                            chunk = bf.read(1024)
                            if b'\x00' in chunk:
                                continue
                    except OSError:
                        continue

                rel_dir = os.path.dirname(rel).replace('\\', '/')
                is_site_avail = rel.startswith('sites-available/') and '/' not in rel[len('sites-available/'):]
                is_site_enabled = None
                if is_site_avail:
                    try:
                        real_fp = os.path.realpath(fp)
                        sym_path = os.path.join(enabled_dir, fn)
                        is_site_enabled = (real_fp in enabled_targets) or (os.path.islink(sym_path) and os.path.realpath(sym_path) == real_fp)
                    except OSError:
                        is_site_enabled = False

                server_names = []
                if (rel.startswith('sites-available/') or rel.startswith('conf.d/') or (rel.startswith('sites-enabled/') and not is_link)) and not is_link:
                    server_names = extract_server_names(fp)

                items.append({
                    'rel': rel,
                    'name': fn,
                    'dir': rel_dir,
                    'is_symlink': is_link,
                    'symlink_target': link_target,
                    'is_site_avail': is_site_avail,
                    'is_site_enabled': is_site_enabled,
                    'size': size,
                    'mtime': mtime,
                    'server_names': server_names,
                })

        print('__FILES_JSON__=' + json.dumps(items, separators=(',', ':')))
        PYEOF
        else
          echo "__FILES_JSON__=[]"
        fi
        :
        """;

    public async Task<NginxOverviewDto> GetOverviewAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, NormalizeScript(ProbeScript), requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            var errDetail = CombineCommandOutput(res);
            logger.LogWarning("探测远端 Nginx 环境失败 | HostId={HostId} Error={Error}", hostId, errDetail);
            throw new DeployOpsException("NGINX_PROBE_FAILED", $"探测远端 Nginx 环境失败: {errDetail}", 502);
        }

        return ParseOverviewOutput(res.StandardOutput);
    }

    public async Task<NginxFileContentDto> GetFileContentAsync(int hostId, string relativePath, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(relativePath);
        var fullPath = $"{ConfigRoot}/{validRel}";
        var backupDir = $"{BackupRoot}/{EncodeBackupKey(validRel)}";
        var host = await LoadHostAsync(hostId, ct);

        var escapedFull = PosixShellEscaper.Escape(fullPath);
        var escapedBackupDir = PosixShellEscaper.Escape(backupDir);
        var escapedEnabledLink = PosixShellEscaper.Escape($"{ConfigRoot}/sites-enabled/{Path.GetFileName(validRel)}");
        var isSiteAvail = IsSitesAvailableSingleFile(validRel);

        var script = NormalizeScript($$"""
            TARGET={{escapedFull}}
            BACKUP_DIR={{escapedBackupDir}}
            if [ ! -e "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            if [ -d "$TARGET" ]; then
              echo "__IS_DIR__"
              exit 0
            fi
            SIZE=$(wc -c < "$TARGET" | tr -d ' ')
            if [ "$SIZE" -gt {{MaxEditableBytes}} ]; then
              echo "__TOO_LARGE__=$SIZE"
              exit 0
            fi
            MTIME=$(stat -c '%Y' "$TARGET" 2>/dev/null || echo 0)
            BACKUP_COUNT=0
            if [ -d "$BACKUP_DIR" ]; then
              BACKUP_COUNT=$(find "$BACKUP_DIR" -maxdepth 1 -name '*.bak' 2>/dev/null | wc -l | tr -d ' ')
            fi
            SITE_ENABLED=""
            if [ "{{(isSiteAvail ? "1" : "0")}}" = "1" ]; then
              LINK_PATH={{escapedEnabledLink}}
              if [ -e "$LINK_PATH" ] && [ "$(readlink -f "$LINK_PATH" 2>/dev/null)" = "$(readlink -f "$TARGET" 2>/dev/null)" ]; then
                SITE_ENABLED="1"
              else
                SITE_ENABLED="0"
              fi
            fi
            echo "__META__=$SIZE|$MTIME|$BACKUP_COUNT|$SITE_ENABLED"
            echo "__B64_START__"
            base64 "$TARGET" | tr -d '\r\n'
            echo ""
            echo "__B64_END__"
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_READ_FAILED", $"读取 Nginx 配置文件 [{validRel}] 失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_NOT_FOUND", $"远端不存在配置文件: {fullPath}", 404);
        }
        if (lines.Contains("__IS_DIR__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_IS_DIRECTORY", $"目标路径是目录而非文件: {fullPath}", 400);
        }
        var tooLargeLine = lines.FirstOrDefault(l => l.StartsWith("__TOO_LARGE__=", StringComparison.Ordinal));
        if (tooLargeLine is not null)
        {
            throw new DeployOpsException("NGINX_FILE_TOO_LARGE", $"文件超过 2MB 编辑限制 ({tooLargeLine["__TOO_LARGE__=".Length..]} 字节)。", 400);
        }

        long sizeBytes = 0;
        long mtime = 0;
        int backupCount = 0;
        bool? siteEnabled = isSiteAvail ? false : null;

        var metaLine = lines.FirstOrDefault(l => l.StartsWith("__META__=", StringComparison.Ordinal));
        if (metaLine is not null)
        {
            var parts = metaLine["__META__=".Length..].Split('|');
            if (parts.Length >= 1) _ = long.TryParse(parts[0], out sizeBytes);
            if (parts.Length >= 2) _ = long.TryParse(parts[1], out mtime);
            if (parts.Length >= 3) _ = int.TryParse(parts[2], out backupCount);
            if (parts.Length >= 4 && isSiteAvail)
            {
                siteEnabled = parts[3].Trim() == "1";
            }
        }

        var b64 = ExtractBetweenMarkers(lines, "__B64_START__", "__B64_END__");
        string content;
        try
        {
            var bytes = string.IsNullOrEmpty(b64) ? [] : Convert.FromBase64String(b64);
            if (bytes.Contains((byte)0))
            {
                throw new DeployOpsException("NGINX_BINARY_FILE", $"文件 [{validRel}] 包含二进制空字节，不支持文本编辑。", 400);
            }
            content = PosixShellEscaper.NormalizeToLf(Encoding.UTF8.GetString(bytes));
        }
        catch (FormatException ex)
        {
            throw new DeployOpsException("NGINX_DECODE_FAILED", $"解码配置文件 [{validRel}] 失败: {ex.Message}", 502);
        }

        return new NginxFileContentDto(
            validRel,
            fullPath,
            content,
            sizeBytes,
            mtime,
            IsProtectedFile(validRel),
            isSiteAvail,
            siteEnabled,
            backupCount);
    }

    public async Task<SaveNginxFileResultDto> SaveFileAsync(int hostId, SaveNginxFileRequest request, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(request.RelativePath);
        var fullPath = $"{ConfigRoot}/{validRel}";
        var backupDir = $"{BackupRoot}/{EncodeBackupKey(validRel)}";
        var backupId = GenerateBackupId();
        var lfContent = PosixShellEscaper.NormalizeToLf(request.Content ?? string.Empty);
        var contentB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(lfContent));

        var host = await LoadHostAsync(hostId, ct);
        var guid = Guid.NewGuid().ToString("N");
        var tempNewPath = $"/tmp/deployops_ng_new_{guid}";
        var escapedTarget = PosixShellEscaper.Escape(fullPath);
        var escapedBackupDir = PosixShellEscaper.Escape(backupDir);
        var escapedTmpNew = PosixShellEscaper.Escape(tempNewPath);
        var escapedTmpOrig = PosixShellEscaper.Escape($"/tmp/deployops_ng_orig_{guid}");
        var useSftpUpload = contentB64.Length > 60_000;

        var validateBlock = BuildValidateBlock(
            request.ValidateBeforeApply,
            """
            if [ "$HAD_ORIG" -eq 1 ] && [ -f "$TMP_ORIG" ]; then
              cp -p "$TMP_ORIG" "$TARGET"
            else
              rm -f "$TARGET"
            fi
            """);

        var reloadBlock = BuildReloadBlock(request.ReloadAfterSave);

        var writeTempBlock = useSftpUpload
            ? """
              if [ ! -f "$TMP_NEW" ]; then
                echo "临时上传文件丢失: $TMP_NEW" >&2
                exit 1
              fi
              """
            : $"printf '%s' '{contentB64}' | base64 -d > \"$TMP_NEW\"";

        var script = NormalizeScript($$"""
            set -e
            TARGET={{escapedTarget}}
            BACKUP_DIR={{escapedBackupDir}}
            TMP_NEW={{escapedTmpNew}}
            TMP_ORIG={{escapedTmpOrig}}
            HAD_ORIG=0
            CREATED_BACKUP=""
            cleanup() {
              rm -f "$TMP_NEW" "$TMP_ORIG"
            }
            trap cleanup EXIT

            if [ -L "$TARGET" ]; then
              echo "__SYMLINK_REJECTED__"
              exit 0
            fi

            mkdir -p "$(dirname "$TARGET")"
            if [ -f "$TARGET" ]; then
              HAD_ORIG=1
              cp -p "$TARGET" "$TMP_ORIG"
              mkdir -p "$BACKUP_DIR"
              cp -p "$TARGET" "$BACKUP_DIR/{{backupId}}.bak"
              CREATED_BACKUP="{{backupId}}"
              ls -1t "$BACKUP_DIR"/*.bak 2>/dev/null | tail -n +{{MaxBackupsPerFile + 1}} | xargs -r rm -f || true
            fi

            {{writeTempBlock}}
            chmod 0644 "$TMP_NEW"
            chown root:root "$TMP_NEW" 2>/dev/null || true
            mv -f "$TMP_NEW" "$TARGET"
            echo "__BACKUP_ID__=$CREATED_BACKUP"
            {{validateBlock}}
            {{reloadBlock}}
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        if (useSftpUpload)
        {
            using var sftp = await session.ConnectSftpAsync(ct);
            await using var ms = new MemoryStream(Encoding.UTF8.GetBytes(lfContent));
            await Task.Run(() => sftp.UploadFile(ms, tempNewPath, canOverride: true), ct);
        }
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            var err = CombineCommandOutput(res);
            logger.LogWarning("保存 Nginx 配置文件失败 | HostId={HostId} Path={Path} Error={Error}", hostId, validRel, err);
            throw new DeployOpsException("NGINX_SAVE_FAILED", $"保存 Nginx 配置文件失败: {err}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__SYMLINK_REJECTED__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_SYMLINK_EDIT_BLOCKED", $"[{validRel}] 是软链接文件，请直接编辑 sites-available/ 下的源配置文件。", 400);
        }

        return BuildSaveResult(hostId, validRel, fullPath, lines, request.ValidateBeforeApply, request.ReloadAfterSave, "配置保存成功");
    }

    public async Task<SaveNginxFileResultDto> CreateFileAsync(int hostId, CreateNginxFileRequest request, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(request.RelativePath);
        if (validRel.StartsWith("sites-enabled/", StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException("INVALID_NGINX_PATH", "请勿直接在 sites-enabled/ 下新建文件，请创建到 sites-available/ 或 conf.d/ 目录。", 400);
        }

        var fullPath = $"{ConfigRoot}/{validRel}";
        var content = RenderTemplate(request.TemplateKey, request.Domain, request.UpstreamPort, request.RootPath);
        var contentB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
        var isSiteAvail = IsSitesAvailableSingleFile(validRel);
        var shouldEnable = request.EnableSite && isSiteAvail;
        var enabledLinkPath = $"{ConfigRoot}/sites-enabled/{Path.GetFileName(validRel)}";

        var host = await LoadHostAsync(hostId, ct);
        var guid = Guid.NewGuid().ToString("N");
        var escapedTarget = PosixShellEscaper.Escape(fullPath);
        var escapedLink = PosixShellEscaper.Escape(enabledLinkPath);
        var escapedTmpNew = PosixShellEscaper.Escape($"/tmp/deployops_ng_create_{guid}");

        var linkBlock = shouldEnable
            ? $$"""
              mkdir -p {{PosixShellEscaper.Escape($"{ConfigRoot}/sites-enabled")}}
              ln -sfn "$TARGET" "$LINK_PATH"
              CREATED_LINK=1
              """
            : string.Empty;

        var validateBlock = BuildValidateBlock(
            request.ValidateBeforeApply,
            """
            if [ "$CREATED_LINK" -eq 1 ]; then
              rm -f "$LINK_PATH"
            fi
            rm -f "$TARGET"
            """);

        var reloadBlock = BuildReloadBlock(request.ReloadAfterSave);

        var script = NormalizeScript($$"""
            set -e
            TARGET={{escapedTarget}}
            LINK_PATH={{escapedLink}}
            TMP_NEW={{escapedTmpNew}}
            CREATED_LINK=0
            trap 'rm -f "$TMP_NEW"' EXIT

            if [ -e "$TARGET" ] || [ -L "$TARGET" ]; then
              echo "__ALREADY_EXISTS__"
              exit 0
            fi

            mkdir -p "$(dirname "$TARGET")"
            printf '%s' '{{contentB64}}' | base64 -d > "$TMP_NEW"
            chmod 0644 "$TMP_NEW"
            mv "$TMP_NEW" "$TARGET"
            {{linkBlock}}
            {{validateBlock}}
            {{reloadBlock}}
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_CREATE_FAILED", $"创建 Nginx 配置文件失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__ALREADY_EXISTS__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_EXISTS", $"目标配置文件已存在: {fullPath}", 409);
        }

        return BuildSaveResult(hostId, validRel, fullPath, lines, request.ValidateBeforeApply, request.ReloadAfterSave, "配置文件创建成功");
    }

    public async Task<SaveNginxFileResultDto> RenameFileAsync(int hostId, RenameNginxFileRequest request, CancellationToken ct = default)
    {
        var oldRel = PosixShellEscaper.ValidateNginxRelativePath(request.OldRelativePath);
        var newRel = PosixShellEscaper.ValidateNginxRelativePath(request.NewRelativePath);

        if (string.Equals(oldRel, newRel, StringComparison.Ordinal))
        {
            throw new DeployOpsException("INVALID_NGINX_PATH", "新旧文件路径相同。", 400);
        }

        if (IsProtectedFile(oldRel) || IsProtectedFile(newRel))
        {
            throw new DeployOpsException("PROTECTED_NGINX_FILE", $"[{oldRel}] 属于 Nginx 核心文件，禁止重命名。", 403);
        }

        if (oldRel.StartsWith("sites-enabled/", StringComparison.OrdinalIgnoreCase) ||
            newRel.StartsWith("sites-enabled/", StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException("INVALID_NGINX_PATH", "禁止直接重命名或移动到 sites-enabled/ 目录。", 400);
        }

        var oldFull = $"{ConfigRoot}/{oldRel}";
        var newFull = $"{ConfigRoot}/{newRel}";
        var oldIsSite = IsSitesAvailableSingleFile(oldRel);
        var newIsSite = IsSitesAvailableSingleFile(newRel);
        var oldLink = $"{ConfigRoot}/sites-enabled/{Path.GetFileName(oldRel)}";
        var newLink = $"{ConfigRoot}/sites-enabled/{Path.GetFileName(newRel)}";

        var host = await LoadHostAsync(hostId, ct);
        var validateBlock = BuildValidateBlock(
            request.ValidateBeforeApply,
            """
            mv "$NEW_PATH" "$OLD_PATH"
            if [ "$MOVED_LINK" -eq 1 ]; then
              rm -f "$NEW_LINK"
              ln -sfn "$OLD_PATH" "$OLD_LINK"
            elif [ "$REMOVED_LINK" -eq 1 ]; then
              ln -sfn "$OLD_PATH" "$OLD_LINK"
            fi
            """);

        var reloadBlock = BuildReloadBlock(request.ReloadAfterSave);

        var script = NormalizeScript($$"""
            set -e
            OLD_PATH={{PosixShellEscaper.Escape(oldFull)}}
            NEW_PATH={{PosixShellEscaper.Escape(newFull)}}
            OLD_LINK={{PosixShellEscaper.Escape(oldLink)}}
            NEW_LINK={{PosixShellEscaper.Escape(newLink)}}
            OLD_IS_SITE="{{(oldIsSite ? "1" : "0")}}"
            NEW_IS_SITE="{{(newIsSite ? "1" : "0")}}"
            MOVED_LINK=0
            REMOVED_LINK=0

            if [ ! -f "$OLD_PATH" ] || [ -L "$OLD_PATH" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            if [ -e "$NEW_PATH" ] || [ -L "$NEW_PATH" ]; then
              echo "__TARGET_EXISTS__"
              exit 0
            fi

            HAD_ACTIVE_LINK=0
            if [ "$OLD_IS_SITE" = "1" ] && [ -L "$OLD_LINK" ] && [ "$(readlink -f "$OLD_LINK" 2>/dev/null)" = "$(readlink -f "$OLD_PATH" 2>/dev/null)" ]; then
              HAD_ACTIVE_LINK=1
            fi

            mkdir -p "$(dirname "$NEW_PATH")"
            mv "$OLD_PATH" "$NEW_PATH"

            if [ "$HAD_ACTIVE_LINK" -eq 1 ]; then
              rm -f "$OLD_LINK"
              if [ "$NEW_IS_SITE" = "1" ]; then
                ln -sfn "$NEW_PATH" "$NEW_LINK"
                MOVED_LINK=1
              else
                REMOVED_LINK=1
              fi
            fi

            {{validateBlock}}
            {{reloadBlock}}
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_RENAME_FAILED", $"重命名配置文件失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_NOT_FOUND", $"源文件不存在或为软链接: {oldFull}", 404);
        }
        if (lines.Contains("__TARGET_EXISTS__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_EXISTS", $"目标路径已存在文件: {newFull}", 409);
        }

        return BuildSaveResult(hostId, newRel, newFull, lines, request.ValidateBeforeApply, request.ReloadAfterSave, $"已重命名为 {newRel}");
    }

    public async Task<SaveNginxFileResultDto> DeleteFileAsync(
        int hostId,
        string relativePath,
        string? confirmRelativePath = null,
        bool validateBeforeApply = true,
        bool reloadAfterDelete = false,
        CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(relativePath);
        if (IsProtectedFile(validRel))
        {
            throw new DeployOpsException("PROTECTED_NGINX_FILE", $"[{validRel}] 属于 Nginx 核心系统文件，禁止删除。", 403);
        }

        if (!string.Equals(confirmRelativePath?.Trim().Replace('\\', '/'), validRel, StringComparison.Ordinal))
        {
            throw new DeployOpsException("CONFIRMATION_REQUIRED", $"删除 [{validRel}] 属于高危操作，请输入完整路径 [{validRel}] 以确认。", 400);
        }

        var fullPath = $"{ConfigRoot}/{validRel}";
        var backupDir = $"{BackupRoot}/{EncodeBackupKey(validRel)}";
        var backupId = GenerateBackupId();
        var isSiteAvail = IsSitesAvailableSingleFile(validRel);
        var siteLinkPath = $"{ConfigRoot}/sites-enabled/{Path.GetFileName(validRel)}";

        var host = await LoadHostAsync(hostId, ct);
        var guid = Guid.NewGuid().ToString("N");
        var escapedTmpOrig = PosixShellEscaper.Escape($"/tmp/deployops_ng_del_{guid}");

        var validateBlock = BuildValidateBlock(
            validateBeforeApply,
            """
            cp -p "$TMP_ORIG" "$TARGET"
            if [ "$HAD_LINK" -eq 1 ]; then
              ln -sfn "$TARGET" "$LINK_PATH"
            fi
            """);

        var reloadBlock = BuildReloadBlock(reloadAfterDelete);

        var script = NormalizeScript($$"""
            set -e
            TARGET={{PosixShellEscaper.Escape(fullPath)}}
            BACKUP_DIR={{PosixShellEscaper.Escape(backupDir)}}
            LINK_PATH={{PosixShellEscaper.Escape(siteLinkPath)}}
            IS_SITE="{{(isSiteAvail ? "1" : "0")}}"
            TMP_ORIG={{escapedTmpOrig}}
            HAD_LINK=0
            trap 'rm -f "$TMP_ORIG"' EXIT

            if [ ! -e "$TARGET" ] && [ ! -L "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi

            if [ -L "$TARGET" ]; then
              rm -f "$TARGET"
              echo "__BACKUP_ID__="
              {{validateBlock}}
              {{reloadBlock}}
              exit 0
            fi

            cp -p "$TARGET" "$TMP_ORIG"
            mkdir -p "$BACKUP_DIR"
            cp -p "$TARGET" "$BACKUP_DIR/{{backupId}}.bak"
            ls -1t "$BACKUP_DIR"/*.bak 2>/dev/null | tail -n +{{MaxBackupsPerFile + 1}} | xargs -r rm -f || true
            echo "__BACKUP_ID__={{backupId}}"

            if [ "$IS_SITE" = "1" ] && [ -L "$LINK_PATH" ] && [ "$(readlink -f "$LINK_PATH" 2>/dev/null)" = "$(readlink -f "$TARGET" 2>/dev/null)" ]; then
              HAD_LINK=1
              rm -f "$LINK_PATH"
            fi

            rm -f "$TARGET"
            {{validateBlock}}
            {{reloadBlock}}
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_DELETE_FAILED", $"删除配置文件失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_NOT_FOUND", $"远端不存在配置文件: {fullPath}", 404);
        }

        return BuildSaveResult(hostId, validRel, fullPath, lines, validateBeforeApply, reloadAfterDelete, $"已删除 {validRel}（删除前已自动备份）");
    }

    public async Task<SaveNginxFileResultDto> ToggleSiteAsync(int hostId, ToggleNginxSiteRequest request, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(request.RelativePath);
        if (!IsSitesAvailableSingleFile(validRel))
        {
            throw new DeployOpsException("INVALID_NGINX_SITE", "仅支持对 sites-available/ 下的站点配置文件执行启用或停用操作。", 400);
        }

        var fullPath = $"{ConfigRoot}/{validRel}";
        var linkPath = $"{ConfigRoot}/sites-enabled/{Path.GetFileName(validRel)}";
        var host = await LoadHostAsync(hostId, ct);

        var validateBlock = BuildValidateBlock(
            request.ValidateBeforeApply,
            """
            if [ "$PREV_LINK_EXISTS" -eq 1 ]; then
              if [ -n "$PREV_LINK_TARGET" ]; then
                ln -sfn "$PREV_LINK_TARGET" "$LINK_PATH"
              fi
            else
              rm -f "$LINK_PATH"
            fi
            """);

        var reloadBlock = BuildReloadBlock(request.ReloadAfterToggle);

        var actionBlock = request.Enabled
            ? """
              mkdir -p "$(dirname "$LINK_PATH")"
              ln -sfn "$TARGET" "$LINK_PATH"
              """
            : """
              rm -f "$LINK_PATH"
              """;

        var script = NormalizeScript($$"""
            set -e
            TARGET={{PosixShellEscaper.Escape(fullPath)}}
            LINK_PATH={{PosixShellEscaper.Escape(linkPath)}}
            if [ ! -f "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            PREV_LINK_EXISTS=0
            PREV_LINK_TARGET=""
            if [ -L "$LINK_PATH" ]; then
              PREV_LINK_EXISTS=1
              PREV_LINK_TARGET=$(readlink "$LINK_PATH" 2>/dev/null || true)
            fi
            {{actionBlock}}
            {{validateBlock}}
            {{reloadBlock}}
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_TOGGLE_FAILED", $"切换站点启用状态失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_FILE_NOT_FOUND", $"远端不存在站点配置: {fullPath}", 404);
        }

        var okMsg = request.Enabled ? $"已启用站点 {Path.GetFileName(validRel)}" : $"已停用站点 {Path.GetFileName(validRel)}";
        return BuildSaveResult(hostId, validRel, fullPath, lines, request.ValidateBeforeApply, request.ReloadAfterToggle, okMsg);
    }

    public async Task<IReadOnlyList<NginxBackupItemDto>> ListBackupsAsync(int hostId, string relativePath, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(relativePath);
        var backupDir = $"{BackupRoot}/{EncodeBackupKey(validRel)}";
        var host = await LoadHostAsync(hostId, ct);

        var script = NormalizeScript($$"""
            BACKUP_DIR={{PosixShellEscaper.Escape(backupDir)}}
            if [ ! -d "$BACKUP_DIR" ]; then
              exit 0
            fi
            for f in $(ls -1t "$BACKUP_DIR"/*.bak 2>/dev/null || true); do
              [ -f "$f" ] || continue
              BN=$(basename "$f" .bak)
              SZ=$(wc -c < "$f" | tr -d ' ')
              MT=$(stat -c '%Y' "$f" 2>/dev/null || echo 0)
              echo "$BN|$SZ|$MT"
            done
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_BACKUP_LIST_FAILED", $"读取配置备份列表失败: {CombineCommandOutput(res)}", 502);
        }

        var items = new List<NginxBackupItemDto>();
        foreach (var line in res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|');
            if (parts.Length < 2) continue;
            var id = parts[0];
            _ = long.TryParse(parts[1], out var size);
            long mtime = 0;
            if (parts.Length >= 3) _ = long.TryParse(parts[2], out mtime);
            var createdUtc = mtime > 0
                ? DateTimeOffset.FromUnixTimeSeconds(mtime).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'")
                : id;
            items.Add(new NginxBackupItemDto(id, validRel, createdUtc, size));
        }

        return items;
    }

    public async Task<NginxBackupContentDto> GetBackupContentAsync(int hostId, string relativePath, string backupId, CancellationToken ct = default)
    {
        var validRel = PosixShellEscaper.ValidateNginxRelativePath(relativePath);
        var validId = PosixShellEscaper.ValidateNginxBackupId(backupId);
        var backupFile = $"{BackupRoot}/{EncodeBackupKey(validRel)}/{validId}.bak";
        var host = await LoadHostAsync(hostId, ct);

        var script = NormalizeScript($$"""
            BF={{PosixShellEscaper.Escape(backupFile)}}
            if [ ! -f "$BF" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            echo "__B64_START__"
            base64 "$BF" | tr -d '\r\n'
            echo ""
            echo "__B64_END__"
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_BACKUP_READ_FAILED", $"读取备份内容失败: {CombineCommandOutput(res)}", 502);
        }

        var lines = res.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NGINX_BACKUP_NOT_FOUND", $"备份不存在: {validId}", 404);
        }

        var b64 = ExtractBetweenMarkers(lines, "__B64_START__", "__B64_END__");
        var bytes = string.IsNullOrEmpty(b64) ? [] : Convert.FromBase64String(b64);
        var content = PosixShellEscaper.NormalizeToLf(Encoding.UTF8.GetString(bytes));
        return new NginxBackupContentDto(validId, validRel, content);
    }

    public async Task<SaveNginxFileResultDto> RestoreBackupAsync(int hostId, RestoreNginxBackupRequest request, CancellationToken ct = default)
    {
        var backup = await GetBackupContentAsync(hostId, request.RelativePath, request.BackupId, ct);
        return await SaveFileAsync(
            hostId,
            new SaveNginxFileRequest(
                backup.RelativePath,
                backup.Content,
                request.ValidateBeforeApply,
                request.ReloadAfterRestore),
            ct);
    }

    public async Task<NginxCommandResultDto> ExecuteServiceActionAsync(int hostId, NginxServiceActionRequest request, CancellationToken ct = default)
    {
        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedActions.Contains(action))
        {
            throw new DeployOpsException("INVALID_NGINX_ACTION", $"不支持的 Nginx 服务操作: {request.Action}");
        }

        var host = await LoadHostAsync(hostId, ct);
        var cmd = $"systemctl {action} nginx";
        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, cmd, requiresSudo: true, scrubber, ct: ct);
        var output = CombineCommandOutput(res);
        var success = res.ExitCode == 0;
        var updated = await TryGetOverviewAsync(host, hostId, ct);

        if (success)
        {
            logger.LogInformation("执行 Nginx 服务操作成功 | HostId={HostId} Action={Action}", hostId, action);
        }
        else
        {
            logger.LogWarning("执行 Nginx 服务操作失败 | HostId={HostId} Action={Action} Output={Output}", hostId, action, output);
        }

        return new NginxCommandResultDto(
            success,
            cmd,
            string.IsNullOrWhiteSpace(output) ? (success ? $"已成功执行 {cmd}" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    public async Task<NginxCommandResultDto> TestConfigAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, "nginx -t 2>&1", requiresSudo: true, scrubber, ct: ct);
        var output = CombineCommandOutput(res);
        var updated = await TryGetOverviewAsync(host, hostId, ct);
        return new NginxCommandResultDto(
            res.ExitCode == 0,
            "nginx -t",
            string.IsNullOrWhiteSpace(output) ? (res.ExitCode == 0 ? "syntax is ok" : $"退出码: {res.ExitCode}") : output,
            updated);
    }

    public async Task<NginxFullDumpResponseDto> GetFullConfigDumpAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, "nginx -T 2>&1", requiresSudo: true, scrubber, ct: ct);
        return new NginxFullDumpResponseDto(res.ExitCode == 0, PosixShellEscaper.NormalizeToLf(CombineCommandOutput(res)));
    }

    public async Task<NginxLogsResponseDto> GetLogTailAsync(int hostId, string fileName, int lines = 200, CancellationToken ct = default)
    {
        var validFile = PosixShellEscaper.ValidateNginxLogFileName(fileName);
        var clampedLines = Math.Clamp(lines, 10, 2000);
        var fullPath = $"{LogRoot}/{validFile}";
        var host = await LoadHostAsync(hostId, ct);

        var script = NormalizeScript($$"""
            LF={{PosixShellEscaper.Escape(fullPath)}}
            if [ ! -f "$LF" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            tail -n {{clampedLines}} "$LF" 2>&1
            :
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("NGINX_LOG_READ_FAILED", $"读取 Nginx 日志失败: {CombineCommandOutput(res)}", 502);
        }

        var output = PosixShellEscaper.NormalizeToLf(res.StandardOutput);
        if (output.Trim() == "__NOT_FOUND__")
        {
            throw new DeployOpsException("NGINX_LOG_NOT_FOUND", $"远端不存在日志文件: {fullPath}", 404);
        }

        return new NginxLogsResponseDto(validFile, fullPath, clampedLines, output);
    }

    public async Task<NginxCommandResultDto> InstallNginxAsync(int hostId, CancellationToken ct = default)
    {
        var host = await LoadHostAsync(hostId, ct);
        const string summary = "apt-get update && apt-get install -y nginx && systemctl enable --now nginx";
        var script = NormalizeScript("""
            set -e
            if ! command -v apt-get >/dev/null 2>&1; then
              echo "当前服务器未检测到 apt-get，无法通过 APT 自动安装 Nginx。" >&2
              exit 1
            fi
            export DEBIAN_FRONTEND=noninteractive
            apt-get update
            apt-get install -y nginx
            if [ -d /run/systemd/system ]; then
              systemctl enable --now nginx || true
            fi
            nginx -v 2>&1
            :
            """);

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
        var updated = await TryGetOverviewAsync(host, hostId, ct);

        if (success)
        {
            logger.LogInformation("一键安装 Nginx 成功 | HostId={HostId}", hostId);
        }
        else
        {
            logger.LogWarning("一键安装 Nginx 失败 | HostId={HostId} ExitCode={ExitCode}", hostId, res.ExitCode);
        }

        return new NginxCommandResultDto(
            success,
            summary,
            string.IsNullOrWhiteSpace(output) ? (success ? "Nginx 安装完成" : $"命令退出码: {res.ExitCode}") : output,
            updated);
    }

    internal static NginxOverviewDto ParseOverviewOutput(string output)
    {
        string nginxBin = string.Empty;
        string nginxVer = string.Empty;
        bool hasApt = false;
        bool hasSystemd = false;
        string activeState = "unknown";
        string subState = "unknown";
        string unitFileState = "unknown";
        int? mainPid = null;
        int workerCount = 0;
        int testExit = -1;
        string filesJson = "[]";
        var testLines = new List<string>();
        var logFiles = new List<string>();
        var section = string.Empty;

        foreach (var rawLine in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine == "__TEST_START__") { section = "test"; continue; }
            if (rawLine == "__TEST_END__") { section = string.Empty; continue; }
            if (rawLine == "__LOGS_START__") { section = "logs"; continue; }
            if (rawLine == "__LOGS_END__") { section = string.Empty; continue; }

            if (section == "test") { testLines.Add(rawLine); continue; }
            if (section == "logs")
            {
                var trimmedLog = rawLine.Trim();
                if (!string.IsNullOrEmpty(trimmedLog)) logFiles.Add(trimmedLog);
                continue;
            }

            if (rawLine.StartsWith("__NGINX_BIN__=", StringComparison.Ordinal))
                nginxBin = rawLine["__NGINX_BIN__=".Length..].Trim();
            else if (rawLine.StartsWith("__NGINX_VER__=", StringComparison.Ordinal))
                nginxVer = rawLine["__NGINX_VER__=".Length..].Trim();
            else if (rawLine.StartsWith("__HAS_APT__=", StringComparison.Ordinal))
                hasApt = rawLine["__HAS_APT__=".Length..].Trim() == "1";
            else if (rawLine.StartsWith("__HAS_SYSTEMD__=", StringComparison.Ordinal))
                hasSystemd = rawLine["__HAS_SYSTEMD__=".Length..].Trim() == "1";
            else if (rawLine.StartsWith("__ACTIVE_STATE__=", StringComparison.Ordinal))
                activeState = rawLine["__ACTIVE_STATE__=".Length..].Trim();
            else if (rawLine.StartsWith("__SUB_STATE__=", StringComparison.Ordinal))
                subState = rawLine["__SUB_STATE__=".Length..].Trim();
            else if (rawLine.StartsWith("__UNIT_FILE_STATE__=", StringComparison.Ordinal))
                unitFileState = rawLine["__UNIT_FILE_STATE__=".Length..].Trim();
            else if (rawLine.StartsWith("__MAIN_PID__=", StringComparison.Ordinal))
            {
                if (int.TryParse(rawLine["__MAIN_PID__=".Length..].Trim(), out var pid) && pid > 0)
                {
                    mainPid = pid;
                }
            }
            else if (rawLine.StartsWith("__WORKER_COUNT__=", StringComparison.Ordinal))
                _ = int.TryParse(rawLine["__WORKER_COUNT__=".Length..].Trim(), out workerCount);
            else if (rawLine.StartsWith("__TEST_EXIT__=", StringComparison.Ordinal))
                _ = int.TryParse(rawLine["__TEST_EXIT__=".Length..].Trim(), out testExit);
            else if (rawLine.StartsWith("__FILES_JSON__=", StringComparison.Ordinal))
                filesJson = rawLine["__FILES_JSON__=".Length..].Trim();
        }

        var installed = !string.IsNullOrWhiteSpace(nginxBin);
        var testOutput = string.Join('\n', testLines).Trim();
        bool? configValid = installed && testExit >= 0 ? testExit == 0 : null;

        List<RemoteNginxFileRaw> rawFiles;
        try
        {
            rawFiles = JsonSerializer.Deserialize<List<RemoteNginxFileRaw>>(string.IsNullOrWhiteSpace(filesJson) ? "[]" : filesJson) ?? [];
        }
        catch (JsonException)
        {
            rawFiles = [];
        }

        var files = rawFiles.Select(r => new NginxConfigFileItemDto(
            r.rel,
            $"{ConfigRoot}/{r.rel}",
            r.name,
            r.dir ?? string.Empty,
            ClassifyRelativePath(r.rel),
            r.is_symlink,
            r.symlink_target,
            r.is_site_avail,
            r.is_site_enabled,
            IsProtectedFile(r.rel),
            r.size,
            r.mtime,
            r.server_names ?? [])).ToList();

        return new NginxOverviewDto(
            installed,
            string.IsNullOrWhiteSpace(nginxVer) ? null : nginxVer,
            installed ? nginxBin : null,
            ConfigRoot,
            string.IsNullOrWhiteSpace(activeState) ? "unknown" : activeState,
            string.IsNullOrWhiteSpace(subState) ? "unknown" : subState,
            string.IsNullOrWhiteSpace(unitFileState) ? "unknown" : unitFileState,
            mainPid,
            workerCount,
            hasApt,
            hasSystemd,
            configValid,
            string.IsNullOrWhiteSpace(testOutput) ? null : testOutput,
            files,
            logFiles);
    }

    internal static string ClassifyRelativePath(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (string.Equals(normalized, "nginx.conf", StringComparison.Ordinal))
        {
            return "main";
        }

        if (normalized.StartsWith("sites-available/", StringComparison.Ordinal) ||
            normalized.StartsWith("conf.d/", StringComparison.Ordinal) ||
            normalized.StartsWith("sites-enabled/", StringComparison.Ordinal))
        {
            return "site";
        }

        if (normalized.StartsWith("snippets/", StringComparison.Ordinal))
        {
            return "snippet";
        }

        if (ParamsRelativePaths.Contains(normalized) ||
            (!normalized.Contains('/') && normalized.EndsWith("_params", StringComparison.Ordinal)))
        {
            return "params";
        }

        return "other";
    }

    internal static bool IsProtectedFile(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        return ProtectedRelativePaths.Contains(normalized);
    }

    internal static int? ParseNginxErrorLine(string? output, string expectedFullPath)
    {
        if (string.IsNullOrWhiteSpace(output) || string.IsNullOrWhiteSpace(expectedFullPath))
        {
            return null;
        }

        string? enabledAliasPath = null;
        const string availPrefix = ConfigRoot + "/sites-available/";
        if (expectedFullPath.StartsWith(availPrefix, StringComparison.Ordinal))
        {
            var sub = expectedFullPath[availPrefix.Length..];
            if (!sub.Contains('/'))
            {
                enabledAliasPath = $"{ConfigRoot}/sites-enabled/{sub}";
            }
        }

        foreach (Match match in NginxErrorLocationRegex().Matches(output))
        {
            var errPath = match.Groups[1].Value.Trim();
            if (string.Equals(errPath, expectedFullPath, StringComparison.Ordinal) ||
                (enabledAliasPath is not null && string.Equals(errPath, enabledAliasPath, StringComparison.Ordinal)))
            {
                if (int.TryParse(match.Groups[2].Value, out var lineNum) && lineNum > 0)
                {
                    return lineNum;
                }
            }
        }

        return null;
    }

    internal static string RenderTemplate(
        string? templateKey,
        string? domain = null,
        int? upstreamPort = null,
        string? rootPath = null)
    {
        var key = (templateKey ?? "blank").Trim().ToLowerInvariant();
        var serverName = SanitizeTemplateServerName(domain);
        var firstDomain = serverName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "example.com";
        if (firstDomain == "_") firstDomain = "example.com";
        var port = Math.Clamp(upstreamPort ?? 5000, 1, 65535);
        var webRoot = SanitizeTemplateRoot(rootPath);

        var raw = key switch
        {
            "blank" => """
                # Nginx configuration file

                """,
            "reverse-proxy" => $$"""
                server {
                    listen 80;
                    listen [::]:80;
                    server_name {{serverName}};

                    client_max_body_size 50m;

                    location / {
                        proxy_pass http://127.0.0.1:{{port}};
                        proxy_set_header Host $host;
                        proxy_set_header X-Real-IP $remote_addr;
                        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
                        proxy_set_header X-Forwarded-Proto $scheme;
                    }
                }
                """,
            "aspnet-proxy" => $$"""
                server {
                    listen 80;
                    listen [::]:80;
                    server_name {{serverName}};

                    client_max_body_size 100m;

                    location / {
                        proxy_pass http://127.0.0.1:{{port}};
                        proxy_http_version 1.1;
                        proxy_set_header Upgrade $http_upgrade;
                        proxy_set_header Connection $http_connection;
                        proxy_cache_bypass $http_upgrade;
                        proxy_set_header Host $host;
                        proxy_set_header X-Real-IP $remote_addr;
                        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
                        proxy_set_header X-Forwarded-Proto $scheme;
                        proxy_read_timeout 300s;
                    }
                }
                """,
            "static-spa" => $$"""
                server {
                    listen 80;
                    listen [::]:80;
                    server_name {{serverName}};

                    root {{webRoot}};
                    index index.html index.htm;

                    location / {
                        try_files $uri $uri/ /index.html;
                    }

                    location ~* \.(?:css|js|jpg|jpeg|gif|png|svg|ico|webp|woff2?)$ {
                        expires 30d;
                        add_header Cache-Control "public, immutable";
                    }
                }
                """,
            "https-proxy" => $$"""
                server {
                    listen 80;
                    listen [::]:80;
                    server_name {{serverName}};
                    return 301 https://$host$request_uri;
                }

                server {
                    listen 443 ssl http2;
                    listen [::]:443 ssl http2;
                    server_name {{serverName}};

                    ssl_certificate /etc/letsencrypt/live/{{firstDomain}}/fullchain.pem;
                    ssl_certificate_key /etc/letsencrypt/live/{{firstDomain}}/privkey.pem;
                    ssl_protocols TLSv1.2 TLSv1.3;
                    ssl_prefer_server_ciphers on;

                    client_max_body_size 100m;

                    location / {
                        proxy_pass http://127.0.0.1:{{port}};
                        proxy_http_version 1.1;
                        proxy_set_header Upgrade $http_upgrade;
                        proxy_set_header Connection $http_connection;
                        proxy_cache_bypass $http_upgrade;
                        proxy_set_header Host $host;
                        proxy_set_header X-Real-IP $remote_addr;
                        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
                        proxy_set_header X-Forwarded-Proto $scheme;
                    }
                }
                """,
            "snippet-proxy-headers" => """
                # 通用反向代理与 WebSocket 转发头片段
                proxy_http_version 1.1;
                proxy_set_header Upgrade $http_upgrade;
                proxy_set_header Connection $http_connection;
                proxy_cache_bypass $http_upgrade;
                proxy_set_header Host $host;
                proxy_set_header X-Real-IP $remote_addr;
                proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
                proxy_set_header X-Forwarded-Proto $scheme;
                proxy_buffering off;
                """,
            "snippet-security-headers" => """
                # 安全响应头与 Gzip 优化片段
                add_header X-Frame-Options "SAMEORIGIN" always;
                add_header X-Content-Type-Options "nosniff" always;
                add_header Referrer-Policy "strict-origin-when-cross-origin" always;

                gzip on;
                gzip_vary on;
                gzip_min_length 1024;
                gzip_types text/plain text/css application/json application/javascript text/xml application/xml text/javascript;
                """,
            _ => throw new DeployOpsException("INVALID_NGINX_TEMPLATE", $"不支持的 Nginx 配置模板: {templateKey}")
        };

        return PosixShellEscaper.NormalizeToLf(raw);
    }

    internal static string GetProbeScript() => NormalizeScript(ProbeScript);

    internal static string BuildValidateBlock(bool validateBeforeApply, string rollbackCommands)
    {
        if (!validateBeforeApply)
        {
            return NormalizeScript("""
                echo "__TEST_RC__=0"
                echo "__TEST_START__"
                echo "__TEST_END__"
                """);
        }

        return NormalizeScript($$"""
            set +e
            TEST_OUT=$(nginx -t </dev/null 2>&1)
            TEST_RC=$?
            set -e
            echo "__TEST_RC__=$TEST_RC"
            echo "__TEST_START__"
            printf '%s\n' "$TEST_OUT"
            echo "__TEST_END__"
            if [ "$TEST_RC" -ne 0 ]; then
            {{rollbackCommands}}
              echo "__ROLLED_BACK__=1"
              exit 0
            fi
            """);
    }

    internal static string BuildReloadBlock(bool reloadAfter)
    {
        if (!reloadAfter)
        {
            return string.Empty;
        }

        return NormalizeScript("""
            set +e
            if [ -d /run/systemd/system ]; then
              RELOAD_OUT=$(systemctl reload nginx </dev/null 2>&1)
              RELOAD_RC=$?
            else
              RELOAD_OUT=$(nginx -s reload </dev/null 2>&1)
              RELOAD_RC=$?
            fi
            set -e
            echo "__RELOAD_RC__=$RELOAD_RC"
            echo "__RELOAD_START__"
            printf '%s\n' "$RELOAD_OUT"
            echo "__RELOAD_END__"
            """);
    }

    internal static string EncodeBackupKey(string relativePath)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(relativePath))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static bool IsSitesAvailableSingleFile(string relativePath)
    {
        const string prefix = "sites-available/";
        if (!relativePath.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }
        var sub = relativePath[prefix.Length..];
        return sub.Length > 0 && !sub.Contains('/');
    }

    private SaveNginxFileResultDto BuildSaveResult(
        int hostId,
        string relativePath,
        string fullPath,
        string[] lines,
        bool validateBeforeApply,
        bool reloadAfterSave,
        string successBaseMessage)
    {
        var backupIdLine = lines.FirstOrDefault(l => l.StartsWith("__BACKUP_ID__=", StringComparison.Ordinal));
        var backupId = backupIdLine is not null ? backupIdLine["__BACKUP_ID__=".Length..].Trim() : null;
        if (string.IsNullOrEmpty(backupId)) backupId = null;

        var testRcLine = lines.FirstOrDefault(l => l.StartsWith("__TEST_RC__=", StringComparison.Ordinal));
        var testRc = testRcLine is not null && int.TryParse(testRcLine["__TEST_RC__=".Length..].Trim(), out var parsedTestRc)
            ? parsedTestRc
            : 0;
        var testOut = ExtractBetweenMarkers(lines, "__TEST_START__", "__TEST_END__");
        var rolledBack = lines.Any(l => l == "__ROLLED_BACK__=1");

        if (validateBeforeApply && testRc != 0)
        {
            var errLine = ParseNginxErrorLine(testOut, fullPath);
            logger.LogWarning("Nginx 配置校验失败并已回滚 | HostId={HostId} Path={Path} ErrorLine={ErrorLine}", hostId, relativePath, errLine);
            return new SaveNginxFileResultDto(
                false,
                relativePath,
                backupId,
                rolledBack,
                true,
                false,
                testOut,
                rolledBack ? "nginx -t 语法校验未通过，已自动回滚原配置" : "nginx -t 语法校验未通过",
                errLine);
        }

        var reloadRcLine = lines.FirstOrDefault(l => l.StartsWith("__RELOAD_RC__=", StringComparison.Ordinal));
        var hasReload = reloadRcLine is not null;
        var reloadRc = reloadRcLine is not null && int.TryParse(reloadRcLine["__RELOAD_RC__=".Length..].Trim(), out var parsedReloadRc)
            ? parsedReloadRc
            : 0;
        var reloadOut = ExtractBetweenMarkers(lines, "__RELOAD_START__", "__RELOAD_END__");

        var combinedOutput = string.Join(
            '\n',
            new[] { testOut, reloadOut }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();

        if (reloadAfterSave && hasReload && reloadRc != 0)
        {
            return new SaveNginxFileResultDto(
                false,
                relativePath,
                backupId,
                false,
                validateBeforeApply,
                false,
                combinedOutput,
                $"{successBaseMessage}，但重载 Nginx 服务失败（请检查 Nginx 是否正在运行）");
        }

        var msg = reloadAfterSave && hasReload
            ? $"{successBaseMessage}并已平滑重载 Nginx"
            : validateBeforeApply
                ? $"{successBaseMessage}（nginx -t 校验通过）"
                : $"{successBaseMessage}（未执行 nginx -t 校验）";

        return new SaveNginxFileResultDto(
            true,
            relativePath,
            backupId,
            false,
            validateBeforeApply,
            reloadAfterSave && hasReload && reloadRc == 0,
            string.IsNullOrWhiteSpace(combinedOutput) ? msg : combinedOutput,
            msg);
    }

    private async Task<NginxOverviewDto?> TryGetOverviewAsync(HostEntity host, int hostId, CancellationToken ct)
    {
        try
        {
            var scrubber = new SecretScrubber();
            using var session = sessionFactory.CreateSession(host, scrubber);
            using var ssh = await session.ConnectSshAsync(ct);
            var res = await executor.ExecuteAsync(ssh, host, NormalizeScript(ProbeScript), requiresSudo: true, scrubber, ct: ct);
            return res.ExitCode == 0 ? ParseOverviewOutput(res.StandardOutput) : null;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "刷新 Nginx 状态概览失败 | HostId={HostId}", hostId);
            return null;
        }
    }

    private async Task<HostEntity> LoadHostAsync(int hostId, CancellationToken ct)
        => await db.Hosts.FindAsync([hostId], ct)
           ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到服务器 #{hostId}。", 404);

    private static string GenerateBackupId()
        => DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");

    private static string NormalizeScript(string script)
        => script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string ExtractBetweenMarkers(string[] lines, string startMarker, string endMarker)
    {
        var collecting = false;
        var sb = new List<string>();
        foreach (var line in lines)
        {
            if (line == startMarker) { collecting = true; continue; }
            if (line == endMarker) { collecting = false; continue; }
            if (collecting) sb.Add(line);
        }
        return string.Join('\n', sb).Trim();
    }

    private static string SanitizeTemplateServerName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "example.com";
        }

        var tokens = raw.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var clean = new List<string>();
        foreach (var tok in tokens)
        {
            var t = tok.Replace("https://", "", StringComparison.OrdinalIgnoreCase)
                .Replace("http://", "", StringComparison.OrdinalIgnoreCase)
                .TrimEnd('/')
                .ToLowerInvariant();
            if (t == "_")
            {
                clean.Add("_");
                continue;
            }
            try
            {
                clean.Add(PosixShellEscaper.ValidateDomainName(t));
            }
            catch (DeployOpsException)
            {
                if (IPAddress.TryParse(t, out _))
                {
                    clean.Add(t);
                }
            }
        }

        return clean.Count > 0 ? string.Join(' ', clean.Distinct(StringComparer.OrdinalIgnoreCase)) : "example.com";
    }

    private static string SanitizeTemplateRoot(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "/var/www/html";
        }

        var trimmed = raw.Trim();
        try
        {
            return PosixShellEscaper.ValidateRemoteDirectory(trimmed);
        }
        catch (DeployOpsException)
        {
            return "/var/www/html";
        }
    }

    private static string CombineCommandOutput(RemoteCommandResult res)
        => string.Join('\n', new[] { res.StandardOutput, res.StandardError }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
}
