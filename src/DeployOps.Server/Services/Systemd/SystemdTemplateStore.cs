using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Services.Systemd;

public interface ISystemdTemplateStore
{
    Task<AspNetTemplateConfigDto> GetAspNetConfigAsync(CancellationToken ct = default);
    Task<AspNetTemplateConfigDto> SaveAspNetConfigAsync(string content, CancellationToken ct = default);
    Task<AspNetTemplateConfigDto> ResetAspNetConfigAsync(CancellationToken ct = default);
    Task<(SystemdUnitModelDto Model, string RawContent)> RenderAspNetAsync(SystemdTemplateRequest req, CancellationToken ct = default);
    (SystemdUnitModelDto Model, string RawContent) PreviewAspNet(PreviewAspNetTemplateRequest req);
}

public sealed class SystemdTemplateStore(DeployOpsDbContext db) : ISystemdTemplateStore
{
    public const string AspNetTemplateSettingKey = "systemd.template.aspnet";
    public const int MaxTemplateLength = 65_536;

    public async Task<AspNetTemplateConfigDto> GetAspNetConfigAsync(CancellationToken ct = default)
    {
        var setting = await db.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AspNetTemplateSettingKey, ct);

        var isCustomized = setting is not null && !string.IsNullOrWhiteSpace(setting.Value);
        var content = isCustomized
            ? PosixShellEscaper.NormalizeToLf(setting!.Value)
            : ServiceUnitParser.DefaultAspNetTemplateSource;

        return new AspNetTemplateConfigDto(
            content,
            ServiceUnitParser.DefaultAspNetTemplateSource,
            isCustomized,
            isCustomized ? setting!.UpdatedAt : null,
            ServiceUnitParser.TemplatePlaceholders);
    }

    public async Task<AspNetTemplateConfigDto> SaveAspNetConfigAsync(string content, CancellationToken ct = default)
    {
        var normalized = ValidateTemplateContent(content, requireServiceSection: true);
        var now = DateTimeOffset.UtcNow;

        var existing = await db.AppSettings.FindAsync([AspNetTemplateSettingKey], ct);
        if (existing is null)
        {
            db.AppSettings.Add(new AppSettingEntity
            {
                Key = AspNetTemplateSettingKey,
                Value = normalized,
                UpdatedAt = now
            });
        }
        else
        {
            existing.Value = normalized;
            existing.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        return new AspNetTemplateConfigDto(
            normalized,
            ServiceUnitParser.DefaultAspNetTemplateSource,
            true,
            now,
            ServiceUnitParser.TemplatePlaceholders);
    }

    public async Task<AspNetTemplateConfigDto> ResetAspNetConfigAsync(CancellationToken ct = default)
    {
        var existing = await db.AppSettings.FindAsync([AspNetTemplateSettingKey], ct);
        if (existing is not null)
        {
            db.AppSettings.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        return new AspNetTemplateConfigDto(
            ServiceUnitParser.DefaultAspNetTemplateSource,
            ServiceUnitParser.DefaultAspNetTemplateSource,
            false,
            null,
            ServiceUnitParser.TemplatePlaceholders);
    }

    public async Task<(SystemdUnitModelDto Model, string RawContent)> RenderAspNetAsync(
        SystemdTemplateRequest req,
        CancellationToken ct = default)
    {
        var setting = await db.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AspNetTemplateSettingKey, ct);

        var templateSource = setting is not null && !string.IsNullOrWhiteSpace(setting.Value)
            ? setting.Value
            : ServiceUnitParser.DefaultAspNetTemplateSource;

        return ServiceUnitParser.RenderFromTemplate(
            templateSource,
            req.UnitName,
            req.Description,
            req.WorkingDirectory,
            req.ExecStart,
            req.User,
            req.Group,
            req.ExtractedEnvVars,
            req.EnvMergeComment);
    }

    public (SystemdUnitModelDto Model, string RawContent) PreviewAspNet(PreviewAspNetTemplateRequest req)
    {
        var normalized = ValidateTemplateContent(req.TemplateContent, requireServiceSection: false);

        return ServiceUnitParser.RenderFromTemplate(
            normalized,
            req.UnitName,
            req.Description,
            req.WorkingDirectory,
            req.ExecStart,
            req.User,
            req.Group,
            req.ExtractedEnvVars,
            req.EnvMergeComment);
    }

    private static string ValidateTemplateContent(string? content, bool requireServiceSection)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new DeployOpsException("INVALID_SYSTEMD_TEMPLATE", "模板内容不能为空。", 400);
        }

        if (content.Contains('\0'))
        {
            throw new DeployOpsException("INVALID_SYSTEMD_TEMPLATE", "模板内容包含非法空字符。", 400);
        }

        if (content.Length > MaxTemplateLength)
        {
            throw new DeployOpsException("INVALID_SYSTEMD_TEMPLATE", "模板内容长度不能超过 64 KB。", 400);
        }

        var normalized = PosixShellEscaper.NormalizeToLf(content);

        if (requireServiceSection)
        {
            var hasServiceSection = normalized
                .Split('\n')
                .Any(line => string.Equals(line.Trim(), "[Service]", StringComparison.OrdinalIgnoreCase));

            if (!hasServiceSection)
            {
                throw new DeployOpsException("INVALID_SYSTEMD_TEMPLATE", "模板内容必须包含 [Service] 配置段。", 400);
            }
        }

        return normalized;
    }
}
