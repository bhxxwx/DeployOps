using DeployOps.Server.Models;
using DeployOps.Server.Services.Nginx;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
public sealed class NginxController(INginxServiceManager manager) : ControllerBase
{
    [HttpGet("api/hosts/{hostId:int}/nginx")]
    public async Task<ActionResult<NginxOverviewDto>> GetOverview(int hostId, CancellationToken ct)
        => Ok(await manager.GetOverviewAsync(hostId, ct));

    [HttpGet("api/hosts/{hostId:int}/nginx/file")]
    public async Task<ActionResult<NginxFileContentDto>> GetFile(
        int hostId,
        [FromQuery] string path,
        CancellationToken ct)
        => Ok(await manager.GetFileContentAsync(hostId, path, ct));

    [HttpPut("api/hosts/{hostId:int}/nginx/file")]
    public async Task<ActionResult<SaveNginxFileResultDto>> SaveFile(
        int hostId,
        [FromBody] SaveNginxFileRequest req,
        CancellationToken ct)
        => Ok(await manager.SaveFileAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/files")]
    public async Task<ActionResult<SaveNginxFileResultDto>> CreateFile(
        int hostId,
        [FromBody] CreateNginxFileRequest req,
        CancellationToken ct)
        => Ok(await manager.CreateFileAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/files/rename")]
    public async Task<ActionResult<SaveNginxFileResultDto>> RenameFile(
        int hostId,
        [FromBody] RenameNginxFileRequest req,
        CancellationToken ct)
        => Ok(await manager.RenameFileAsync(hostId, req, ct));

    [HttpDelete("api/hosts/{hostId:int}/nginx/file")]
    public async Task<ActionResult<SaveNginxFileResultDto>> DeleteFile(
        int hostId,
        [FromQuery] string path,
        [FromQuery] string? confirmRelativePath = null,
        [FromQuery] bool validateBeforeApply = true,
        [FromQuery] bool reloadAfterDelete = false,
        CancellationToken ct = default)
        => Ok(await manager.DeleteFileAsync(hostId, path, confirmRelativePath, validateBeforeApply, reloadAfterDelete, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/sites/toggle")]
    public async Task<ActionResult<SaveNginxFileResultDto>> ToggleSite(
        int hostId,
        [FromBody] ToggleNginxSiteRequest req,
        CancellationToken ct)
        => Ok(await manager.ToggleSiteAsync(hostId, req, ct));

    [HttpGet("api/hosts/{hostId:int}/nginx/backups")]
    public async Task<ActionResult<IReadOnlyList<NginxBackupItemDto>>> ListBackups(
        int hostId,
        [FromQuery] string path,
        CancellationToken ct)
        => Ok(await manager.ListBackupsAsync(hostId, path, ct));

    [HttpGet("api/hosts/{hostId:int}/nginx/backups/{backupId}")]
    public async Task<ActionResult<NginxBackupContentDto>> GetBackupContent(
        int hostId,
        string backupId,
        [FromQuery] string path,
        CancellationToken ct)
        => Ok(await manager.GetBackupContentAsync(hostId, path, backupId, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/backups/restore")]
    public async Task<ActionResult<SaveNginxFileResultDto>> RestoreBackup(
        int hostId,
        [FromBody] RestoreNginxBackupRequest req,
        CancellationToken ct)
        => Ok(await manager.RestoreBackupAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/service/action")]
    public async Task<ActionResult<NginxCommandResultDto>> ServiceAction(
        int hostId,
        [FromBody] NginxServiceActionRequest req,
        CancellationToken ct)
        => Ok(await manager.ExecuteServiceActionAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/test")]
    public async Task<ActionResult<NginxCommandResultDto>> TestConfig(int hostId, CancellationToken ct)
        => Ok(await manager.TestConfigAsync(hostId, ct));

    [HttpGet("api/hosts/{hostId:int}/nginx/dump")]
    public async Task<ActionResult<NginxFullDumpResponseDto>> GetFullDump(int hostId, CancellationToken ct)
        => Ok(await manager.GetFullConfigDumpAsync(hostId, ct));

    [HttpGet("api/hosts/{hostId:int}/nginx/logs")]
    public async Task<ActionResult<NginxLogsResponseDto>> GetLogs(
        int hostId,
        [FromQuery] string fileName = "error.log",
        [FromQuery] int lines = 200,
        CancellationToken ct = default)
        => Ok(await manager.GetLogTailAsync(hostId, fileName, lines, ct));

    [HttpPost("api/hosts/{hostId:int}/nginx/install")]
    public async Task<ActionResult<NginxCommandResultDto>> Install(int hostId, CancellationToken ct)
        => Ok(await manager.InstallNginxAsync(hostId, ct));
}
