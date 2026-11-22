using DeployOps.Server.Models;
using DeployOps.Server.Services.Tmux;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/hosts/{hostId:int}/tmux")]
public sealed class TmuxController(ITmuxMigrationService tmuxService) : ControllerBase
{
    [HttpGet("panes")]
    public async Task<ActionResult<IReadOnlyList<TmuxPaneDto>>> ScanPanes(int hostId, CancellationToken ct)
        => Ok(await tmuxService.ScanPanesAsync(hostId, ct));

    [HttpPost("migrate")]
    public async Task<ActionResult<TmuxMigrateResultDto>> Migrate(int hostId, [FromBody] TmuxMigrateRequest req, CancellationToken ct)
        => Ok(await tmuxService.MigrateAsync(hostId, req, ct));
}
