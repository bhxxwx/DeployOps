export type AuthType = 'Password' | 'PrivateKeyText' | 'PrivateKeyFile';

export interface HostProbeResultDto {
  sshConnected: boolean;
  sftpConnected: boolean;
  fingerprint?: string | null;
  osPrettyName?: string | null;
  kernelVersion?: string | null;
  cpuCores?: number | null;
  loadAverage?: string | null;
  memoryTotalMb?: number | null;
  memoryUsedMb?: number | null;
  diskRootSummary?: string | null;
  dotnetRuntimes: string[];
  hasPython3: boolean;
  hasTar: boolean;
  hasSystemctl: boolean;
  hasTmux: boolean;
  hasCurl: boolean;
  sudoReady?: boolean | null;
  sudoNote?: string | null;
  probedAt: string;
}

export interface HostLiveMetricsDto {
  hostId: number;
  cpuUsagePercent?: number | null;
  cpuCores?: number | null;
  loadAverage?: string | null;
  memoryTotalBytes?: number | null;
  memoryUsedBytes?: number | null;
  memoryAvailableBytes?: number | null;
  memoryUsagePercent?: number | null;
  swapTotalBytes?: number | null;
  swapUsedBytes?: number | null;
  swapUsagePercent?: number | null;
  collectedAt: string;
}

export interface HostDto {
  id: number;
  name: string;
  address: string;
  port: number;
  username: string;
  authType: AuthType;
  hasPassword: boolean;
  hasPrivateKey: boolean;
  privateKeyPath?: string | null;
  hasPassphrase: boolean;
  useSudo: boolean;
  hasSudoPassword: boolean;
  hostKeyFingerprint?: string | null;
  lastProbe?: HostProbeResultDto | null;
  lastProbedAt?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface SaveHostRequest {
  name: string;
  address: string;
  port: number;
  username: string;
  authType: AuthType;
  password?: string | null;
  clearPassword: boolean;
  privateKeyText?: string | null;
  clearPrivateKey: boolean;
  privateKeyPath?: string | null;
  passphrase?: string | null;
  clearPassphrase: boolean;
  useSudo: boolean;
  sudoPassword?: string | null;
  clearSudoPassword: boolean;
}

export interface ExcludeRuleDto {
  pattern: string;
  enabled: boolean;
  isDefault?: boolean;
}

export interface DeploymentRunSummaryDto {
  id: string;
  projectId: number;
  projectName: string;
  hostId: number;
  hostName: string;
  boundServiceUnit?: string | null;
  triggerType: string;
  status: 'Running' | 'Succeeded' | 'Warning' | 'Failed' | 'Cancelled' | string;
  currentStage: string;
  includedLocalBuild: boolean;
  cleanedExtraFiles: boolean;
  backupArchivePath?: string | null;
  addedCount: number;
  modifiedCount: number;
  deletedCount: number;
  unchangedCount: number;
  skippedProtectedCount: number;
  transferredBytes: number;
  errorMessage?: string | null;
  startedAt: string;
  finishedAt?: string | null;
}

export interface ProjectDto {
  id: number;
  hostId: number;
  hostName: string;
  name: string;
  localPublishDir: string;
  remoteWorkDir: string;
  boundServiceUnit?: string | null;
  excludeRules: ExcludeRuleDto[];
  cleanRemoteExtraFiles: boolean;
  backupBeforeDeploy: boolean;
  backupDir?: string | null;
  buildEnabled: boolean;
  cleanPublishDirBeforeBuild: boolean;
  buildWorkingDir?: string | null;
  buildCommand?: string | null;
  preDeployHook?: string | null;
  postDeployHook?: string | null;
  executablePaths: string[];
  healthCheckUrl?: string | null;
  healthCheckTimeoutSec: number;
  createdAt: string;
  updatedAt: string;
  lastDeployment?: DeploymentRunSummaryDto | null;
}

export interface SaveProjectRequest {
  hostId: number;
  name: string;
  localPublishDir: string;
  remoteWorkDir: string;
  boundServiceUnit?: string | null;
  excludeRules: ExcludeRuleDto[];
  cleanRemoteExtraFiles: boolean;
  backupBeforeDeploy: boolean;
  backupDir?: string | null;
  buildEnabled: boolean;
  cleanPublishDirBeforeBuild: boolean;
  buildWorkingDir?: string | null;
  buildCommand?: string | null;
  preDeployHook?: string | null;
  postDeployHook?: string | null;
  executablePaths?: string[];
  healthCheckUrl?: string | null;
  healthCheckTimeoutSec: number;
}

export interface DiffFileItemDto {
  relativePath: string;
  changeType: string;
  localSize: number;
  remoteSize: number;
  isExecutable: boolean;
}

export interface SyncDiffPreviewDto {
  projectId: number;
  remoteDirExists: boolean;
  cleanRemoteExtraFiles: boolean;
  addedCount: number;
  modifiedCount: number;
  deletedCount: number;
  unchangedCount: number;
  extraRemoteIgnoredCount: number;
  protectedSkippedCount: number;
  totalUploadRawBytes: number;
  added: DiffFileItemDto[];
  modified: DiffFileItemDto[];
  deleted: DiffFileItemDto[];
  extraRemoteIgnored: DiffFileItemDto[];
  protectedSkipped: DiffFileItemDto[];
}

export interface StartDeployRequest {
  runLocalBuild?: boolean | null;
  createBackup?: boolean | null;
  confirmCleanExtraFiles: boolean;
}

export interface DeploymentFileChangeDto {
  id: number;
  relativePath: string;
  changeType: string;
  fileSize: number;
  sha256?: string | null;
}

export interface DeploymentRunDetailDto {
  run: DeploymentRunSummaryDto;
  summaryLog?: string | null;
  fileChanges: DeploymentFileChangeDto[];
}

export interface SystemdServiceSummaryDto {
  unitName: string;
  loadState: string;
  activeState: string;
  subState: string;
  unitFileState: string;
  description?: string | null;
  fragmentPath?: string | null;
  isCustom: boolean;
  isProtected: boolean;
  isProjectBound: boolean;
  mainPid?: number | null;
  memoryBytes?: number | null;
  workingDirectory?: string | null;
  boundProjectNames?: string[] | null;
}

export interface EnvVarPairDto {
  key: string;
  value: string;
}

export interface SystemdUnitModelDto {
  unitName: string;
  description: string;
  after: string;
  wants: string;
  serviceType: string;
  workingDirectory: string;
  execStart: string;
  restart: string;
  restartSec: number;
  user: string;
  group?: string | null;
  environment: EnvVarPairDto[];
  wantedBy: string;
  extraUnitLines: string[];
  extraServiceLines: string[];
  extraInstallLines: string[];
}

export interface SystemdServiceSourceDto {
  unitName: string;
  fragmentPath: string;
  exists: boolean;
  rawContent: string;
  parsedModel: SystemdUnitModelDto;
  isProtected: boolean;
  isCustom: boolean;
  boundProjectNames: string[];
}

export interface SystemdDeleteResultDto {
  unitName: string;
  deleted: boolean;
  output: string;
  unboundProjectNames: string[];
}

export interface SystemdVerifyResultDto {
  isValid: boolean;
  output: string;
}

export interface SystemdActionResultDto {
  unitName: string;
  action: string;
  success: boolean;
  output: string;
  updatedState?: SystemdServiceSummaryDto | null;
}

export interface JournalLogsResponseDto {
  unitName: string;
  linesRequested: number;
  content: string;
}

export interface SystemdTemplateRequest {
  unitName: string;
  description?: string | null;
  workingDirectory?: string | null;
  execStart?: string | null;
  user?: string | null;
  group?: string | null;
  extractedEnvVars?: EnvVarPairDto[] | null;
  envMergeComment?: string | null;
}

export interface SystemdTemplatePlaceholderDto {
  token: string;
  label: string;
  description: string;
  exampleValue: string;
}

export interface AspNetTemplateConfigDto {
  content: string;
  defaultContent: string;
  isCustomized: boolean;
  updatedAt?: string | null;
  placeholders: SystemdTemplatePlaceholderDto[];
}

export interface PreviewAspNetTemplateRequest {
  templateContent: string;
  unitName?: string;
  description?: string | null;
  workingDirectory?: string | null;
  execStart?: string | null;
  user?: string | null;
  group?: string | null;
  extractedEnvVars?: EnvVarPairDto[] | null;
  envMergeComment?: string | null;
}

export interface SystemdPatchRequest {
  baseContent: string;
  unitName?: string | null;
  description?: string | null;
  after?: string | null;
  wants?: string | null;
  serviceType?: string | null;
  workingDirectory?: string | null;
  execStart?: string | null;
  restart?: string | null;
  restartSec?: number | null;
  user?: string | null;
  group?: string | null;
  environment?: EnvVarPairDto[] | null;
  wantedBy?: string | null;
  previousUnitName?: string | null;
  previousUser?: string | null;
  previousWorkingDirectory?: string | null;
}

export interface TmuxPaneDto {
  sessionName: string;
  windowIndex: number;
  windowName: string;
  paneIndex: number;
  panePid: number;
  paneCurrentPath: string;
  paneCommand: string;
  targetPid?: number | null;
  resolvedCommandLine?: string | null;
  resolvedWorkingDir?: string | null;
  processUser?: string | null;
  extractedEnvVars: EnvVarPairDto[];
  suggestedServiceName: string;
  suggestedDescription: string;
}

export interface TmuxMigrateRequest {
  unitName: string;
  rawContent: string;
  killExistingTmuxProcess: boolean;
  targetPid?: number | null;
  sessionName?: string | null;
  windowIndex?: number | null;
  paneIndex?: number | null;
  enableOnBoot: boolean;
  startNow: boolean;
}

export interface TmuxMigrateResultDto {
  unitName: string;
  killedOldProcess: boolean;
  killMessage?: string | null;
  serviceStarted: boolean;
  activeState: string;
  subState: string;
  output: string;
}

export interface FileSystemBrowseResponseDto {
  currentPath?: string | null;
  parentPath?: string | null;
  entries: { name: string; fullPath: string; isDirectory: boolean; hasSubdirectories: boolean }[];
}

export interface ValidateLocalPathResponseDto {
  exists: boolean;
  isDirectory: boolean;
  fileCountHint: number;
  message?: string | null;
}

export interface AppLogEntryDto {
  timestamp: string;
  level: string;
  sourceContext: string;
  message: string;
  exception?: string | null;
}

export interface AppLogFileInfoDto {
  fileName: string;
  sizeBytes: number;
  lastModified: string;
}

export interface AppLogRecentResponseDto {
  logsDirectory: string;
  retentionDays: number;
  entries: AppLogEntryDto[];
  files: AppLogFileInfoDto[];
}

export interface CertbotCertificateDto {
  certName: string;
  domains: string[];
  expiryDate?: string | null;
  daysRemaining?: number | null;
  isValid: boolean;
  keyType?: string | null;
  certificatePath?: string | null;
  privateKeyPath?: string | null;
  serialNumber?: string | null;
}

export interface CertbotOverviewDto {
  installed: boolean;
  version?: string | null;
  nginxInstalled: boolean;
  autoRenewTimerState?: string | null;
  autoRenewNextTrigger?: string | null;
  defaultEmail?: string | null;
  nginxServerNames: string[];
  certificates: CertbotCertificateDto[];
  rawDiagnostic?: string | null;
  autoRenewUnitName?: string | null;
  autoRenewSchedule?: string | null;
  autoRenewDelayMinutes?: number | null;
  autoRenewDeployHook?: string | null;
  hasApt?: boolean;
  hasSnap?: boolean;
}

export interface InstallCertbotRequest {
  method: 'apt' | 'snap';
  includeNginxPlugin: boolean;
  enableAutoRenew: boolean;
}

export interface ConfigureCertbotAutoRenewRequest {
  enabled: boolean;
  schedulePreset: 'twice-daily' | 'daily' | 'weekly' | 'custom';
  customOnCalendar?: string | null;
  randomizedDelayMinutes: number;
  deployHookCommand?: string | null;
  runDryRunAfterSave: boolean;
}

export interface IssueCertbotCertificateRequest {
  domains: string[];
  mode: 'nginx' | 'nginx-certonly' | 'webroot' | 'standalone';
  certName?: string | null;
  webrootPath?: string | null;
  email?: string | null;
  staging: boolean;
  expandExisting: boolean;
  forceRenewal: boolean;
}

export interface InstallCertbotCertificateRequest {
  installer: 'nginx';
}

export interface RenewCertbotRequest {
  dryRun: boolean;
  certName?: string | null;
}

export interface CertbotCommandResultDto {
  success: boolean;
  commandSummary: string;
  output: string;
  updatedOverview?: CertbotOverviewDto | null;
  certificateSaved?: boolean;
  hint?: string | null;
  suggestedInstallCertName?: string | null;
}

export type NginxConfigCategory = 'main' | 'site' | 'snippet' | 'params' | 'other';

export interface NginxConfigFileItemDto {
  relativePath: string;
  fullPath: string;
  name: string;
  directory: string;
  category: NginxConfigCategory;
  isSymlink: boolean;
  symlinkTarget?: string | null;
  isSiteAvailable: boolean;
  isSiteEnabled?: boolean | null;
  isProtected: boolean;
  sizeBytes: number;
  modifiedAtUnix: number;
  serverNames: string[];
}

export interface NginxOverviewDto {
  installed: boolean;
  version?: string | null;
  binaryPath?: string | null;
  configRoot: string;
  activeState: string;
  subState: string;
  unitFileState: string;
  mainPid?: number | null;
  workerCount: number;
  hasApt: boolean;
  hasSystemd: boolean;
  configValid?: boolean | null;
  configTestOutput?: string | null;
  files: NginxConfigFileItemDto[];
  logFiles: string[];
}

export interface NginxFileContentDto {
  relativePath: string;
  fullPath: string;
  content: string;
  sizeBytes: number;
  modifiedAtUnix: number;
  isProtected: boolean;
  isSiteAvailable: boolean;
  isSiteEnabled?: boolean | null;
  backupCount: number;
}

export interface SaveNginxFileRequest {
  relativePath: string;
  content: string;
  validateBeforeApply: boolean;
  reloadAfterSave: boolean;
}

export interface SaveNginxFileResultDto {
  success: boolean;
  relativePath: string;
  backupId?: string | null;
  rolledBack: boolean;
  validated: boolean;
  reloaded: boolean;
  output: string;
  message: string;
  errorLine?: number | null;
}

export type NginxTemplateKey =
  | 'blank'
  | 'reverse-proxy'
  | 'aspnet-proxy'
  | 'static-spa'
  | 'https-proxy'
  | 'snippet-proxy-headers'
  | 'snippet-security-headers';

export interface CreateNginxFileRequest {
  relativePath: string;
  templateKey: NginxTemplateKey;
  domain?: string | null;
  upstreamPort?: number | null;
  rootPath?: string | null;
  enableSite: boolean;
  validateBeforeApply: boolean;
  reloadAfterSave: boolean;
}

export interface RenameNginxFileRequest {
  oldRelativePath: string;
  newRelativePath: string;
  validateBeforeApply: boolean;
  reloadAfterSave: boolean;
}

export interface ToggleNginxSiteRequest {
  relativePath: string;
  enabled: boolean;
  validateBeforeApply: boolean;
  reloadAfterToggle: boolean;
}

export interface NginxServiceActionRequest {
  action: 'start' | 'stop' | 'restart' | 'reload' | 'enable' | 'disable';
  confirm?: boolean;
}

export interface NginxCommandResultDto {
  success: boolean;
  commandSummary: string;
  output: string;
  updatedOverview?: NginxOverviewDto | null;
}

export interface NginxBackupItemDto {
  backupId: string;
  relativePath: string;
  createdAtUtc: string;
  sizeBytes: number;
}

export interface NginxBackupContentDto {
  backupId: string;
  relativePath: string;
  content: string;
}

export interface RestoreNginxBackupRequest {
  relativePath: string;
  backupId: string;
  validateBeforeApply: boolean;
  reloadAfterRestore: boolean;
}

export interface NginxLogsResponseDto {
  fileName: string;
  fullPath: string;
  linesRequested: number;
  content: string;
}

export interface NginxFullDumpResponseDto {
  success: boolean;
  content: string;
}

export interface ProjectFileEntryDto {
  name: string;
  relativePath: string;
  isDirectory: boolean;
  isSymlink: boolean;
  sizeBytes: number;
  modifiedAtUnix: number;
  permissions?: string | null;
  isProtected: boolean;
}

export interface ProjectDirectoryListingDto {
  projectId: number;
  projectName: string;
  remoteRootDir: string;
  currentRelativePath: string;
  rootExists: boolean;
  entries: ProjectFileEntryDto[];
}

export interface ProjectFileContentDto {
  relativePath: string;
  fileName: string;
  fullPath: string;
  sizeBytes: number;
  modifiedAtUnix: number;
  permissions?: string | null;
  isProtected: boolean;
  isBinary: boolean;
  isTooLarge: boolean;
  isEditable: boolean;
  nonEditableReason?: string | null;
  content?: string | null;
}

export interface SaveProjectFileRequest {
  relativePath: string;
  content: string;
  restartBoundService?: boolean;
}

export interface SaveProjectFileResultDto {
  success: boolean;
  relativePath: string;
  sizeBytes: number;
  modifiedAtUnix: number;
  serviceRestarted: boolean;
  message: string;
}

export interface CreateProjectFileEntryRequest {
  parentRelativePath?: string | null;
  name: string;
  isDirectory: boolean;
  initialContent?: string | null;
}

export interface RenameProjectFileEntryRequest {
  relativePath: string;
  newName: string;
}

export interface ProjectFileActionResultDto {
  success: boolean;
  relativePath: string;
  message: string;
}
