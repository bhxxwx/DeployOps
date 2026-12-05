using System.Net;
using System.Net.Http.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeployOps.Tests;

public sealed class ApiIntegrationTests : IDisposable
{
    private readonly DirectoryInfo _tempDir;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public ApiIntegrationTests()
    {
        _tempDir = Directory.CreateTempSubdirectory("deployops_api_test_");
        var dbPath = Path.Combine(_tempDir.FullName, "test.db");
        var keyDir = Path.Combine(_tempDir.FullName, "keys");

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["DeployOps:DatabasePath"] = dbPath,
                        ["DeployOps:DataProtectionKeyPath"] = keyDir
                    });
                });
            });

        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task Host_And_Project_Crud_Encrypts_Secrets_And_Never_Leaks_Them()
    {
        // 1. Default exclude presets
        var defaults = await _client.GetFromJsonAsync<List<ExcludeRuleDto>>("/api/projects/default-excludes");
        Assert.NotNull(defaults);
        Assert.Contains(defaults, r => r.Pattern == "*.db" && r.Enabled);
        Assert.Contains(defaults, r => r.Pattern == "appsettings.Production.json" && r.Enabled);

        // 2. Create Host with password + sudo password
        var hostReq = new SaveHostRequest(
            "Test Ubuntu",
            "127.0.0.1",
            2222,
            "deploy",
            "Password",
            "SuperSecretSshPassword!",
            false,
            null,
            false,
            null,
            null,
            false,
            true,
            "SuperSecretSudoPassword!",
            false);

        var createHostRes = await _client.PostAsJsonAsync("/api/hosts", hostReq);
        Assert.Equal(HttpStatusCode.Created, createHostRes.StatusCode);

        var rawBody = await createHostRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SuperSecretSshPassword!", rawBody);
        Assert.DoesNotContain("SuperSecretSudoPassword!", rawBody);

        var host = await createHostRes.Content.ReadFromJsonAsync<HostDto>();
        Assert.NotNull(host);
        Assert.True(host.HasPassword);
        Assert.True(host.HasSudoPassword);

        // Verify stored encrypted in SQLite
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DeployOpsDbContext>();
            var entity = await db.Hosts.AsNoTracking().FirstAsync(h => h.Id == host.Id);
            Assert.NotNull(entity.EncryptedPassword);
            Assert.NotEqual("SuperSecretSshPassword!", entity.EncryptedPassword);
            Assert.NotNull(entity.EncryptedSudoPassword);
            Assert.NotEqual("SuperSecretSudoPassword!", entity.EncryptedSudoPassword);
        }

        // 3. Create Project bound to Host
        var localDir = Directory.CreateDirectory(Path.Combine(_tempDir.FullName, "publish")).FullName;
        var projReq = new SaveProjectRequest(
            host.Id,
            "Billing Api",
            localDir,
            "/var/www/billing",
            "billing-api",
            defaults,
            false,
            true,
            null,
            false,
            null,
            null,
            null,
            null,
            null,
            "http://127.0.0.1:5000/health",
            30);

        var createProjRes = await _client.PostAsJsonAsync("/api/projects", projReq);
        Assert.Equal(HttpStatusCode.Created, createProjRes.StatusCode);
        var project = await createProjRes.Content.ReadFromJsonAsync<ProjectDto>();
        Assert.NotNull(project);
        Assert.Equal("billing-api.service", project.BoundServiceUnit);
        Assert.False(project.CleanPublishDirBeforeBuild);

        var disabledBuild = await _client.PostAsJsonAsync($"/api/projects/{project.Id}/deploy", new StartDeployRequest(RunLocalBuild: true));
        Assert.Equal(HttpStatusCode.Conflict, disabledBuild.StatusCode);
        Assert.Contains("LOCAL_BUILD_DISABLED", await disabledBuild.Content.ReadAsStringAsync());
        Assert.Empty(await _client.GetFromJsonAsync<List<DeploymentRunSummaryDto>>($"/api/projects/{project.Id}/deployments") ?? []);

        // Creating another project on the same host bound to the same service must conflict (409)
        var dupProjReq = projReq with { Name = "Duplicate Binding", BoundServiceUnit = "BILLING-API" };
        var dupProjRes = await _client.PostAsJsonAsync("/api/projects", dupProjReq);
        Assert.Equal(HttpStatusCode.Conflict, dupProjRes.StatusCode);
        var dupBody = await dupProjRes.Content.ReadAsStringAsync();
        Assert.Contains("SERVICE_ALREADY_BOUND", dupBody);

        // Updating the same project keeping its own BoundServiceUnit must succeed
        var updateSelfRes = await _client.PutAsJsonAsync($"/api/projects/{project.Id}", projReq with
        {
            Name = "Billing Api Updated", BuildEnabled = true, BuildWorkingDir = _tempDir.FullName,
            CleanPublishDirBeforeBuild = true, BuildCommand = "dotnet publish -o ./publish"
        });
        Assert.Equal(HttpStatusCode.OK, updateSelfRes.StatusCode);
        var savedProject = await _client.GetFromJsonAsync<ProjectDto>($"/api/projects/{project.Id}");
        Assert.True(savedProject!.CleanPublishDirBeforeBuild);

        // Deleting systemd service on existing host without matching confirmUnitName must fail (400)
        var missingConfirmDel = await _client.DeleteAsync($"/api/hosts/{host.Id}/services/my-custom.service");
        Assert.Equal(HttpStatusCode.BadRequest, missingConfirmDel.StatusCode);
        Assert.Contains("CONFIRMATION_REQUIRED", await missingConfirmDel.Content.ReadAsStringAsync());

        var wrongConfirmDel = await _client.DeleteAsync($"/api/hosts/{host.Id}/services/my-custom.service?confirmUnitName=other.service");
        Assert.Equal(HttpStatusCode.BadRequest, wrongConfirmDel.StatusCode);
        Assert.Contains("CONFIRMATION_REQUIRED", await wrongConfirmDel.Content.ReadAsStringAsync());

        // Certbot endpoints validation checks
        var certDeleteMissingConfirm = await _client.DeleteAsync($"/api/hosts/{host.Id}/certbot/certificates/example.com");
        Assert.Equal(HttpStatusCode.BadRequest, certDeleteMissingConfirm.StatusCode);
        Assert.Contains("CONFIRMATION_REQUIRED", await certDeleteMissingConfirm.Content.ReadAsStringAsync());

        var certInvalidDomain = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/certificates",
            new IssueCertbotCertificateRequest(["invalid domain"], "nginx"));
        Assert.Equal(HttpStatusCode.BadRequest, certInvalidDomain.StatusCode);
        Assert.Contains("INVALID_DOMAIN", await certInvalidDomain.Content.ReadAsStringAsync());

        var certInvalidMode = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/certificates",
            new IssueCertbotCertificateRequest(["example.com"], "apache"));
        Assert.Equal(HttpStatusCode.BadRequest, certInvalidMode.StatusCode);
        Assert.Contains("INVALID_CERTBOT_MODE", await certInvalidMode.Content.ReadAsStringAsync());

        var certInstallInvalidName = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/certificates/bad%20name/install",
            new InstallCertbotCertificateRequest("nginx"));
        Assert.Equal(HttpStatusCode.BadRequest, certInstallInvalidName.StatusCode);
        Assert.Contains("INVALID_CERT_NAME", await certInstallInvalidName.Content.ReadAsStringAsync());

        var certInstallInvalidInstaller = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/certificates/example.com/install",
            new InstallCertbotCertificateRequest("apache"));
        Assert.Equal(HttpStatusCode.BadRequest, certInstallInvalidInstaller.StatusCode);
        Assert.Contains("INVALID_CERTBOT_INSTALLER", await certInstallInvalidInstaller.Content.ReadAsStringAsync());

        var certInvalidInstall = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/install",
            new InstallCertbotRequest("brew"));
        Assert.Equal(HttpStatusCode.BadRequest, certInvalidInstall.StatusCode);
        Assert.Contains("INVALID_INSTALL_METHOD", await certInvalidInstall.Content.ReadAsStringAsync());

        var certInvalidCalendar = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/auto-renew",
            new ConfigureCertbotAutoRenewRequest(true, "custom", "daily; rm -rf /"));
        Assert.Equal(HttpStatusCode.BadRequest, certInvalidCalendar.StatusCode);
        Assert.Contains("INVALID_CALENDAR", await certInvalidCalendar.Content.ReadAsStringAsync());

        var certInvalidHook = await _client.PostAsJsonAsync(
            $"/api/hosts/{host.Id}/certbot/auto-renew",
            new ConfigureCertbotAutoRenewRequest(true, "twice-daily", null, 60, "echo ok\nrm -rf /"));
        Assert.Equal(HttpStatusCode.BadRequest, certInvalidHook.StatusCode);
        Assert.Contains("INVALID_HOOK_COMMAND", await certInvalidHook.Content.ReadAsStringAsync());

        // Verify list endpoints (including SQLite DateTimeOffset ordering)
        var hostsList = await _client.GetFromJsonAsync<List<HostDto>>("/api/hosts");
        Assert.NotNull(hostsList);
        Assert.Single(hostsList);

        var projectsList = await _client.GetFromJsonAsync<List<ProjectDto>>("/api/projects");
        Assert.NotNull(projectsList);
        Assert.Single(projectsList);

        var recentRuns = await _client.GetFromJsonAsync<List<DeploymentRunSummaryDto>>("/api/deployments/recent");
        Assert.NotNull(recentRuns);

        var projRuns = await _client.GetFromJsonAsync<List<DeploymentRunSummaryDto>>($"/api/projects/{project.Id}/deployments");
        Assert.NotNull(projRuns);

        // Deleting host while project exists must conflict (409)
        var delHostConflict = await _client.DeleteAsync($"/api/hosts/{host.Id}");
        Assert.Equal(HttpStatusCode.Conflict, delHostConflict.StatusCode);

        // 4. Validate FS endpoints
        var fsRes = await _client.PostAsJsonAsync("/api/fs/validate", new ValidateLocalPathRequest(localDir));
        fsRes.EnsureSuccessStatusCode();
        var fsDto = await fsRes.Content.ReadFromJsonAsync<ValidateLocalPathResponseDto>();
        Assert.NotNull(fsDto);
        Assert.True(fsDto.Exists && fsDto.IsDirectory);

        // Live metrics & Project files validation checks
        var missingHostMetrics = await _client.GetAsync("/api/hosts/9999/metrics");
        Assert.Equal(HttpStatusCode.NotFound, missingHostMetrics.StatusCode);
        Assert.Contains("HOST_NOT_FOUND", await missingHostMetrics.Content.ReadAsStringAsync());

        var missingProjectFiles = await _client.GetAsync("/api/projects/9999/files");
        Assert.Equal(HttpStatusCode.NotFound, missingProjectFiles.StatusCode);
        Assert.Contains("PROJECT_NOT_FOUND", await missingProjectFiles.Content.ReadAsStringAsync());

        var traversalList = await _client.GetAsync($"/api/projects/{project.Id}/files?path=..%2Fetc");
        Assert.Equal(HttpStatusCode.BadRequest, traversalList.StatusCode);
        Assert.Contains("PATH_TRAVERSAL_BLOCKED", await traversalList.Content.ReadAsStringAsync());

        var invalidEntryName = await _client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/files/entry",
            new CreateProjectFileEntryRequest(null, "a/b", false));
        Assert.Equal(HttpStatusCode.BadRequest, invalidEntryName.StatusCode);
        Assert.Contains("INVALID_FILE_NAME", await invalidEntryName.Content.ReadAsStringAsync());

        var emptyDeletePath = await _client.DeleteAsync($"/api/projects/{project.Id}/files/entry?path=");
        Assert.Equal(HttpStatusCode.BadRequest, emptyDeletePath.StatusCode);
        Assert.Contains("INVALID_PATH", await emptyDeletePath.Content.ReadAsStringAsync());

        // 5. Delete project then host cleanly
        var delProj = await _client.DeleteAsync($"/api/projects/{project.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delProj.StatusCode);
        var delHost = await _client.DeleteAsync($"/api/hosts/{host.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delHost.StatusCode);
    }

    [Fact]
    public async Task Systemd_Template_Parse_And_Render_Endpoints_Work()
    {
        var tplRes = await _client.GetFromJsonAsync<SystemdTemplateEnvelope>("/api/systemd/template/aspnet?unitName=demo-web");
        Assert.NotNull(tplRes);
        Assert.Equal("demo-web.service", tplRes.model.UnitName);
        Assert.Contains("ASPNETCORE_ENVIRONMENT=Production", tplRes.rawContent);

        var parseRes = await _client.PostAsJsonAsync("/api/hosts/1/services/parse", new SystemdVerifyRequest("demo-web", tplRes.rawContent));
        parseRes.EnsureSuccessStatusCode();
        var parsed = await parseRes.Content.ReadFromJsonAsync<SystemdUnitModelDto>();
        Assert.NotNull(parsed);
        Assert.Equal("demo-web.service", parsed.UnitName);

        var customTplRes = await _client.PostAsJsonAsync("/api/systemd/template", new SystemdTemplateRequest(
            UnitName: "fpgalab.service",
            Description: "FPGA Lab",
            WorkingDirectory: "/home/fpga",
            ExecStart: "/home/fpga/run",
            User: "fpga",
            Group: "fpga",
            ExtractedEnvVars: [new EnvVarPairDto("FPGA_MODE", "1")]));
        customTplRes.EnsureSuccessStatusCode();
        var customTpl = await customTplRes.Content.ReadFromJsonAsync<SystemdTemplateEnvelope>();
        Assert.NotNull(customTpl);
        Assert.Contains("Environment=FPGA_MODE=1", customTpl.rawContent);

        var edited = customTpl.rawContent.Replace("KillSignal=SIGTERM", "KillSignal=SIGINT", StringComparison.Ordinal);
        var patchRes = await _client.PostAsJsonAsync("/api/hosts/1/services/patch", new SystemdPatchRequest(
            BaseContent: edited,
            User: "fpga2",
            PreviousUser: "fpga"));
        patchRes.EnsureSuccessStatusCode();
        var patchObj = await patchRes.Content.ReadFromJsonAsync<SystemdPatchEnvelope>();
        Assert.NotNull(patchObj);
        Assert.Contains("KillSignal=SIGINT", patchObj.rawContent);
        Assert.Contains("User=fpga2", patchObj.rawContent);
        Assert.Contains("Group=fpga2", patchObj.rawContent);
        Assert.Contains("# 安全沙箱", patchObj.rawContent);
    }

    [Fact]
    public async Task AspNet_Template_Config_Crud_Preview_And_Unified_Rendering_Work()
    {
        // 1. Default config
        var initial = await _client.GetFromJsonAsync<AspNetTemplateConfigDto>("/api/systemd/template/aspnet/config");
        Assert.NotNull(initial);
        Assert.False(initial.IsCustomized);
        Assert.Null(initial.UpdatedAt);
        Assert.Contains("{{workingDirectory}}", initial.Content);
        Assert.NotEmpty(initial.Placeholders);

        // 2. Validation failures (empty / missing [Service])
        var emptyRes = await _client.PutAsJsonAsync("/api/systemd/template/aspnet/config", new SaveAspNetTemplateRequest("   "));
        Assert.Equal(HttpStatusCode.BadRequest, emptyRes.StatusCode);
        Assert.Contains("INVALID_SYSTEMD_TEMPLATE", await emptyRes.Content.ReadAsStringAsync());

        var noServiceRes = await _client.PutAsJsonAsync("/api/systemd/template/aspnet/config", new SaveAspNetTemplateRequest("[Unit]\nDescription=Only Unit\n"));
        Assert.Equal(HttpStatusCode.BadRequest, noServiceRes.StatusCode);
        Assert.Contains("INVALID_SYSTEMD_TEMPLATE", await noServiceRes.Content.ReadAsStringAsync());

        // 3. Preview draft without saving
        const string draftTemplate =
            "[Unit]\r\nDescription={{description}}\r\n\r\n" +
            "[Service]\r\nType=exec\r\nUser=deploy\r\nWorkingDirectory={{workingDirectory}}\r\n" +
            "ExecStart={{execStart}}\r\nMemoryMax=2G\r\nSyslogIdentifier={{shortName}}\r\n\r\n" +
            "[Install]\r\nWantedBy=multi-user.target\r\n";

        var previewRes = await _client.PostAsJsonAsync(
            "/api/systemd/template/aspnet/preview",
            new PreviewAspNetTemplateRequest(
                TemplateContent: draftTemplate,
                UnitName: "orders.service",
                WorkingDirectory: "/srv/orders",
                User: "ignored-user"));
        previewRes.EnsureSuccessStatusCode();
        var preview = await previewRes.Content.ReadFromJsonAsync<SystemdTemplateEnvelope>();
        Assert.NotNull(preview);
        Assert.DoesNotContain("\r", preview.rawContent);
        Assert.Contains("User=deploy\n", preview.rawContent);
        Assert.Contains("MemoryMax=2G\n", preview.rawContent);
        Assert.Contains("WorkingDirectory=/srv/orders\n", preview.rawContent);

        // 4. Save custom template
        var saveRes = await _client.PutAsJsonAsync("/api/systemd/template/aspnet/config", new SaveAspNetTemplateRequest(draftTemplate));
        saveRes.EnsureSuccessStatusCode();
        var saved = await saveRes.Content.ReadFromJsonAsync<AspNetTemplateConfigDto>();
        Assert.NotNull(saved);
        Assert.True(saved.IsCustomized);
        Assert.NotNull(saved.UpdatedAt);
        Assert.DoesNotContain("\r", saved.Content);

        // 5. Both GET /api/systemd/template/aspnet and POST /api/systemd/template use the saved template
        var getRendered = await _client.GetFromJsonAsync<SystemdTemplateEnvelope>("/api/systemd/template/aspnet?unitName=pay-api&workingDirectory=/srv/pay");
        Assert.NotNull(getRendered);
        Assert.Contains("User=deploy\n", getRendered.rawContent);
        Assert.Contains("MemoryMax=2G\n", getRendered.rawContent);
        Assert.Contains("SyslogIdentifier=pay-api\n", getRendered.rawContent);

        var postRenderedRes = await _client.PostAsJsonAsync("/api/systemd/template", new SystemdTemplateRequest(
            UnitName: "pay-api.service",
            Description: "Pay API",
            WorkingDirectory: "/srv/pay",
            ExecStart: "/usr/bin/dotnet /srv/pay/Pay.dll",
            User: "www-data",
            ExtractedEnvVars: [new EnvVarPairDto("ASPNETCORE_URLS", "http://127.0.0.1:5099")],
            EnvMergeComment: "# 保留原服务环境变量"));
        postRenderedRes.EnsureSuccessStatusCode();
        var postRendered = await postRenderedRes.Content.ReadFromJsonAsync<SystemdTemplateEnvelope>();
        Assert.NotNull(postRendered);
        Assert.Contains("User=deploy\n", postRendered.rawContent);
        Assert.Contains("MemoryMax=2G\n", postRendered.rawContent);
        Assert.Contains("# 保留原服务环境变量\nEnvironment=ASPNETCORE_URLS=http://127.0.0.1:5099\n", postRendered.rawContent);

        // 6. Reset to built-in default
        var resetRes = await _client.DeleteAsync("/api/systemd/template/aspnet/config");
        resetRes.EnsureSuccessStatusCode();
        var reset = await resetRes.Content.ReadFromJsonAsync<AspNetTemplateConfigDto>();
        Assert.NotNull(reset);
        Assert.False(reset.IsCustomized);
        Assert.Null(reset.UpdatedAt);

        var afterReset = await _client.GetFromJsonAsync<SystemdTemplateEnvelope>("/api/systemd/template/aspnet?unitName=pay-api");
        Assert.NotNull(afterReset);
        Assert.Contains("MemoryMax=800M\n", afterReset.rawContent);
    }

    [Fact]
    public async Task Systemd_Delete_Endpoint_Rejects_Protected_Invalid_And_Missing_Host()
    {
        var protectedRes = await _client.DeleteAsync("/api/hosts/1/services/ssh.service");
        Assert.Equal(HttpStatusCode.Forbidden, protectedRes.StatusCode);
        var protectedBody = await protectedRes.Content.ReadAsStringAsync();
        Assert.Contains("PROTECTED_SERVICE_DELETE_FORBIDDEN", protectedBody);

        var prefixProtectedRes = await _client.DeleteAsync("/api/hosts/1/services/systemd-journald.service");
        Assert.Equal(HttpStatusCode.Forbidden, prefixProtectedRes.StatusCode);

        var invalidRes = await _client.DeleteAsync("/api/hosts/1/services/bad%20unit");
        Assert.Equal(HttpStatusCode.BadRequest, invalidRes.StatusCode);
        var invalidBody = await invalidRes.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_UNIT_NAME", invalidBody);

        var missingHostRes = await _client.DeleteAsync("/api/hosts/9999/services/my-custom.service");
        Assert.Equal(HttpStatusCode.NotFound, missingHostRes.StatusCode);
        var missingHostBody = await missingHostRes.Content.ReadAsStringAsync();
        Assert.Contains("HOST_NOT_FOUND", missingHostBody);
    }

    [Fact]
    public void Existing_database_gains_cleanup_option_disabled_and_keeps_existing_projects()
    {
        using var db = new DeployOpsDbContext(new DbContextOptionsBuilder<DeployOpsDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        db.Database.OpenConnection();
        db.Database.ExecuteSqlRaw("CREATE TABLE Projects (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
        db.Database.ExecuteSqlRaw("INSERT INTO Projects VALUES (1, 'legacy')");
        db.EnsureSchema();
        db.EnsureSchema();
        Assert.Equal(0, db.Database.SqlQueryRaw<int>(
            "SELECT CleanPublishDirBeforeBuild AS Value FROM Projects WHERE Name = 'legacy'").Single());
    }

    private sealed record SystemdTemplateEnvelope(SystemdUnitModelDto model, string rawContent);
    private sealed record SystemdPatchEnvelope(string rawContent);

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        try { _tempDir.Delete(true); } catch { /* ignore */ }
    }
}
