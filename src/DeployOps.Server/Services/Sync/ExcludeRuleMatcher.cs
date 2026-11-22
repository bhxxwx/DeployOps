using System.Text.Json;
using DeployOps.Server.Models;
using DotNet.Globbing;

namespace DeployOps.Server.Services.Sync;

public sealed class ExcludeRuleMatcher
{
    private static readonly GlobOptions MatcherOptions = new()
    {
        Evaluation = { CaseInsensitive = true }
    };

    private sealed record CompiledRule(string RawPattern, Glob FullPathGlob, Glob? BasenameGlob, string? DirectoryPrefix);

    private readonly List<CompiledRule> _rules = [];

    public static IReadOnlyList<ExcludeRuleDto> DefaultPresets { get; } =
    [
        new("*.db", true, true),
        new("*.db-wal", true, true),
        new("*.db-shm", true, true),
        new("appsettings.Production.json", true, true),
        new("logs/**", true, true),
        new("temp/**", true, true)
    ];

    public ExcludeRuleMatcher(IEnumerable<ExcludeRuleDto> rules)
    {
        foreach (var rule in rules.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Pattern)))
        {
            var normalized = NormalizePattern(rule.Pattern);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            var fullGlob = Glob.Parse(normalized, MatcherOptions);
            Glob? basenameGlob = !normalized.Contains('/') ? Glob.Parse(normalized, MatcherOptions) : null;

            string? dirPrefix = null;
            if (normalized.EndsWith("/**", StringComparison.Ordinal))
            {
                dirPrefix = normalized[..^3].TrimEnd('/');
            }
            else if (normalized.EndsWith("/*", StringComparison.Ordinal))
            {
                dirPrefix = normalized[..^2].TrimEnd('/');
            }
            else if (normalized.EndsWith('/'))
            {
                dirPrefix = normalized.TrimEnd('/');
            }

            _rules.Add(new CompiledRule(normalized, fullGlob, basenameGlob, dirPrefix));
        }
    }

    public IReadOnlyList<string> EnabledPatterns => _rules.Select(r => r.RawPattern).ToList();

    public static IReadOnlyList<ExcludeRuleDto> DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultPresets;
        }

        try
        {
            return JsonSerializer.Deserialize<List<ExcludeRuleDto>>(json) ?? [.. DefaultPresets];
        }
        catch
        {
            return DefaultPresets;
        }
    }

    public bool IsFileExcluded(string relativePosixPath)
    {
        if (_rules.Count == 0 || string.IsNullOrWhiteSpace(relativePosixPath))
        {
            return false;
        }

        var path = NormalizeRelative(relativePosixPath);
        var lastSlash = path.LastIndexOf('/');
        var fileName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;

        foreach (var rule in _rules)
        {
            if (rule.FullPathGlob.IsMatch(path))
            {
                return true;
            }

            if (rule.BasenameGlob is not null && rule.BasenameGlob.IsMatch(fileName))
            {
                return true;
            }

            if (rule.DirectoryPrefix is not null &&
                (path.Equals(rule.DirectoryPrefix, StringComparison.OrdinalIgnoreCase) ||
                 path.StartsWith(rule.DirectoryPrefix + "/", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsDirectoryExcluded(string relativeDirPosixPath)
    {
        if (_rules.Count == 0 || string.IsNullOrWhiteSpace(relativeDirPosixPath))
        {
            return false;
        }

        var dir = NormalizeRelative(relativeDirPosixPath).TrimEnd('/');
        foreach (var rule in _rules)
        {
            if (rule.DirectoryPrefix is not null &&
                (dir.Equals(rule.DirectoryPrefix, StringComparison.OrdinalIgnoreCase) ||
                 dir.StartsWith(rule.DirectoryPrefix + "/", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (rule.FullPathGlob.IsMatch(dir) || rule.FullPathGlob.IsMatch(dir + "/"))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizePattern(string pattern)
    {
        var p = pattern.Replace('\\', '/').Trim();
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }
        return p.TrimStart('/');
    }

    private static string NormalizeRelative(string path)
    {
        var p = path.Replace('\\', '/').Trim();
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }
        return p.TrimStart('/');
    }
}
