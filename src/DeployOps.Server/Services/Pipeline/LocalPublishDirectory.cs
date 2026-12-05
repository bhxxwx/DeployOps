using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

internal static class LocalPublishDirectory
{
    internal static bool Contains(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    // Resolve junctions in the working directory too, so aliases cannot hide a source directory.
    internal static string ResolvePath(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Parent is null) return directory.FullName;
        var resolved = new DirectoryInfo(Path.Combine(ResolvePath(directory.Parent.FullName), directory.Name));
        return resolved.LinkTarget is null ? resolved.FullName : resolved.ResolveLinkTarget(true)!.FullName;
    }

    internal static DirectoryInfo ValidateCleanupTarget(string publishDir, string? workingDir)
    {
        if (string.IsNullOrWhiteSpace(workingDir))
            throw new DeployOpsException("BUILD_WORKDIR_NOT_FOUND", "请先填写构建工作目录。");
        if (!Path.IsPathFullyQualified(publishDir))
            throw new DeployOpsException("UNSAFE_PUBLISH_DIR", "清理前请将本地发布产物目录设为完整的绝对路径。");

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(publishDir));
        if (OperatingSystem.IsWindows() && (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            fullPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            fullPath.Split('\\').Any(part => part.EndsWith('.') || part.EndsWith(' '))))
            throw new DeployOpsException("UNSAFE_PUBLISH_DIR", "清理前请选择标准 Windows 目录路径。");

        var directory = new DirectoryInfo(fullPath);
        var target = ResolvePath(directory.FullName);
        if (directory.Parent is null || Contains(target, ResolvePath(workingDir)))
            throw new DeployOpsException("UNSAFE_PUBLISH_DIR", "不能清空磁盘根目录、构建工作目录或其上级目录。");

        for (var ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.LinkTarget is not null)
                throw new DeployOpsException("UNSAFE_PUBLISH_DIR", "发布目录路径含有符号链接或目录联接，请选择实际的产物目录。");
        }
        return directory;
    }

    internal static void Clear(string publishDir, string workingDir, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var directory = ValidateCleanupTarget(publishDir, workingDir);
        // A first build may not have an output directory yet.
        if (!Directory.Exists(directory.FullName))
        {
            Directory.CreateDirectory(directory.FullName);
            return;
        }

        DeleteContents(directory, ct);
    }

    private static void DeleteContents(DirectoryInfo directory, CancellationToken ct)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            ct.ThrowIfCancellationRequested();
            if (entry is DirectoryInfo child && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                DeleteContents(child, ct);
            entry.Delete();
        }
    }
}
