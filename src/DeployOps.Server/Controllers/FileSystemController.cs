using DeployOps.Server.Models;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/fs")]
public sealed class FileSystemController : ControllerBase
{
    [HttpGet("browse")]
    public ActionResult<FileSystemBrowseResponseDto> Browse([FromQuery] string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => new FileSystemEntryDto(d.Name.TrimEnd('\\'), d.RootDirectory.FullName, true, true))
                .ToList();

            return Ok(new FileSystemBrowseResponseDto(null, null, drives));
        }

        var fullPath = Path.GetFullPath(path.Trim());
        if (!Directory.Exists(fullPath))
        {
            return NotFound(new { code = "DIR_NOT_FOUND", message = $"本地目录不存在: {fullPath}" });
        }

        var parent = Directory.GetParent(fullPath)?.FullName;
        var entries = new List<FileSystemEntryDto>();

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(fullPath).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var info = new DirectoryInfo(dir);
                if ((info.Attributes & FileAttributes.System) != 0) continue;

                var hasSub = false;
                try { hasSub = Directory.EnumerateDirectories(dir).Any(); }
                catch { /* unauthorized subdir */ }

                entries.Add(new FileSystemEntryDto(info.Name, info.FullName, true, hasSub));
            }
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "ACCESS_DENIED", message = $"无权限读取目录: {fullPath}" });
        }

        return Ok(new FileSystemBrowseResponseDto(fullPath, parent, entries));
    }

    [HttpPost("validate")]
    public ActionResult<ValidateLocalPathResponseDto> Validate([FromBody] ValidateLocalPathRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Path))
        {
            return Ok(new ValidateLocalPathResponseDto(false, false, 0, "路径不能为空。"));
        }

        var fullPath = Path.GetFullPath(req.Path.Trim());
        if (!Directory.Exists(fullPath))
        {
            var fileExists = System.IO.File.Exists(fullPath);
            return Ok(new ValidateLocalPathResponseDto(
                fileExists,
                false,
                0,
                fileExists ? "指定路径是文件而非目录。" : "目录不存在。"));
        }

        try
        {
            var count = Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories).Take(1000).Count();
            return Ok(new ValidateLocalPathResponseDto(true, true, count, count >= 1000 ? "目录有效（包含 1000+ 个文件）" : $"目录有效（约 {count} 个文件）"));
        }
        catch (Exception ex)
        {
            return Ok(new ValidateLocalPathResponseDto(true, true, 0, $"目录存在但部分文件不可读: {ex.Message}"));
        }
    }
}
