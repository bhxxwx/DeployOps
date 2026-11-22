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
public sealed class DeploymentsController(
    DeployOpsDbContext db,
    ISyncEngine syncEngine,
    IDeploymentPipelineService pipelineService) : ControllerBase
{
    [HttpPost("api/projects/{id:int}/diff-preview")]
    public async Task<ActionResult<SyncDiffPreviewDto>> PreviewDiff(int id, CancellationToken ct)
    {
        var project = await db.Projects
            .Include(p => p.Host)
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new DeployOpsException("PROJECT_NOT_FOUND", $"找不到项目 #{id}。", 404);

        if (project.Host is null)
        {
            throw new DeployOpsException("HOST_NOT_FOUND", "项目所属服务器不存在。", 404);
        }

        var diff = await syncEngine.ComputeDiffAsync(project, project.Host, ct: ct);
        return Ok(diff.ToPreviewDto());
    }

    [HttpPost("api/projects/{id:int}/deploy")]
    public async Task<ActionResult<StartDeployResponse>> StartDeploy(int id, [FromBody] StartDeployRequest? req, CancellationToken ct)
    {
        var runId = await pipelineService.StartDeployAsync(id, req ?? new StartDeployRequest(), "Manual", ct);
        return Accepted(new StartDeployResponse(runId));
    }

    [HttpPost("api/deployments/{runId}/cancel")]
    public IActionResult Cancel(string runId)
    {
        var cancelled = pipelineService.CancelDeploy(runId);
        return Ok(new { runId, cancelled });
    }

    [HttpGet("api/deployments/recent")]
    public async Task<ActionResult<IReadOnlyList<DeploymentRunSummaryDto>>> GetRecent([FromQuery] int take = 15, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(take, 1, 100);
        var runs = await db.DeploymentRuns
            .Include(r => r.Project)
            .ThenInclude(p => p!.Host)
            .OrderByDescending(r => r.StartedAt)
            .Take(clamped)
            .ToListAsync(ct);

        return Ok(runs.Select(r => ToSummaryDto(r, r.Project)).ToList());
    }

    [HttpGet("api/projects/{id:int}/deployments")]
    public async Task<ActionResult<IReadOnlyList<DeploymentRunSummaryDto>>> GetProjectHistory(int id, [FromQuery] int take = 30, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(take, 1, 100);
        var runs = await db.DeploymentRuns
            .Include(r => r.Project)
            .ThenInclude(p => p!.Host)
            .Where(r => r.ProjectId == id)
            .OrderByDescending(r => r.StartedAt)
            .Take(clamped)
            .ToListAsync(ct);

        return Ok(runs.Select(r => ToSummaryDto(r, r.Project)).ToList());
    }

    [HttpGet("api/deployments/{runId}")]
    public async Task<ActionResult<DeploymentRunDetailDto>> GetDetail(string runId, CancellationToken ct)
    {
        var run = await db.DeploymentRuns
            .Include(r => r.Project)
            .ThenInclude(p => p!.Host)
            .Include(r => r.FileChanges)
            .FirstOrDefaultAsync(r => r.Id == runId, ct);

        if (run is null) return NotFound(new { code = "RUN_NOT_FOUND", message = $"找不到发布记录 {runId}。" });

        var changes = run.FileChanges
            .OrderBy(c => c.ChangeType)
            .ThenBy(c => c.RelativePath)
            .Select(c => new DeploymentFileChangeDto(c.Id, c.RelativePath, c.ChangeType, c.FileSize, c.Sha256))
            .ToList();

        return Ok(new DeploymentRunDetailDto(ToSummaryDto(run, run.Project), run.SummaryLog, changes));
    }

    [HttpGet("api/deployments/{runId}/log")]
    public async Task<IActionResult> GetFullLog(string runId, CancellationToken ct)
    {
        var run = await db.DeploymentRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return NotFound(new { code = "RUN_NOT_FOUND", message = $"找不到发布记录 {runId}。" });

        if (!string.IsNullOrWhiteSpace(run.LogFilePath) && System.IO.File.Exists(run.LogFilePath))
        {
            var text = await System.IO.File.ReadAllTextAsync(run.LogFilePath, ct);
            return Ok(new { runId, content = text });
        }

        return Ok(new { runId, content = run.SummaryLog ?? string.Empty });
    }

    internal static DeploymentRunSummaryDto ToSummaryDto(DeploymentRunEntity r, ProjectEntity? p) =>
        new(
            r.Id,
            r.ProjectId,
            p?.Name ?? $"Project #{r.ProjectId}",
            p?.HostId ?? 0,
            p?.Host?.Name ?? (p is null ? "" : $"Host #{p.HostId}"),
            p?.BoundServiceUnit,
            r.TriggerType,
            r.Status,
            r.CurrentStage,
            r.IncludedLocalBuild,
            r.CleanedExtraFiles,
            r.BackupArchivePath,
            r.AddedCount,
            r.ModifiedCount,
            r.DeletedCount,
            r.UnchangedCount,
            r.SkippedProtectedCount,
            r.TransferredBytes,
            r.ErrorMessage,
            r.StartedAt,
            r.FinishedAt);
}
