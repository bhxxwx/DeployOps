using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.ProjectFiles;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/projects/{projectId:int}/files")]
public sealed class ProjectFilesController(IProjectFileManager manager) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ProjectDirectoryListingDto>> List(
        int projectId,
        [FromQuery] string? path = null,
        CancellationToken ct = default)
        => Ok(await manager.ListDirectoryAsync(projectId, path, ct));

    [HttpGet("content")]
    public async Task<ActionResult<ProjectFileContentDto>> ReadContent(
        int projectId,
        [FromQuery] string? path = null,
        CancellationToken ct = default)
        => Ok(await manager.ReadFileAsync(projectId, path ?? string.Empty, ct));

    [HttpPut("content")]
    public async Task<ActionResult<SaveProjectFileResultDto>> SaveContent(
        int projectId,
        [FromBody] SaveProjectFileRequest req,
        CancellationToken ct = default)
        => Ok(await manager.SaveFileAsync(projectId, req, ct));

    [HttpPost("entry")]
    public async Task<ActionResult<ProjectFileActionResultDto>> CreateEntry(
        int projectId,
        [FromBody] CreateProjectFileEntryRequest req,
        CancellationToken ct = default)
        => Ok(await manager.CreateEntryAsync(projectId, req, ct));

    [HttpPost("rename")]
    public async Task<ActionResult<ProjectFileActionResultDto>> RenameEntry(
        int projectId,
        [FromBody] RenameProjectFileEntryRequest req,
        CancellationToken ct = default)
        => Ok(await manager.RenameEntryAsync(projectId, req, ct));

    [HttpDelete("entry")]
    public async Task<ActionResult<ProjectFileActionResultDto>> DeleteEntry(
        int projectId,
        [FromQuery] string? path = null,
        CancellationToken ct = default)
        => Ok(await manager.DeleteEntryAsync(projectId, path ?? string.Empty, ct));

    [HttpPost("upload")]
    [RequestSizeLimit(104_857_600)]
    [RequestFormLimits(MultipartBodyLengthLimit = 104_857_600)]
    public async Task<ActionResult<ProjectFileActionResultDto>> Upload(
        int projectId,
        [FromForm] string? parentPath,
        [FromForm] bool overwrite,
        IFormFile? file,
        CancellationToken ct = default)
    {
        if (file is null)
        {
            throw new DeployOpsException("MISSING_UPLOAD_FILE", "请选择要上传的文件。");
        }

        await using var stream = file.OpenReadStream();
        var originalFileName = Path.GetFileName(file.FileName);
        return Ok(await manager.UploadFileAsync(projectId, parentPath, originalFileName, stream, overwrite, ct));
    }

    [HttpGet("download")]
    public async Task<IActionResult> Download(
        int projectId,
        [FromQuery] string? path = null,
        [FromQuery] bool archive = false,
        CancellationToken ct = default)
    {
        var (stream, fileName, contentType, cleanup) = await manager.OpenDownloadAsync(projectId, path, archive, ct);
        try
        {
            HttpContext.Response.RegisterForDisposeAsync(cleanup);
            return File(stream, contentType, fileName);
        }
        catch
        {
            await cleanup.DisposeAsync();
            throw;
        }
    }
}
