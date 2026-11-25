namespace DeployOps.Server.Models;

public sealed record CertbotCertificateDto(
    string CertName,
    IReadOnlyList<string> Domains,
    string? ExpiryDate,
    int? DaysRemaining,
    bool IsValid,
    string? KeyType,
    string? CertificatePath,
    string? PrivateKeyPath,
    string? SerialNumber);

public sealed record CertbotOverviewDto(
    bool Installed,
    string? Version,
    bool NginxInstalled,
    string? AutoRenewTimerState,
    string? AutoRenewNextTrigger,
    string? DefaultEmail,
    IReadOnlyList<string> NginxServerNames,
    IReadOnlyList<CertbotCertificateDto> Certificates,
    string? RawDiagnostic = null,
    string? AutoRenewUnitName = null,
    string? AutoRenewSchedule = null,
    int? AutoRenewDelayMinutes = null,
    string? AutoRenewDeployHook = null,
    bool HasApt = false,
    bool HasSnap = false);

public sealed record InstallCertbotRequest(
    string Method = "apt",
    bool IncludeNginxPlugin = true,
    bool EnableAutoRenew = true);

public sealed record ConfigureCertbotAutoRenewRequest(
    bool Enabled,
    string SchedulePreset = "twice-daily",
    string? CustomOnCalendar = null,
    int RandomizedDelayMinutes = 60,
    string? DeployHookCommand = null,
    bool RunDryRunAfterSave = false);

public sealed record IssueCertbotCertificateRequest(
    IReadOnlyList<string> Domains,
    string Mode,
    string? CertName = null,
    string? WebrootPath = null,
    string? Email = null,
    bool Staging = false,
    bool ExpandExisting = false,
    bool ForceRenewal = false);

public sealed record DeleteCertbotCertificateRequest(
    string ConfirmCertName,
    bool RevokeBeforeDelete = false);

public sealed record InstallCertbotCertificateRequest(
    string Installer = "nginx");

public sealed record RenewCertbotRequest(
    bool DryRun = false,
    string? CertName = null);

public sealed record CertbotCommandResultDto(
    bool Success,
    string CommandSummary,
    string Output,
    CertbotOverviewDto? UpdatedOverview = null,
    bool CertificateSaved = false,
    string? Hint = null,
    string? SuggestedInstallCertName = null);
