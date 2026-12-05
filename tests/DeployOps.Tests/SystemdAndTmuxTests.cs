using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Systemd;
using DeployOps.Server.Services.Tmux;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Tests;

public sealed class SystemdAndTmuxTests
{
    [Fact]
    public void ServiceUnitParser_RoundTrips_With_Env_And_LF_Normalization()
    {
        var model = new SystemdUnitModelDto(
            "orders-api.service",
            "Orders Web API",
            "network.target",
            "postgresql.service",
            "simple",
            "/var/www/orders",
            "/usr/bin/dotnet /var/www/orders/Orders.Api.dll",
            "always",
            5,
            "www-data",
            null,
            [
                new EnvVarPairDto("ASPNETCORE_ENVIRONMENT", "Production"),
                new EnvVarPairDto("CUSTOM_LABEL", "Order Service V2")
            ],
            "multi-user.target",
            [],
            ["SyslogIdentifier=orders-api"],
            []);

        var rendered = ServiceUnitParser.Render(model);
        Assert.DoesNotContain("\r\n", rendered);
        Assert.Contains("Environment=\"CUSTOM_LABEL=Order Service V2\"", rendered);

        var reparsed = ServiceUnitParser.Parse("orders-api", rendered.Replace("\n", "\r\n"));
        Assert.Equal("orders-api.service", reparsed.UnitName);
        Assert.Equal("Orders Web API", reparsed.Description);
        Assert.Equal("/var/www/orders", reparsed.WorkingDirectory);
        Assert.Equal(2, reparsed.Environment.Count);
        Assert.Equal("Order Service V2", reparsed.Environment[1].Value);
        Assert.Contains("SyslogIdentifier=orders-api", reparsed.ExtraServiceLines);
    }

    [Fact]
    public void ProtectedServicesGuard_Requires_Explicit_Confirmation_For_Critical_Units()
    {
        Assert.True(ProtectedServicesGuard.IsProtected("ssh.service"));
        Assert.True(ProtectedServicesGuard.IsProtected("systemd-journald.service"));
        Assert.True(ProtectedServicesGuard.IsProtected("ufw"));
        Assert.False(ProtectedServicesGuard.IsProtected("my-dotnet-app.service"));

        // Non-destructive action like restart/status doesn't throw, stop without confirmation does
        Assert.Throws<DeployOpsException>(() =>
            ProtectedServicesGuard.EnsureActionAllowed("ssh.service", "stop", null));

        ProtectedServicesGuard.EnsureActionAllowed("ssh.service", "stop", "ssh.service");
        ProtectedServicesGuard.EnsureActionAllowed("my-dotnet-app.service", "stop", null);
    }

    [Fact]
    public void TmuxProcessTreeParser_Extracts_App_Name_And_Filters_Terminal_Env()
    {
        const string json = """
        [
          {
            "session": "prod",
            "window_index": 0,
            "window_name": "api",
            "pane_index": 0,
            "pane_pid": 1001,
            "pane_path": "/home/ubuntu",
            "pane_cmd": "bash",
            "target_pid": 1042,
            "resolved_cmd": "dotnet /var/www/BillingService.dll --urls http://0.0.0.0:5000",
            "resolved_cwd": "/var/www/billing",
            "proc_user": "ubuntu",
            "env": {
              "TERM": "xterm-256color",
              "TMUX": "/tmp/tmux-1000/default,123,0",
              "SSH_CONNECTION": "1.2.3.4",
              "ASPNETCORE_ENVIRONMENT": "Production",
              "PORT": "5000"
            }
          }
        ]
        """;

        var panes = TmuxProcessTreeParser.ParsePayload(json);
        var pane = Assert.Single(panes);

        Assert.Equal(1042, pane.TargetPid);
        Assert.Equal("/var/www/billing", pane.ResolvedWorkingDir);
        Assert.Equal("billingservice.service", pane.SuggestedServiceName);
        Assert.Equal(2, pane.ExtractedEnvVars.Count);
        Assert.Contains(pane.ExtractedEnvVars, e => e.Key == "ASPNETCORE_ENVIRONMENT" && e.Value == "Production");
        Assert.Contains(pane.ExtractedEnvVars, e => e.Key == "PORT" && e.Value == "5000");
    }

    [Fact]
    public void CreateComprehensiveTemplate_Includes_DetailedComments_CommentedSandbox_And_Merges_TmuxEnvVars()
    {
        var (model, raw) = ServiceUnitParser.CreateComprehensiveTemplate(
            "acm-web.service",
            "ACM Web Server (.NET on Port 5088)",
            "/home/ACMLinux",
            "/home/ACMLinux/ACMonitorWeb",
            "acm",
            "acm",
            [
                new EnvVarPairDto("ASPNETCORE_ENVIRONMENT", "Staging"),
                new EnvVarPairDto("CUSTOM_KEY", "hello world"),
                new EnvVarPairDto("PORT", "5088"),
            ]);

        Assert.DoesNotContain("\r", raw);

        // [Unit]
        Assert.Contains("Description=ACM Web Server (.NET on Port 5088)\n", raw);
        Assert.Contains("After=network-online.target\n", raw);
        Assert.Contains("Wants=network-online.target\n", raw);
        Assert.Contains("StartLimitIntervalSec=60\n", raw);
        Assert.Contains("StartLimitBurst=5\n", raw);

        // [Service]
        Assert.Contains("Type=exec\n", raw);
        Assert.Contains("User=acm\n", raw);
        Assert.Contains("Group=acm\n", raw);
        Assert.Contains("WorkingDirectory=/home/ACMLinux\n", raw);
        Assert.Contains("ExecStart=/home/ACMLinux/ACMonitorWeb\n", raw);
        Assert.Contains("Restart=on-failure\n", raw);
        Assert.Contains("RestartSec=10\n", raw);
        Assert.Contains("KillSignal=SIGTERM\n", raw);
        Assert.Contains("TimeoutStopSec=90\n", raw);
        Assert.Contains("MemoryMax=800M\n", raw);
        Assert.Contains("LimitNOFILE=65535\n", raw);
        Assert.Contains("SyslogIdentifier=acm-web\n", raw);

        // All security sandbox and optional hardening directives must be commented out
        var sandboxDirectives = new[]
        {
            "NoNewPrivileges=true",
            "PrivateTmp=true",
            "ProtectSystem=strict",
            "ProtectHome=true",
            "ReadWritePaths=/home/ACMLinux",
            "ProtectKernelModules=true",
            "ProtectControlGroups=true",
            "RestrictSUIDSGID=true",
            "RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6",
            "LimitCORE=0",
        };
        var lines = raw.Split('\n');
        foreach (var directive in sandboxDirectives)
        {
            Assert.Contains($"# {directive}", lines);
            Assert.DoesNotContain(lines, line => !line.TrimStart().StartsWith('#') && line.TrimStart().StartsWith(directive.Split('=')[0] + "=", StringComparison.OrdinalIgnoreCase));
        }

        // Q3 env merging: defaults first (with override applied, no duplicates), then extracted section
        Assert.Single(lines, l => l.StartsWith("Environment=ASPNETCORE_ENVIRONMENT=", StringComparison.Ordinal));
        Assert.Contains("Environment=ASPNETCORE_ENVIRONMENT=Staging\n", raw);
        Assert.Contains("Environment=ASPNETCORE_FORWARDEDHEADERS_ENABLED=true\n", raw);
        Assert.Contains("Environment=DOTNET_NOLOGO=true\n", raw);
        Assert.Contains("# 以下为从 tmux 进程提取的环境变量，请核对后保留\nEnvironment=\"CUSTOM_KEY=hello world\"\nEnvironment=PORT=5088\n", raw);

        Assert.Equal("acm-web.service", model.UnitName);
        Assert.Equal("exec", model.ServiceType);
        Assert.Equal("on-failure", model.Restart);
    }

    [Fact]
    public void RenderFromTemplate_Substitutes_Placeholders_Preserves_Hardcoded_Values_And_Merges_EnvVars()
    {
        const string customTemplate =
            "[Unit]\r\n" +
            "Description={{description}}\r\n" +
            "\r\n" +
            "[Service]\r\n" +
            "Type=exec\r\n" +
            "User=deploy\r\n" +
            "WorkingDirectory={{workingDirectory}}\r\n" +
            "ExecStart={{execStart}}\r\n" +
            "MemoryMax=2G\r\n" +
            "Environment=ASPNETCORE_ENVIRONMENT=Staging\r\n" +
            "Environment=CUSTOM_FLAG=on\r\n" +
            "SyslogIdentifier={{shortName}}\r\n" +
            "\r\n" +
            "[Install]\r\n" +
            "WantedBy=multi-user.target\r\n";

        var (model, raw) = ServiceUnitParser.RenderFromTemplate(
            customTemplate,
            unitName: "billing.service",
            description: "Billing API",
            workingDirectory: "/srv/billing",
            execStart: "/usr/bin/dotnet /srv/billing/Billing.dll",
            user: "root",
            group: "root",
            extractedEnvVars:
            [
                new EnvVarPairDto("ASPNETCORE_ENVIRONMENT", "Production"),
                new EnvVarPairDto("DB_CONN", "Host=127.0.0.1;Port=5432")
            ],
            envMergeComment: "# 以下为当前服务原有的自定义环境变量，请核对后保留");

        Assert.DoesNotContain("\r", raw);
        Assert.Contains("Description=Billing API\n", raw);
        // Hardcoded User=deploy must NOT be overwritten by incoming user="root"
        Assert.Contains("User=deploy\n", raw);
        Assert.DoesNotContain("User=root", raw);
        Assert.Contains("WorkingDirectory=/srv/billing\n", raw);
        Assert.Contains("ExecStart=/usr/bin/dotnet /srv/billing/Billing.dll\n", raw);
        Assert.Contains("MemoryMax=2G\n", raw);
        Assert.Contains("SyslogIdentifier=billing\n", raw);

        // Merged env vars: existing key overridden in place, template-only key preserved, extra key appended
        Assert.Contains("Environment=ASPNETCORE_ENVIRONMENT=Production\n", raw);
        Assert.DoesNotContain("ASPNETCORE_ENVIRONMENT=Staging", raw);
        Assert.Contains("Environment=CUSTOM_FLAG=on\n", raw);
        Assert.Contains("# 以下为当前服务原有的自定义环境变量，请核对后保留\nEnvironment=\"DB_CONN=Host=127.0.0.1;Port=5432\"\n", raw);

        Assert.Equal("billing.service", model.UnitName);
        Assert.Equal("deploy", model.User);
        Assert.Equal(3, model.Environment.Count);
    }

    [Fact]
    public void Patch_Preserves_Comments_Order_And_CustomDirectives_Like_KillSignal()
    {
        var (_, initial) = ServiceUnitParser.CreateComprehensiveTemplate(
            "oldapp.service",
            "Old App",
            "/home/olddir",
            "/home/olddir/app",
            "olduser",
            "olduser");

        var edited = initial
            .Replace("KillSignal=SIGTERM\n", "KillSignal=SIGINT\n# my note\nLimitMEMLOCK=infinity\n", StringComparison.Ordinal);

        var patched = ServiceUnitParser.Patch(new SystemdPatchRequest(
            BaseContent: edited,
            UnitName: "newapp.service",
            Description: "New App",
            WorkingDirectory: "/home/newdir",
            ExecStart: "/home/newdir/run --port 8080",
            User: "newuser",
            PreviousUnitName: "oldapp.service",
            PreviousUser: "olduser",
            PreviousWorkingDirectory: "/home/olddir"));

        Assert.DoesNotContain("\r", patched);
        Assert.Contains("KillSignal=SIGINT\n", patched);
        Assert.Contains("# my note\n", patched);
        Assert.Contains("LimitMEMLOCK=infinity\n", patched);
        Assert.Contains("# 停止信号：.NET 的优雅关闭监听的是 SIGTERM，而非 SIGINT\n", patched);

        Assert.Contains("Description=New App\n", patched);
        Assert.Contains("User=newuser\n", patched);
        Assert.Contains("Group=newuser\n", patched);
        Assert.Contains("WorkingDirectory=/home/newdir\n", patched);
        Assert.Contains("ExecStart=/home/newdir/run --port 8080\n", patched);
        Assert.Contains("# ReadWritePaths=/home/newdir\n", patched);
        Assert.Contains("# ReadWritePaths=/var/log/oldapp /var/lib/oldapp\n", patched);
        Assert.Contains("# 日志标识：便于 journalctl -t newapp 精确过滤\nSyslogIdentifier=newapp\n", patched);

        // Customized Group should NOT be overwritten when User changes
        var withCustomGroup = patched.Replace("Group=newuser\n", "Group=staff\n", StringComparison.Ordinal);
        var patchedAfterCustomGroup = ServiceUnitParser.Patch(new SystemdPatchRequest(
            BaseContent: withCustomGroup,
            User: "anotheruser",
            PreviousUser: "newuser"));
        Assert.Contains("User=anotheruser\n", patchedAfterCustomGroup);
        Assert.Contains("Group=staff\n", patchedAfterCustomGroup);
    }

    [Fact]
    public void Patch_Environment_Updates_InPlace_Without_Losing_Comments()
    {
        const string unit = """
            [Unit]
            Description=Env Test

            [Service]
            ExecStart=/usr/bin/app
            # keep comment 1
            Environment=FOO=1
            # keep comment 2
            Environment=BAR=2

            [Install]
            WantedBy=multi-user.target
            """;

        // Unchanged environment list must preserve all comments exactly
        var unchanged = ServiceUnitParser.Patch(new SystemdPatchRequest(
            BaseContent: unit,
            Environment: [new EnvVarPairDto("FOO", "1"), new EnvVarPairDto("BAR", "2")]));
        Assert.Equal(PosixShellEscaper.NormalizeToLf(unit), unchanged);

        // Modified/removed/added env updates in place cleanly
        var modified = ServiceUnitParser.Patch(new SystemdPatchRequest(
            BaseContent: unit,
            Environment: [new EnvVarPairDto("FOO", "updated value"), new EnvVarPairDto("BAZ", "3")]));
        Assert.Contains("# keep comment 1\nEnvironment=\"FOO=updated value\"\nEnvironment=BAZ=3\n# keep comment 2\n", modified);
        Assert.DoesNotContain("BAR=2", modified);
    }

    [Fact]
    public void Patch_Inserts_Missing_Key_Into_Target_Section_And_Removes_Cleared_Key()
    {
        const string unit = """
            [Unit]
            Description=Demo
            Wants=network-online.target

            [Service]
            ExecStart=/usr/bin/demo

            [Install]
            WantedBy=multi-user.target
            """;

        var patched = ServiceUnitParser.Patch(new SystemdPatchRequest(
            BaseContent: unit,
            Wants: "",
            WorkingDirectory: "/srv/demo"));

        Assert.DoesNotContain("Wants=", patched);
        Assert.Contains("[Service]\nExecStart=/usr/bin/demo\nWorkingDirectory=/srv/demo\n\n[Install]\n", patched);
    }

    [Fact]
    public void ProtectedServicesGuard_Blocks_Deletion_For_Core_Units_And_Allows_Custom_Units()
    {
        foreach (var unit in new[] { "ssh.service", "sshd", "systemd-journald.service", "docker.service", "ufw" })
        {
            var ex = Assert.Throws<DeployOpsException>(() => ProtectedServicesGuard.EnsureDeleteAllowed(unit));
            Assert.Equal("PROTECTED_SERVICE_DELETE_FORBIDDEN", ex.Code);
            Assert.Equal(403, ex.StatusCode);
        }

        ProtectedServicesGuard.EnsureDeleteAllowed("my-dotnet-app.service");
        ProtectedServicesGuard.EnsureDeleteAllowed("my-dotnet-app");
    }

    [Fact]
    public void BuildDeleteServiceScript_Stops_Disables_Deletes_And_Guards_Custom_Unit()
    {
        var script = SystemdServiceManager.BuildDeleteServiceScript("my-app.service");

        Assert.DoesNotContain("\r", script);
        Assert.Contains("TARGET='/etc/systemd/system/my-app.service'\n", script);
        Assert.Contains("DROPIN_DIR='/etc/systemd/system/my-app.service.d'\n", script);
        Assert.Contains("if [ ! -f \"$TARGET\" ] || [ -L \"$TARGET\" ]; then", script);
        Assert.Contains("if [ -n \"$FP\" ] && [ \"$FP\" != \"$TARGET\" ]; then", script);
        Assert.Contains("__DELETE_REJECTED_NOT_CUSTOM__", script);
        Assert.Contains("systemctl stop 'my-app.service'", script);
        Assert.Contains("systemctl disable 'my-app.service'", script);
        Assert.Contains("rm -f \"$TARGET\"", script);
        Assert.Contains("rm -rf \"$DROPIN_DIR\"", script);
        Assert.Contains("systemctl daemon-reload", script);
        Assert.Contains("systemctl reset-failed 'my-app.service'", script);
        Assert.Contains("__DELETE_OK__", script);
    }

    [Fact]
    public async Task UnbindProjectsAsync_Clears_Matching_Host_Projects_Only()
    {
        var tempDir = Directory.CreateTempSubdirectory("deployops_unbind_test_");
        var dbPath = Path.Combine(tempDir.FullName, "test.db");

        try
        {
            var options = new DbContextOptionsBuilder<DeployOpsDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var db = new DeployOpsDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var host1 = new HostEntity { Name = "H1", Address = "127.0.0.1", Port = 22, Username = "root", AuthType = "Password" };
            var host2 = new HostEntity { Name = "H2", Address = "127.0.0.2", Port = 22, Username = "root", AuthType = "Password" };
            db.Hosts.AddRange(host1, host2);
            await db.SaveChangesAsync();

            var p1 = new ProjectEntity
            {
                HostId = host1.Id,
                Name = "Proj-Exact",
                LocalPublishDir = "C:\\app1",
                RemoteWorkDir = "/var/www/app1",
                BoundServiceUnit = "my-app.service"
            };
            var p2 = new ProjectEntity
            {
                HostId = host1.Id,
                Name = "Proj-NoSuffix-Case",
                LocalPublishDir = "C:\\app2",
                RemoteWorkDir = "/var/www/app2",
                BoundServiceUnit = "MY-APP"
            };
            var p3 = new ProjectEntity
            {
                HostId = host1.Id,
                Name = "Proj-OtherUnit",
                LocalPublishDir = "C:\\app3",
                RemoteWorkDir = "/var/www/app3",
                BoundServiceUnit = "other.service"
            };
            var p4 = new ProjectEntity
            {
                HostId = host2.Id,
                Name = "Proj-OtherHost",
                LocalPublishDir = "C:\\app4",
                RemoteWorkDir = "/var/www/app4",
                BoundServiceUnit = "my-app.service"
            };
            db.Projects.AddRange(p1, p2, p3, p4);
            await db.SaveChangesAsync();

            var unbound = await SystemdServiceManager.UnbindProjectsAsync(db, host1.Id, "my-app.service", CancellationToken.None);

            Assert.Equal(2, unbound.Count);
            Assert.Contains("Proj-Exact", unbound);
            Assert.Contains("Proj-NoSuffix-Case", unbound);

            Assert.Null((await db.Projects.AsNoTracking().FirstAsync(p => p.Id == p1.Id)).BoundServiceUnit);
            Assert.Null((await db.Projects.AsNoTracking().FirstAsync(p => p.Id == p2.Id)).BoundServiceUnit);
            Assert.Equal("other.service", (await db.Projects.AsNoTracking().FirstAsync(p => p.Id == p3.Id)).BoundServiceUnit);
            Assert.Equal("my-app.service", (await db.Projects.AsNoTracking().FirstAsync(p => p.Id == p4.Id)).BoundServiceUnit);

            await db.Database.CloseConnectionAsync();
        }
        finally
        {
            try { tempDir.Delete(true); } catch { /* ignore */ }
        }
    }
}
