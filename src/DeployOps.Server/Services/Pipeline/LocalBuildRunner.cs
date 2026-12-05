using System.Diagnostics;
using System.Text;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

public interface ILocalBuildRunner
{
    Task RunBuildAsync(
        string workingDir,
        string buildCommand,
        string localPublishDir,
        bool cleanPublishDirBeforeBuild,
        Action<string, string> onOutputLine,
        CancellationToken ct = default);
}

public sealed class LocalBuildRunner : ILocalBuildRunner
{
    public async Task RunBuildAsync(
        string workingDir,
        string buildCommand,
        string localPublishDir,
        bool cleanPublishDirBeforeBuild,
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

        LocalPublishCommand.ValidateDirectory(localPublishDir);
        var isWindows = OperatingSystem.IsWindows();
        var outputReference = isWindows ? $"\"%{LocalPublishCommand.OutputVariable}%\"" : $"\"${LocalPublishCommand.OutputVariable}\"";
        var command = LocalPublishCommand.WithOutput(buildCommand, localPublishDir, outputReference)!;
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? "cmd.exe" : "/bin/sh",
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (command != buildCommand)
        {
            // Pass the directory as data so cmd does not expand percent sequences in folder names.
            var directory = Path.GetFullPath(localPublishDir);
            psi.Environment[LocalPublishCommand.OutputVariable] = isWindows
                ? LocalPublishCommand.EscapeTrailingBackslashes(directory)
                : directory;
        }
        if (isWindows)
            psi.Arguments = command != buildCommand ? $"/d /v:off /c {command}" : $"/c {command}";
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command);
        }

        if (cleanPublishDirBeforeBuild)
        {
            onOutputLine("Info", $"正在清理本地发布产物目录 {localPublishDir}");
            LocalPublishDirectory.Clear(localPublishDir, workingDir, ct);
            onOutputLine("Info", "本地发布产物目录已清空。");
        }
        ct.ThrowIfCancellationRequested();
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
