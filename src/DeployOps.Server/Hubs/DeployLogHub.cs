using System.Collections.Concurrent;
using System.Text;
using DeployOps.Server.Data;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Microsoft.AspNetCore.SignalR;

namespace DeployOps.Server.Hubs;

public sealed class DeployLogHub(
    IServiceScopeFactory scopeFactory,
    ISshSessionFactory sessionFactory,
    ICredentialProtector protector) : Hub
{
    private static readonly ConcurrentDictionary<string, (string ConnectionId, CancellationTokenSource Cts)> ActiveJournalStreams = new();

    public const string AppLogsGroupName = "app-logs";

    public Task JoinRun(string runId)
        => Groups.AddToGroupAsync(Context.ConnectionId, GroupName(runId));

    public Task LeaveRun(string runId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(runId));

    public Task JoinAppLogs()
        => Groups.AddToGroupAsync(Context.ConnectionId, AppLogsGroupName);

    public Task LeaveAppLogs()
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, AppLogsGroupName);

    public async Task<string> StartJournalTail(int hostId, string unitName)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var streamId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        var connId = Context.ConnectionId;
        var callerProxy = Clients.Caller;

        ActiveJournalStreams[streamId] = (connId, cts);

        _ = Task.Run(async () =>
        {
            var scrubber = new SecretScrubber();
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DeployOpsDbContext>();
                var host = await db.Hosts.FindAsync([hostId], cts.Token);
                if (host is null)
                {
                    await callerProxy.SendAsync("JournalStreamError", new { streamId, message = $"找不到服务器 #{hostId}" });
                    return;
                }

                using var session = sessionFactory.CreateSession(host, scrubber);
                using var ssh = await session.ConnectSshAsync(cts.Token);

                var escapedUnit = PosixShellEscaper.Escape(validUnit);
                var isRoot = string.Equals(host.Username, "root", StringComparison.Ordinal);
                var baseCmd = $"journalctl -u {escapedUnit} -n 50 -f --no-pager";
                string finalCmd;
                if (isRoot || !host.UseSudo)
                {
                    finalCmd = baseCmd;
                }
                else
                {
                    var pw = protector.UnprotectNullable(host.EncryptedSudoPassword);
                    if (!string.IsNullOrEmpty(pw))
                    {
                        scrubber.Register(pw);
                        finalCmd = $"printf '%s\\n' {PosixShellEscaper.Escape(pw)} | sudo -S -p '' {baseCmd}";
                    }
                    else
                    {
                        finalCmd = $"sudo -n {baseCmd}";
                    }
                }

                using var cmd = ssh.CreateCommand(finalCmd);
                var asyncRes = cmd.BeginExecute();

                using var reader = new StreamReader(cmd.OutputStream, Encoding.UTF8);
                while (!cts.Token.IsCancellationRequested)
                {
                    var readTask = reader.ReadLineAsync(cts.Token).AsTask();
                    var line = await readTask;
                    if (line is null)
                    {
                        if (asyncRes.IsCompleted) break;
                        await Task.Delay(100, cts.Token);
                        continue;
                    }

                    await callerProxy.SendAsync("JournalLogLine", new
                    {
                        streamId,
                        unitName = validUnit,
                        line = scrubber.Scrub(line)
                    }, cts.Token);
                }

                cmd.CancelAsync();
            }
            catch (OperationCanceledException)
            {
                // expected on stop/disconnect
            }
            catch (Exception ex)
            {
                try
                {
                    await callerProxy.SendAsync("JournalStreamError", new
                    {
                        streamId,
                        message = scrubber.Scrub(ex.Message)
                    });
                }
                catch
                {
                    // client disconnected
                }
            }
            finally
            {
                ActiveJournalStreams.TryRemove(streamId, out _);
                cts.Dispose();
            }
        });

        return streamId;
    }

    public Task StopJournalTail(string streamId)
    {
        if (ActiveJournalStreams.TryRemove(streamId, out var entry))
        {
            entry.Cts.Cancel();
        }
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        var connId = Context.ConnectionId;
        foreach (var kv in ActiveJournalStreams.ToArray())
        {
            if (kv.Value.ConnectionId == connId && ActiveJournalStreams.TryRemove(kv.Key, out var entry))
            {
                entry.Cts.Cancel();
            }
        }
        return base.OnDisconnectedAsync(exception);
    }

    public static string GroupName(string runId) => $"run:{runId}";

    public static void CancelAllStreams()
    {
        foreach (var kv in ActiveJournalStreams.ToArray())
        {
            if (ActiveJournalStreams.TryRemove(kv.Key, out var entry))
            {
                try { entry.Cts.Cancel(); } catch { /* ignore */ }
            }
        }
    }
}
