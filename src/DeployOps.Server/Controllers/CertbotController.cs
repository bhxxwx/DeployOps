using DeployOps.Server.Models;
using DeployOps.Server.Services.Certbot;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
public sealed class CertbotController(ICertbotServiceManager manager) : ControllerBase
{
    [HttpGet("api/hosts/{hostId:int}/certbot")]
    public async Task<ActionResult<CertbotOverviewDto>> GetOverview(int hostId, CancellationToken ct)
        => Ok(await manager.GetOverviewAsync(hostId, ct));

    [HttpPost("api/hosts/{hostId:int}/certbot/certificates")]
    public async Task<ActionResult<CertbotCommandResultDto>> IssueOrUpdate(
        int hostId,
        [FromBody] IssueCertbotCertificateRequest req,
        CancellationToken ct)
        => Ok(await manager.IssueOrUpdateCertificateAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/certbot/certificates/{certName}/install")]
    public async Task<ActionResult<CertbotCommandResultDto>> InstallCertificate(
        int hostId,
        string certName,
        [FromBody] InstallCertbotCertificateRequest? req,
        CancellationToken ct)
        => Ok(await manager.InstallCertificateAsync(hostId, certName, req ?? new InstallCertbotCertificateRequest(), ct));

    [HttpDelete("api/hosts/{hostId:int}/certbot/certificates/{certName}")]
    public async Task<ActionResult<CertbotCommandResultDto>> Delete(
        int hostId,
        string certName,
        [FromQuery] string? confirmCertName = null,
        [FromQuery] bool revokeBeforeDelete = false,
        CancellationToken ct = default)
        => Ok(await manager.DeleteCertificateAsync(
            hostId,
            certName,
            new DeleteCertbotCertificateRequest(confirmCertName ?? string.Empty, revokeBeforeDelete),
            ct));

    [HttpPost("api/hosts/{hostId:int}/certbot/renew")]
    public async Task<ActionResult<CertbotCommandResultDto>> Renew(
        int hostId,
        [FromBody] RenewCertbotRequest req,
        CancellationToken ct)
        => Ok(await manager.RenewCertificatesAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/certbot/install")]
    public async Task<ActionResult<CertbotCommandResultDto>> Install(
        int hostId,
        [FromBody] InstallCertbotRequest req,
        CancellationToken ct)
        => Ok(await manager.InstallCertbotAsync(hostId, req, ct));

    [HttpPost("api/hosts/{hostId:int}/certbot/auto-renew")]
    public async Task<ActionResult<CertbotCommandResultDto>> ConfigureAutoRenew(
        int hostId,
        [FromBody] ConfigureCertbotAutoRenewRequest req,
        CancellationToken ct)
        => Ok(await manager.ConfigureAutoRenewAsync(hostId, req, ct));
}
