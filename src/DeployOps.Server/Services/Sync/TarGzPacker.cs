using System.Formats.Tar;
using System.IO.Compression;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Sync;

public sealed class TarGzPacker
{
    private const UnixFileMode ExecutableMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute; // 0755

    private const UnixFileMode RegularMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead |
        UnixFileMode.OtherRead; // 0644

    public async Task<string> PackFilesAsync(
        IReadOnlyList<LocalFileEntry> files,
        string archiveOutputPath,
        CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(archiveOutputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var fileStream = new FileStream(
            archiveOutputPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 65536,
            useAsync: true);

        await using var gzipStream = new GZipStream(fileStream, CompressionLevel.Optimal, leaveOpen: false);
        await using var tarWriter = new TarWriter(gzipStream, TarEntryFormat.Pax, leaveOpen: false);

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var posixPath = PosixShellEscaper.ValidateRelativePath(file.RelativePath);

            var entry = new PaxTarEntry(TarEntryType.RegularFile, posixPath)
            {
                Mode = file.IsExecutable ? ExecutableMode : RegularMode,
                ModificationTime = DateTimeOffset.UtcNow
            };

            await using var inputStream = new FileStream(
                file.FullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 65536,
                useAsync: true);

            entry.DataStream = inputStream;
            await tarWriter.WriteEntryAsync(entry, ct);
        }

        return archiveOutputPath;
    }
}
