using DeployOps.Server.Security;
using Microsoft.AspNetCore.DataProtection;

namespace DeployOps.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void CredentialProtector_RoundTrips_Password_And_Nullables()
    {
        var tempKeys = Directory.CreateTempSubdirectory("deployops_keys_");
        try
        {
            var provider = DataProtectionProvider.Create(tempKeys);
            var protector = new CredentialProtector(provider);

            var cipher = protector.Protect("S3cr3t!P@ssw0rd");
            Assert.NotEqual("S3cr3t!P@ssw0rd", cipher);
            Assert.Equal("S3cr3t!P@ssw0rd", protector.Unprotect(cipher));

            Assert.Null(protector.ProtectNullable(null));
            Assert.Null(protector.ProtectNullable(string.Empty));
            Assert.Null(protector.UnprotectNullable(null));
        }
        finally
        {
            tempKeys.Delete(true);
        }
    }

    [Fact]
    public void SecretScrubber_Masks_SingleLine_And_MultiLine_Secrets()
    {
        var scrubber = new SecretScrubber();
        scrubber.Register("MySudoP@ss!");
        scrubber.Register("-----BEGIN OPENSSH PRIVATE KEY-----\nabcdef12345678\n-----END OPENSSH PRIVATE KEY-----");

        var log = "Running sudo with MySudoP@ss! and key abcdef12345678 failed";
        var scrubbed = scrubber.Scrub(log);

        Assert.DoesNotContain("MySudoP@ss!", scrubbed);
        Assert.DoesNotContain("abcdef12345678", scrubbed);
        Assert.Contains("******", scrubbed);
    }

    [Theory]
    [InlineData("simple", "'simple'")]
    [InlineData("it's a test", "'it'\\''s a test'")]
    [InlineData("a b; rm -rf /", "'a b; rm -rf /'")]
    public void PosixShellEscaper_Escapes_Safely(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.Escape(input));
    }

    [Theory]
    [InlineData("myapp", "myapp.service")]
    [InlineData("my-api_01.service", "my-api_01.service")]
    [InlineData("worker@prod", "worker@prod.service")]
    public void ValidateUnitName_Normalizes_Valid_Names(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateUnitName(input));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("foo/bar")]
    [InlineData("bad name")]
    [InlineData("")]
    public void ValidateUnitName_Rejects_Unsafe_Names(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateUnitName(input));
    }

    [Theory]
    [InlineData(@"wwwroot\css\app.css", "wwwroot/css/app.css")]
    [InlineData("./bin/app.dll", "bin/app.dll")]
    public void ValidateRelativePath_Normalizes_Valid_Paths(string input, string expected)
    {
        Assert.Equal(expected, PosixShellEscaper.ValidateRelativePath(input));
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("a/../../b")]
    [InlineData("/etc/passwd")]
    public void ValidateRelativePath_Blocks_Traversal(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateRelativePath(input));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/var/www/../etc")]
    [InlineData("relative/dir")]
    public void ValidateRemoteDirectory_Blocks_Root_And_Traversal(string input)
    {
        Assert.Throws<DeployOpsException>(() => PosixShellEscaper.ValidateRemoteDirectory(input));
    }

    [Fact]
    public void NormalizeToLf_Strips_Bom_And_Converts_Crlf()
    {
        var input = "\uFEFF[Unit]\r\nDescription=Demo\r\n\r\n[Service]\r\nExecStart=/app";
        var expected = "[Unit]\nDescription=Demo\n\n[Service]\nExecStart=/app\n";
        Assert.Equal(expected, PosixShellEscaper.NormalizeToLf(input));
    }
}
