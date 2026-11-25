using System.Text.Json;
using DeployOps.Server.Data;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Models;
using DeployOps.Server.Security;
using DeployOps.Server.Services.Ssh;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeployOps.Server.Controllers;

[ApiController]
[Route("api/hosts")]
public sealed class HostsController(
    DeployOpsDbContext db,
    ICredentialProtector protector,
    IHostProbeService probeService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<HostDto>>> GetAll(CancellationToken ct)
    {
        var hosts = await db.Hosts
            .OrderByDescending(h => h.UpdatedAt)
            .ToListAsync(ct);

        return Ok(hosts.Select(ToDto).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<HostDto>> GetById(int id, CancellationToken ct)
    {
        var host = await db.Hosts.FindAsync([id], ct);
        if (host is null) return NotFound(new { code = "HOST_NOT_FOUND", message = $"找不到服务器 #{id}。" });
        return Ok(ToDto(host));
    }

    [HttpPost]
    public async Task<ActionResult<HostDto>> Create([FromBody] SaveHostRequest req, CancellationToken ct)
    {
        ValidateHostRequest(req);

        var now = DateTimeOffset.UtcNow;
        var entity = new HostEntity
        {
            Name = req.Name.Trim(),
            Address = req.Address.Trim(),
            Port = req.Port is > 0 and <= 65535 ? req.Port : 22,
            Username = req.Username.Trim(),
            AuthType = req.AuthType,
            EncryptedPassword = protector.ProtectNullable(req.Password),
            EncryptedPrivateKey = protector.ProtectNullable(req.PrivateKeyText),
            PrivateKeyPath = string.IsNullOrWhiteSpace(req.PrivateKeyPath) ? null : req.PrivateKeyPath.Trim(),
            EncryptedPassphrase = protector.ProtectNullable(req.Passphrase),
            UseSudo = req.UseSudo,
            EncryptedSudoPassword = protector.ProtectNullable(req.SudoPassword),
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Hosts.Add(entity);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, ToDto(entity));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<HostDto>> Update(int id, [FromBody] SaveHostRequest req, CancellationToken ct)
    {
        var entity = await db.Hosts.FindAsync([id], ct);
        if (entity is null) return NotFound(new { code = "HOST_NOT_FOUND", message = $"找不到服务器 #{id}。" });

        ValidateHostRequest(req);

        var endpointChanged = !string.Equals(entity.Address, req.Address.Trim(), StringComparison.OrdinalIgnoreCase)
            || entity.Port != (req.Port is > 0 and <= 65535 ? req.Port : 22);

        entity.Name = req.Name.Trim();
        entity.Address = req.Address.Trim();
        entity.Port = req.Port is > 0 and <= 65535 ? req.Port : 22;
        entity.Username = req.Username.Trim();
        entity.AuthType = req.AuthType;
        entity.PrivateKeyPath = string.IsNullOrWhiteSpace(req.PrivateKeyPath) ? null : req.PrivateKeyPath.Trim();
        entity.UseSudo = req.UseSudo;
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        if (endpointChanged)
        {
            entity.HostKeyFingerprint = null;
        }

        if (req.ClearPassword) entity.EncryptedPassword = null;
        else if (!string.IsNullOrEmpty(req.Password)) entity.EncryptedPassword = protector.Protect(req.Password);

        if (req.ClearPrivateKey) entity.EncryptedPrivateKey = null;
        else if (!string.IsNullOrEmpty(req.PrivateKeyText)) entity.EncryptedPrivateKey = protector.Protect(req.PrivateKeyText);

        if (req.ClearPassphrase) entity.EncryptedPassphrase = null;
        else if (!string.IsNullOrEmpty(req.Passphrase)) entity.EncryptedPassphrase = protector.Protect(req.Passphrase);

        if (req.ClearSudoPassword) entity.EncryptedSudoPassword = null;
        else if (!string.IsNullOrEmpty(req.SudoPassword)) entity.EncryptedSudoPassword = protector.Protect(req.SudoPassword);

        await db.SaveChangesAsync(ct);
        return Ok(ToDto(entity));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var entity = await db.Hosts.FindAsync([id], ct);
        if (entity is null) return NotFound(new { code = "HOST_NOT_FOUND", message = $"找不到服务器 #{id}。" });

        var inUse = await db.Projects.AnyAsync(p => p.HostId == id, ct);
        if (inUse)
        {
            return Conflict(new { code = "HOST_IN_USE", message = "该服务器仍绑定有应用项目，请先删除或迁移相关项目。" });
        }

        db.Hosts.Remove(entity);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:int}/test")]
    public async Task<ActionResult<HostProbeResultDto>> TestConnection(int id, CancellationToken ct)
    {
        var result = await probeService.ProbeHostAsync(id, ct);
        return Ok(result);
    }

    [HttpGet("{id:int}/metrics")]
    public async Task<ActionResult<HostLiveMetricsDto>> GetLiveMetrics(int id, CancellationToken ct)
        => Ok(await probeService.GetLiveMetricsAsync(id, ct));

    [HttpPost("{id:int}/trust-fingerprint")]
    public async Task<ActionResult<HostDto>> TrustFingerprint(int id, [FromBody] TrustFingerprintRequest req, CancellationToken ct)
    {
        var entity = await db.Hosts.FindAsync([id], ct);
        if (entity is null) return NotFound(new { code = "HOST_NOT_FOUND", message = $"找不到服务器 #{id}。" });
        if (string.IsNullOrWhiteSpace(req.Fingerprint))
        {
            throw new DeployOpsException("INVALID_FINGERPRINT", "指纹不能为空。");
        }

        entity.HostKeyFingerprint = req.Fingerprint.Trim();
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ToDto(entity));
    }

    private static void ValidateHostRequest(SaveHostRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new DeployOpsException("INVALID_HOST", "服务器名称不能为空。");
        if (string.IsNullOrWhiteSpace(req.Address)) throw new DeployOpsException("INVALID_HOST", "服务器地址不能为空。");
        if (string.IsNullOrWhiteSpace(req.Username)) throw new DeployOpsException("INVALID_HOST", "登录用户名不能为空。");
        if (req.AuthType is not (HostAuthTypes.Password or HostAuthTypes.PrivateKeyText or HostAuthTypes.PrivateKeyFile))
        {
            throw new DeployOpsException("INVALID_HOST", $"不支持的认证方式: {req.AuthType}");
        }
    }

    internal static HostDto ToDto(HostEntity h)
    {
        HostProbeResultDto? lastProbe = null;
        if (!string.IsNullOrWhiteSpace(h.LastKnownOsInfo))
        {
            try { lastProbe = JsonSerializer.Deserialize<HostProbeResultDto>(h.LastKnownOsInfo); }
            catch { /* ignore malformed historical JSON */ }
        }

        return new HostDto(
            h.Id,
            h.Name,
            h.Address,
            h.Port,
            h.Username,
            h.AuthType,
            !string.IsNullOrEmpty(h.EncryptedPassword),
            !string.IsNullOrEmpty(h.EncryptedPrivateKey),
            h.PrivateKeyPath,
            !string.IsNullOrEmpty(h.EncryptedPassphrase),
            h.UseSudo,
            !string.IsNullOrEmpty(h.EncryptedSudoPassword),
            h.HostKeyFingerprint,
            lastProbe,
            h.LastProbedAt,
            h.CreatedAt,
            h.UpdatedAt);
    }
}
