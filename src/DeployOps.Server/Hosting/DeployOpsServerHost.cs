using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using DeployOps.Server.Controllers;
using DeployOps.Server.Data;
using DeployOps.Server.Hubs;
using DeployOps.Server.Logging;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Certbot;
using DeployOps.Server.Services.Nginx;
using DeployOps.Server.Services.Pipeline;
using DeployOps.Server.Services.ProjectFiles;
using DeployOps.Server.Services.Ssh;
using DeployOps.Server.Services.Sync;
using DeployOps.Server.Services.Systemd;
using DeployOps.Server.Services.Tmux;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Serilog;
using Serilog.Events;

namespace DeployOps.Server.Hosting;

public static class DeployOpsServerHost
{
    public static string ResolveAvailableLoopbackUrl(int preferredPort = 6501)
    {
        try {
            using var probe = new TcpListener(IPAddress.Loopback, preferredPort);
            probe.Start();
            probe.Stop();
            return $"http://127.0.0.1:{preferredPort}";
        }
        catch (SocketException) {
            using var fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start();
            var port = ((IPEndPoint)fallback.LocalEndpoint).Port;
            fallback.Stop();
            return $"http://127.0.0.1:{port}";
        }
    }

    public static WebApplication BuildApp(
        string[] args,
        string? contentRootPath = null,
        string? webRootPath = null,
        string? listenUrl = null)
    {
        var options = new WebApplicationOptions {
            Args = args,
            ApplicationName = typeof(DeployOpsServerHost).Assembly.GetName().Name,
            ContentRootPath = string.IsNullOrWhiteSpace(contentRootPath) ? null : contentRootPath,
            WebRootPath = string.IsNullOrWhiteSpace(webRootPath) ? null : webRootPath
        };

        var builder = WebApplication.CreateBuilder(options);

        var configuredUrls = listenUrl
            ?? builder.Configuration["ASPNETCORE_URLS"]
            ?? builder.Configuration["urls"];
        if (string.IsNullOrWhiteSpace(configuredUrls)) {
            configuredUrls = "http://127.0.0.1:6501";
        }
        builder.WebHost.UseUrls(configuredUrls);

        // Configure isolated Serilog logger per host instance (safe for parallel WebApplicationFactory tests)
        builder.Services.AddSerilog((sp, loggerConfig) => {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var effectiveLogsDir = SerilogSetup.ResolveAppLogsDirectory(cfg);
            SerilogSetup.ConfigureLogger(loggerConfig, cfg, effectiveLogsDir);
        }, preserveStaticLogger: true);

        // Resolve DPAPI key ring path (honor early config or env var)
        var initialDbPath = ResolveDatabasePath(builder.Configuration);
        var initialDbDir = Path.GetDirectoryName(Path.GetFullPath(initialDbPath));
        var keyRingDir = builder.Configuration["DeployOps:DataProtectionKeyPath"]
            ?? Environment.GetEnvironmentVariable("DeployOps__DataProtectionKeyPath");
        if (string.IsNullOrWhiteSpace(keyRingDir)) {
            keyRingDir = Path.Combine(initialDbDir ?? DefaultAppDataDir, "dpapi-keys");
        }
        Directory.CreateDirectory(keyRingDir);

        var dpBuilder = builder.Services.AddDataProtection()
            .SetApplicationName("DeployOps")
            .PersistKeysToFileSystem(new DirectoryInfo(keyRingDir));

        if (OperatingSystem.IsWindows()) {
            dpBuilder.ProtectKeysWithDpapi();
        }

        builder.Services.AddDbContext<DeployOpsDbContext>((sp, opt) => {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var effectiveDbPath = ResolveDatabasePath(cfg);
            var dir = Path.GetDirectoryName(Path.GetFullPath(effectiveDbPath));
            if (!string.IsNullOrEmpty(dir)) {
                Directory.CreateDirectory(dir);
            }
            opt.UseSqlite($"Data Source={effectiveDbPath}");
        });

        // Ensure Controllers in DeployOps.Server assembly are discovered when hosted by DeployOps.Desktop
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(HostsController).Assembly);
        builder.Services.AddSignalR();

        // Core security & SSH services
        builder.Services.AddSingleton<ICredentialProtector, CredentialProtector>();
        builder.Services.AddSingleton<ISshSessionFactory, SshSessionFactory>();
        builder.Services.AddSingleton<IRemoteCommandExecutor, RemoteCommandExecutor>();
        builder.Services.AddScoped<IHostProbeService, HostProbeService>();

        // Sync engine services
        builder.Services.AddSingleton<ILocalFileScanner, LocalFileScanner>();
        builder.Services.AddSingleton<IRemoteFileScanner, RemoteFileScanner>();
        builder.Services.AddSingleton<TarGzPacker>();
        builder.Services.AddSingleton<ISyncEngine, RealTimeHashTarSyncEngine>();

        // Pipeline services
        builder.Services.AddSingleton<ProjectLockManager>();
        builder.Services.AddSingleton<ILocalBuildRunner, LocalBuildRunner>();
        builder.Services.AddSingleton<IHealthCheckService, HealthCheckService>();
        builder.Services.AddScoped<IDeploymentPipelineService, DeploymentPipelineService>();

        // Systemd, tmux, certbot, nginx & project files services
        builder.Services.AddScoped<ISystemdTemplateStore, SystemdTemplateStore>();
        builder.Services.AddScoped<ISystemdServiceManager, SystemdServiceManager>();
        builder.Services.AddScoped<ITmuxMigrationService, TmuxMigrationService>();
        builder.Services.AddScoped<ICertbotServiceManager, CertbotServiceManager>();
        builder.Services.AddScoped<INginxServiceManager, NginxServiceManager>();
        builder.Services.AddScoped<IProjectFileManager, ProjectFileManager>();

        // Real-time Serilog console forwarder
        builder.Services.AddHostedService<AppLogSignalRForwarder>();

        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromMilliseconds(350));

        var app = builder.Build();

        app.Lifetime.ApplicationStopping.Register(DeployLogHub.CancelAllStreams);

        // Ensure SQLite schema & WAL mode on startup
        using (var scope = app.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<DeployOpsDbContext>();
            db.EnsureSchema();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        var effectiveDbPath = ResolveDatabasePath(app.Configuration);
        var effectiveLogsDir = SerilogSetup.ResolveAppLogsDirectory(app.Configuration);
        var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DeployOps.Startup");
        startupLogger.LogInformation(
            "DeployOps 服务初始化完成 | 监听地址: {Urls} | 数据库: {DbPath} | 应用日志目录: {LogsDir}",
            configuredUrls,
            effectiveDbPath,
            effectiveLogsDir);

        // Structured error handling middleware
        app.Use(async (context, next) => {
            try {
                await next();
            }
            catch (DeployOpsException ex) {
                var reqLogger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("DeployOps.DomainError");
                reqLogger.LogWarning("业务异常 [{Code}] ({StatusCode}) on {Path}: {Message}", ex.Code, ex.StatusCode, context.Request.Path, ex.Message);

                context.Response.StatusCode = ex.StatusCode;
                context.Response.ContentType = "application/json; charset=utf-8";
                var payload = JsonSerializer.Serialize(new {
                    code = ex.Code,
                    message = ex.Message,
                    details = ex.Details
                });
                await context.Response.WriteAsync(payload);
            }
            catch (Exception ex) {
                var reqLogger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("DeployOps.UnhandledError");
                reqLogger.LogError(ex, "处理请求 {Path} 时发生未预期异常", context.Request.Path);
                context.Response.StatusCode = 500;
                context.Response.ContentType = "application/json; charset=utf-8";
                var payload = JsonSerializer.Serialize(new {
                    code = "INTERNAL_ERROR",
                    message = "服务器处理请求时发生未预期异常，请查看应用日志文件。"
                });
                await context.Response.WriteAsync(payload);
            }
        });

        app.UseSerilogRequestLogging(opts => {
            opts.Logger = app.Services.GetService<Serilog.ILogger>();
            opts.MessageTemplate = "HTTP {RequestMethod} {RequestPath} -> {StatusCode} ({Elapsed:0.0} ms)";
            opts.GetLevel = (httpContext, _, ex) => {
                if (ex is not null || httpContext.Response.StatusCode >= 500) {
                    return LogEventLevel.Error;
                }

                var path = httpContext.Request.Path.Value ?? string.Empty;
                if (path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("/hubs", StringComparison.OrdinalIgnoreCase)) {
                    return LogEventLevel.Information;
                }

                return LogEventLevel.Debug;
            };
        });

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapControllers();
        app.MapHub<DeployLogHub>("/hubs/deploy");
        app.MapFallbackToFile("index.html");

        return app;
    }

    private static string DefaultAppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeployOps");

    private static string ResolveDatabasePath(IConfiguration configuration)
    {
        var dbPath = configuration["DeployOps:DatabasePath"]
            ?? Environment.GetEnvironmentVariable("DeployOps__DatabasePath");
        return string.IsNullOrWhiteSpace(dbPath)
            ? Path.Combine(DefaultAppDataDir, "deployops.db")
            : dbPath;
    }
}
