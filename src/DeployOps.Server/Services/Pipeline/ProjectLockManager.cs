using System.Collections.Concurrent;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

public sealed class ProjectLockManager
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly Lock _publishLock = new();
    private readonly List<PublishLease> _publishDirectories = [];

    internal IDisposable AcquirePublishDirectory(string path, bool clearBeforeBuild)
    {
        var directory = LocalPublishDirectory.ResolvePath(path);
        lock (_publishLock)
        {
            foreach (var active in _publishDirectories)
            {
                if ((clearBeforeBuild || active.ClearsDirectory) &&
                    (LocalPublishDirectory.Contains(directory, active.Directory) || LocalPublishDirectory.Contains(active.Directory, directory)))
                    throw new DeploymentConflictException($"本地发布目录 {path} 与正在部署的项目共用文件，本次清理与部署无法同时进行。");
            }
            var lease = new PublishLease(this, directory, clearBeforeBuild);
            _publishDirectories.Add(lease);
            return lease;
        }
    }

    private sealed class PublishLease(ProjectLockManager owner, string directory, bool clearsDirectory) : IDisposable
    {
        public string Directory { get; } = directory;
        public bool ClearsDirectory { get; } = clearsDirectory;

        public void Dispose()
        {
            lock (owner._publishLock) owner._publishDirectories.Remove(this);
        }
    }

    public IDisposable AcquireDeployLock(int projectId, int hostId, string remoteWorkDir)
    {
        var normalizedDir = PosixShellEscaper.ValidateRemoteDirectory(remoteWorkDir);
        var keys = new[]
        {
            $"host:{hostId}:dir:{normalizedDir}",
            $"project:{projectId}"
        }.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        var acquired = new List<SemaphoreSlim>(2);
        try
        {
            foreach (var key in keys)
            {
                var sem = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
                if (!sem.Wait(0))
                {
                    throw new DeploymentConflictException($"该项目或远端目录 ({normalizedDir}) 正在执行另一项部署任务，请等待完成后重试。");
                }
                acquired.Add(sem);
            }

            return new LockReleaser(acquired);
        }
        catch
        {
            foreach (var sem in acquired)
            {
                sem.Release();
            }
            throw;
        }
    }

    private sealed class LockReleaser(List<SemaphoreSlim> semaphores) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                foreach (var sem in semaphores)
                {
                    sem.Release();
                }
            }
        }
    }
}
