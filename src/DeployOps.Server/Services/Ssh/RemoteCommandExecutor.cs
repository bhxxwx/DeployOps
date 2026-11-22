using DeployOps.Server.Data.Entities;
using DeployOps.Server.Security;
using Renci.SshNet;

namespace DeployOps.Server.Services.Ssh;

public sealed record RemoteCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

public interface IRemoteCommandExecutor
{
    Task<RemoteCommandResult> ExecuteAsync(
        SshClient client,
        HostEntity host,
        string command,
        bool requiresSudo = false,
        SecretScrubber? scrubber = null,
        TimeSpan? commandTimeout = null,
        CancellationToken ct = default);
}

public sealed class RemoteCommandExecutor(ICredentialProtector protector) : IRemoteCommandExecutor
{
    public async Task<RemoteCommandResult> ExecuteAsync(
        SshClient client,
        HostEntity host,
        string command,
        bool requiresSudo = false,
        SecretScrubber? scrubber = null,
        TimeSpan? commandTimeout = null,
        CancellationToken ct = default)
    {
        // Remote shells are POSIX: strip Windows line endings so no stray '\r' leaks into arguments.
        var lfCommand = command.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var effectiveCommand = BuildCommand(host, lfCommand, requiresSudo, scrubber);

        using var sshCmd = client.CreateCommand(effectiveCommand);
        sshCmd.CommandTimeout = commandTimeout ?? TimeSpan.FromMinutes(3);

        await sshCmd.ExecuteAsync(ct);

        var exitCode = sshCmd.ExitStatus ?? -1;
        var stdout = scrubber is not null ? scrubber.Scrub(sshCmd.Result) : sshCmd.Result;
        var stderr = scrubber is not null ? scrubber.Scrub(sshCmd.Error) : sshCmd.Error;

        return new RemoteCommandResult(exitCode, stdout, stderr);
    }

    private string BuildCommand(HostEntity host, string command, bool requiresSudo, SecretScrubber? scrubber)
    {
        var isRoot = string.Equals(host.Username, "root", StringComparison.Ordinal);
        if (!requiresSudo || isRoot)
        {
            return command;
        }

        var innerEscaped = PosixShellEscaper.Escape($"{command} </dev/null");
        var sudoPassword = protector.UnprotectNullable(host.EncryptedSudoPassword);

        if (!string.IsNullOrEmpty(sudoPassword))
        {
            scrubber?.Register(sudoPassword);
            var pwEscaped = PosixShellEscaper.Escape(sudoPassword);
            return $"printf '%s\\n' {pwEscaped} | sudo -S -p '' sh -c {innerEscaped}";
        }

        if (!host.UseSudo)
        {
            return command;
        }

        return $"sudo -n sh -c {innerEscaped}";
    }
}
