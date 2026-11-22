using System.Text.RegularExpressions;

namespace DeployOps.Server.Security;

public static partial class PosixShellEscaper
{
    [GeneratedRegex(@"^[a-zA-Z0-9_.@:-]+(\.service)?$", RegexOptions.Compiled)]
    private static partial Regex UnitNameRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._-]+$", RegexOptions.Compiled)]
    private static partial Regex CertNameRegex();

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.Compiled)]
    private static partial Regex DomainLabelRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9*:.,/_ -]+$", RegexOptions.Compiled)]
    private static partial Regex SystemdCalendarRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._@+-]+$", RegexOptions.Compiled)]
    private static partial Regex NginxPathSegmentRegex();

    [GeneratedRegex(@"^[0-9]{8}-[0-9]{6}-[0-9]{3}$", RegexOptions.Compiled)]
    private static partial Regex NginxBackupIdRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._-]+$", RegexOptions.Compiled)]
    private static partial Regex NginxLogFileNameRegex();

    /// <summary>
    /// Wraps a value in single quotes for safe POSIX sh execution, escaping embedded single quotes.
    /// </summary>
    public static string Escape(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0'))
        {
            throw new DeployOpsException("INVALID_SHELL_ARG", "参数包含非法空字符 (NUL)。");
        }

        return "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// Validates and normalizes a systemd service unit name (appending .service when omitted).
    /// </summary>
    public static string ValidateUnitName(string unitName)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            throw new DeployOpsException("INVALID_UNIT_NAME", "服务名称不能为空。");
        }

        var trimmed = unitName.Trim();
        if (trimmed.Contains("..") || trimmed.Contains('/') || trimmed.Contains('\\') || !UnitNameRegex().IsMatch(trimmed))
        {
            throw new DeployOpsException("INVALID_UNIT_NAME", $"非法 systemd 服务名称: {trimmed}");
        }

        return trimmed.EndsWith(".service", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^".service".Length] + ".service"
            : trimmed + ".service";
    }

    /// <summary>
    /// Validates and normalizes a POSIX relative file path, preventing traversal or absolute escapes.
    /// </summary>
    public static string ValidateRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new DeployOpsException("INVALID_PATH", "相对路径不能为空。");
        }

        var normalized = relativePath.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized.Length == 0 || normalized.StartsWith('/') || normalized.Contains('\0'))
        {
            throw new DeployOpsException("INVALID_PATH", $"非法相对路径: {relativePath}");
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", $"路径存在越权或非法段: {relativePath}");
        }

        foreach (var ch in normalized)
        {
            if (char.IsControl(ch))
            {
                throw new DeployOpsException("INVALID_PATH", $"路径包含非法控制字符: {relativePath}");
            }
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// Validates an absolute remote POSIX directory (disallows '/' root or traversal segments).
    /// </summary>
    public static string ValidateRemoteDirectory(string remoteDir)
    {
        if (string.IsNullOrWhiteSpace(remoteDir))
        {
            throw new DeployOpsException("INVALID_REMOTE_DIR", "远端工作目录不能为空。");
        }

        var normalized = remoteDir.Replace('\\', '/').Trim();
        if (!normalized.StartsWith('/') || normalized.Contains('\0'))
        {
            throw new DeployOpsException("INVALID_REMOTE_DIR", $"远端目录必须为绝对路径: {remoteDir}");
        }

        foreach (var ch in normalized)
        {
            if (char.IsControl(ch))
            {
                throw new DeployOpsException("INVALID_REMOTE_DIR", $"远端目录包含非法控制字符: {remoteDir}");
            }
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            throw new DeployOpsException("INVALID_REMOTE_DIR", "出于安全考虑，不允许直接将根目录 '/' 作为部署工作目录。");
        }

        if (segments.Any(s => s is "." or ".."))
        {
            throw new DeployOpsException("PATH_TRAVERSAL_BLOCKED", $"远端目录不允许包含 '.' 或 '..' 段: {remoteDir}");
        }

        return "/" + string.Join('/', segments);
    }

    /// <summary>
    /// Validates and normalizes a DNS domain name for Certbot operations.
    /// </summary>
    public static string ValidateDomainName(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            throw new DeployOpsException("INVALID_DOMAIN", "域名不能为空。");
        }

        var normalized = domain.Trim().ToLowerInvariant();
        if (normalized.Length > 253 || normalized.Contains('\0') || normalized.Any(char.IsWhiteSpace) || normalized.Any(char.IsControl))
        {
            throw new DeployOpsException("INVALID_DOMAIN", $"非法域名格式: {domain}");
        }

        if (normalized.Contains('/') || normalized.Contains('\\') || normalized.Contains(".."))
        {
            throw new DeployOpsException("INVALID_DOMAIN", $"非法域名格式: {domain}");
        }

        var labels = normalized.Split('.');
        if (labels.Length < 2 || labels.Any(l => !DomainLabelRegex().IsMatch(l)))
        {
            throw new DeployOpsException("INVALID_DOMAIN", $"非法域名格式: {domain}");
        }

        var tld = labels[^1];
        if (tld.Length < 2 || tld.All(char.IsDigit))
        {
            throw new DeployOpsException("INVALID_DOMAIN", $"非法顶级域名格式: {domain}");
        }

        return normalized;
    }

    /// <summary>
    /// Validates a Certbot certificate name (--cert-name).
    /// </summary>
    public static string ValidateCertName(string certName)
    {
        if (string.IsNullOrWhiteSpace(certName))
        {
            throw new DeployOpsException("INVALID_CERT_NAME", "证书名称不能为空。");
        }

        var trimmed = certName.Trim();
        if (trimmed.Contains("..") || trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains('\0') || !CertNameRegex().IsMatch(trimmed))
        {
            throw new DeployOpsException("INVALID_CERT_NAME", $"非法证书名称: {trimmed}");
        }

        return trimmed;
    }

    /// <summary>
    /// Validates an email address for Certbot registration.
    /// </summary>
    public static string ValidateEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new DeployOpsException("INVALID_EMAIL", "邮箱地址不能为空。");
        }

        var trimmed = email.Trim();
        if (trimmed.Contains('\0') || trimmed.Any(char.IsWhiteSpace) || trimmed.Any(char.IsControl))
        {
            throw new DeployOpsException("INVALID_EMAIL", $"非法邮箱格式: {email}");
        }

        var parts = trimmed.Split('@');
        if (parts.Length != 2 || string.IsNullOrEmpty(parts[0]) || parts[0].Length > 64)
        {
            throw new DeployOpsException("INVALID_EMAIL", $"非法邮箱格式: {email}");
        }

        try
        {
            ValidateDomainName(parts[1]);
        }
        catch (DeployOpsException)
        {
            throw new DeployOpsException("INVALID_EMAIL", $"非法邮箱格式: {email}");
        }

        return trimmed;
    }

    /// <summary>
    /// Validates a systemd OnCalendar expression to prevent control characters or shell injection.
    /// </summary>
    public static string ValidateSystemdCalendar(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DeployOpsException("INVALID_CALENDAR", "systemd OnCalendar 表达式不能为空。");
        }

        var trimmed = expression.Trim();
        if (trimmed.Length > 120 || trimmed.Contains('\0') || trimmed.Any(char.IsControl) || !SystemdCalendarRegex().IsMatch(trimmed))
        {
            throw new DeployOpsException("INVALID_CALENDAR", $"非法 systemd OnCalendar 表达式: {expression}");
        }

        return trimmed;
    }

    /// <summary>
    /// Validates a single-line Certbot deploy hook shell command.
    /// </summary>
    public static string ValidateSingleLineHookCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            throw new DeployOpsException("INVALID_HOOK_COMMAND", "续期钩子命令不能为空。");
        }

        var trimmed = command.Trim();
        if (trimmed.Length > 500 || trimmed.Contains('\0') || trimmed.Any(char.IsControl))
        {
            throw new DeployOpsException("INVALID_HOOK_COMMAND", "续期钩子命令不能包含换行或控制字符，且长度不得超过 500 字符。");
        }

        return trimmed;
    }

    /// <summary>
    /// Validates and normalizes a relative path under /etc/nginx, preventing traversal or unsafe shell characters.
    /// </summary>
    public static string ValidateNginxRelativePath(string relativePath)
    {
        var normalized = ValidateRelativePath(relativePath);
        if (normalized.Length > 240)
        {
            throw new DeployOpsException("INVALID_NGINX_PATH", "Nginx 配置文件路径长度不得超过 240 个字符。");
        }

        var segments = normalized.Split('/');
        foreach (var seg in segments)
        {
            if (seg.Contains("..", StringComparison.Ordinal) ||
                string.Equals(seg, ".git", StringComparison.OrdinalIgnoreCase) ||
                !NginxPathSegmentRegex().IsMatch(seg))
            {
                throw new DeployOpsException("INVALID_NGINX_PATH", $"非法 Nginx 配置路径段: {seg}");
            }
        }

        return normalized;
    }

    /// <summary>
    /// Validates a timestamped Nginx backup identifier (yyyyMMdd-HHmmss-fff).
    /// </summary>
    public static string ValidateNginxBackupId(string backupId)
    {
        if (string.IsNullOrWhiteSpace(backupId))
        {
            throw new DeployOpsException("INVALID_NGINX_BACKUP_ID", "备份 ID 不能为空。");
        }

        var trimmed = backupId.Trim();
        if (!NginxBackupIdRegex().IsMatch(trimmed))
        {
            throw new DeployOpsException("INVALID_NGINX_BACKUP_ID", $"非法 Nginx 备份 ID: {backupId}");
        }

        return trimmed;
    }

    /// <summary>
    /// Validates a single-segment log file name under /var/log/nginx.
    /// </summary>
    public static string ValidateNginxLogFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new DeployOpsException("INVALID_NGINX_LOG_FILE", "日志文件名不能为空。");
        }

        var trimmed = fileName.Trim();
        if (trimmed.Length > 128 ||
            trimmed is "." or ".." ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            trimmed.Contains('\0') ||
            !NginxLogFileNameRegex().IsMatch(trimmed))
        {
            throw new DeployOpsException("INVALID_NGINX_LOG_FILE", $"非法 Nginx 日志文件名: {fileName}");
        }

        return trimmed;
    }

    /// <summary>
    /// Strips UTF-8 BOM and normalizes CRLF/CR line endings to LF for Linux systemd unit files.
    /// </summary>
    public static string NormalizeToLf(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var clean = content.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (clean.Length > 0 && !clean.EndsWith('\n'))
        {
            clean += "\n";
        }

        return clean;
    }
}
