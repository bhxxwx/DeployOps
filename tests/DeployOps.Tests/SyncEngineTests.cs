using System.Formats.Tar;
using System.IO.Compression;
using DeployOps.Server.Models;
using DeployOps.Server.Services.Sync;

namespace DeployOps.Tests;

public sealed class SyncEngineTests
{
    [Fact]
    public void ExcludeRuleMatcher_Protects_Defaults_At_Root_And_Nested_Dirs()
    {
        var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DefaultPresets);

        Assert.True(matcher.IsFileExcluded("app.db"));
        Assert.True(matcher.IsFileExcluded("data/production.db"));
        Assert.True(matcher.IsFileExcluded("data/production.db-wal"));
        Assert.True(matcher.IsFileExcluded("data/production.db-shm"));
        Assert.True(matcher.IsFileExcluded("appsettings.Production.json"));
        Assert.True(matcher.IsFileExcluded("config/appsettings.Production.json"));
        Assert.True(matcher.IsFileExcluded("logs/2026-11-20.log"));
        Assert.True(matcher.IsDirectoryExcluded("logs"));
        Assert.True(matcher.IsDirectoryExcluded("temp/cache"));

        Assert.False(matcher.IsFileExcluded("appsettings.json"));
        Assert.False(matcher.IsFileExcluded("MyApp.dll"));
        Assert.False(matcher.IsDirectoryExcluded("wwwroot"));
    }

    [Fact]
    public async Task LocalScanner_And_TarGzPacker_Detect_Elf_And_Preserve_Modes()
    {
        var tempDir = Directory.CreateTempSubdirectory("deployops_sync_");
        try
        {
            var binPath = Path.Combine(tempDir.FullName, "MyApp");
            await File.WriteAllBytesAsync(binPath, [0x7F, (byte)'E', (byte)'L', (byte)'F', 0x02, 0x01]);

            var dllPath = Path.Combine(tempDir.FullName, "MyApp.dll");
            await File.WriteAllTextAsync(dllPath, "dummy managed assembly");

            var dbDir = Path.Combine(tempDir.FullName, "data");
            Directory.CreateDirectory(dbDir);
            await File.WriteAllTextAsync(Path.Combine(dbDir, "prod.db"), "sqlite-bytes");

            var logsDir = Path.Combine(tempDir.FullName, "logs");
            Directory.CreateDirectory(logsDir);
            await File.WriteAllTextAsync(Path.Combine(logsDir, "app.log"), "log-line");

            var scanner = new LocalFileScanner();
            var matcher = new ExcludeRuleMatcher(ExcludeRuleMatcher.DefaultPresets);
            var scan = await scanner.ScanAsync(tempDir.FullName, matcher, new HashSet<string>());

            Assert.Equal(2, scan.Files.Count);
            var elf = Assert.Single(scan.Files, f => f.RelativePath == "MyApp");
            Assert.True(elf.IsExecutable);
            var dll = Assert.Single(scan.Files, f => f.RelativePath == "MyApp.dll");
            Assert.False(dll.IsExecutable);

            Assert.Contains("data/prod.db", scan.ProtectedSkipped);
            Assert.Contains("logs/", scan.ProtectedSkipped);

            var archivePath = Path.Combine(tempDir.FullName, "bundle.tar.gz");
            var packer = new TarGzPacker();
            await packer.PackFilesAsync(scan.Files, archivePath);

            await using var fs = File.OpenRead(archivePath);
            await using var gz = new GZipStream(fs, CompressionMode.Decompress);
            await using var reader = new TarReader(gz);

            var modes = new Dictionary<string, UnixFileMode>();
            while (await reader.GetNextEntryAsync() is { } entry)
            {
                modes[entry.Name] = entry.Mode;
            }

            Assert.Equal((UnixFileMode)Convert.ToInt32("755", 8), modes["MyApp"]);
            Assert.Equal((UnixFileMode)Convert.ToInt32("644", 8), modes["MyApp.dll"]);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void SyncDiffCalculator_Respects_CleanRemoteExtraFiles_Toggle()
    {
        var local = new LocalScanResult(
            [
                new LocalFileEntry("a.dll", "C:\\a.dll", 10, "hash_a_new", false),
                new LocalFileEntry("b.dll", "C:\\b.dll", 20, "hash_b", false),
                new LocalFileEntry("c.dll", "C:\\c.dll", 30, "hash_c", false)
            ],
            ["app.db"]);

        var remote = new RemoteScanResult(
            true,
            [
                new RemoteFileEntry("a.dll", 10, "hash_a_old"),
                new RemoteFileEntry("b.dll", 20, "hash_b"),
                new RemoteFileEntry("obsolete.dll", 40, "hash_old")
            ],
            ["logs/"]);

        var noClean = SyncDiffCalculator.Compute(1, local, remote, cleanRemoteExtraFiles: false);
        Assert.Single(noClean.Added, f => f.RelativePath == "c.dll");
        Assert.Single(noClean.Modified, f => f.RelativePath == "a.dll");
        Assert.Single(noClean.Unchanged, f => f.RelativePath == "b.dll");
        Assert.Empty(noClean.Deleted);
        Assert.Single(noClean.ExtraRemoteIgnored, f => f.RelativePath == "obsolete.dll");
        Assert.Contains("app.db", noClean.ProtectedSkipped);
        Assert.Contains("logs/", noClean.ProtectedSkipped);

        var withClean = SyncDiffCalculator.Compute(1, local, remote, cleanRemoteExtraFiles: true);
        Assert.Single(withClean.Deleted, f => f.RelativePath == "obsolete.dll");
        Assert.Empty(withClean.ExtraRemoteIgnored);
    }
}
