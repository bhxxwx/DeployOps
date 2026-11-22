using DeployOps.Server.Models;
using DeployOps.Server.Services.Systemd;
using Microsoft.AspNetCore.Mvc;

namespace DeployOps.Server.Controllers;

[ApiController]
public sealed class SystemdController(ISystemdServiceManager manager) : ControllerBase
{
    [HttpGet("api/hosts/{hostId:int}/services")]
    public async Task<ActionResult<IReadOnlyList<SystemdServiceSummaryDto>>> List(
        int hostId,
        [FromQuery] string scope = "custom",
        CancellationToken ct = default)
        => Ok(await manager.ListServicesAsync(hostId, scope, ct));

    [HttpGet("api/hosts/{hostId:int}/services/{unit}/source")]
    public async Task<ActionResult<SystemdServiceSourceDto>> GetSource(int hostId, string unit, CancellationToken ct)
        => Ok(await manager.GetServiceSourceAsync(hostId, unit, ct));

    [HttpPost("api/hosts/{hostId:int}/services/parse")]
    public ActionResult<SystemdUnitModelDto> Parse([FromBody] SystemdVerifyRequest req)
        => Ok(ServiceUnitParser.Parse(req.UnitName, req.RawContent));

    [HttpPost("api/hosts/{hostId:int}/services/render")]
    public ActionResult<object> Render([FromBody] SystemdUnitModelDto model)
        => Ok(new { rawContent = ServiceUnitParser.Render(model) });

    [HttpPost("api/hosts/{hostId:int}/services/patch")]
    public ActionResult<object> Patch([FromBody] SystemdPatchRequest req)
        => Ok(new { rawContent = ServiceUnitParser.Patch(req) });

    [HttpGet("api/systemd/template/aspnet")]
    public ActionResult<object> GetAspNetTemplate(
        [FromQuery] string unitName = "myapp.service",
        [FromQuery] string? description = null,
        [FromQuery] string? workingDirectory = null,
        [FromQuery] string? execStart = null,
        [FromQuery] string? user = null)
    {
        var (model, rawContent) = ServiceUnitParser.CreateComprehensiveTemplate(
            unitName,
            description,
            workingDirectory,
            execStart,
            user);
        return Ok(new { model, rawContent });
    }

    [HttpPost("api/systemd/template")]
    public ActionResult<object> CreateTemplate([FromBody] SystemdTemplateRequest req)
    {
        var (model, rawContent) = ServiceUnitParser.CreateComprehensiveTemplate(
            req.UnitName,
            req.Description,
            req.WorkingDirectory,
            req.ExecStart,
            req.User,
            req.Group,
            req.ExtractedEnvVars);
        return Ok(new { model, rawContent });
    }

    [HttpPost("api/hosts/{hostId:int}/services/verify")]
    public async Task<ActionResult<SystemdVerifyResultDto>> Verify(int hostId, [FromBody] SystemdVerifyRequest req, CancellationToken ct)
        => Ok(await manager.VerifyAsync(hostId, req.UnitName, req.RawContent, ct));

    [HttpPut("api/hosts/{hostId:int}/services/{unit}")]
    public async Task<ActionResult<SystemdServiceSummaryDto>> Save(
        int hostId,
        string unit,
        [FromBody] SaveSystemdServiceRequest req,
        CancellationToken ct)
        => Ok(await manager.SaveAndApplyAsync(hostId, unit, req, ct));

    [HttpPost("api/hosts/{hostId:int}/services/{unit}/action")]
    public async Task<ActionResult<SystemdActionResultDto>> Action(
        int hostId,
        string unit,
        [FromBody] SystemdActionRequest req,
        CancellationToken ct)
        => Ok(await manager.ExecuteActionAsync(hostId, unit, req, ct));

    [HttpDelete("api/hosts/{hostId:int}/services/{unit}")]
    public async Task<ActionResult<SystemdDeleteResultDto>> Delete(
        int hostId,
        string unit,
        [FromQuery] string? confirmUnitName = null,
        CancellationToken ct = default)
        => Ok(await manager.DeleteServiceAsync(hostId, unit, confirmUnitName, ct));

    [HttpGet("api/hosts/{hostId:int}/services/{unit}/logs")]
    public async Task<ActionResult<JournalLogsResponseDto>> GetLogs(
        int hostId,
        string unit,
        [FromQuery] int lines = 200,
        [FromQuery] bool errorsOnly = false,
        CancellationToken ct = default)
        => Ok(await manager.GetJournalLogsAsync(hostId, unit, lines, errorsOnly, ct));
}
