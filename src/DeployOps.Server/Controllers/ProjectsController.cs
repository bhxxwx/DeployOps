using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Pipeline;
using DeployOps.Server.Services.Sync;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/projects")]
public sealed class ProjectsController(DeployOpsDbContext db) : ControllerBase
{
    [HttpGet("default-excludes")]
    public ActionResult<IReadOnlyList<ExcludeRuleDto>> GetDefaultExcludes()
        => Ok(ExcludeRuleMatcher.DefaultPresets);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProjectDto>>> GetAll(CancellationToken ct)
    {
        var projects = await db.Projects
            .Include(p => p.Host)
            .OrderByDescending(p => p.UpdatedAt)
            .ToListAsync(ct);

        var projectIds = projects.Select(p => p.Id).ToList();
        var latestRuns = (await db.DeploymentRuns
                .Where(r => projectIds.Contains(r.ProjectId))
                .OrderByDescending(r => r.StartedAt)
                .ToListAsync(ct))
            .GroupBy(r => r.ProjectId)
            .Select(g => g.First())
            .ToList();

        var runMap = latestRuns.ToDictionary(r => r.ProjectId);

        return Ok(projects.Select(p =>
        {
            runMap.TryGetValue(p.Id, out var lastRun);
            return ToDto(p, lastRun);
        }).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProjectDto>> GetById(int id, CancellationToken ct)
    {
        var project = await db.Projects
            .Include(p => p.Host)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (project is null) return NotFound(new { code = "PROJECT_NOT_FOUND", message = $"找不到项目 #{id}。" });

        var lastRun = await db.DeploymentRuns
            .Where(r => r.ProjectId == id)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);

        return Ok(ToDto(project, lastRun));
    }

    [HttpPost]
    public async Task<ActionResult<ProjectDto>> Create([FromBody] SaveProjectRequest req, CancellationToken ct)
    {
        var host = await ValidateAndNormalizeAsync(req, null, ct);
        var now = DateTimeOffset.UtcNow;

        var entity = new ProjectEntity
        {
            HostId = req.HostId,
            Name = req.Name.Trim(),
            LocalPublishDir = req.LocalPublishDir.Trim(),
            RemoteWorkDir = PosixShellEscaper.ValidateRemoteDirectory(req.RemoteWorkDir),
            BoundServiceUnit = NormalizeUnit(req.BoundServiceUnit),
            ExcludeRulesJson = JsonSerializer.Serialize(req.ExcludeRules ?? ExcludeRuleMatcher.DefaultPresets),
            CleanRemoteExtraFiles = req.CleanRemoteExtraFiles,
            BackupBeforeDeploy = req.BackupBeforeDeploy,
            BackupDir = string.IsNullOrWhiteSpace(req.BackupDir) ? null : PosixShellEscaper.ValidateRemoteDirectory(req.BackupDir),
            BuildEnabled = req.BuildEnabled,
            CleanPublishDirBeforeBuild = req.BuildEnabled && req.CleanPublishDirBeforeBuild,
            BuildWorkingDir = string.IsNullOrWhiteSpace(req.BuildWorkingDir) ? null : req.BuildWorkingDir.Trim(),
            BuildCommand = string.IsNullOrWhiteSpace(req.BuildCommand) ? null : req.BuildCommand.Trim(),
            PreDeployHook = string.IsNullOrWhiteSpace(req.PreDeployHook) ? null : req.PreDeployHook.Trim(),
            PostDeployHook = string.IsNullOrWhiteSpace(req.PostDeployHook) ? null : req.PostDeployHook.Trim(),
            ExecutablePathsJson = JsonSerializer.Serialize(NormalizeExecPaths(req.ExecutablePaths)),
            HealthCheckUrl = string.IsNullOrWhiteSpace(req.HealthCheckUrl) ? null : req.HealthCheckUrl.Trim(),
            HealthCheckTimeoutSec = Math.Clamp(req.HealthCheckTimeoutSec <= 0 ? 30 : req.HealthCheckTimeoutSec, 5, 300),
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Projects.Add(entity);
        await db.SaveChangesAsync(ct);
        entity.Host = host;

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, ToDto(entity, null));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ProjectDto>> Update(int id, [FromBody] SaveProjectRequest req, CancellationToken ct)
    {
        var entity = await db.Projects.Include(p => p.Host).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return NotFound(new { code = "PROJECT_NOT_FOUND", message = $"找不到项目 #{id}。" });

        var host = await ValidateAndNormalizeAsync(req, id, ct);

        entity.HostId = req.HostId;
        entity.Host = host;
        entity.Name = req.Name.Trim();
        entity.LocalPublishDir = req.LocalPublishDir.Trim();
        entity.RemoteWorkDir = PosixShellEscaper.ValidateRemoteDirectory(req.RemoteWorkDir);
        entity.BoundServiceUnit = NormalizeUnit(req.BoundServiceUnit);
        entity.ExcludeRulesJson = JsonSerializer.Serialize(req.ExcludeRules ?? ExcludeRuleMatcher.DefaultPresets);
        entity.CleanRemoteExtraFiles = req.CleanRemoteExtraFiles;
        entity.BackupBeforeDeploy = req.BackupBeforeDeploy;
        entity.BackupDir = string.IsNullOrWhiteSpace(req.BackupDir) ? null : PosixShellEscaper.ValidateRemoteDirectory(req.BackupDir);
        entity.BuildEnabled = req.BuildEnabled;
        entity.CleanPublishDirBeforeBuild = req.BuildEnabled && req.CleanPublishDirBeforeBuild;
        entity.BuildWorkingDir = string.IsNullOrWhiteSpace(req.BuildWorkingDir) ? null : req.BuildWorkingDir.Trim();
        entity.BuildCommand = string.IsNullOrWhiteSpace(req.BuildCommand) ? null : req.BuildCommand.Trim();
        entity.PreDeployHook = string.IsNullOrWhiteSpace(req.PreDeployHook) ? null : req.PreDeployHook.Trim();
        entity.PostDeployHook = string.IsNullOrWhiteSpace(req.PostDeployHook) ? null : req.PostDeployHook.Trim();
        entity.ExecutablePathsJson = JsonSerializer.Serialize(NormalizeExecPaths(req.ExecutablePaths));
        entity.HealthCheckUrl = string.IsNullOrWhiteSpace(req.HealthCheckUrl) ? null : req.HealthCheckUrl.Trim();
        entity.HealthCheckTimeoutSec = Math.Clamp(req.HealthCheckTimeoutSec <= 0 ? 30 : req.HealthCheckTimeoutSec, 5, 300);
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        var lastRun = await db.DeploymentRuns
            .Where(r => r.ProjectId == id)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);

        return Ok(ToDto(entity, lastRun));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var entity = await db.Projects.FindAsync([id], ct);
        if (entity is null) return NotFound(new { code = "PROJECT_NOT_FOUND", message = $"找不到项目 #{id}。" });

        db.Projects.Remove(entity);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<HostEntity> ValidateAndNormalizeAsync(SaveProjectRequest req, int? excludeProjectId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new DeployOpsException("INVALID_PROJECT", "项目名称不能为空。");
        if (string.IsNullOrWhiteSpace(req.LocalPublishDir)) throw new DeployOpsException("INVALID_PROJECT", "本地发布目录不能为空。");
        if (req.BuildEnabled) LocalPublishCommand.ValidateDirectory(req.LocalPublishDir);
        if (req.BuildEnabled && req.CleanPublishDirBeforeBuild)
            LocalPublishDirectory.ValidateCleanupTarget(req.LocalPublishDir.Trim(), req.BuildWorkingDir?.Trim());
        PosixShellEscaper.ValidateRemoteDirectory(req.RemoteWorkDir);

        var host = await db.Hosts.FindAsync([req.HostId], ct)
            ?? throw new DeployOpsException("HOST_NOT_FOUND", $"所选服务器 #{req.HostId} 不存在。");

        var normalizedUnit = NormalizeUnit(req.BoundServiceUnit);
        if (!string.IsNullOrEmpty(normalizedUnit))
        {
            var existingOnHost = await db.Projects
                .AsNoTracking()
                .Where(p => p.HostId == req.HostId
                    && (!excludeProjectId.HasValue || p.Id != excludeProjectId.Value)
                    && p.BoundServiceUnit != null
                    && p.BoundServiceUnit != "")
                .Select(p => new { p.Name, BoundUnit = p.BoundServiceUnit! })
                .ToListAsync(ct);

            foreach (var item in existingOnHost)
            {
                string existingUnit;
                try { existingUnit = PosixShellEscaper.ValidateUnitName(item.BoundUnit); }
                catch { existingUnit = item.BoundUnit.Trim(); }

                if (string.Equals(existingUnit, normalizedUnit, StringComparison.OrdinalIgnoreCase))
                {
                    throw new DeployOpsException(
                        "SERVICE_ALREADY_BOUND",
                        $"服务 [{normalizedUnit}] 已被项目 [{item.Name}] 绑定，不允许重复纳管或重复绑定。",
                        409);
                }
            }
        }

        return host;
    }

    private static string? NormalizeUnit(string? unit)
        => string.IsNullOrWhiteSpace(unit) ? null : PosixShellEscaper.ValidateUnitName(unit);

    private static List<string> NormalizeExecPaths(IReadOnlyList<string>? paths)
    {
        if (paths is null || paths.Count == 0) return [];
        return paths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(PosixShellEscaper.ValidateRelativePath)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    internal static ProjectDto ToDto(ProjectEntity p, DeploymentRunEntity? lastRun)
    {
        var rules = ExcludeRuleMatcher.DeserializeRules(p.ExcludeRulesJson);
        List<string> execs;
        try { execs = JsonSerializer.Deserialize<List<string>>(p.ExecutablePathsJson) ?? []; }
        catch { execs = []; }

        return new ProjectDto(
            p.Id,
            p.HostId,
            p.Host?.Name ?? $"Host #{p.HostId}",
            p.Name,
            p.LocalPublishDir,
            p.RemoteWorkDir,
            p.BoundServiceUnit,
            rules,
            p.CleanRemoteExtraFiles,
            p.BackupBeforeDeploy,
            p.BackupDir,
            p.BuildEnabled,
            p.CleanPublishDirBeforeBuild,
            p.BuildWorkingDir,
            p.BuildEnabled ? LocalPublishCommand.WithOutput(p.BuildCommand, p.LocalPublishDir) : p.BuildCommand,
            p.PreDeployHook,
            p.PostDeployHook,
            execs,
            p.HealthCheckUrl,
            p.HealthCheckTimeoutSec,
            p.CreatedAt,
            p.UpdatedAt,
            lastRun is null ? null : DeploymentsController.ToSummaryDto(lastRun, p));
    }
}
