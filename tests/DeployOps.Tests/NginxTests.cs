using DeployOps.Server.Security;
using DeployOps.Server.Services.Nginx;

namespace DeployOps.Tests;

public sealed class NginxTests
{
    [Theory]
    [InlineData("nginx.conf", "nginx.conf")]
    [InlineData("sites-available/myapp.conf", "sites-available/myapp.conf")]
    [InlineData("./snippets/proxy-headers.conf", "snippets/proxy-headers.conf")]
    [InlineData(@"conf.d\api_v1.0+prod@host.conf", "conf.d/api_v1.0+prod@host.conf")]
    [InlineData("proxy_params", "proxy_params")]
    public void ValidateNginxRelativePath_Accepts_And_Normalizes_Safe_Paths(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateNginxRelativePath(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/etc/nginx/nginx.conf")]
    [InlineData("../etc/passwd")]
    [InlineData("sites-available/../nginx.conf")]
    [InlineData(".git/config")]
    [InlineData("sites-available/my app.conf")]
    [InlineData("sites-available/app;rm -rf.conf")]
    [InlineData("conf.d/*.conf")]
    [InlineData("sites-available/app\n.conf")]
    [InlineData("sites-available/a..b.conf")]
    public void ValidateNginxRelativePath_Rejects_Unsafe_Paths(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateNginxRelativePath(input));
    }

    [Fact]
    public void ValidateNginxRelativePath_Rejects_Too_Long_Path()
    {
        var tooLong = "conf.d/" + new string('a', 240) + ".conf";
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateNginxRelativePath(tooLong));
    }

    [Theory]
    [InlineData("error.log", "error.log")]
    [InlineData("  access.log  ", "access.log")]
    [InlineData("site-api_error.log.1", "site-api_error.log.1")]
    public void ValidateNginxLogFileName_Accepts_Valid_Names(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateNginxLogFileName(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("sub/error.log")]
    [InlineData("../auth.log")]
    [InlineData("error log")]
    [InlineData("error.log;id")]
    public void ValidateNginxLogFileName_Rejects_Unsafe_Names(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateNginxLogFileName(input));
    }

    [Theory]
    [InlineData("20261121-161500-123", "20261121-161500-123")]
    [InlineData("  20261121-000000-000  ", "20261121-000000-000")]
    public void ValidateNginxBackupId_Accepts_Valid_Ids(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateNginxBackupId(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("20261121-161500")]
    [InlineData("../20261121-161500-123")]
    [InlineData("20261121-161500-123;rm")]
    [InlineData("abc")]
    public void ValidateNginxBackupId_Rejects_Invalid_Ids(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateNginxBackupId(input));
    }

    [Theory]
    [InlineData("nginx.conf", "main", true)]
    [InlineData("sites-available/app.conf", "site", false)]
    [InlineData("conf.d/default.conf", "site", false)]
    [InlineData("sites-enabled/app.conf", "site", false)]
    [InlineData("snippets/proxy.conf", "snippet", false)]
    [InlineData("proxy_params", "params", true)]
    [InlineData("fastcgi_params", "params", true)]
    [InlineData("fastcgi.conf", "params", true)]
    [InlineData("uwsgi_params", "params", true)]
    [InlineData("scgi_params", "params", true)]
    [InlineData("mime.types", "params", true)]
    [InlineData("custom_params", "params", false)]
    [InlineData("ssl/options.conf", "other", false)]
    public void ClassifyRelativePath_And_IsProtectedFile_Work_As_Expected(
        string relPath,
        string expectedCategory,
        bool expectedProtected)
    {
        Assert.Equal(expectedCategory, NginxServiceManager.ClassifyRelativePath(relPath));
        Assert.Equal(expectedProtected, NginxServiceManager.IsProtectedFile(relPath));
    }

    [Fact]
    public void ParseNginxErrorLine_Matches_Target_And_Symlink_Alias_Only()
    {
        const string errSameFile = "nginx: [emerg] unknown directive \"bad_dir\" in /etc/nginx/sites-available/api.conf:27\nnginx: configuration file /etc/nginx/nginx.conf test failed";
        Assert.Equal(27, NginxServiceManager.ParseNginxErrorLine(errSameFile, "/etc/nginx/sites-available/api.conf"));

        const string errViaEnabledLink = "nginx: [emerg] unexpected \";\" in /etc/nginx/sites-enabled/api.conf:14";
        Assert.Equal(14, NginxServiceManager.ParseNginxErrorLine(errViaEnabledLink, "/etc/nginx/sites-available/api.conf"));

        const string errDifferentFile = "nginx: [emerg] unknown directive \"oops\" in /etc/nginx/snippets/ssl.conf:9";
        Assert.Null(NginxServiceManager.ParseNginxErrorLine(errDifferentFile, "/etc/nginx/sites-available/api.conf"));
    }

    [Theory]
    [InlineData("blank", "# Nginx configuration file")]
    [InlineData("reverse-proxy", "proxy_pass http://127.0.0.1:8080;")]
    [InlineData("aspnet-proxy", "proxy_set_header Upgrade $http_upgrade;")]
    [InlineData("static-spa", "try_files $uri $uri/ /index.html;")]
    [InlineData("https-proxy", "/etc/letsencrypt/live/api.example.com/fullchain.pem;")]
    [InlineData("snippet-proxy-headers", "proxy_http_version 1.1;")]
    [InlineData("snippet-security-headers", "X-Frame-Options")]
    public void RenderTemplate_Generates_Valid_Lf_Config_Without_Cr(string templateKey, string expectedFragment)
    {
        var content = NginxServiceManager.RenderTemplate(templateKey, "api.example.com", 8080, "/var/www/spa");
        Assert.DoesNotContain("\r", content);
        Assert.EndsWith("\n", content);
        Assert.Contains(expectedFragment, content);
    }

    [Fact]
    public void RenderTemplate_Rejects_Unknown_Template()
    {
        Assert.Throws<DeployOpsException>(() => NginxServiceManager.RenderTemplate("does-not-exist"));
    }

    [Fact]
    public void ParseOverviewOutput_Handles_Installed_And_Uninstalled_States()
    {
        const string uninstalled = """
            __NGINX_BIN__=
            __NGINX_VER__=
            __HAS_APT__=1
            __HAS_SYSTEMD__=1
            __ACTIVE_STATE__=unknown
            __SUB_STATE__=unknown
            __UNIT_FILE_STATE__=unknown
            __MAIN_PID__=0
            __WORKER_COUNT__=0
            __TEST_EXIT__=-1
            __TEST_START__
            __TEST_END__
            __LOGS_START__
            __LOGS_END__
            __FILES_JSON__=[]
            """;

        var empty = NginxServiceManager.ParseOverviewOutput(uninstalled);
        Assert.False(empty.Installed);
        Assert.Null(empty.Version);
        Assert.True(empty.HasApt);
        Assert.Null(empty.ConfigValid);
        Assert.Empty(empty.Files);
        Assert.Empty(empty.LogFiles);

        const string installed = """
            __NGINX_BIN__=/usr/sbin/nginx
            __NGINX_VER__=nginx version: nginx/1.24.0 (Ubuntu)
            __HAS_APT__=1
            __HAS_SYSTEMD__=1
            __ACTIVE_STATE__=active
            __SUB_STATE__=running
            __UNIT_FILE_STATE__=enabled
            __MAIN_PID__=1024
            __WORKER_COUNT__=4
            __TEST_EXIT__=0
            __TEST_START__
            nginx: the configuration file /etc/nginx/nginx.conf syntax is ok
            nginx: configuration file /etc/nginx/nginx.conf test is successful
            __TEST_END__
            __LOGS_START__
            access.log
            error.log
            __LOGS_END__
            __FILES_JSON__=[{"rel":"nginx.conf","name":"nginx.conf","dir":"","is_symlink":false,"symlink_target":null,"is_site_avail":false,"is_site_enabled":null,"size":1440,"mtime":1760000000,"server_names":[]},{"rel":"sites-available/api.conf","name":"api.conf","dir":"sites-available","is_symlink":false,"symlink_target":null,"is_site_avail":true,"is_site_enabled":true,"size":512,"mtime":1760000001,"server_names":["api.example.com"]},{"rel":"sites-enabled/api.conf","name":"api.conf","dir":"sites-enabled","is_symlink":true,"symlink_target":"/etc/nginx/sites-available/api.conf","is_site_avail":false,"is_site_enabled":null,"size":512,"mtime":1760000001,"server_names":[]},{"rel":"snippets/ssl.conf","name":"ssl.conf","dir":"snippets","is_symlink":false,"symlink_target":null,"is_site_avail":false,"is_site_enabled":null,"size":256,"mtime":1760000002,"server_names":[]},{"rel":"proxy_params","name":"proxy_params","dir":"","is_symlink":false,"symlink_target":null,"is_site_avail":false,"is_site_enabled":null,"size":128,"mtime":1760000003,"server_names":[]}]
            """;

        var overview = NginxServiceManager.ParseOverviewOutput(installed);
        Assert.True(overview.Installed);
        Assert.Equal("nginx version: nginx/1.24.0 (Ubuntu)", overview.Version);
        Assert.Equal("/usr/sbin/nginx", overview.BinaryPath);
        Assert.Equal("active", overview.ActiveState);
        Assert.Equal(1024, overview.MainPid);
        Assert.Equal(4, overview.WorkerCount);
        Assert.True(overview.ConfigValid);
        Assert.Contains("syntax is ok", overview.ConfigTestOutput);
        Assert.Equal(["access.log", "error.log"], overview.LogFiles);
        Assert.Equal(5, overview.Files.Count);

        var mainFile = overview.Files.Single(f => f.RelativePath == "nginx.conf");
        Assert.Equal("main", mainFile.Category);
        Assert.True(mainFile.IsProtected);

        var siteFile = overview.Files.Single(f => f.RelativePath == "sites-available/api.conf");
        Assert.Equal("site", siteFile.Category);
        Assert.True(siteFile.IsSiteAvailable);
        Assert.True(siteFile.IsSiteEnabled);
        Assert.Equal(["api.example.com"], siteFile.ServerNames);

        var snippetFile = overview.Files.Single(f => f.RelativePath == "snippets/ssl.conf");
        Assert.Equal("snippet", snippetFile.Category);
        Assert.False(snippetFile.IsProtected);

        var paramsFile = overview.Files.Single(f => f.RelativePath == "proxy_params");
        Assert.Equal("params", paramsFile.Category);
        Assert.True(paramsFile.IsProtected);
    }

    [Fact]
    public void Generated_Scripts_Use_Lf_Only_And_Do_Not_End_With_Bare_Heredoc_Terminator()
    {
        var probe = NginxServiceManager.GetProbeScript();
        Assert.DoesNotContain("\r", probe);
        var lastLine = probe.TrimEnd('\n').Split('\n')[^1].Trim();
        Assert.NotEqual("PYEOF", lastLine);
        Assert.NotEqual("EOF", lastLine);

        var validate = NginxServiceManager.BuildValidateBlock(true, "  cp -p \"$TMP_ORIG\" \"$TARGET\"");
        Assert.DoesNotContain("\r", validate);
        Assert.Contains("__ROLLED_BACK__=1", validate);

        var reload = NginxServiceManager.BuildReloadBlock(true);
        Assert.DoesNotContain("\r", reload);
        Assert.Contains("systemctl reload nginx </dev/null", reload);
    }
}
