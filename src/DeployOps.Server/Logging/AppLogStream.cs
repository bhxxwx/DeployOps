using System.Collections.Concurrent;
using System.Threading.Channels;
using DeployOps.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Serilog.Core;
using Serilog.Events;

namespace DeployOps.Server.Logging;

public sealed record AppLogEntryDto(
    DateTimeOffset Timestamp,
    string Level,
    string SourceContext,
    string Message,
    string? Exception);

public sealed record AppLogFileInfoDto(
    string FileName,
    long SizeBytes,
    DateTimeOffset LastModified);

public sealed record AppLogRecentResponseDto(
    string LogsDirectory,
    int RetentionDays,
    IReadOnlyList<AppLogEntryDto> Entries,
    IReadOnlyList<AppLogFileInfoDto> Files);

public sealed class AppLogBuffer
{
    private const int MaxBufferedEntries = 1000;
    private readonly ConcurrentQueue<AppLogEntryDto> _entries = new();
    private readonly Channel<AppLogEntryDto> _streamChannel = Channel.CreateBounded<AppLogEntryDto>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });

    public static AppLogBuffer Instance { get; } = new();

    public ChannelReader<AppLogEntryDto> Reader => _streamChannel.Reader;

    public void Publish(AppLogEntryDto entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > MaxBufferedEntries && _entries.TryDequeue(out _))
        {
        }

        _streamChannel.Writer.TryWrite(entry);
    }

    public IReadOnlyList<AppLogEntryDto> GetRecent(int take = 300)
    {
        var snapshot = _entries.ToArray();
        if (snapshot.Length <= take)
        {
            return snapshot;
        }

        return snapshot[^take..];
    }
}

public sealed class AppLogSerilogSink : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        var level = logEvent.Level switch
        {
            LogEventLevel.Verbose => "VRB",
            LogEventLevel.Debug => "DBG",
            LogEventLevel.Information => "INF",
            LogEventLevel.Warning => "WRN",
            LogEventLevel.Error => "ERR",
            LogEventLevel.Fatal => "FTL",
            _ => "INF"
        };

        var source = string.Empty;
        if (logEvent.Properties.TryGetValue("SourceContext", out var srcProp))
        {
            source = srcProp.ToString().Trim('"');
        }

        var message = logEvent.RenderMessage();
        var exception = logEvent.Exception?.ToString();

        AppLogBuffer.Instance.Publish(new AppLogEntryDto(
            logEvent.Timestamp,
            level,
            source,
            message,
            exception));
    }
}

public sealed class AppLogSignalRForwarder(IHubContext<DeployLogHub> hubContext) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var entry in AppLogBuffer.Instance.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await hubContext.Clients
                    .Group(DeployLogHub.AppLogsGroupName)
                    .SendAsync("AppLogLine", entry, stoppingToken);
            }
            catch
            {
                // Ignore transient SignalR broadcast errors without re-logging to avoid sink loops
            }
        }
    }
}
