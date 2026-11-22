using System.Text;
using System.Text.Json;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Renci.SshNet;

namespace DeployOps.Server.Services.Sync;

public interface IRemoteFileScanner
{
    Task<RemoteScanResult> ScanAsync(
        SshClient ssh,
        HostEntity host,
        string remoteWorkDir,
        ExcludeRuleMatcher matcher,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default);
}

public sealed class RemoteFileScanner(IRemoteCommandExecutor executor) : IRemoteFileScanner
{
    private sealed record RemoteScanPayload(
        bool exists,
        List<RemoteFileEntryDto>? files,
        List<string>? skipped);

    private sealed record RemoteFileEntryDto(string path, long size, string sha256);

    public async Task<RemoteScanResult> ScanAsync(
        SshClient ssh,
        HostEntity host,
        string remoteWorkDir,
        ExcludeRuleMatcher matcher,
        SecretScrubber? scrubber = null,
        CancellationToken ct = default)
    {
        var validDir = PosixShellEscaper.ValidateRemoteDirectory(remoteWorkDir);
        var escapedDir = PosixShellEscaper.Escape(validDir);
        var rulesB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(matcher.EnabledPatterns)));

        // Single-shot script: prefer python3 for exact glob pruning & zero-touch on protected files; fallback to find + sha256sum.
        var script = $$"""
            TARGET={{escapedDir}}
            if [ ! -d "$TARGET" ]; then
              echo '{"exists":false,"files":[],"skipped":[]}'
              exit 0
            fi
            if command -v python3 >/dev/null 2>&1; then
              python3 - "$TARGET" "{{rulesB64}}" <<'PYEOF'
            import sys, os, json, base64, fnmatch, hashlib

            root = sys.argv[1]
            rules = json.loads(base64.b64decode(sys.argv[2]).decode('utf-8'))

            def match_rule(rel, is_dir):
                base = os.path.basename(rel)
                for p in rules:
                    p_norm = p.strip('/')
                    if is_dir:
                        prefix = p_norm[:-3].rstrip('/') if p_norm.endswith('/**') else (p_norm[:-2].rstrip('/') if p_norm.endswith('/*') else p_norm)
                        if rel == prefix or rel.startswith(prefix + '/') or fnmatch.fnmatch(rel.lower(), p_norm.lower()):
                            return True
                    else:
                        if '/' not in p_norm and fnmatch.fnmatch(base.lower(), p_norm.lower()):
                            return True
                        if p_norm.endswith('/**'):
                            pref = p_norm[:-3].rstrip('/')
                            if rel == pref or rel.startswith(pref + '/'):
                                return True
                        if fnmatch.fnmatch(rel.lower(), p_norm.lower()):
                            return True
                return False

            files = []
            skipped = []
            for dirpath, dirnames, filenames in os.walk(root, followlinks=False):
                kept_dirs = []
                for d in dirnames:
                    full_d = os.path.join(dirpath, d)
                    if os.path.islink(full_d):
                        continue
                    rel_d = os.path.relpath(full_d, root).replace('\\', '/')
                    if match_rule(rel_d, True):
                        skipped.append(rel_d + '/')
                    else:
                        kept_dirs.append(d)
                dirnames[:] = kept_dirs
                for f in filenames:
                    full_f = os.path.join(dirpath, f)
                    if os.path.islink(full_f):
                        continue
                    rel_f = os.path.relpath(full_f, root).replace('\\', '/')
                    if match_rule(rel_f, False):
                        skipped.append(rel_f)
                        continue
                    try:
                        h = hashlib.sha256()
                        sz = 0
                        with open(full_f, 'rb') as fp:
                            while True:
                                chunk = fp.read(65536)
                                if not chunk:
                                    break
                                sz += len(chunk)
                                h.update(chunk)
                        files.append({"path": rel_f, "size": sz, "sha256": h.hexdigest()})
                    except OSError:
                        pass

            print(json.dumps({"exists": True, "files": files, "skipped": skipped}, separators=(',', ':')))
            PYEOF
            else
              echo "__FALLBACK_START__"
              cd "$TARGET" && find . -type f -print0 | xargs -0 -r sha256sum 2>/dev/null || true
              echo "__FALLBACK_END__"
            fi
            """;

        var needsSudoForScan = !string.Equals(host.Username, "root", StringComparison.Ordinal) && host.UseSudo;
        // Try without sudo first (fast read), fallback with sudo if permission denied
        var result = await executor.ExecuteAsync(ssh, host, script, requiresSudo: false, scrubber, ct: ct);
        if (result.ExitCode != 0 && needsSudoForScan)
        {
            result = await executor.ExecuteAsync(ssh, host, script, requiresSudo: true, scrubber, ct: ct);
        }

        if (result.ExitCode != 0)
        {
            throw new DeployOpsException("REMOTE_SCAN_FAILED", $"远端目录扫描失败 ({validDir}): {result.StandardError}");
        }

        var output = result.StandardOutput.Trim();
        if (output.Contains("__FALLBACK_START__", StringComparison.Ordinal))
        {
            return ParseFallbackOutput(output, matcher);
        }

        var jsonLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim()
            ?? "{\"exists\":false,\"files\":[],\"skipped\":[]}";

        var payload = JsonSerializer.Deserialize<RemoteScanPayload>(jsonLine)
            ?? new RemoteScanPayload(false, [], []);

        if (!payload.exists)
        {
            return new RemoteScanResult(false, [], []);
        }

        var files = (payload.files ?? [])
            .Select(f => new RemoteFileEntry(PosixShellEscaper.ValidateRelativePath(f.path), f.size, f.sha256))
            .Where(f => !matcher.IsFileExcluded(f.RelativePath))
            .ToList();

        return new RemoteScanResult(true, files, payload.skipped ?? []);
    }

    internal static RemoteScanResult ParseFallbackOutput(string output, ExcludeRuleMatcher matcher)
    {
        var files = new List<RemoteFileEntry>();
        var skipped = new List<string>();
        var inBody = false;

        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.TrimEnd('\r');
            if (line == "__FALLBACK_START__") { inBody = true; continue; }
            if (line == "__FALLBACK_END__") { break; }
            if (!inBody || line.Length < 67) continue;

            // sha256sum format: "<64hex>  ./relative/path"
            var hash = line[..64].ToLowerInvariant();
            var rawPath = line[66..].Trim();
            var relPath = PosixShellEscaper.ValidateRelativePath(rawPath);

            if (matcher.IsFileExcluded(relPath))
            {
                skipped.Add(relPath);
                continue;
            }

            files.Add(new RemoteFileEntry(relPath, 0, hash));
        }

        return new RemoteScanResult(true, files, skipped);
    }
}
