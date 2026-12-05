using System.Diagnostics;
using DeployOps.Server.Services.Pipeline;
using DeployOps.Server.Security;

namespace DeployOps.Tests;

public sealed class LocalPublishTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Local_build_publishes_to_the_directory_used_for_sync(bool clean)
    {
        var work = Directory.CreateTempSubdirectory("deployops_local_build_");
        try
        {
            // A minimal MSBuild Publish target exercises the real CLI without restoring packages.
            await File.WriteAllTextAsync(Path.Combine(work.FullName, "sample.proj"), """
                <Project>
                  <Target Name="Publish">
                    <MakeDir Directories="$(PublishDir)" />
                    <WriteLinesToFile File="$(PublishDir)/artifact.txt" Lines="published" />
                  </Target>
                </Project>
                """);
            var directory = Path.Combine(work.FullName, "发布 产物 & %OS%") + Path.DirectorySeparatorChar;
            var previous = Directory.CreateDirectory(Path.Combine(directory, "previous"));
            var staleFile = Path.Combine(previous.FullName, "old.dll");
            await File.WriteAllTextAsync(staleFile, "old");
            const string legacyCommand = "dotnet publish sample.proj --no-restore -o ./publish";
            var command = LocalPublishCommand.WithOutput(legacyCommand, directory)!;
            Assert.Contains(directory, command);
            Assert.DoesNotContain("./publish", command);

            await new LocalBuildRunner().RunBuildAsync(work.FullName, command, directory, clean, (_, _) => { });
            Assert.True(File.Exists(Path.Combine(directory, "artifact.txt")));
            Assert.Equal(!clean, File.Exists(staleFile));
            Assert.Equal(!clean, Directory.Exists(previous.FullName));
            Assert.False(Directory.Exists(Path.Combine(work.FullName, "publish")));
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    [Fact]
    public void Cleanup_protects_source_parents_and_root_and_accepts_first_build()
    {
        var temp = Directory.CreateTempSubdirectory("deployops_clean_");
        try
        {
            var source = temp.CreateSubdirectory("src");
            var marker = Path.Combine(source.FullName, "source.txt");
            File.WriteAllText(marker, "source");
            foreach (var path in new[] { source.FullName, temp.FullName, source.Root.FullName })
                Assert.Throws<DeployOpsException>(() => LocalPublishDirectory.ValidateCleanupTarget(path, source.FullName));
            var publish = Path.Combine(source.FullName, "publish");
            LocalPublishDirectory.Clear(publish, source.FullName, default);
            Assert.True(Directory.Exists(publish));
            Assert.True(File.Exists(marker));
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void Cleanup_removes_nested_link_but_preserves_its_target()
    {
        var temp = Directory.CreateTempSubdirectory("deployops_link_");
        try
        {
            var publish = temp.CreateSubdirectory("publish");
            var nested = publish.CreateSubdirectory("nested");
            var source = temp.CreateSubdirectory("source");
            var marker = Path.Combine(source.FullName, "source.txt");
            File.WriteAllText(marker, "source");
            var link = Path.Combine(nested.FullName, "linked");
            if (OperatingSystem.IsWindows())
            {
                // Directory junctions work without the symbolic-link privilege on Windows.
                using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{source.FullName}\"")
                    { UseShellExecute = false, CreateNoWindow = true })!;
                mklink.WaitForExit();
                Assert.Equal(0, mklink.ExitCode);
            }
            else Directory.CreateSymbolicLink(link, source.FullName);

            Assert.Throws<DeployOpsException>(() => LocalPublishDirectory.ValidateCleanupTarget(link, temp.FullName));
            LocalPublishDirectory.Clear(publish.FullName, source.FullName, default);
            Assert.Empty(publish.EnumerateFileSystemInfos());
            Assert.True(File.Exists(marker));
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void Cleaning_and_deploying_overlapping_directories_are_mutually_exclusive()
    {
        var locks = new ProjectLockManager();
        var parent = Path.Combine(Path.GetTempPath(), "output");
        var child = Path.Combine(parent, "child");
        using (locks.AcquirePublishDirectory(child, false))
        {
            using var secondReader = locks.AcquirePublishDirectory(child, false);
            Assert.Throws<DeploymentConflictException>(() => locks.AcquirePublishDirectory(parent, true));
        }
        using var cleaner = locks.AcquirePublishDirectory(parent, true);
        Assert.Throws<DeploymentConflictException>(() => locks.AcquirePublishDirectory(child, false));
    }

    [Theory]
    [InlineData("dotnet publish -o ./other")]
    [InlineData("dotnet publish -p:Description=\"set -o ./publish here\"")]
    [InlineData("dotnet publish && echo -o ./publish")]
    [InlineData("build.cmd -o ./publish")]
    public void Keeps_custom_commands_and_unrelated_arguments(string command)
    {
        Assert.Equal(command, LocalPublishCommand.WithOutput(command, @"D:\发布目录"));
    }
}
