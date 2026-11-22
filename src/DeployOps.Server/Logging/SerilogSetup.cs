using System.Text;
using Serilog;
using Serilog.Events;

namespace DeployOps.Server.Logging;

public static class SerilogSetup
{
    public const int LogRetentionDays = 5;

    public static string ResolveAppLogsDirectory(IConfiguration? configuration = null)
    {
        var explicitDir = configuration?["DeployOps:AppLogsDirectory"]
            ?? Environment.GetEnvironmentVariable("DeployOps__AppLogsDirectory");
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            return Path.GetFullPath(explicitDir);
        }

        var dbPath = configuration?["DeployOps:DatabasePath"]
            ?? Environment.GetEnvironmentVariable("DeployOps__DatabasePath");
        if (!string.IsNullOrWhiteSpace(dbPath))
        {
            var dbParent = Path.GetDirectoryName(Path.GetFullPath(dbPath));
            if (!string.IsNullOrEmpty(dbParent))
            {
                return Path.Combine(dbParent, "app-logs");
            }
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeployOps",
            "app-logs");
    }

    public static void ConfigureLogger(
        LoggerConfiguration loggerConfig,
        IConfiguration? configuration,
        string appLogsDir)
    {
        Directory.CreateDirectory(appLogsDir);

        if (configuration is not null)
        {
            loggerConfig.ReadFrom.Configuration(configuration);
        }
        else
        {
            loggerConfig
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning);
        }

        loggerConfig
            .Enrich.FromLogContext()
            .WriteTo.Console(
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                path: Path.Combine(appLogsDir, "deployops-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: LogRetentionDays,
                fileSizeLimitBytes: 20_971_520,
                rollOnFileSizeLimit: true,
                shared: true,
                flushToDiskInterval: TimeSpan.FromSeconds(1),
                encoding: Encoding.UTF8,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.Sink(new AppLogSerilogSink());
    }
}
