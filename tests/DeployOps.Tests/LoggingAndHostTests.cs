using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using DeployOps.Server.Hosting;
using DeployOps.Server.Logging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace DeployOps.Tests;

public sealed class LoggingAndHostTests
{
    [Fact]
    public async Task Serilog_Writes_Daily_Rolling_Log_File_On_Startup_And_Request()
    {
        var tempDir = Directory.CreateTempSubdirectory("deployops_serilog_test_");
        var dbPath = Path.Combine(tempDir.FullName, "test.db");
        var keyDir = Path.Combine(tempDir.FullName, "keys");
        var appLogsDir = Path.Combine(tempDir.FullName, "app-logs");

        try
        {
            await using (var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((_, cfg) =>
                    {
                        cfg.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["DeployOps:DatabasePath"] = dbPath,
                            ["DeployOps:DataProtectionKeyPath"] = keyDir,
                            ["DeployOps:AppLogsDirectory"] = appLogsDir
                        });
                    });
                }))
            {
                using var client = factory.CreateClient();
                var res = await client.GetAsync("/api/hosts");
                res.EnsureSuccessStatusCode();
            }

            var logFiles = Directory.GetFiles(appLogsDir, "deployops-*.log");
            Assert.NotEmpty(logFiles);

            using var stream = new FileStream(logFiles[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var content = await reader.ReadToEndAsync();

            Assert.Contains("DeployOps 服务初始化完成", content);
            Assert.Contains("/api/hosts", content);
        }
        finally
        {
            try { tempDir.Delete(true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ResolveAvailableLoopbackUrl_Falls_Back_When_Preferred_Port_Busy()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        var busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        var resolvedUrl = DeployOpsServerHost.ResolveAvailableLoopbackUrl(busyPort);
        Assert.StartsWith("http://127.0.0.1:", resolvedUrl);

        var uri = new Uri(resolvedUrl);
        Assert.NotEqual(busyPort, uri.Port);
        Assert.True(uri.Port > 0);
    }

    [Fact]
    public async Task AppLogsController_Returns_5Day_Retention_Entries_And_Reads_File_Safely()
    {
        var tempDir = Directory.CreateTempSubdirectory("deployops_applogs_api_");
        var dbPath = Path.Combine(tempDir.FullName, "test.db");
        var keyDir = Path.Combine(tempDir.FullName, "keys");
        var appLogsDir = Path.Combine(tempDir.FullName, "app-logs");

        try
        {
            await using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((_, cfg) =>
                    {
                        cfg.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["DeployOps:DatabasePath"] = dbPath,
                            ["DeployOps:DataProtectionKeyPath"] = keyDir,
                            ["DeployOps:AppLogsDirectory"] = appLogsDir
                        });
                    });
                });

            using var client = factory.CreateClient();
            var hostsRes = await client.GetAsync("/api/hosts");
            hostsRes.EnsureSuccessStatusCode();

            var recent = await client.GetFromJsonAsync<AppLogRecentResponseDto>("/api/app-logs/recent?take=200");
            Assert.NotNull(recent);
            Assert.Equal(5, recent.RetentionDays);
            Assert.NotEmpty(recent.Entries);
            Assert.NotEmpty(recent.Files);

            var fileRes = await client.GetFromJsonAsync<LogFilePayload>($"/api/app-logs/files/{Uri.EscapeDataString(recent.Files[0].FileName)}");
            Assert.NotNull(fileRes);
            Assert.Contains("DeployOps 服务初始化完成", fileRes.content);

            var badRes = await client.GetAsync("/api/app-logs/files/..%5Csecret.log");
            Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
        }
        finally
        {
            try { tempDir.Delete(true); } catch { /* ignore */ }
        }
    }

    private sealed record LogFilePayload(string fileName, string content);
}
