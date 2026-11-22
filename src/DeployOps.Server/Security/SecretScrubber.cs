namespace DeployOps.Server.Security;

/// <summary>
/// Thread-safe secret scrubber that redacts sensitive credentials from logs, console streams, and error messages.
/// </summary>
public sealed class SecretScrubber
{
    private readonly Lock _lock = new();
    private readonly HashSet<string> _secrets = new(StringComparer.Ordinal);

    public void Register(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return;
        }

        lock (_lock)
        {
            _secrets.Add(secret);

            // Also scrub line-normalized private key variants or individual non-trivial key lines.
            if (secret.Contains('\n') || secret.Contains('\r'))
            {
                var normalized = secret.Replace("\r\n", "\n").Replace('\r', '\n');
                _secrets.Add(normalized);
                foreach (var line in normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (line.Length >= 8)
                    {
                        _secrets.Add(line);
                    }
                }
            }
        }
    }

    public string Scrub(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input ?? string.Empty;
        }

        string[] ordered;
        lock (_lock)
        {
            if (_secrets.Count == 0)
            {
                return input;
            }
            ordered = _secrets.OrderByDescending(s => s.Length).ToArray();
        }

        var output = input;
        foreach (var secret in ordered)
        {
            output = output.Replace(secret, "******", StringComparison.Ordinal);
        }

        return output;
    }
}
