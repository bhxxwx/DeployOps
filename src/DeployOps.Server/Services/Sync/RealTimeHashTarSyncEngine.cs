using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Renci.SshNet;

namespace DeployOps.Server.Services.Sync;

public interface ISyncEngine
{
    Task<SyncDiffResult> ComputeDiffAsync(
        ProjectEntity project,
        HostEntity host,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default);

    Task<SyncExecutionResult> SyncAsync(
        ProjectEntity project,
        HostEntity host,
        string runId,
        bool cleanRemoteExtraFiles,
        Action<SyncTransferProgress>? onProgress,
        Action<string>? onLog,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default);
}

public sealed class RealTimeHashTarSyncEngine(
    ISshSessionFactory sessionFactory,
    IRemoteCommandExecutor executor,
    ILocalFileScanner localScanner,
    IRemoteFileScanner remoteScanner,
    TarGzPacker tarGzPacker) : ISyncEngine
{
    public async Task<SyncDiffResult> ComputeDiffAsync(
        ProjectEntity project,
        HostEntity host,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default)
    {
        var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DeserializeRules(project.ExcludeRulesJson));
        var explicitExecs = ParseExecutableSet(project.ExecutablePathsJson);

        var localTask = localScanner.ScanAsync(project.LocalPublishDir, matcher, explicitExecs, ct);

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        var remoteTask = remoteScanner.ScanAsync(ssh, host, project.RemoteWorkDir, matcher, scrubber, ct);
        await Task.WhenAll(localTask, remoteTask);

        return SyncDiffCalculator.Compute(
            project.Id,
            await localTask,
            await remoteTask,
            project.CleanRemoteExtraFiles);
    }

    public async Task<SyncExecutionResult> SyncAsync(
        ProjectEntity project,
        HostEntity host,
        string runId,
        bool cleanRemoteExtraFiles,
        Action<SyncTransferProgress>? onProgress,
        Action<string>? onLog,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default)
    {
        var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DeserializeRules(project.ExcludeRulesJson));
        var explicitExecs = ParseExecutableSet(project.ExecutablePathsJson);
        var validRemoteDir = PosixShellEscaper.ValidateRemoteDirectory(project.RemoteWorkDir);

        onLog?.Invoke($"正在并行扫描本地目录 SHA-256: {project.LocalPublishDir}");
        var localScan = await localScanner.ScanAsync(project.LocalPublishDir, matcher, explicitExecs, ct);

        using var session = sessionFactory.CreateSession(host, scrubber);
        using var ssh = await session.ConnectSshAsync(ct);

        onLog?.Invoke($"正在实时扫描远端目录 SHA-256: {validRemoteDir}");
        var remoteScan = await remoteScanner.ScanAsync(ssh, host, validRemoteDir, matcher, scrubber, ct);

        var diff = SyncDiffCalculator.Compute(project.Id, localScan, remoteScan, cleanRemoteExtraFiles);
        onLog?.Invoke($"差异计算完成: 新增 {diff.Added.Count}, 修改 {diff.Modified.Count}, 未变更 {diff.Unchanged.Count}, 跳过受保护 {diff.ProtectedSkipped.Count}, 待清理 {diff.Deleted.Count}");

        var filesToUpload = diff.Added.Concat(diff.Modified).ToList();
        long archiveBytes = 0;

        if (filesToUpload.Count > 0)
        {
            var tempArchiveLocal = Path.Combine(Path.GetTempPath(), $"deployops_{runId}.tar.gz");
            var remoteTempArchive = $"/tmp/deployops_{runId}.tar.gz";

            try
            {
                onLog?.Invoke($"正在流式打包 {filesToUpload.Count} 个变更文件 (原始大小 {FormatBytes(diff.TotalUploadRawBytes)})...");
                await tarGzPacker.PackFilesAsync(filesToUpload, tempArchiveLocal, ct);

                var archiveInfo = new FileInfo(tempArchiveLocal);
                archiveBytes = archiveInfo.Length;
                onLog?.Invoke($"压缩归档完成: {FormatBytes(archiveBytes)} (压缩率 {CalcCompressionRatio(diff.TotalUploadRawBytes, archiveBytes)}%)");

                using (var sftp = await session.ConnectSftpAsync(ct))
                {
                    await using var uploadStream = new FileStream(tempArchiveLocal, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var sw = Stopwatch.StartNew();
                    long lastReportedBytes = 0;
                    var lastReportTime = TimeSpan.Zero;

                    var progress = new Progress<Renci.SshNet.UploadFileProgressReport>(report =>
                    {
                        var uploaded = (long)report.TotalBytesUploaded;
                        var elapsed = sw.Elapsed;
                        if (uploaded < archiveBytes && (elapsed - lastReportTime).TotalMilliseconds < 150 && uploaded - lastReportedBytes < 65536)
                        {
                            return;
                        }

                        lastReportTime = elapsed;
                        lastReportedBytes = uploaded;
                        var pct = archiveBytes > 0 ? Math.Min(100.0, uploaded * 100.0 / archiveBytes) : 100.0;
                        var speed = elapsed.TotalSeconds > 0.05 ? uploaded / elapsed.TotalSeconds : 0;
                        onProgress?.Invoke(new SyncTransferProgress(uploaded, archiveBytes, pct, speed));
                    });

                    onLog?.Invoke($"正在通过 SFTP 上传归档至 {remoteTempArchive}...");
                    await sftp.UploadFileAsync(uploadStream, remoteTempArchive, true, progress, ct);
                    onProgress?.Invoke(new SyncTransferProgress(archiveBytes, archiveBytes, 100.0, sw.Elapsed.TotalSeconds > 0 ? archiveBytes / sw.Elapsed.TotalSeconds : archiveBytes));
                }

                onLog?.Invoke($"正在解压部署至 {validRemoteDir}...");
                var needsSudo = host.UseSudo && !string.Equals(host.Username, "root", StringComparison.Ordinal);
                var escapedArchive = PosixShellEscaper.Escape(remoteTempArchive);
                var escapedDir = PosixShellEscaper.Escape(validRemoteDir);

                var extractCmd = $$"""
                    trap 'rm -f {{escapedArchive}}' EXIT
                    mkdir -p {{escapedDir}} && tar -xzpf {{escapedArchive}} -C {{escapedDir}} --no-same-owner
                    """;

                var extractResult = await executor.ExecuteAsync(ssh, host, extractCmd, requiresSudo: needsSudo, scrubber, ct: ct);
                if (extractResult.ExitCode != 0)
                {
                    throw new DeployOpsException("REMOTE_EXTRACT_FAILED", $"远端解压归档失败: {extractResult.StandardError}");
                }
            }
            finally
            {
                if (File.Exists(tempArchiveLocal))
                {
                    try { File.Delete(tempArchiveLocal); } catch { /* ignore cleanup error */ }
                }
            }
        }
        else
        {
            onLog?.Invoke("所有目标文件哈希均一致，无需上传文件。");
        }

        var deletedPaths = new List<string>();
        if (cleanRemoteExtraFiles && diff.Deleted.Count > 0)
        {
            // Defense-in-depth: re-verify every deletion candidate against rules & traversal guard
            var safeDeleteList = diff.Deleted
                .Select(d => PosixShellEscaper.ValidateRelativePath(d.RelativePath))
                .Where(p => !matcher.IsFileExcluded(p))
                .ToList();

            if (safeDeleteList.Count > 0)
            {
                onLog?.Invoke($"正在清理 {safeDeleteList.Count} 个非受保护的远端多余文件...");
                await ExecuteSafeRemoteDeleteAsync(ssh, host, validRemoteDir, safeDeleteList, scrubber, ct);
                deletedPaths.AddRange(safeDeleteList);
            }
        }

        var execSynced = filesToUpload.Where(f => f.IsExecutable).Select(f => f.RelativePath).ToList();
        return new SyncExecutionResult(diff, archiveBytes, execSynced, deletedPaths);
    }

    private async Task ExecuteSafeRemoteDeleteAsync(
        SshClient ssh,
        HostEntity host,
        string validRemoteDir,
        IReadOnlyList<string> relativePaths,
        SecretScrubber? scrubber,
        CancellationToken ct)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(relativePaths)));
        var escapedDir = PosixShellEscaper.Escape(validRemoteDir);

        var deleteCmd = $$"""
            TARGET={{escapedDir}}
            if command -v python3 >/dev/null 2>&1; then
              python3 - "$TARGET" "{{b64}}" <<'PYEOF'
            import sys, os, json, base64
            root = os.path.realpath(sys.argv[1])
            items = json.loads(base64.b64decode(sys.argv[2]).decode('utf-8'))
            for rel in items:
                cand = os.path.realpath(os.path.join(root, rel))
                if cand != root and cand.startswith(root + os.sep) and os.path.isfile(cand):
                    os.remove(cand)
            PYEOF
            else
              cd "$TARGET" || exit 1
              for rel in {{string.Join(" ", relativePaths.Select(PosixShellEscaper.Escape))}}; do
                rm -f -- "$rel"
              done
            fi
            """;

        var needsSudo = host.UseSudo && !string.Equals(host.Username, "root", StringComparison.Ordinal);
        var res = await executor.ExecuteAsync(ssh, host, deleteCmd, requiresSudo: needsSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("REMOTE_CLEANUP_FAILED", $"清理远端多余文件失败: {res.StandardError}");
        }
    }

    private static HashSet<string> ParseExecutableSet(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? [];
            return list
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(PosixShellEscaper.ValidateRelativePath)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    private static string CalcCompressionRatio(long raw, long compressed)
    {
        if (raw <= 0) return "0.0";
        return ((1.0 - (double)compressed / raw) * 100.0).ToString("F1");
    }
}
