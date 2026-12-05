using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Hubs;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using DeployOps.Server.Services.Sync;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Services.Pipeline;

public interface IDeploymentPipelineService
{
    Task<string> StartDeployAsync(int projectId, StartDeployRequest request, string triggerType = "Manual", CancellationToken ct = default);
    bool CancelDeploy(string runId);
}

public sealed class DeploymentPipelineService(
    DeployOpsDbContext db,
    IServiceScopeFactory scopeFactory,
    ProjectLockManager lockManager,
    IConfiguration configuration,
    IHubContext<DeployLogHub> hubContext,
    ILogger<DeploymentPipelineService> logger) : IDeploymentPipelineService
{
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> ActiveRuns = new(StringComparer.Ordinal);

    public async Task<string> StartDeployAsync(int projectId, StartDeployRequest request, string triggerType = "Manual", CancellationToken ct = default)
    {
        var project = await db.Projects
            .Include(p => p.Host)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new DeployOpsException("PROJECT_NOT_FOUND", $"找不到项目 #{projectId}。", 404);

        if (project.Host is null)
        {
            throw new DeployOpsException("HOST_NOT_FOUND", "项目关联的服务器配置不存在。", 404);
        }

        if (request.RunLocalBuild == true && !project.BuildEnabled)
        {
            throw new DeployOpsException("LOCAL_BUILD_DISABLED", "请先在项目设置中启用前置本地构建。", 409);
        }

        if (project.CleanRemoteExtraFiles && !request.ConfirmCleanExtraFiles)
        {
            throw new DeployOpsException(
                "CLEANUP_CONFIRMATION_REQUIRED",
                "该项目已开启“清理远端多余文件”，请先完成 Diff 预览并在弹窗中二次确认后触发部署。",
                409);
        }

        var deployLock = lockManager.AcquireDeployLock(project.Id, project.HostId, project.RemoteWorkDir);

        var runId = $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..8]}";
        var runLocalBuild = request.RunLocalBuild ?? project.BuildEnabled;
        var createBackup = request.CreateBackup ?? project.BackupBeforeDeploy;

        var logsDir = ResolveLogsDirectory(configuration);
        Directory.CreateDirectory(logsDir);
        var logFilePath = Path.Combine(logsDir, $"{runId}.log");

        var runEntity = new DeploymentRunEntity
        {
            Id = runId,
            ProjectId = project.Id,
            TriggerType = triggerType,
            Status = "Running",
            CurrentStage = "Initializing",
            IncludedLocalBuild = runLocalBuild,
            CleanedExtraFiles = project.CleanRemoteExtraFiles && request.ConfirmCleanExtraFiles,
            LogFilePath = logFilePath,
            StartedAt = DateTimeOffset.UtcNow
        };

        db.DeploymentRuns.Add(runEntity);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "触发部署流水线 | RunId={RunId} ProjectId={ProjectId} Project={ProjectName} Build={RunBuild} Backup={CreateBackup}",
            runId, project.Id, project.Name, runLocalBuild, createBackup);

        var cts = new CancellationTokenSource();
        ActiveRuns[runId] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await ExecutePipelineAsync(runId, project.Id, runLocalBuild, createBackup, runEntity.CleanedExtraFiles, logFilePath, cts.Token);
            }
            finally
            {
                ActiveRuns.TryRemove(runId, out _);
                cts.Dispose();
                deployLock.Dispose();
            }
        });

        return runId;
    }

    public bool CancelDeploy(string runId)
    {
        if (ActiveRuns.TryGetValue(runId, out var cts))
        {
            cts.Cancel();
            return true;
        }
        return false;
    }

    private async Task ExecutePipelineAsync(
        string runId,
        int projectId,
        bool runLocalBuild,
        bool createBackup,
        bool cleanExtraFiles,
        string logFilePath,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var scopedDb = scope.ServiceProvider.GetRequiredService<DeployOpsDbContext>();
        var sessionFactory = scope.ServiceProvider.GetRequiredService<ISshSessionFactory>();
        var executor = scope.ServiceProvider.GetRequiredService<IRemoteCommandExecutor>();
        var buildRunner = scope.ServiceProvider.GetRequiredService<ILocalBuildRunner>();
        var syncEngine = scope.ServiceProvider.GetRequiredService<ISyncEngine>();
        var healthCheck = scope.ServiceProvider.GetRequiredService<IHealthCheckService>();

        var project = await scopedDb.Projects.Include(p => p.Host).FirstAsync(p => p.Id == projectId);
        var host = project.Host!;
        var run = await scopedDb.DeploymentRuns.FirstAsync(r => r.Id == runId);

        var scrubber = new SecretScrubber();
        var logBuffer = new StringBuilder();
        var logLock = new Lock();

        void EmitLog(string stage, string level, string rawMessage)
        {
            var scrubbed = scrubber.Scrub(rawMessage);
            var ts = DateTimeOffset.UtcNow;
            var line = $"[{ts:HH:mm:ss}][{stage}][{level}] {scrubbed}";
            lock (logLock)
            {
                logBuffer.AppendLine(line);
            }

            _ = hubContext.Clients.Group(DeployLogHub.GroupName(runId)).SendAsync("LogLine", new
            {
                runId,
                timestamp = ts,
                stage,
                level,
                message = scrubbed
            });
        }

        async Task SetStageAsync(string stage, string status = "Running")
        {
            run.CurrentStage = stage;
            await scopedDb.SaveChangesAsync();
            logger.LogInformation("部署阶段切换 | RunId={RunId} Stage={Stage} Status={Status}", runId, stage, status);
            await hubContext.Clients.Group(DeployLogHub.GroupName(runId)).SendAsync("StageChanged", new
            {
                runId,
                stage,
                status,
                timestamp = DateTimeOffset.UtcNow
            });
        }

        var currentStage = "Initializing";
        var finalStatus = "Succeeded";
        string? errorMsg = null;

        try
        {
            var cleanPublishDir = runLocalBuild && project.BuildEnabled && project.CleanPublishDirBeforeBuild;
            using var publishDirectoryLock = lockManager.AcquirePublishDirectory(project.LocalPublishDir, cleanPublishDir);
            // Stage 0: Pre-Build (Optional Local Build)
            if (runLocalBuild)
            {
                currentStage = "PreBuild";
                await SetStageAsync(currentStage);
                var buildCommand = LocalPublishCommand.WithOutput(project.BuildCommand, project.LocalPublishDir) ?? string.Empty;
                EmitLog(currentStage, "Info", $"开始执行本地构建: {buildCommand} (工作目录: {project.BuildWorkingDir})");
                await buildRunner.RunBuildAsync(
                    project.BuildWorkingDir ?? string.Empty,
                    project.BuildCommand ?? string.Empty,
                    project.LocalPublishDir,
                    cleanPublishDir,
                    (lvl, line) => EmitLog(currentStage, lvl, line),
                    ct);
                EmitLog(currentStage, "Info", "本地构建完成。");
            }

            using var session = sessionFactory.CreateSession(host, scrubber);
            using var ssh = await session.ConnectSshAsync(ct);
            var needsSudo = !string.Equals(host.Username, "root", StringComparison.Ordinal) && host.UseSudo;
            var validRemoteDir = PosixShellEscaper.ValidateRemoteDirectory(project.RemoteWorkDir);

            // Stage 1: Pre-Deploy (Hook -> Stop Service -> On-Demand Backup)
            currentStage = "PreDeploy";
            await SetStageAsync(currentStage);

            if (!string.IsNullOrWhiteSpace(project.PreDeployHook))
            {
                EmitLog(currentStage, "Command", $"执行自定义 Pre-Deploy Hook: {project.PreDeployHook}");
                var hookRes = await executor.ExecuteAsync(ssh, host, project.PreDeployHook, requiresSudo: needsSudo, scrubber, ct: ct);
                if (!string.IsNullOrWhiteSpace(hookRes.StandardOutput)) EmitLog(currentStage, "Info", hookRes.StandardOutput.Trim());
                if (hookRes.ExitCode != 0)
                {
                    throw new DeployOpsException("PRE_DEPLOY_HOOK_FAILED", $"Pre-Deploy Hook 执行失败 (退出码 {hookRes.ExitCode}): {hookRes.StandardError}");
                }
            }

            if (!string.IsNullOrWhiteSpace(project.BoundServiceUnit))
            {
                var unit = PosixShellEscaper.ValidateUnitName(project.BoundServiceUnit);
                var escapedUnit = PosixShellEscaper.Escape(unit);
                EmitLog(currentStage, "Info", $"停止关联 systemd 服务: {unit}");
                var stopCmd = $"if systemctl list-unit-files {escapedUnit} --no-legend 2>/dev/null | grep -q . || systemctl status {escapedUnit} >/dev/null 2>&1; then systemctl stop {escapedUnit}; else echo 'UNIT_NOT_PRESENT'; fi";
                var stopRes = await executor.ExecuteAsync(ssh, host, stopCmd, requiresSudo: needsSudo, scrubber, ct: ct);
                if (stopRes.StandardOutput.Contains("UNIT_NOT_PRESENT", StringComparison.Ordinal))
                {
                    EmitLog(currentStage, "Warn", $"远端尚未注册服务 {unit}，已跳过停服步骤。");
                }
                else if (stopRes.ExitCode != 0)
                {
                    throw new DeployOpsException("SERVICE_STOP_FAILED", $"停止服务 {unit} 失败: {stopRes.StandardError}");
                }
                else
                {
                    EmitLog(currentStage, "Info", $"服务 {unit} 已停止。");
                }
            }

            if (createBackup)
            {
                var backupArchive = await CreateRemoteBackupAsync(executor, ssh, host, project, validRemoteDir, runId, needsSudo, scrubber, EmitLog, ct);
                run.BackupArchivePath = backupArchive;
            }

            // Stage 2: Sync
            currentStage = "Sync";
            await SetStageAsync(currentStage);

            var syncResult = await syncEngine.SyncAsync(
                project,
                host,
                runId,
                cleanExtraFiles,
                progress =>
                {
                    _ = hubContext.Clients.Group(DeployLogHub.GroupName(runId)).SendAsync("TransferProgress", new
                    {
                        runId,
                        uploadedBytes = progress.UploadedBytes,
                        totalBytes = progress.TotalArchiveBytes,
                        percentage = Math.Round(progress.Percentage, 1),
                        speedBytesPerSec = Math.Round(progress.SpeedBytesPerSec, 0)
                    });
                },
                msg => EmitLog(currentStage, "Info", msg),
                scrubber,
                ct);

            run.AddedCount = syncResult.Diff.Added.Count;
            run.ModifiedCount = syncResult.Diff.Modified.Count;
            run.DeletedCount = syncResult.DeletedPaths.Count;
            run.UnchangedCount = syncResult.Diff.Unchanged.Count;
            run.SkippedProtectedCount = syncResult.Diff.ProtectedSkipped.Count;
            run.TransferredBytes = syncResult.ArchiveBytesTransferred;

            var changes = new List<DeploymentFileChangeEntity>();
            changes.AddRange(syncResult.Diff.Added.Select(f => new DeploymentFileChangeEntity
            {
                RunId = runId, RelativePath = f.RelativePath, ChangeType = "Added", FileSize = f.Size, Sha256 = f.Sha256
            }));
            changes.AddRange(syncResult.Diff.Modified.Select(f => new DeploymentFileChangeEntity
            {
                RunId = runId, RelativePath = f.RelativePath, ChangeType = "Modified", FileSize = f.Size, Sha256 = f.Sha256
            }));
            changes.AddRange(syncResult.Diff.Deleted.Where(d => syncResult.DeletedPaths.Contains(d.RelativePath)).Select(d => new DeploymentFileChangeEntity
            {
                RunId = runId, RelativePath = d.RelativePath, ChangeType = "Deleted", FileSize = d.Size, Sha256 = d.Sha256
            }));

            if (changes.Count > 0)
            {
                scopedDb.DeploymentFileChanges.AddRange(changes);
                await scopedDb.SaveChangesAsync(ct);
            }

            // Stage 3: Post-Deploy (chmod +x -> Post-Deploy Hook -> Start Service)
            currentStage = "PostDeploy";
            await SetStageAsync(currentStage);

            var explicitExecs = DeserializeStringList(project.ExecutablePathsJson);
            var allExecs = syncResult.ExecutablePathsSynced
                .Concat(explicitExecs)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(PosixShellEscaper.ValidateRelativePath)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (allExecs.Count > 0)
            {
                var escapedDir = PosixShellEscaper.Escape(validRemoteDir);
                var escapedFiles = string.Join(" ", allExecs.Select(PosixShellEscaper.Escape));
                EmitLog(currentStage, "Info", $"正在确认可执行权限 (chmod +x): {string.Join(", ", allExecs)}");
                var chmodCmd = $"cd {escapedDir} && for f in {escapedFiles}; do [ -f \"$f\" ] && chmod +x \"$f\"; done";
                var chmodRes = await executor.ExecuteAsync(ssh, host, chmodCmd, requiresSudo: needsSudo, scrubber, ct: ct);
                if (chmodRes.ExitCode != 0)
                {
                    EmitLog(currentStage, "Warn", $"chmod +x 返回警告: {chmodRes.StandardError}");
                }
            }

            if (!string.IsNullOrWhiteSpace(project.PostDeployHook))
            {
                EmitLog(currentStage, "Command", $"执行自定义 Post-Deploy Hook: {project.PostDeployHook}");
                var hookRes = await executor.ExecuteAsync(ssh, host, project.PostDeployHook, requiresSudo: needsSudo, scrubber, ct: ct);
                if (!string.IsNullOrWhiteSpace(hookRes.StandardOutput)) EmitLog(currentStage, "Info", hookRes.StandardOutput.Trim());
                if (hookRes.ExitCode != 0)
                {
                    throw new DeployOpsException("POST_DEPLOY_HOOK_FAILED", $"Post-Deploy Hook 执行失败 (退出码 {hookRes.ExitCode}): {hookRes.StandardError}");
                }
            }

            if (!string.IsNullOrWhiteSpace(project.BoundServiceUnit))
            {
                var unit = PosixShellEscaper.ValidateUnitName(project.BoundServiceUnit);
                var escapedUnit = PosixShellEscaper.Escape(unit);
                EmitLog(currentStage, "Info", $"启动关联 systemd 服务: {unit}");
                var startRes = await executor.ExecuteAsync(ssh, host, $"systemctl restart {escapedUnit}", requiresSudo: needsSudo, scrubber, ct: ct);
                if (startRes.ExitCode != 0)
                {
                    throw new DeployOpsException("SERVICE_START_FAILED", $"启动服务 {unit} 失败: {startRes.StandardError}");
                }
            }

            // Stage 4: Health Check
            if (!string.IsNullOrWhiteSpace(project.BoundServiceUnit) || !string.IsNullOrWhiteSpace(project.HealthCheckUrl))
            {
                currentStage = "HealthCheck";
                await SetStageAsync(currentStage);

                var outcome = await healthCheck.VerifyAsync(
                    ssh,
                    host,
                    project.BoundServiceUnit,
                    project.HealthCheckUrl,
                    project.HealthCheckTimeoutSec,
                    (lvl, msg) => EmitLog(currentStage, lvl, msg),
                    scrubber,
                    ct);

                if (!outcome.Healthy)
                {
                    finalStatus = "Warning";
                    errorMsg = outcome.Summary;
                    EmitLog(currentStage, "Warn", outcome.Summary);
                }
                else
                {
                    EmitLog(currentStage, "Info", outcome.Summary);
                }
            }

            EmitLog("Completed", finalStatus == "Warning" ? "Warn" : "Info",
                finalStatus == "Warning"
                    ? "部署文件同步已完成，但健康探活未通过预警。请点击“查看 journalctl 日志”定位问题。"
                    : "部署流水线全部阶段成功完成！");
        }
        catch (OperationCanceledException)
        {
            finalStatus = "Cancelled";
            errorMsg = "部署任务已被用户取消。";
            EmitLog(currentStage, "Warn", errorMsg);
        }
        catch (Exception ex)
        {
            finalStatus = "Failed";
            errorMsg = scrubber.Scrub(ex.Message);
            logger.LogError("部署流水线失败 | RunId={RunId} Stage={Stage} Error={Error}", runId, currentStage, errorMsg);
            EmitLog(currentStage, "Error", $"部署失败: {errorMsg}");
        }
        finally
        {
            run.Status = finalStatus;
            run.CurrentStage = finalStatus;
            run.ErrorMessage = errorMsg;
            run.FinishedAt = DateTimeOffset.UtcNow;

            string fullLog;
            lock (logLock)
            {
                fullLog = logBuffer.ToString();
            }

            try
            {
                await File.WriteAllTextAsync(logFilePath, fullLog, Encoding.UTF8);
            }
            catch (Exception logEx)
            {
                logger.LogWarning(logEx, "写入单次发布日志文件失败 | RunId={RunId} Path={LogPath}", runId, logFilePath);
            }

            // Store tail summary in DB (capped at 16KB)
            run.SummaryLog = fullLog.Length > 16384 ? fullLog[^16384..] : fullLog;
            await scopedDb.SaveChangesAsync();

            var durationMs = (long)(run.FinishedAt.Value - run.StartedAt).TotalMilliseconds;
            logger.LogInformation(
                "部署流水线结束 | RunId={RunId} Status={Status} DurationMs={DurationMs} Added={Added} Modified={Modified} Deleted={Deleted}",
                runId, finalStatus, durationMs, run.AddedCount, run.ModifiedCount, run.DeletedCount);

            await hubContext.Clients.Group(DeployLogHub.GroupName(runId)).SendAsync("RunCompleted", new
            {
                runId,
                status = finalStatus,
                durationMs,
                errorMessage = errorMsg,
                hostId = host.Id,
                boundServiceUnit = project.BoundServiceUnit
            });
        }
    }

    private static async Task<string?> CreateRemoteBackupAsync(
        IRemoteCommandExecutor executor,
        Renci.SshNet.SshClient ssh,
        HostEntity host,
        ProjectEntity project,
        string validRemoteDir,
        string runId,
        bool needsSudo,
        SecretScrubber scrubber,
        Action<string, string, string> emitLog,
        CancellationToken ct)
    {
        var parentDir = Path.GetDirectoryName(validRemoteDir)?.Replace('\\', '/') ?? "/tmp";
        var defaultBackupDir = $"{parentDir.TrimEnd('/')}/.deployops-backups";
        var targetBackupDir = string.IsNullOrWhiteSpace(project.BackupDir)
            ? defaultBackupDir
            : PosixShellEscaper.ValidateRemoteDirectory(project.BackupDir);

        var slug = new string(project.Name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (string.IsNullOrEmpty(slug)) slug = $"project-{project.Id}";

        var archivePath = $"{targetBackupDir.TrimEnd('/')}/{slug}_{runId}.tar.gz";
        var rules = ExcludeRuleMatcher.DeserializeRules(project.ExcludeRulesJson)
            .Where(r => r.Enabled)
            .Select(r => r.Pattern.Replace('\\', '/').Trim().TrimStart('/'))
            .ToList();

        var excludeArgs = new StringBuilder();
        foreach (var r in rules)
        {
            var tarPattern = r.EndsWith("/**", StringComparison.Ordinal) ? r[..^3] : r;
            if (!string.IsNullOrWhiteSpace(tarPattern))
            {
                excludeArgs.Append(" --exclude=").Append(PosixShellEscaper.Escape(tarPattern));
            }
        }

        var escapedRemoteDir = PosixShellEscaper.Escape(validRemoteDir);
        var escapedBackupDir = PosixShellEscaper.Escape(targetBackupDir);
        var escapedArchive = PosixShellEscaper.Escape(archivePath);

        var backupScript = $$"""
            if [ ! -d {{escapedRemoteDir}} ] || [ -z "$(ls -A {{escapedRemoteDir}} 2>/dev/null)" ]; then
              echo "NO_EXISTING_FILES"
              exit 0
            fi
            mkdir -p {{escapedBackupDir}}
            tar -czf {{escapedArchive}}{{excludeArgs}} -C {{escapedRemoteDir}} .
            echo "BACKUP_CREATED"
            """;

        emitLog("PreDeploy", "Info", $"正在按需归档备份现有远端版本至 {archivePath}（已排除受保护规则项）...");
        var res = await executor.ExecuteAsync(ssh, host, backupScript, requiresSudo: needsSudo, scrubber, ct: ct);
        if (res.ExitCode != 0)
        {
            throw new DeployOpsException("REMOTE_BACKUP_FAILED", $"远端归档备份失败: {res.StandardError}");
        }

        if (res.StandardOutput.Contains("NO_EXISTING_FILES", StringComparison.Ordinal))
        {
            emitLog("PreDeploy", "Info", "远端工作目录尚为空或未创建，跳过本次备份。");
            return null;
        }

        emitLog("PreDeploy", "Info", $"备份归档已创建: {archivePath}");
        return archivePath;
    }

    private static List<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch { return []; }
    }

    public static string ResolveLogsDirectory(IConfiguration config)
    {
        var configured = config["DeployOps:LogsDirectory"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        var dbPath = config["DeployOps:DatabasePath"];
        if (!string.IsNullOrWhiteSpace(dbPath))
        {
            return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? Path.GetTempPath(), "logs");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeployOps",
            "logs");
    }
}
