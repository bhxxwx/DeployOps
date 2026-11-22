using System.Collections.Concurrent;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

public sealed class ProjectLockManager
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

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
