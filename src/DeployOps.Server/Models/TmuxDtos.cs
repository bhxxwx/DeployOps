namespace DeployOps.Server.Models;

public sealed record TmuxPaneDto(
    string SessionName,
    int WindowIndex,
    string WindowName,
    int PaneIndex,
    int PanePid,
    string PaneCurrentPath,
    string PaneCommand,
    int? TargetPid,
    string? ResolvedCommandLine,
    string? ResolvedWorkingDir,
    string? ProcessUser,
    IReadOnlyList<EnvVarPairDto> ExtractedEnvVars,
    string SuggestedServiceName,
    string SuggestedDescription);

public sealed record TmuxMigrateRequest(
    string UnitName,
    string RawContent,
    bool KillExistingTmuxProcess,
    int? TargetPid,
    string? SessionName,
    int? WindowIndex,
    int? PaneIndex,
    bool EnableOnBoot = true,
    bool StartNow = true);

public sealed record TmuxMigrateResultDto(
    string UnitName,
    bool KilledOldProcess,
    string? KillMessage,
    bool ServiceStarted,
    string ActiveState,
    string SubState,
    string Output);
