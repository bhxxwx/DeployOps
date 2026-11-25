using System.Text;
using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using DeployOps.Server.Services.Sync;
using DeployOps.Server.Services.Systemd;
using Microsoft.EntityFrameworkCore;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace DeployOps.Server.Services.ProjectFiles;

public interface IProjectFileManager
{
    Task<ProjectDirectoryListingDto> ListDirectoryAsync(int projectId, string? relativePath, CancellationToken ct = default);
    Task<ProjectFileContentDto> ReadFileAsync(int projectId, string relativePath, CancellationToken ct = default);
    Task<SaveProjectFileResultDto> SaveFileAsync(int projectId, SaveProjectFileRequest request, CancellationToken ct = default);
    Task<ProjectFileActionResultDto> CreateEntryAsync(int projectId, CreateProjectFileEntryRequest request, CancellationToken ct = default);
    Task<ProjectFileActionResultDto> RenameEntryAsync(int projectId, RenameProjectFileEntryRequest request, CancellationToken ct = default);
    Task<ProjectFileActionResultDto> DeleteEntryAsync(int projectId, string relativePath, CancellationToken ct = default);
    Task<ProjectFileActionResultDto> UploadFileAsync(int projectId, string? parentRelativePath, string fileName, Stream fileStream, bool overwrite, CancellationToken ct = default);
    Task<(Stream Stream, string FileName, string ContentType, IAsyncDisposable Cleanup)> OpenDownloadAsync(int projectId, string? relativePath, bool archiveDirectory, CancellationToken ct = default);
}

public sealed class ProjectFileManager(
    DeployOpsDbContext db,
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ISystemdServiceManager systemdManager,
    ILogger<ProjectFileManager> logger) : IProjectFileManager
{
    public const int MaxEditableBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record RemoteEntryRaw(
        string name,
        bool is_dir,
        bool is_symlink,
        long size,
        long mtime,
        string? perms);

    public async Task<ProjectDirectoryListingDto> ListDirectoryAsync(int projectId, string? relativePath, CancellationToken ct = default)
    {
        var (project, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var relDir = NormalizeOptionalRelativePath(relativePath);
        var targetDir = string.IsNullOrEmpty(relDir) ? rootDir : $"{rootDir}/{relDir}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedTarget = PosixShellEscaper.Escape(targetDir);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        var script = NormalizeScript($$"""
            {{sandboxCheck}}
            if [ ! -d "$ROOT" ]; then
              echo "__ROOT_MISSING__"
              exit 0
            fi
            if [ ! -e "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            if [ ! -d "$TARGET" ]; then
              echo "__NOT_DIR__"
              exit 0
            fi
            if command -v python3 >/dev/null 2>&1; then
              echo "__JSON_START__"
              python3 - "$TARGET" <<'PYEOF'
            import json, os, stat, sys
            target = sys.argv[1]
            items = []
            try:
                with os.scandir(target) as it:
                    for entry in it:
                        try:
                            is_symlink = entry.is_symlink()
                            st = entry.stat(follow_symlinks=True)
                            is_dir = stat.S_ISDIR(st.st_mode)
                            size = 0 if is_dir else st.st_size
                            mtime = int(st.st_mtime)
                            perms = stat.filemode(st.st_mode)
                        except OSError:
                            is_symlink = entry.is_symlink()
                            is_dir = entry.is_dir(follow_symlinks=False)
                            size = 0
                            mtime = 0
                            perms = None
                        items.append({
                            "name": entry.name,
                            "is_dir": is_dir,
                            "is_symlink": is_symlink,
                            "size": size,
                            "mtime": mtime,
                            "perms": perms,
                        })
            except PermissionError:
                print("__PERM_DENIED__", file=sys.stderr)
                sys.exit(13)
            print(json.dumps(items, ensure_ascii=False))
            PYEOF
              echo "__JSON_END__"
            else
              echo "__RAW_START__"
              for entry in "$TARGET"/* "$TARGET"/.[!.]* "$TARGET"/..?*; do
                [ -e "$entry" ] || [ -L "$entry" ] || continue
                name=$(basename "$entry")
                is_sym=0; [ -L "$entry" ] && is_sym=1
                is_dir=0; [ -d "$entry" ] && is_dir=1
                meta=$(stat -Lc '%s|%Y|%A' "$entry" 2>/dev/null || echo '0|0|')
                printf '%s\t%s\t%s\t%s\n' "$name" "$is_dir" "$is_sym" "$meta"
              done
              echo "__RAW_END__"
            fi
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_FILES_LIST_FAILED", $"读取项目目录 [{targetDir}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标路径超出项目远端工作目录范围，已拒绝访问。", 403);
        }
        if (lines.Contains("__ROOT_MISSING__", StringComparer.Ordinal))
        {
            return new ProjectDirectoryListingDto(project.Id, project.Name, rootDir, relDir, false, []);
        }
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("DIR_NOT_FOUND", $"远端目录不存在: {targetDir}", 404);
        }
        if (lines.Contains("__NOT_DIR__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("NOT_A_DIRECTORY", $"目标路径不是目录: {targetDir}", 400);
        }

        var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DeserializeRules(project.ExcludeRulesJson));
        var entries = new List<ProjectFileEntryDto>();

        var jsonRaw = ExtractBetweenMarkers(lines, "__JSON_START__", "__JSON_END__");
        if (!string.IsNullOrWhiteSpace(jsonRaw))
        {
            var rawItems = JsonSerializer.Deserialize<List<RemoteEntryRaw>>(jsonRaw, JsonOptions) ?? [];
            foreach (var item in rawItems)
            {
                var entryRel = CombineRelativePath(relDir, item.name);
                var isProtected = item.is_dir
                    ? matcher.IsDirectoryExcluded(entryRel)
                    : matcher.IsFileExcluded(entryRel);

                entries.Add(new ProjectFileEntryDto(
                    item.name,
                    entryRel,
                    item.is_dir,
                    item.is_symlink,
                    item.size,
                    item.mtime,
                    item.perms,
                    isProtected));
            }
        }
        else
        {
            var rawBlock = ExtractBetweenMarkers(lines, "__RAW_START__", "__RAW_END__");
            foreach (var row in rawBlock.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var cols = row.Split('\t');
                if (cols.Length < 4) continue;
                var name = cols[0];
                var isDir = cols[1] == "1";
                var isSym = cols[2] == "1";
                var meta = cols[3].Split('|');
                _ = long.TryParse(meta.ElementAtOrDefault(0), out var size);
                _ = long.TryParse(meta.ElementAtOrDefault(1), out var mtime);
                var perms = meta.ElementAtOrDefault(2);
                var entryRel = CombineRelativePath(relDir, name);
                var isProtected = isDir
                    ? matcher.IsDirectoryExcluded(entryRel)
                    : matcher.IsFileExcluded(entryRel);

                entries.Add(new ProjectFileEntryDto(
                    name,
                    entryRel,
                    isDir,
                    isSym,
                    isDir ? 0 : size,
                    mtime,
                    string.IsNullOrWhiteSpace(perms) ? null : perms,
                    isProtected));
            }
        }

        var ordered = entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ProjectDirectoryListingDto(project.Id, project.Name, rootDir, relDir, true, ordered);
    }

    public async Task<ProjectFileContentDto> ReadFileAsync(int projectId, string relativePath, CancellationToken ct = default)
    {
        var (project, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var rel = PosixShellEscaper.ValidateRelativePath(relativePath);
        var fullPath = $"{rootDir}/{rel}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedTarget = PosixShellEscaper.Escape(fullPath);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        var script = NormalizeScript($$"""
            {{sandboxCheck}}
            if [ ! -e "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            if [ -d "$TARGET" ]; then
              echo "__IS_DIR__"
              exit 0
            fi
            SIZE=$(wc -c < "$TARGET" | tr -d ' ')
            MTIME=$(stat -Lc '%Y' "$TARGET" 2>/dev/null || echo 0)
            PERMS=$(stat -Lc '%A' "$TARGET" 2>/dev/null || echo '')
            echo "__META__=$SIZE|$MTIME|$PERMS"
            if [ "$SIZE" -gt {{MaxEditableBytes}} ]; then
              echo "__TOO_LARGE__"
              exit 0
            fi
            echo "__B64_START__"
            base64 "$TARGET" | tr -d '\r\n'
            echo ""
            echo "__B64_END__"
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_FILE_READ_FAILED", $"读取项目文件 [{rel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标文件超出项目远端工作目录范围，已拒绝访问。", 403);
        }
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("FILE_NOT_FOUND", $"远端文件不存在: {fullPath}", 404);
        }
        if (lines.Contains("__IS_DIR__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("IS_DIRECTORY", $"目标路径是目录而非文件: {fullPath}", 400);
        }

        long sizeBytes = 0;
        long mtime = 0;
        string? perms = null;
        var metaLine = lines.FirstOrDefault(l => l.StartsWith("__META__=", StringComparison.Ordinal));
        if (metaLine is not null)
        {
            var parts = metaLine["__META__=".Length..].Split('|');
            _ = long.TryParse(parts.ElementAtOrDefault(0), out sizeBytes);
            _ = long.TryParse(parts.ElementAtOrDefault(1), out mtime);
            var p = parts.ElementAtOrDefault(2)?.Trim();
            perms = string.IsNullOrEmpty(p) ? null : p;
        }

        var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DeserializeRules(project.ExcludeRulesJson));
        var isProtected = matcher.IsFileExcluded(rel);
        var fileName = Path.GetFileName(rel);

        if (lines.Contains("__TOO_LARGE__", StringComparer.Ordinal))
        {
            return new ProjectFileContentDto(
                rel,
                fileName,
                fullPath,
                sizeBytes,
                mtime,
                perms,
                isProtected,
                false,
                true,
                false,
                $"文件大小为 {sizeBytes:N0} 字节，超过 2 MB 在线编辑上限，请直接下载查看。",
                null);
        }

        var b64 = ExtractBetweenMarkers(lines, "__B64_START__", "__B64_END__");
        byte[] bytes;
        try
        {
            bytes = string.IsNullOrEmpty(b64) ? [] : Convert.FromBase64String(b64);
        }
        catch (FormatException ex)
        {
            throw new DeployOpsException("FILE_DECODE_FAILED", $"解码项目文件 [{rel}] 失败: {ex.Message}", 502);
        }

        if (IsBinaryContent(bytes))
        {
            return new ProjectFileContentDto(
                rel,
                fileName,
                fullPath,
                sizeBytes,
                mtime,
                perms,
                isProtected,
                true,
                false,
                false,
                "检测到二进制文件（包含空字节），不支持在线文本编辑，请直接下载。",
                null);
        }

        var content = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return new ProjectFileContentDto(
            rel,
            fileName,
            fullPath,
            sizeBytes,
            mtime,
            perms,
            isProtected,
            false,
            false,
            true,
            null,
            content);
    }

    public async Task<SaveProjectFileResultDto> SaveFileAsync(int projectId, SaveProjectFileRequest request, CancellationToken ct = default)
    {
        var (project, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var rel = PosixShellEscaper.ValidateRelativePath(request.RelativePath);
        var fullPath = $"{rootDir}/{rel}";

        var lfContent = PosixShellEscaper.NormalizeToLf(request.Content ?? string.Empty);
        var bytes = Encoding.UTF8.GetBytes(lfContent);
        if (bytes.Length > MaxEditableBytes)
        {
            throw new DeployOpsException("FILE_TOO_LARGE", "保存内容超过 2 MB 在线编辑限制。", 400);
        }

        var contentB64 = Convert.ToBase64String(bytes);
        var guid = Guid.NewGuid().ToString("N");
        var tempPath = $"/tmp/deployops_pf_{guid}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedTarget = PosixShellEscaper.Escape(fullPath);
        var escapedTemp = PosixShellEscaper.Escape(tempPath);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var useSftpUpload = contentB64.Length > 60_000;
        if (useSftpUpload)
        {
            using var sftp = await session.ConnectSftpAsync(ct);
            using var ms = new MemoryStream(bytes);
            sftp.UploadFile(ms, tempPath, canOverride: true);
        }

        var writeTempBlock = useSftpUpload
            ? string.Empty
            : $"printf '%s' '{contentB64}' | base64 -d > \"$TMP\"";

        var script = NormalizeScript($$"""
            TMP={{escapedTemp}}
            cleanup() { rm -f "$TMP"; }
            trap cleanup EXIT
            {{sandboxCheck}}
            if [ -d "$TARGET" ]; then
              echo "__IS_DIR__"
              exit 0
            fi
            PARENT_DIR=$(dirname "$TARGET")
            if [ ! -d "$PARENT_DIR" ]; then
              echo "__PARENT_MISSING__"
              exit 0
            fi
            {{writeTempBlock}}
            if [ -e "$TARGET" ]; then
              cat "$TMP" > "$TARGET"
            else
              mv "$TMP" "$TARGET"
            fi
            SIZE=$(wc -c < "$TARGET" | tr -d ' ')
            MTIME=$(stat -Lc '%Y' "$TARGET" 2>/dev/null || echo 0)
            echo "__SAVED__=$SIZE|$MTIME"
            """);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_FILE_SAVE_FAILED", $"保存项目文件 [{rel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标文件超出项目远端工作目录范围，已拒绝保存。", 403);
        }
        if (lines.Contains("__IS_DIR__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("IS_DIRECTORY", $"目标路径是目录，无法保存文件内容: {fullPath}", 400);
        }
        if (lines.Contains("__PARENT_MISSING__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PARENT_DIR_MISSING", "目标父目录不存在，请刷新目录树后重试。", 404);
        }

        long sizeBytes = bytes.Length;
        long mtime = 0;
        var savedLine = lines.FirstOrDefault(l => l.StartsWith("__SAVED__=", StringComparison.Ordinal));
        if (savedLine is not null)
        {
            var parts = savedLine["__SAVED__=".Length..].Split('|');
            _ = long.TryParse(parts.ElementAtOrDefault(0), out sizeBytes);
            _ = long.TryParse(parts.ElementAtOrDefault(1), out mtime);
        }

        var serviceRestarted = false;
        var message = $"已保存 {rel}";
        if (request.RestartBoundService && !string.IsNullOrWhiteSpace(project.BoundServiceUnit))
        {
            var restartRes = await systemdManager.ExecuteActionAsync(
                project.HostId,
                project.BoundServiceUnit,
                new SystemdActionRequest("restart", project.BoundServiceUnit),
                ct);
            serviceRestarted = restartRes.Success;
            message = restartRes.Success
                ? $"已保存 {rel} 并重启服务 {project.BoundServiceUnit}"
                : $"已保存 {rel}，但重启服务 {project.BoundServiceUnit} 未成功: {restartRes.Output}";
        }

        logger.LogInformation(
            "项目文件已保存 | ProjectId={ProjectId} Path={Path} Size={Size} RestartService={Restart}",
            projectId, rel, sizeBytes, serviceRestarted);

        return new SaveProjectFileResultDto(true, rel, sizeBytes, mtime, serviceRestarted, message);
    }

    public async Task<ProjectFileActionResultDto> CreateEntryAsync(
        int projectId,
        CreateProjectFileEntryRequest request,
        CancellationToken ct = default)
    {
        var (_, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var parentRel = NormalizeOptionalRelativePath(request.ParentRelativePath);
        var validName = ValidateSingleSegmentName(request.Name);
        var targetRel = CombineRelativePath(parentRel, validName);

        var parentDir = string.IsNullOrEmpty(parentRel) ? rootDir : $"{rootDir}/{parentRel}";
        var fullTarget = $"{rootDir}/{targetRel}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedParent = PosixShellEscaper.Escape(parentDir);
        var escapedTarget = PosixShellEscaper.Escape(fullTarget);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        string createAction;
        if (request.IsDirectory)
        {
            createAction = """
                mkdir "$TARGET"
                echo "__CREATED__"
                """;
        }
        else
        {
            var content = string.IsNullOrEmpty(request.InitialContent)
                ? string.Empty
                : PosixShellEscaper.NormalizeToLf(request.InitialContent);
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
            createAction = string.IsNullOrEmpty(b64)
                ? """
                  : > "$TARGET"
                  echo "__CREATED__"
                  """
                : $$"""
                  printf '%s' '{{b64}}' | base64 -d > "$TARGET"
                  echo "__CREATED__"
                  """;
        }

        var script = NormalizeScript($$"""
            PARENT={{escapedParent}}
            {{sandboxCheck}}
            if [ ! -d "$PARENT" ]; then
              echo "__PARENT_MISSING__"
              exit 0
            fi
            if [ -e "$TARGET" ] || [ -L "$TARGET" ]; then
              echo "__ALREADY_EXISTS__"
              exit 0
            fi
            {{createAction}}
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_ENTRY_CREATE_FAILED", $"创建项目条目 [{targetRel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标路径超出项目远端工作目录范围，已拒绝创建。", 403);
        }
        if (lines.Contains("__PARENT_MISSING__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PARENT_DIR_MISSING", $"父目录不存在: {parentDir}", 404);
        }
        if (lines.Contains("__ALREADY_EXISTS__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("ENTRY_ALREADY_EXISTS", $"同名文件或文件夹已存在: {targetRel}", 409);
        }

        return new ProjectFileActionResultDto(true, targetRel, request.IsDirectory ? $"已创建文件夹 {targetRel}" : $"已创建文件 {targetRel}");
    }

    public async Task<ProjectFileActionResultDto> RenameEntryAsync(
        int projectId,
        RenameProjectFileEntryRequest request,
        CancellationToken ct = default)
    {
        var (_, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var oldRel = PosixShellEscaper.ValidateRelativePath(request.RelativePath);
        var newName = ValidateSingleSegmentName(request.NewName);

        var lastSlash = oldRel.LastIndexOf('/');
        var parentRel = lastSlash >= 0 ? oldRel[..lastSlash] : string.Empty;
        var newRel = CombineRelativePath(parentRel, newName);

        if (string.Equals(oldRel, newRel, StringComparison.Ordinal))
        {
            return new ProjectFileActionResultDto(true, newRel, "名称未变化");
        }

        var oldFull = $"{rootDir}/{oldRel}";
        var newFull = $"{rootDir}/{newRel}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedOld = PosixShellEscaper.Escape(oldFull);
        var escapedNew = PosixShellEscaper.Escape(newFull);

        var script = NormalizeScript($$"""
            ROOT={{escapedRoot}}
            OLD={{escapedOld}}
            NEW={{escapedNew}}
            ROOT_REAL=$(realpath -m "$ROOT" 2>/dev/null || readlink -m "$ROOT" 2>/dev/null || printf '%s' "$ROOT")
            OLD_REAL=$(realpath -m "$OLD" 2>/dev/null || readlink -m "$OLD" 2>/dev/null || printf '%s' "$OLD")
            NEW_REAL=$(realpath -m "$NEW" 2>/dev/null || readlink -m "$NEW" 2>/dev/null || printf '%s' "$NEW")
            case "$OLD_REAL" in "$ROOT_REAL"/*) ;; *) echo "__SANDBOX_VIOLATION__"; exit 0 ;; esac
            case "$NEW_REAL" in "$ROOT_REAL"/*) ;; *) echo "__SANDBOX_VIOLATION__"; exit 0 ;; esac
            if [ ! -e "$OLD" ] && [ ! -L "$OLD" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            if [ -e "$NEW" ] || [ -L "$NEW" ]; then
              echo "__ALREADY_EXISTS__"
              exit 0
            fi
            mv -- "$OLD" "$NEW"
            echo "__RENAMED__"
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_ENTRY_RENAME_FAILED", $"重命名 [{oldRel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标路径超出项目远端工作目录范围，已拒绝重命名。", 403);
        }
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("ENTRY_NOT_FOUND", $"目标不存在: {oldFull}", 404);
        }
        if (lines.Contains("__ALREADY_EXISTS__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("ENTRY_ALREADY_EXISTS", $"目标名称已存在: {newRel}", 409);
        }

        return new ProjectFileActionResultDto(true, newRel, $"已将 {oldRel} 重命名为 {newRel}");
    }

    public async Task<ProjectFileActionResultDto> DeleteEntryAsync(int projectId, string relativePath, CancellationToken ct = default)
    {
        var (_, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var rel = PosixShellEscaper.ValidateRelativePath(relativePath);
        var fullTarget = $"{rootDir}/{rel}";

        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedTarget = PosixShellEscaper.Escape(fullTarget);

        var script = NormalizeScript($$"""
            ROOT={{escapedRoot}}
            TARGET={{escapedTarget}}
            ROOT_REAL=$(realpath -m "$ROOT" 2>/dev/null || readlink -m "$ROOT" 2>/dev/null || printf '%s' "$ROOT")
            TARGET_REAL=$(realpath -m "$TARGET" 2>/dev/null || readlink -m "$TARGET" 2>/dev/null || printf '%s' "$TARGET")
            case "$TARGET_REAL" in
              "$ROOT_REAL"/*) ;;
              *) echo "__SANDBOX_VIOLATION__"; exit 0 ;;
            esac
            if [ ! -e "$TARGET" ] && [ ! -L "$TARGET" ]; then
              echo "__NOT_FOUND__"
              exit 0
            fi
            rm -rf -- "$TARGET"
            echo "__DELETED__"
            """);

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_ENTRY_DELETE_FAILED", $"删除 [{rel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "不允许删除项目根目录或工作目录之外的路径。", 403);
        }
        if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("ENTRY_NOT_FOUND", $"目标不存在: {fullTarget}", 404);
        }

        logger.LogInformation("项目远端文件/目录已删除 | ProjectId={ProjectId} Path={Path}", projectId, rel);
        return new ProjectFileActionResultDto(true, rel, $"已删除 {rel}");
    }

    public async Task<ProjectFileActionResultDto> UploadFileAsync(
        int projectId,
        string? parentRelativePath,
        string fileName,
        Stream fileStream,
        bool overwrite,
        CancellationToken ct = default)
    {
        var (_, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var parentRel = NormalizeOptionalRelativePath(parentRelativePath);
        var validName = ValidateSingleSegmentName(fileName);
        var targetRel = CombineRelativePath(parentRel, validName);

        var parentDir = string.IsNullOrEmpty(parentRel) ? rootDir : $"{rootDir}/{parentRel}";
        var fullTarget = $"{rootDir}/{targetRel}";
        var tempRemote = $"/tmp/deployops_up_{Guid.NewGuid():N}";

        var scrubber = new SecretScrubber();
        using var session = sessionFactory.CreateSession(host, scrubber, TimeSpan.FromMinutes(2));

        using (var sftp = await session.ConnectSftpAsync(ct))
        {
            sftp.UploadFile(fileStream, tempRemote, canOverride: true);
        }

        using var ssh = await session.ConnectSshAsync(ct);
        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedParent = PosixShellEscaper.Escape(parentDir);
        var escapedTarget = PosixShellEscaper.Escape(fullTarget);
        var escapedTemp = PosixShellEscaper.Escape(tempRemote);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        var script = NormalizeScript($$"""
            TMP={{escapedTemp}}
            PARENT={{escapedParent}}
            cleanup() { rm -f "$TMP"; }
            trap cleanup EXIT
            {{sandboxCheck}}
            if [ ! -d "$PARENT" ]; then
              echo "__PARENT_MISSING__"
              exit 0
            fi
            if [ -d "$TARGET" ]; then
              echo "__IS_DIR__"
              exit 0
            fi
            if [ -e "$TARGET" ] && [ "{{(overwrite ? "1" : "0")}}" != "1" ]; then
              echo "__ALREADY_EXISTS__"
              exit 0
            fi
            if [ -e "$TARGET" ]; then
              cat "$TMP" > "$TARGET"
            else
              mv -- "$TMP" "$TARGET"
            fi
            echo "__UPLOADED__"
            """);

        var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, commandTimeout: TimeSpan.FromMinutes(2), ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("PROJECT_FILE_UPLOAD_FAILED", $"上传文件 [{targetRel}] 失败: {CombineOutput(res)}", 502);
        }

        var lines = SplitLines(res.StandardOutput);
        if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标路径超出项目远端工作目录范围，已拒绝上传。", 403);
        }
        if (lines.Contains("__PARENT_MISSING__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("PARENT_DIR_MISSING", $"父目录不存在: {parentDir}", 404);
        }
        if (lines.Contains("__IS_DIR__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("IS_DIRECTORY", $"目标路径是同名目录，无法覆盖为文件: {targetRel}", 400);
        }
        if (lines.Contains("__ALREADY_EXISTS__", StringComparer.Ordinal))
        {
            throw new DeployOpsException("ENTRY_ALREADY_EXISTS", $"远端已存在同名文件: {targetRel}", 409);
        }

        logger.LogInformation("项目文件上传成功 | ProjectId={ProjectId} Path={Path} Overwrite={Overwrite}", projectId, targetRel, overwrite);
        return new ProjectFileActionResultDto(true, targetRel, $"已上传 {targetRel}");
    }

    public async Task<(Stream Stream, string FileName, string ContentType, IAsyncDisposable Cleanup)> OpenDownloadAsync(
        int projectId,
        string? relativePath,
        bool archiveDirectory,
        CancellationToken ct = default)
    {
        var (project, host, rootDir) = await LoadProjectAndHostAsync(projectId, ct);
        var rel = NormalizeOptionalRelativePath(relativePath);

        if (!archiveDirectory && string.IsNullOrEmpty(rel))
        {
            throw new DeployOpsException("INVALID_PATH", "单文件下载必须指定有效的文件相对路径。", 400);
        }

        var fullTarget = string.IsNullOrEmpty(rel) ? rootDir : $"{rootDir}/{rel}";
        var escapedRoot = PosixShellEscaper.Escape(rootDir);
        var escapedTarget = PosixShellEscaper.Escape(fullTarget);
        var sandboxCheck = BuildSandboxCheckSnippet(escapedRoot, escapedTarget);

        var scrubber = new SecretScrubber();
        var session = sessionFactory.CreateSession(host, scrubber, TimeSpan.FromMinutes(5));
        SshClient? ssh = null;
        SftpClient? sftp = null;
        Stream? downloadStream = null;
        string? tempRemoteFile = null;

        try
        {
            ssh = await session.ConnectSshAsync(ct);

            if (archiveDirectory)
            {
                tempRemoteFile = $"/tmp/deployops_dir_{Guid.NewGuid():N}.tar.gz";
                var escapedTemp = PosixShellEscaper.Escape(tempRemoteFile);

                string tarDir;
                string tarMember;
                string downloadFileName;
                if (string.IsNullOrEmpty(rel))
                {
                    tarDir = rootDir;
                    tarMember = ".";
                    downloadFileName = $"{SanitizeArchiveName(project.Name)}.tar.gz";
                }
                else
                {
                    var lastSlash = rel.LastIndexOf('/');
                    var parentRel = lastSlash >= 0 ? rel[..lastSlash] : string.Empty;
                    var folderName = lastSlash >= 0 ? rel[(lastSlash + 1)..] : rel;
                    tarDir = string.IsNullOrEmpty(parentRel) ? rootDir : $"{rootDir}/{parentRel}";
                    tarMember = folderName;
                    downloadFileName = $"{SanitizeArchiveName(folderName)}.tar.gz";
                }

                var script = NormalizeScript($$"""
                    {{sandboxCheck}}
                    if [ ! -e "$TARGET" ]; then
                      echo "__NOT_FOUND__"
                      exit 0
                    fi
                    if [ ! -d "$TARGET" ]; then
                      echo "__NOT_DIR__"
                      exit 0
                    fi
                    tar -czf {{escapedTemp}} -C {{PosixShellEscaper.Escape(tarDir)}} -- {{PosixShellEscaper.Escape(tarMember)}}
                    chmod 0644 {{escapedTemp}}
                    echo "__ARCHIVE_READY__"
                    """);

                var res = await executor.ExecuteAsync(ssh, host, script, requiresSudo: host.UseSudo, scrubber, commandTimeout: TimeSpan.FromMinutes(5), ct: ct);
                if (res.ExitCode != 0)
                {
                    throw new DeployOpsException("ARCHIVE_FAILED", $"打包目录 [{rel}] 失败: {CombineOutput(res)}", 502);
                }

                var lines = SplitLines(res.StandardOutput);
                if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标目录超出项目远端工作目录范围，已拒绝下载。", 403);
                }
                if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("DIR_NOT_FOUND", $"远端目录不存在: {fullTarget}", 404);
                }
                if (lines.Contains("__NOT_DIR__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("NOT_A_DIRECTORY", $"目标路径不是目录，无法打包下载: {fullTarget}", 400);
                }

                sftp = await session.ConnectSftpAsync(ct);
                downloadStream = sftp.OpenRead(tempRemoteFile);
                var cleanup = new DownloadCleanup(downloadStream, sftp, ssh, session, executor, host, tempRemoteFile, scrubber);
                return (downloadStream, downloadFileName, "application/gzip", cleanup);
            }
            else
            {
                var verifyScript = NormalizeScript($$"""
                    {{sandboxCheck}}
                    if [ ! -e "$TARGET" ]; then
                      echo "__NOT_FOUND__"
                      exit 0
                    fi
                    if [ -d "$TARGET" ]; then
                      echo "__IS_DIR__"
                      exit 0
                    fi
                    echo "__FILE_OK__"
                    """);

                var res = await executor.ExecuteAsync(ssh, host, verifyScript, requiresSudo: host.UseSudo, scrubber, ct: ct);
                if (res.ExitCode != 0)
                {
                    throw new DeployOpsException("DOWNLOAD_VERIFY_FAILED", $"校验文件 [{rel}] 失败: {CombineOutput(res)}", 502);
                }

                var lines = SplitLines(res.StandardOutput);
                if (lines.Contains("__SANDBOX_VIOLATION__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", "目标文件超出项目远端工作目录范围，已拒绝下载。", 403);
                }
                if (lines.Contains("__NOT_FOUND__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("FILE_NOT_FOUND", $"远端文件不存在: {fullTarget}", 404);
                }
                if (lines.Contains("__IS_DIR__", StringComparer.Ordinal))
                {
                    throw new DeployOpsException("IS_DIRECTORY", $"目标路径是目录，请使用打包下载: {fullTarget}", 400);
                }

                sftp = await session.ConnectSftpAsync(ct);
                try
                {
                    downloadStream = sftp.OpenRead(fullTarget);
                }
                catch (Exception ex) when (host.UseSudo && (ex is SftpPermissionDeniedException || ex is UnauthorizedAccessException))
                {
                    tempRemoteFile = $"/tmp/deployops_dl_{Guid.NewGuid():N}";
                    var copyScript = NormalizeScript($$"""
                        cp -- {{escapedTarget}} {{PosixShellEscaper.Escape(tempRemoteFile)}}
                        chmod 0644 {{PosixShellEscaper.Escape(tempRemoteFile)}}
                        """);
                    var copyRes = await executor.ExecuteAsync(ssh, host, copyScript, requiresSudo: true, scrubber, ct: ct);
                    if (copyRes.ExitCode != 0)
                    {
                        throw new DeployOpsException("DOWNLOAD_FAILED", $"准备下载文件 [{rel}] 失败: {CombineOutput(copyRes)}", 502);
                    }
                    downloadStream = sftp.OpenRead(tempRemoteFile);
                }

                var fileName = Path.GetFileName(rel);
                var cleanup = new DownloadCleanup(downloadStream, sftp, ssh, session, executor, host, tempRemoteFile, scrubber);
                return (downloadStream, fileName, "application/octet-stream", cleanup);
            }
        }
        catch
        {
            if (downloadStream is not null)
            {
                try { await downloadStream.DisposeAsync(); } catch { /* ignore */ }
            }
            if (tempRemoteFile is not null && ssh is not null)
            {
                try { await executor.ExecuteAsync(ssh, host, $"rm -f -- {PosixShellEscaper.Escape(tempRemoteFile)}", requiresSudo: host.UseSudo, scrubber, ct: CancellationToken.None); }
                catch { /* ignore */ }
            }
            sftp?.Dispose();
            ssh?.Dispose();
            session.Dispose();
            throw;
        }
    }

    internal static string NormalizeOptionalRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        var trimmed = relativePath.Replace('\\', '/').Trim();
        if (trimmed is "." or "/")
        {
            return string.Empty;
        }

        return PosixShellEscaper.ValidateRelativePath(trimmed);
    }

    internal static string ValidateSingleSegmentName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DeployOpsException("INVALID_FILE_NAME", "文件或目录名称不能为空。");
        }

        var trimmed = name.Trim();
        if (trimmed is "." or ".." ||
            trimmed.Length > 255 ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            trimmed.Contains('\0') ||
            trimmed.Any(char.IsControl))
        {
            throw new DeployOpsException("INVALID_FILE_NAME", $"非法文件或目录名称: {name}");
        }

        return trimmed;
    }

    internal static string CombineRelativePath(string parentRelativePath, string childName)
        => string.IsNullOrEmpty(parentRelativePath) ? childName : $"{parentRelativePath}/{childName}";

    internal static bool IsBinaryContent(ReadOnlySpan<byte> bytes)
    {
        var checkLen = Math.Min(bytes.Length, 8192);
        for (var i = 0; i < checkLen; i++)
        {
            if (bytes[i] == 0) return true;
        }
        return false;
    }

    internal static string BuildSandboxCheckSnippet(string rootEscaped, string targetEscaped)
        => $$"""
            ROOT={{rootEscaped}}
            TARGET={{targetEscaped}}
            ROOT_REAL=$(realpath -m "$ROOT" 2>/dev/null || readlink -m "$ROOT" 2>/dev/null || printf '%s' "$ROOT")
            TARGET_REAL=$(realpath -m "$TARGET" 2>/dev/null || readlink -m "$TARGET" 2>/dev/null || printf '%s' "$TARGET")
            case "$TARGET_REAL" in
              "$ROOT_REAL"|"$ROOT_REAL"/*) ;;
              *) echo "__SANDBOX_VIOLATION__"; exit 0 ;;
            esac
            """;

    private async Task<(ProjectEntity Project, HostEntity Host, string RootDir)> LoadProjectAndHostAsync(int projectId, CancellationToken ct)
    {
        var project = await db.Projects
            .Include(p => p.Host)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new DeployOpsException("PROJECT_NOT_FOUND", $"找不到项目 #{projectId}。", 404);

        var host = project.Host
            ?? throw new DeployOpsException("HOST_NOT_FOUND", $"找不到项目关联的服务器 #{project.HostId}。", 404);

        var rootDir = PosixShellEscaper.ValidateRemoteDirectory(project.RemoteWorkDir);
        return (project, host, rootDir);
    }

    private static string SanitizeArchiveName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Trim().Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "project-files" : cleaned;
    }

    private static string[] SplitLines(string output)
        => output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static string ExtractBetweenMarkers(string[] lines, string startMarker, string endMarker)
    {
        var startIdx = Array.IndexOf(lines, startMarker);
        var endIdx = Array.IndexOf(lines, endMarker);
        if (startIdx < 0 || endIdx <= startIdx) return string.Empty;
        return string.Join('\n', lines[(startIdx + 1)..endIdx]);
    }

    private static string NormalizeScript(string script)
        => script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string CombineOutput(RemoteCommandResult res)
        => string.Join('\n', new[] { res.StandardError, res.StandardOutput }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();

    private sealed class DownloadCleanup(
        Stream stream,
        SftpClient sftp,
        SshClient ssh,
        SshSessionHandle session,
        IRemoteCommandExecutor executor,
        HostEntity host,
        string? tempRemoteFile,
        SecretScrubber scrubber) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try { await stream.DisposeAsync(); } catch { /* ignore */ }
            if (!string.IsNullOrEmpty(tempRemoteFile))
            {
                try
                {
                    await executor.ExecuteAsync(
                        ssh,
                        host,
                        $"rm -f -- {PosixShellEscaper.Escape(tempRemoteFile)}",
                        requiresSudo: host.UseSudo,
                        scrubber,
                        commandTimeout: TimeSpan.FromSeconds(15),
                        ct: CancellationToken.None);
                }
                catch
                {
                    // best-effort temp cleanup
                }
            }
            try { sftp.Dispose(); } catch { /* ignore */ }
            try { ssh.Dispose(); } catch { /* ignore */ }
            try { session.Dispose(); } catch { /* ignore */ }
        }
    }
}
