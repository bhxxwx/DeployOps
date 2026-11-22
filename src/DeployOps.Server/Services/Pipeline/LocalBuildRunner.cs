using System.Diagnostics;
using System.Text;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

public interface ILocalBuildRunner
{
    Task RunBuildAsync(
        string workingDir,
        string buildCommand,
        Action<string, string> onOutputLine,
        CancellationToken ct = default);
}

public sealed class LocalBuildRunner : ILocalBuildRunner
{
    public async Task RunBuildAsync(
        string workingDir,
        string buildCommand,
        Action<string, string> onOutputLine,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(workingDir) || !Directory.Exists(workingDir))
        {
            throw new DeployOpsException("BUILD_WORKDIR_NOT_FOUND", $"本地构建工作目录不存在: {workingDir}");
        }

        if (string.IsNullOrWhiteSpace(buildCommand))
        {
            throw new DeployOpsException("BUILD_COMMAND_EMPTY", "未配置本地构建命令 (dotnet publish)。");
        }

        var isWindows = OperatingSystem.IsWindows();
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? "cmd.exe" : "/bin/sh",
            Arguments = isWindows ? $"/c {buildCommand}" : $"-c \"{buildCommand.Replace("\"", "\\\"", StringComparison.Ordinal)}\"",
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Start();

        using var reg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // ignore
            }
        });

        var stdoutTask = PumpStreamAsync(process.StandardOutput, "Info", onOutputLine, ct);
        var stderrTask = PumpStreamAsync(process.StandardError, "Warn", onOutputLine, ct);

        await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync(ct));

        if (process.ExitCode != 0)
        {
            throw new DeployOpsException("LOCAL_BUILD_FAILED", $"本地构建命令退出码非零 ({process.ExitCode})。");
        }
    }

    private static async Task PumpStreamAsync(
        StreamReader reader,
        string level,
        Action<string, string> onOutputLine,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) break;
            if (!string.IsNullOrWhiteSpace(line))
            {
                onOutputLine(level, line);
            }
        }
    }
}
