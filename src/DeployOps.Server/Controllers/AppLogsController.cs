using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DeployOps.Server.Logging;
using DeployOps.Server.Security;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/app-logs")]
public sealed partial class AppLogsController(IConfiguration configuration) : ControllerBase
{
    [GeneratedRegex(@"^deployops-[a-zA-Z0-9_.-]+\.log$", RegexOptions.Compiled)]
    private static partial Regex SafeLogFileNameRegex();

    [HttpGet("recent")]
    public ActionResult<AppLogRecentResponseDto> GetRecent([FromQuery] int take = 300)
    {
        var logsDir = SerilogSetup.ResolveAppLogsDirectory(configuration);
        var clamped = Math.Clamp(take, 20, 1000);
        var entries = AppLogBuffer.Instance.GetRecent(clamped);

        var files = new List<AppLogFileInfoDto>();
        if (Directory.Exists(logsDir))
        {
            foreach (var path in Directory.EnumerateFiles(logsDir, "deployops-*.log"))
            {
                var info = new FileInfo(path);
                files.Add(new AppLogFileInfoDto(info.Name, info.Length, info.LastWriteTimeUtc));
            }
        }

        return Ok(new AppLogRecentResponseDto(
            logsDir,
            SerilogSetup.LogRetentionDays,
            entries,
            files.OrderByDescending(f => f.LastModified).ToList()));
    }

    [HttpGet("files/{fileName}")]
    public async Task<IActionResult> ReadFile(string fileName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !SafeLogFileNameRegex().IsMatch(fileName))
        {
            throw new DeployOpsException("INVALID_LOG_FILE", $"非法日志文件名: {fileName}");
        }

        var logsDir = Path.GetFullPath(SerilogSetup.ResolveAppLogsDirectory(configuration));
        var targetPath = Path.GetFullPath(Path.Combine(logsDir, fileName));
        if (!targetPath.StartsWith(logsDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new DeployOpsException("INVALID_LOG_FILE", "日志文件路径越权。");
        }

        if (!System.IO.File.Exists(targetPath))
        {
            return NotFound(new { code = "LOG_FILE_NOT_FOUND", message = $"找不到日志文件: {fileName}" });
        }

        await using var fs = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        var content = await reader.ReadToEndAsync(ct);
        return Ok(new { fileName, content });
    }

    [HttpPost("open-folder")]
    public IActionResult OpenFolder()
    {
        var logsDir = SerilogSetup.ResolveAppLogsDirectory(configuration);
        Directory.CreateDirectory(logsDir);

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{logsDir}\"") { UseShellExecute = true });
        }

        return Ok(new { logsDirectory = logsDir });
    }
}
