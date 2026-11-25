using System.Text;
using DeployOps.Server.Security;
using DeployOps.Server.Services.ProjectFiles;
using DeployOps.Server.Services.Ssh;

namespace DeployOps.Tests;

public sealed class HostAndProjectFilesTests
{
    [Fact]
    public void ParseLiveMetricsOutput_Calculates_Cpu_Memory_And_Swap_Accurately()
    {
        const string sample = """
            __STAT1__=cpu  1000 100 200 8000 100 0 0 0 0 0
            __STAT2__=cpu  1100 100 250 8450 100 0 0 0 0 0
            __CORES__=4
            __LOAD__=0.42 0.38 0.31
            __MEMINFO_START__
            MemTotal:        8192000 kB
            MemFree:         1024000 kB
            MemAvailable:    4096000 kB
            Buffers:          256000 kB
            Cached:          2048000 kB
            SwapTotal:       2048000 kB
            SwapFree:        1536000 kB
            __MEMINFO_END__
            """;

        var collectedAt = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
        var dto = HostProbeService.ParseLiveMetricsOutput(7, sample, collectedAt);

        Assert.Equal(7, dto.HostId);
        // Delta total = (1100+100+250+8450+100) - (1000+100+200+8000+100) = 10000 - 9400 = 600
        // Delta idle  = (8450+100) - (8000+100) = 450 => busy = 150 => 150/600 = 25.0%
        Assert.Equal(25.0, dto.CpuUsagePercent);
        Assert.Equal(4, dto.CpuCores);
        Assert.Equal("0.42 0.38 0.31", dto.LoadAverage);

        Assert.Equal(8192000L * 1024L, dto.MemoryTotalBytes);
        Assert.Equal(4096000L * 1024L, dto.MemoryAvailableBytes);
        Assert.Equal(4096000L * 1024L, dto.MemoryUsedBytes);
        Assert.Equal(50.0, dto.MemoryUsagePercent);

        Assert.Equal(2048000L * 1024L, dto.SwapTotalBytes);
        Assert.Equal(512000L * 1024L, dto.SwapUsedBytes);
        Assert.Equal(25.0, dto.SwapUsagePercent);
        Assert.Equal(collectedAt, dto.CollectedAt);
    }

    [Fact]
    public void ParseLiveMetricsOutput_Falls_Back_When_MemAvailable_Missing_And_Swap_Disabled()
    {
        const string sample = """
            __STAT1__=cpu  100 0 0 900 0 0 0 0
            __STAT2__=cpu  100 0 0 900 0 0 0 0
            __CORES__=2
            __LOAD__=0.00 0.01 0.05
            __MEMINFO_START__
            MemTotal:        4000000 kB
            MemFree:         1000000 kB
            Buffers:          500000 kB
            Cached:           500000 kB
            SwapTotal:             0 kB
            SwapFree:              0 kB
            __MEMINFO_END__
            """;

        var dto = HostProbeService.ParseLiveMetricsOutput(3, sample, DateTimeOffset.UtcNow);

        Assert.Null(dto.CpuUsagePercent);
        Assert.Equal(2, dto.CpuCores);
        Assert.Equal(2000000L * 1024L, dto.MemoryAvailableBytes);
        Assert.Equal(2000000L * 1024L, dto.MemoryUsedBytes);
        Assert.Equal(50.0, dto.MemoryUsagePercent);
        Assert.Equal(0L, dto.SwapTotalBytes);
        Assert.Equal(0L, dto.SwapUsedBytes);
        Assert.Equal(0.0, dto.SwapUsagePercent);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(".", "")]
    [InlineData("/", "")]
    [InlineData("config/appsettings.json", "config/appsettings.json")]
    [InlineData("./logs/app.log", "logs/app.log")]
    public void NormalizeOptionalRelativePath_Normalizes_Valid_Paths(string? input, string expected)
    {
        Assert.Equal(expected, ProjectFileManager.NormalizeOptionalRelativePath(input));
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("a/../../b")]
    [InlineData("/etc/passwd")]
    public void NormalizeOptionalRelativePath_Rejects_Traversal(string input)
    {
        Assert.Throws<DeployOpsException>(() => ProjectFileManager.NormalizeOptionalRelativePath(input));
    }

    [Theory]
    [InlineData("appsettings.Production.json", "appsettings.Production.json")]
    [InlineData("  中文目录 (1)  ", "中文目录 (1)")]
    [InlineData(".env.local", ".env.local")]
    public void ValidateSingleSegmentName_Accepts_Safe_Names(string input, string expected)
    {
        Assert.Equal(expected, ProjectFileManager.ValidateSingleSegmentName(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("bad\nname")]
    public void ValidateSingleSegmentName_Rejects_Unsafe_Names(string input)
    {
        Assert.Throws<DeployOpsException>(() => ProjectFileManager.ValidateSingleSegmentName(input));
    }

    [Fact]
    public void IsBinaryContent_Detects_Nul_Bytes_And_Allows_Utf8_Text()
    {
        Assert.False(ProjectFileManager.IsBinaryContent(Encoding.UTF8.GetBytes("{\n  \"hello\": \"世界\"\n}")));
        Assert.True(ProjectFileManager.IsBinaryContent([0x4D, 0x5A, 0x00, 0x03]));
    }
}
