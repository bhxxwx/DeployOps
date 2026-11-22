using System.Text.Json;
using System.Text.RegularExpressions;
using DeployOps.Server.Models;

namespace DeployOps.Server.Services.Tmux;

public static partial class TmuxProcessTreeParser
{
    private static readonly string[] IgnoredEnvPrefixes =
    [
        "TMUX", "TERM", "SSH_", "LS_COLORS", "XDG_", "DBUS_", "SHLVL", "PWD", "OLDPWD", "LANG", "LC_", "HOME", "LOGNAME", "USER", "SHELL", "MAIL", "PATH", "_"
    ];

    public sealed record RawTmuxPanePayload(
        string session,
        int window_index,
        string window_name,
        int pane_index,
        int pane_pid,
        string pane_path,
        string pane_cmd,
        int? target_pid,
        string? resolved_cmd,
        string? resolved_cwd,
        string? proc_user,
        Dictionary<string, string>? env);

    [GeneratedRegex(@"[^a-zA-Z0-9_-]+", RegexOptions.Compiled)]
    private static partial Regex NonSlugRegex();

    public static IReadOnlyList<TmuxPaneDto> ParsePayload(string json)
    {
        var trimmed = json.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "[]")
        {
            return [];
        }

        var items = JsonSerializer.Deserialize<List<RawTmuxPanePayload>>(trimmed) ?? [];
        return items.Select(ToDto).ToList();
    }

    public static TmuxPaneDto ToDto(RawTmuxPanePayload raw)
    {
        var envPairs = (raw.env ?? new Dictionary<string, string>())
            .Where(kv => !IsNoisyEnvKey(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new EnvVarPairDto(kv.Key, kv.Value))
            .ToList();

        var suggestedName = DeriveServiceName(raw.resolved_cmd, raw.session, raw.window_name);
        var desc = $"Migrated from tmux session '{raw.session}' ({suggestedName})";

        return new TmuxPaneDto(
            raw.session,
            raw.window_index,
            raw.window_name,
            raw.pane_index,
            raw.pane_pid,
            raw.pane_path,
            raw.pane_cmd,
            raw.target_pid,
            raw.resolved_cmd,
            raw.resolved_cwd ?? raw.pane_path,
            raw.proc_user,
            envPairs,
            suggestedName,
            desc);
    }

    public static bool IsNoisyEnvKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        return IgnoredEnvPrefixes.Any(p =>
            p.EndsWith('_')
                ? key.StartsWith(p, StringComparison.Ordinal)
                : key.Equals(p, StringComparison.Ordinal) || key.StartsWith(p + "_", StringComparison.Ordinal));
    }

    public static string DeriveServiceName(string? cmdLine, string sessionName, string windowName)
    {
        var candidate = string.Empty;

        if (!string.IsNullOrWhiteSpace(cmdLine))
        {
            var tokens = cmdLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                if (token.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    candidate = Path.GetFileNameWithoutExtension(token.Replace('\\', '/'));
                    break;
                }
            }

            if (string.IsNullOrEmpty(candidate) && tokens.Length > 0)
            {
                var first = Path.GetFileName(tokens[0].Replace('\\', '/'));
                if (!first.Equals("dotnet", StringComparison.OrdinalIgnoreCase) &&
                    !first.Equals("python3", StringComparison.OrdinalIgnoreCase) &&
                    !first.Equals("node", StringComparison.OrdinalIgnoreCase))
                {
                    candidate = first;
                }
                else if (tokens.Length > 1 && !tokens[1].StartsWith('-'))
                {
                    candidate = Path.GetFileNameWithoutExtension(tokens[1].Replace('\\', '/'));
                }
            }
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = !string.IsNullOrWhiteSpace(sessionName) ? sessionName : windowName;
        }

        var slug = NonSlugRegex().Replace(candidate.ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrEmpty(slug))
        {
            slug = "migrated-app";
        }

        return slug.EndsWith(".service", StringComparison.Ordinal) ? slug : $"{slug}.service";
    }
}
