namespace DeployOps.Server.Models;

public sealed record SystemdServiceSummaryDto(
    string UnitName,
    string LoadState,
    string ActiveState,
    string SubState,
    string UnitFileState,
    string? Description,
    string? FragmentPath,
    bool IsCustom,
    bool IsProtected,
    bool IsProjectBound,
    int? MainPid,
    long? MemoryBytes,
    string? WorkingDirectory = null,
    IReadOnlyList<string>? BoundProjectNames = null);

public sealed record EnvVarPairDto(string Key, string Value);

public sealed record SystemdUnitModelDto(
    string UnitName,
    string Description,
    string After,
    string Wants,
    string ServiceType,
    string WorkingDirectory,
    string ExecStart,
    string Restart,
    int RestartSec,
    string User,
    string? Group,
    IReadOnlyList<EnvVarPairDto> Environment,
    string WantedBy,
    IReadOnlyList<string> ExtraUnitLines,
    IReadOnlyList<string> ExtraServiceLines,
    IReadOnlyList<string> ExtraInstallLines);

public sealed record SystemdServiceSourceDto(
    string UnitName,
    string FragmentPath,
    bool Exists,
    string RawContent,
    SystemdUnitModelDto ParsedModel,
    bool IsProtected = false,
    bool IsCustom = false,
    IReadOnlyList<string>? BoundProjectNames = null);

public sealed record SystemdDeleteResultDto(
    string UnitName,
    bool Deleted,
    string Output,
    IReadOnlyList<string> UnboundProjectNames);

public sealed record SystemdVerifyRequest(string UnitName, string RawContent);

public sealed record SystemdVerifyResultDto(
    bool IsValid,
    string Output);

public sealed record SaveSystemdServiceRequest(
    string RawContent,
    bool EnableOnBoot,
    bool RestartAfterSave);

public sealed record SystemdActionRequest(
    string Action, // start, stop, restart, reload, enable, disable
    string? ConfirmServiceName = null);

public sealed record SystemdActionResultDto(
    string UnitName,
    string Action,
    bool Success,
    string Output,
    SystemdServiceSummaryDto? UpdatedState);

public sealed record JournalLogsResponseDto(
    string UnitName,
    int LinesRequested,
    string Content);

public sealed record SystemdTemplateRequest(
    string UnitName = "myapp.service",
    string? Description = null,
    string? WorkingDirectory = null,
    string? ExecStart = null,
    string? User = null,
    string? Group = null,
    IReadOnlyList<EnvVarPairDto>? ExtractedEnvVars = null,
    string? EnvMergeComment = null);

public sealed record SystemdTemplatePlaceholderDto(
    string Token,
    string Label,
    string Description,
    string ExampleValue);

public sealed record AspNetTemplateConfigDto(
    string Content,
    string DefaultContent,
    bool IsCustomized,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<SystemdTemplatePlaceholderDto> Placeholders);

public sealed record SaveAspNetTemplateRequest(string Content);

public sealed record PreviewAspNetTemplateRequest(
    string TemplateContent,
    string UnitName = "myapp.service",
    string? Description = null,
    string? WorkingDirectory = null,
    string? ExecStart = null,
    string? User = null,
    string? Group = null,
    IReadOnlyList<EnvVarPairDto>? ExtractedEnvVars = null,
    string? EnvMergeComment = null);

public sealed record SystemdPatchRequest(
    string BaseContent,
    string? UnitName = null,
    string? Description = null,
    string? After = null,
    string? Wants = null,
    string? ServiceType = null,
    string? WorkingDirectory = null,
    string? ExecStart = null,
    string? Restart = null,
    int? RestartSec = null,
    string? User = null,
    string? Group = null,
    IReadOnlyList<EnvVarPairDto>? Environment = null,
    string? WantedBy = null,
    string? PreviousUnitName = null,
    string? PreviousUser = null,
    string? PreviousWorkingDirectory = null);
