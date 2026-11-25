using System.Text;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Certbot;

namespace DeployOps.Tests;

public sealed class CertbotTests
{
    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("  API.My-App.Example.CO.UK  ", "api.my-app.example.co.uk")]
    [InlineData("xn--fsq.xn--0zwm56d", "xn--fsq.xn--0zwm56d")]
    public void ValidateDomainName_Normalizes_Valid_Domains(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateDomainName(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("-bad.example.com")]
    [InlineData("bad-.example.com")]
    [InlineData("*.example.com")]
    [InlineData("bad domain.com")]
    [InlineData("example.com;rm -rf /")]
    [InlineData("example..com")]
    [InlineData("127.0.0.1")]
    public void ValidateDomainName_Rejects_Invalid_Or_Unsafe_Inputs(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateDomainName(input));
    }

    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("api-prod_01", "api-prod_01")]
    public void ValidateCertName_Accepts_Safe_Names(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateCertName(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../evil")]
    [InlineData("foo/bar")]
    [InlineData("foo bar")]
    [InlineData("a;b")]
    public void ValidateCertName_Rejects_Unsafe_Names(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateCertName(input));
    }

    [Theory]
    [InlineData("ops@example.com", "ops@example.com")]
    [InlineData("user+cert@sub.example.org", "user+cert@sub.example.org")]
    public void ValidateEmail_Accepts_Valid_Addresses(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateEmail(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("user@localhost")]
    [InlineData("user name@example.com")]
    public void ValidateEmail_Rejects_Invalid_Addresses(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateEmail(input));
    }

    [Fact]
    public void ParseCertificatesOutput_Parses_Multiple_Certificates_And_Validity()
    {
        const string sample = """
            Saving debug log to /var/log/letsencrypt/letsencrypt.log

            - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - -
            Found the following certs:
              Certificate Name: example.com
                Serial Number: 3a4b5c6d7e8f9a0b1c2d3e4f
                Key Type: ECDSA
                Domains: example.com www.example.com api.example.com
                Expiry Date: 2027-02-19 04:12:33+00:00 (VALID: 89 days)
                Certificate Path: /etc/letsencrypt/live/example.com/fullchain.pem
                Private Key Path: /etc/letsencrypt/live/example.com/privkey.pem
              Certificate Name: old.example.org
                Serial Number: abc123
                Key Type: RSA
                Domains: old.example.org
                Expiry Date: 2024-01-01 00:00:00+00:00 (INVALID: EXPIRED)
                Certificate Path: /etc/letsencrypt/live/old.example.org/fullchain.pem
                Private Key Path: /etc/letsencrypt/live/old.example.org/privkey.pem
            - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - -
            """;

        var certs = CertbotServiceManager.ParseCertificatesOutput(sample);
        Assert.Equal(2, certs.Count);

        Assert.Equal("example.com", certs[0].CertName);
        Assert.Equal("ECDSA", certs[0].KeyType);
        Assert.Equal(["example.com", "www.example.com", "api.example.com"], certs[0].Domains);
        Assert.Equal(89, certs[0].DaysRemaining);
        Assert.True(certs[0].IsValid);
        Assert.Equal("/etc/letsencrypt/live/example.com/fullchain.pem", certs[0].CertificatePath);
        Assert.Equal("/etc/letsencrypt/live/example.com/privkey.pem", certs[0].PrivateKeyPath);

        Assert.Equal("old.example.org", certs[1].CertName);
        Assert.Equal("RSA", certs[1].KeyType);
        Assert.Single(certs[1].Domains, "old.example.org");
        Assert.False(certs[1].IsValid);
        Assert.True(certs[1].DaysRemaining < 0);
    }

    [Fact]
    public void ParseCertificatesOutput_Supports_Modern_Identifiers_Field()
    {
        const string sample = """
            Found the following certs:
              Certificate Name: modern.example.com
                Serial Number: 4a1f9988
                Key Type: ECDSA
                Identifiers: modern.example.com www.modern.example.com
                Expiry Date: 2027-03-01 00:00:00+00:00 (VALID: 89 days)
                Certificate Path: /etc/letsencrypt/live/modern.example.com/fullchain.pem
                Private Key Path: /etc/letsencrypt/live/modern.example.com/privkey.pem
            """;

        var certs = CertbotServiceManager.ParseCertificatesOutput(sample);
        var cert = Assert.Single(certs);
        Assert.Equal("modern.example.com", cert.CertName);
        Assert.Equal(["modern.example.com", "www.modern.example.com"], cert.Domains);
        Assert.True(cert.IsValid);
        Assert.Equal(89, cert.DaysRemaining);
    }

    [Fact]
    public void ParseNginxServerNames_Extracts_Unique_Domains_And_Filters_NonDomains()
    {
        const string nginxDump = """
            server_name _ localhost 127.0.0.1;
            server_name api.example.com www.example.com; # inline comment
            server_name *.wildcard.example.com ~^regex\.example\.com$ app.example.com;
            server_name API.EXAMPLE.COM;
            """;

        var domains = CertbotServiceManager.ParseNginxServerNames(nginxDump);
        Assert.Equal(["api.example.com", "app.example.com", "www.example.com"], domains);
    }

    [Fact]
    public void ParseOverviewOutput_Handles_Installed_And_Uninstalled_States()
    {
        const string notInstalled = """
            __CERTBOT_BIN__=
            __NGINX_BIN__=
            __TIMER_ACTIVE__=
            __TIMER_ENABLED__=
            __TIMER_NEXT__=
            __CRON_EXISTS__=0
            __CERTS_START__
            __CERTS_END__
            __NGINX_START__
            __NGINX_END__
            """;

        var emptyOverview = CertbotServiceManager.ParseOverviewOutput(notInstalled, "ops@example.com");
        Assert.False(emptyOverview.Installed);
        Assert.False(emptyOverview.NginxInstalled);
        Assert.Null(emptyOverview.AutoRenewTimerState);
        Assert.Equal("ops@example.com", emptyOverview.DefaultEmail);
        Assert.Empty(emptyOverview.Certificates);

        const string installed = """
            __CERTBOT_BIN__=/usr/bin/certbot
            __CERTBOT_VER__=certbot 2.9.0
            __NGINX_BIN__=/usr/sbin/nginx
            __TIMER_ACTIVE__=active
            __TIMER_ENABLED__=enabled
            __TIMER_NEXT__=Sat 2026-11-21 18:45:00 UTC
            __CRON_EXISTS__=1
            __CERTS_START__
            No certificates found.
            __CERTS_END__
            __NGINX_START__
            server_name demo.example.com;
            __NGINX_END__
            """;

        var readyOverview = CertbotServiceManager.ParseOverviewOutput(installed, null);
        Assert.True(readyOverview.Installed);
        Assert.Equal("certbot 2.9.0", readyOverview.Version);
        Assert.True(readyOverview.NginxInstalled);
        Assert.Equal("active", readyOverview.AutoRenewTimerState);
        Assert.Equal("Sat 2026-11-21 18:45:00 UTC", readyOverview.AutoRenewNextTrigger);
        Assert.Single(readyOverview.NginxServerNames, "demo.example.com");
        Assert.Empty(readyOverview.Certificates);
        Assert.Null(readyOverview.RawDiagnostic);
    }

    [Fact]
    public void BuildCommands_Construct_Safe_Posix_Commands()
    {
        var nginxCmd = CertbotServiceManager.BuildIssueCommand(
            "nginx",
            ["example.com", "api.example.com"],
            "example.com",
            "ops@example.com",
            null,
            staging: true,
            expandExisting: true,
            forceRenewal: false);

        Assert.Equal(
            "certbot --nginx --non-interactive --agree-tos --email 'ops@example.com' --cert-name 'example.com' --expand --staging -d 'example.com' -d 'api.example.com'",
            nginxCmd);

        var webrootCmd = CertbotServiceManager.BuildIssueCommand(
            "webroot",
            ["site.example.com"],
            null,
            null,
            "/var/www/html",
            staging: false,
            expandExisting: false,
            forceRenewal: true);

        Assert.Equal(
            "certbot certonly --webroot -w '/var/www/html' --non-interactive --agree-tos --register-unsafely-without-email --force-renewal -d 'site.example.com'",
            webrootCmd);

        Assert.Equal(
            "certbot delete --non-interactive --cert-name 'example.com'",
            CertbotServiceManager.BuildDeleteCommand("example.com", revokeBeforeDelete: false));

        Assert.Equal(
            "certbot revoke --non-interactive --cert-name 'example.com' --delete-after-revoke",
            CertbotServiceManager.BuildDeleteCommand("example.com", revokeBeforeDelete: true));

        Assert.Equal(
            "certbot renew --non-interactive --cert-name 'example.com' --dry-run",
            CertbotServiceManager.BuildRenewCommand(dryRun: true, "example.com"));
    }

    [Theory]
    [InlineData("*-*-* 00,12:00:00", "*-*-* 00,12:00:00")]
    [InlineData("  Mon,Thu *-*-* 03:30:00  ", "Mon,Thu *-*-* 03:30:00")]
    [InlineData("daily", "daily")]
    public void ValidateSystemdCalendar_Accepts_Valid_Expressions(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateSystemdCalendar(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("*-*-* 00:00:00; rm -rf /")]
    [InlineData("daily\nExecStart=/bin/sh")]
    [InlineData("*-*-* $(whoami)")]
    [InlineData("daily 'quoted'")]
    public void ValidateSystemdCalendar_Rejects_Unsafe_Expressions(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateSystemdCalendar(input));
    }

    [Fact]
    public void ValidateSingleLineHookCommand_Validates_And_Rejects_Multiline()
    {
        Assert.Equal("systemctl reload nginx", PosixShellEscaper.ValidateSingleLineHookCommand("  systemctl reload nginx  "));
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateSingleLineHookCommand(""));
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateSingleLineHookCommand("systemctl reload nginx\nrm -rf /"));
    }

    [Fact]
    public void ParseOverviewOutput_Parses_Extended_Timer_Apt_Snap_And_DeployHook()
    {
        const string probeOutput = """
            __CERTBOT_BIN__=/snap/bin/certbot
            __CERTBOT_VER__=certbot 2.11.0
            __NGINX_BIN__=/usr/sbin/nginx
            __HAS_APT__=1
            __HAS_SNAP__=1
            __SYSTEMD_RUNNING__=1
            __TIMER_UNIT__=snap.certbot.renew.timer
            __TIMER_ACTIVE__=active
            __TIMER_ENABLED__=enabled
            __TIMER_NEXT__=Sun 2026-11-22 04:10:00 UTC
            __TIMER_CALENDAR__={ OnCalendar=*-*-* 00:00:00 ; next_elapse=... } { OnCalendar=*-*-* 12:00:00 ; next_elapse=... }
            __TIMER_DELAY__=1h 30min
            __CRON_EXISTS__=0
            __DEPLOY_HOOK__=systemctl reload nginx
            __CERTS_START__
            No certificates found.
            __CERTS_END__
            __NGINX_START__
            __NGINX_END__
            """;

        var overview = CertbotServiceManager.ParseOverviewOutput(probeOutput, null);
        Assert.True(overview.Installed);
        Assert.True(overview.HasApt);
        Assert.True(overview.HasSnap);
        Assert.Equal("active", overview.AutoRenewTimerState);
        Assert.Equal("snap.certbot.renew.timer", overview.AutoRenewUnitName);
        Assert.Equal("*-*-* 00:00:00, *-*-* 12:00:00", overview.AutoRenewSchedule);
        Assert.Equal(90, overview.AutoRenewDelayMinutes);
        Assert.Equal("systemctl reload nginx", overview.AutoRenewDeployHook);
    }

    [Fact]
    public void BuildInstallScript_Generates_Apt_And_Snap_Scripts()
    {
        var (aptSummary, aptScript) = CertbotServiceManager.BuildInstallScript("apt", includeNginxPlugin: true, enableAutoRenew: true);
        Assert.Contains("python3-certbot-nginx", aptSummary);
        Assert.Contains("apt-get install -y certbot python3-certbot-nginx", aptScript);
        Assert.Contains("systemctl enable --now certbot.timer", aptScript);
        Assert.DoesNotContain("\r", aptScript);

        var (aptNoPluginSummary, aptNoPluginScript) = CertbotServiceManager.BuildInstallScript("apt", includeNginxPlugin: false, enableAutoRenew: false);
        Assert.DoesNotContain("python3-certbot-nginx", aptNoPluginSummary);
        Assert.DoesNotContain("systemctl enable --now", aptNoPluginScript);

        var (snapSummary, snapScript) = CertbotServiceManager.BuildInstallScript("snap", includeNginxPlugin: true, enableAutoRenew: true);
        Assert.Contains("snap install --classic certbot", snapSummary);
        Assert.Contains("ln -sf /snap/bin/certbot /usr/bin/certbot", snapScript);
        Assert.Contains("systemctl enable --now snap.certbot.renew.timer", snapScript);
    }

    [Fact]
    public void BuildConfigureAutoRenewScript_Handles_Enable_Disable_Override_Hook_And_DryRun()
    {
        var (disableSummary, disableScript) = CertbotServiceManager.BuildConfigureAutoRenewScript(
            enabled: false,
            onCalendar: null,
            delayMinutes: 60,
            deployHookCommand: null,
            runDryRunAfterSave: false);

        Assert.Contains("systemctl disable --now", disableSummary);
        Assert.Contains("snap.certbot.renew.timer certbot.timer deployops-certbot-renew.timer", disableScript);
        Assert.DoesNotContain("\r", disableScript);

        var expectedIni = "[Timer]\nOnCalendar=\nOnCalendar=Mon *-*-* 03:00:00\nRandomizedDelaySec=45m\nPersistent=true\n";
        var expectedIniB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(expectedIni));
        var expectedHook = "#!/bin/sh\n# Managed by DeployOps\nsystemctl reload nginx\n";
        var expectedHookB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(expectedHook));

        var (enableSummary, enableScript) = CertbotServiceManager.BuildConfigureAutoRenewScript(
            enabled: true,
            onCalendar: "Mon *-*-* 03:00:00",
            delayMinutes: 45,
            deployHookCommand: "systemctl reload nginx",
            runDryRunAfterSave: true);

        Assert.Contains("OnCalendar=Mon *-*-* 03:00:00", enableSummary);
        Assert.Contains("RandomizedDelaySec=45m", enableSummary);
        Assert.Contains("Hook=systemctl reload nginx", enableSummary);
        Assert.Contains("--dry-run", enableSummary);
        Assert.Contains(expectedIniB64, enableScript);
        Assert.Contains(expectedHookB64, enableScript);
        Assert.Contains("deployops-certbot-renew.timer", enableScript);
        Assert.Contains("certbot renew --non-interactive --dry-run", enableScript);

        var (_, removeHookScript) = CertbotServiceManager.BuildConfigureAutoRenewScript(
            enabled: true,
            onCalendar: "*-*-* 00,12:00:00",
            delayMinutes: 60,
            deployHookCommand: null,
            runDryRunAfterSave: false);
        Assert.Contains("rm -f /etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh", removeHookScript);
        Assert.DoesNotContain("--dry-run", removeHookScript);
    }

    [Fact]
    public void BuildIssueCommand_Supports_NginxCertonly_And_Rejects_Invalid_Mode()
    {
        var cmd = CertbotServiceManager.BuildIssueCommand(
            "nginx-certonly",
            ["wxujs.top", "embeddedlab.wxujs.top"],
            "wxujs.top",
            "ops@wxujs.top",
            null,
            staging: false,
            expandExisting: true,
            forceRenewal: false);

        Assert.Equal(
            "certbot certonly --nginx --non-interactive --agree-tos --email 'ops@wxujs.top' --cert-name 'wxujs.top' --expand -d 'wxujs.top' -d 'embeddedlab.wxujs.top'",
            cmd);

        Assert.Throws<DeployOpsException>(() => CertbotServiceManager.NormalizeMode("apache"));
    }

    [Fact]
    public void BuildInstallCertificateCommand_Constructs_Safe_Command_And_Validates_Installer()
    {
        var cmd = CertbotServiceManager.BuildInstallCertificateCommand("wxujs.top", "nginx");
        Assert.Equal("certbot install --non-interactive --installer nginx --cert-name 'wxujs.top'", cmd);

        Assert.Throws<DeployOpsException>(() => CertbotServiceManager.NormalizeInstaller("apache"));
    }

    [Fact]
    public void AnalyzeIssueOrInstallOutput_Detects_Partial_Success_And_Normal_Failures()
    {
        const string partialOutput = """
            Renewing an existing certificate for wxujs.top and 10 more

            Successfully received certificate.
            Certificate is saved at: /etc/letsencrypt/live/wxujs.top/fullchain.pem
            Key is saved at:         /etc/letsencrypt/live/wxujs.top/privkey.pem
            This certificate expires on 2027-02-23.

            Deploying certificate
            Successfully deployed certificate for wxujs.top to /etc/nginx/conf.d/wxujs.conf
            Could not install certificate
            NEXT STEPS:
            - The certificate was saved, but could not be installed (installer: nginx). After fixing the error shown below, try installing it again by running:
              certbot install --cert-name wxujs.top

            Could not automatically find a matching server block for embeddedlab.wxujs.top. Set the `server_name` directive to use the Nginx installer.
            """;

        var partial = CertbotServiceManager.AnalyzeIssueOrInstallOutput(partialOutput, "fallback.top");
        Assert.True(partial.CertificateSaved);
        Assert.Equal("wxujs.top", partial.SuggestedInstallCertName);
        Assert.NotNull(partial.Hint);
        Assert.Contains("embeddedlab.wxujs.top", partial.Hint);
        Assert.DoesNotContain("embeddedlab.wxujs.top.", partial.Hint);
        Assert.Contains("请勿重复签发", partial.Hint);

        const string challengeFailure = """
            Certbot failed to authenticate some domains (authenticator: nginx).
            Domain: bad.wxujs.top
            Type: unauthorized
            """;
        var normalFail = CertbotServiceManager.AnalyzeIssueOrInstallOutput(challengeFailure, "bad.wxujs.top");
        Assert.False(normalFail.CertificateSaved);
        Assert.Null(normalFail.SuggestedInstallCertName);
        Assert.Null(normalFail.Hint);

        const string installOnlyMissing = """
            Could not automatically find a matching server block for embeddedlab.wxujs.top. Set the `server_name` directive to use the Nginx installer.
            """;
        var installFail = CertbotServiceManager.AnalyzeIssueOrInstallOutput(installOnlyMissing, "wxujs.top", isInstallOnly: true);
        Assert.False(installFail.CertificateSaved);
        Assert.Equal("wxujs.top", installFail.SuggestedInstallCertName);
        Assert.NotNull(installFail.Hint);
        Assert.Contains("embeddedlab.wxujs.top", installFail.Hint);
        Assert.DoesNotContain("embeddedlab.wxujs.top.", installFail.Hint);
    }
}
