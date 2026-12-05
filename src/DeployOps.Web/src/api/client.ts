import type {
  AppLogRecentResponseDto,
  AspNetTemplateConfigDto,
  CertbotCommandResultDto,
  CertbotOverviewDto,
  ConfigureCertbotAutoRenewRequest,
  CreateNginxFileRequest,
  CreateProjectFileEntryRequest,
  DeploymentRunDetailDto,
  DeploymentRunSummaryDto,
  ExcludeRuleDto,
  FileSystemBrowseResponseDto,
  HostDto,
  HostLiveMetricsDto,
  HostProbeResultDto,
  InstallCertbotCertificateRequest,
  InstallCertbotRequest,
  IssueCertbotCertificateRequest,
  JournalLogsResponseDto,
  NginxBackupContentDto,
  NginxBackupItemDto,
  NginxCommandResultDto,
  NginxFileContentDto,
  NginxFullDumpResponseDto,
  NginxLogsResponseDto,
  NginxOverviewDto,
  NginxServiceActionRequest,
  PreviewAspNetTemplateRequest,
  ProjectDirectoryListingDto,
  ProjectDto,
  ProjectFileActionResultDto,
  ProjectFileContentDto,
  RenameNginxFileRequest,
  RenameProjectFileEntryRequest,
  RenewCertbotRequest,
  RestoreNginxBackupRequest,
  SaveHostRequest,
  SaveNginxFileRequest,
  SaveNginxFileResultDto,
  SaveProjectFileRequest,
  SaveProjectFileResultDto,
  SaveProjectRequest,
  StartDeployRequest,
  SyncDiffPreviewDto,
  SystemdActionResultDto,
  SystemdDeleteResultDto,
  SystemdPatchRequest,
  SystemdServiceSourceDto,
  SystemdServiceSummaryDto,
  SystemdTemplateRequest,
  SystemdUnitModelDto,
  SystemdVerifyResultDto,
  TmuxMigrateRequest,
  TmuxMigrateResultDto,
  TmuxPaneDto,
  ToggleNginxSiteRequest,
  ValidateLocalPathResponseDto,
} from './types';

export class ApiError extends Error {
  readonly code: string;
  readonly status: number;
  readonly details?: Record<string, unknown>;

  constructor(code: string, message: string, status: number, details?: Record<string, unknown>) {
    super(message);
    this.code = code;
    this.status = status;
    this.details = details;
  }
}

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const res = await fetch(url, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...init?.headers,
    },
  });

  if (!res.ok) {
    let body: { code?: string; message?: string; details?: Record<string, unknown> } = {};
    try {
      body = await res.json();
    } catch {
      body = { message: res.statusText };
    }
    throw new ApiError(
      body.code ?? 'HTTP_ERROR',
      body.message ?? `请求失败 (${res.status})`,
      res.status,
      body.details
    );
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return res.json() as Promise<T>;
}

export const hostsApi = {
  list: () => request<HostDto[]>('/api/hosts'),
  get: (id: number) => request<HostDto>(`/api/hosts/${id}`),
  create: (data: SaveHostRequest) => request<HostDto>('/api/hosts', { method: 'POST', body: JSON.stringify(data) }),
  update: (id: number, data: SaveHostRequest) => request<HostDto>(`/api/hosts/${id}`, { method: 'PUT', body: JSON.stringify(data) }),
  remove: (id: number) => request<void>(`/api/hosts/${id}`, { method: 'DELETE' }),
  testConnection: (id: number) => request<HostProbeResultDto>(`/api/hosts/${id}/test`, { method: 'POST' }),
  liveMetrics: (id: number) => request<HostLiveMetricsDto>(`/api/hosts/${id}/metrics`),
  trustFingerprint: (id: number, fingerprint: string) =>
    request<HostDto>(`/api/hosts/${id}/trust-fingerprint`, { method: 'POST', body: JSON.stringify({ fingerprint }) }),
};

export const fsApi = {
  browse: (path?: string) =>
    request<FileSystemBrowseResponseDto>(`/api/fs/browse${path ? `?path=${encodeURIComponent(path)}` : ''}`),
  validate: (path: string) =>
    request<ValidateLocalPathResponseDto>('/api/fs/validate', { method: 'POST', body: JSON.stringify({ path }) }),
};

export const projectsApi = {
  defaultExcludes: () => request<ExcludeRuleDto[]>('/api/projects/default-excludes'),
  list: () => request<ProjectDto[]>('/api/projects'),
  get: (id: number) => request<ProjectDto>(`/api/projects/${id}`),
  create: (data: SaveProjectRequest) => request<ProjectDto>('/api/projects', { method: 'POST', body: JSON.stringify(data) }),
  update: (id: number, data: SaveProjectRequest) => request<ProjectDto>(`/api/projects/${id}`, { method: 'PUT', body: JSON.stringify(data) }),
  remove: (id: number) => request<void>(`/api/projects/${id}`, { method: 'DELETE' }),
};

export const deploymentsApi = {
  previewDiff: (projectId: number) =>
    request<SyncDiffPreviewDto>(`/api/projects/${projectId}/diff-preview`, { method: 'POST' }),
  startDeploy: (projectId: number, req: StartDeployRequest) =>
    request<{ runId: string }>(`/api/projects/${projectId}/deploy`, { method: 'POST', body: JSON.stringify(req) }),
  cancel: (runId: string) => request<{ runId: string; cancelled: boolean }>(`/api/deployments/${runId}/cancel`, { method: 'POST' }),
  recent: (take = 15) => request<DeploymentRunSummaryDto[]>(`/api/deployments/recent?take=${take}`),
  historyByProject: (projectId: number, take = 30) =>
    request<DeploymentRunSummaryDto[]>(`/api/projects/${projectId}/deployments?take=${take}`),
  detail: (runId: string) => request<DeploymentRunDetailDto>(`/api/deployments/${runId}`),
  fullLog: (runId: string) => request<{ runId: string; content: string }>(`/api/deployments/${runId}/log`),
};

export const systemdApi = {
  list: (hostId: number, scope: 'custom' | 'all' = 'custom') =>
    request<SystemdServiceSummaryDto[]>(`/api/hosts/${hostId}/services?scope=${scope}`),
  getSource: (hostId: number, unit: string) =>
    request<SystemdServiceSourceDto>(`/api/hosts/${hostId}/services/${encodeURIComponent(unit)}/source`),
  parse: (hostId: number, unitName: string, rawContent: string) =>
    request<SystemdUnitModelDto>(`/api/hosts/${hostId}/services/parse`, {
      method: 'POST',
      body: JSON.stringify({ unitName, rawContent }),
    }),
  render: (hostId: number, model: SystemdUnitModelDto) =>
    request<{ rawContent: string }>(`/api/hosts/${hostId}/services/render`, {
      method: 'POST',
      body: JSON.stringify(model),
    }),
  patch: (hostId: number, req: SystemdPatchRequest) =>
    request<{ rawContent: string }>(`/api/hosts/${hostId}/services/patch`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  template: (req: SystemdTemplateRequest) =>
    request<{ model: SystemdUnitModelDto; rawContent: string }>('/api/systemd/template', {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  getAspNetTemplateConfig: () =>
    request<AspNetTemplateConfigDto>('/api/systemd/template/aspnet/config'),
  saveAspNetTemplateConfig: (content: string) =>
    request<AspNetTemplateConfigDto>('/api/systemd/template/aspnet/config', {
      method: 'PUT',
      body: JSON.stringify({ content }),
    }),
  resetAspNetTemplateConfig: () =>
    request<AspNetTemplateConfigDto>('/api/systemd/template/aspnet/config', {
      method: 'DELETE',
    }),
  previewAspNetTemplate: (req: PreviewAspNetTemplateRequest) =>
    request<{ model: SystemdUnitModelDto; rawContent: string }>('/api/systemd/template/aspnet/preview', {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  aspNetTemplate: (
    unitName: string,
    workingDirectory?: string,
    execStart?: string,
    user?: string,
    description?: string
  ) => {
    const params = new URLSearchParams({ unitName });
    if (description) params.set('description', description);
    if (workingDirectory) params.set('workingDirectory', workingDirectory);
    if (execStart) params.set('execStart', execStart);
    if (user) params.set('user', user);
    return request<{ model: SystemdUnitModelDto; rawContent: string }>(`/api/systemd/template/aspnet?${params}`);
  },
  verify: (hostId: number, unitName: string, rawContent: string) =>
    request<SystemdVerifyResultDto>(`/api/hosts/${hostId}/services/verify`, {
      method: 'POST',
      body: JSON.stringify({ unitName, rawContent }),
    }),
  saveAndApply: (hostId: number, unit: string, rawContent: string, enableOnBoot: boolean, restartAfterSave: boolean) =>
    request<SystemdServiceSummaryDto>(`/api/hosts/${hostId}/services/${encodeURIComponent(unit)}`, {
      method: 'PUT',
      body: JSON.stringify({ rawContent, enableOnBoot, restartAfterSave }),
    }),
  action: (hostId: number, unit: string, action: string, confirmServiceName?: string) =>
    request<SystemdActionResultDto>(`/api/hosts/${hostId}/services/${encodeURIComponent(unit)}/action`, {
      method: 'POST',
      body: JSON.stringify({ action, confirmServiceName }),
    }),
  deleteService: (hostId: number, unit: string, confirmUnitName: string) =>
    request<SystemdDeleteResultDto>(
      `/api/hosts/${hostId}/services/${encodeURIComponent(unit)}?confirmUnitName=${encodeURIComponent(confirmUnitName)}`,
      {
        method: 'DELETE',
      }
    ),
  logs: (hostId: number, unit: string, lines = 200, errorsOnly = false) =>
    request<JournalLogsResponseDto>(
      `/api/hosts/${hostId}/services/${encodeURIComponent(unit)}/logs?lines=${lines}&errorsOnly=${errorsOnly}`
    ),
};

export const tmuxApi = {
  scanPanes: (hostId: number) => request<TmuxPaneDto[]>(`/api/hosts/${hostId}/tmux/panes`),
  migrate: (hostId: number, req: TmuxMigrateRequest) =>
    request<TmuxMigrateResultDto>(`/api/hosts/${hostId}/tmux/migrate`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
};

export const appLogsApi = {
  recent: (take = 300) => request<AppLogRecentResponseDto>(`/api/app-logs/recent?take=${take}`),
  readFile: (fileName: string) =>
    request<{ fileName: string; content: string }>(`/api/app-logs/files/${encodeURIComponent(fileName)}`),
  openFolder: () => request<{ logsDirectory: string }>('/api/app-logs/open-folder', { method: 'POST' }),
};

export const certbotApi = {
  overview: (hostId: number) => request<CertbotOverviewDto>(`/api/hosts/${hostId}/certbot`),
  issue: (hostId: number, req: IssueCertbotCertificateRequest) =>
    request<CertbotCommandResultDto>(`/api/hosts/${hostId}/certbot/certificates`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  installCertificate: (
    hostId: number,
    certName: string,
    req: InstallCertbotCertificateRequest = { installer: 'nginx' }
  ) =>
    request<CertbotCommandResultDto>(
      `/api/hosts/${hostId}/certbot/certificates/${encodeURIComponent(certName)}/install`,
      { method: 'POST', body: JSON.stringify(req) }
    ),
  deleteCertificate: (
    hostId: number,
    certName: string,
    confirmCertName: string,
    revokeBeforeDelete = false
  ) =>
    request<CertbotCommandResultDto>(
      `/api/hosts/${hostId}/certbot/certificates/${encodeURIComponent(certName)}?confirmCertName=${encodeURIComponent(confirmCertName)}&revokeBeforeDelete=${revokeBeforeDelete}`,
      {
        method: 'DELETE',
      }
    ),
  renew: (hostId: number, req: RenewCertbotRequest) =>
    request<CertbotCommandResultDto>(`/api/hosts/${hostId}/certbot/renew`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  install: (hostId: number, req: InstallCertbotRequest) =>
    request<CertbotCommandResultDto>(`/api/hosts/${hostId}/certbot/install`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  configureAutoRenew: (hostId: number, req: ConfigureCertbotAutoRenewRequest) =>
    request<CertbotCommandResultDto>(`/api/hosts/${hostId}/certbot/auto-renew`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
};

export const nginxApi = {
  overview: (hostId: number) => request<NginxOverviewDto>(`/api/hosts/${hostId}/nginx`),
  getFile: (hostId: number, path: string) =>
    request<NginxFileContentDto>(`/api/hosts/${hostId}/nginx/file?path=${encodeURIComponent(path)}`),
  saveFile: (hostId: number, req: SaveNginxFileRequest) =>
    request<SaveNginxFileResultDto>(`/api/hosts/${hostId}/nginx/file`, {
      method: 'PUT',
      body: JSON.stringify(req),
    }),
  createFile: (hostId: number, req: CreateNginxFileRequest) =>
    request<SaveNginxFileResultDto>(`/api/hosts/${hostId}/nginx/files`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  renameFile: (hostId: number, req: RenameNginxFileRequest) =>
    request<SaveNginxFileResultDto>(`/api/hosts/${hostId}/nginx/files/rename`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  deleteFile: (
    hostId: number,
    path: string,
    confirmRelativePath: string,
    validateBeforeApply = true,
    reloadAfterDelete = false
  ) =>
    request<SaveNginxFileResultDto>(
      `/api/hosts/${hostId}/nginx/file?path=${encodeURIComponent(path)}&confirmRelativePath=${encodeURIComponent(confirmRelativePath)}&validateBeforeApply=${validateBeforeApply}&reloadAfterDelete=${reloadAfterDelete}`,
      {
        method: 'DELETE',
      }
    ),
  toggleSite: (hostId: number, req: ToggleNginxSiteRequest) =>
    request<SaveNginxFileResultDto>(`/api/hosts/${hostId}/nginx/sites/toggle`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  listBackups: (hostId: number, path: string) =>
    request<NginxBackupItemDto[]>(`/api/hosts/${hostId}/nginx/backups?path=${encodeURIComponent(path)}`),
  getBackupContent: (hostId: number, path: string, backupId: string) =>
    request<NginxBackupContentDto>(
      `/api/hosts/${hostId}/nginx/backups/${encodeURIComponent(backupId)}?path=${encodeURIComponent(path)}`
    ),
  restoreBackup: (hostId: number, req: RestoreNginxBackupRequest) =>
    request<SaveNginxFileResultDto>(`/api/hosts/${hostId}/nginx/backups/restore`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  serviceAction: (hostId: number, req: NginxServiceActionRequest) =>
    request<NginxCommandResultDto>(`/api/hosts/${hostId}/nginx/service/action`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  testConfig: (hostId: number) =>
    request<NginxCommandResultDto>(`/api/hosts/${hostId}/nginx/test`, {
      method: 'POST',
    }),
  fullDump: (hostId: number) => request<NginxFullDumpResponseDto>(`/api/hosts/${hostId}/nginx/dump`),
  logs: (hostId: number, fileName = 'error.log', lines = 200) =>
    request<NginxLogsResponseDto>(
      `/api/hosts/${hostId}/nginx/logs?fileName=${encodeURIComponent(fileName)}&lines=${lines}`
    ),
  install: (hostId: number) =>
    request<NginxCommandResultDto>(`/api/hosts/${hostId}/nginx/install`, {
      method: 'POST',
    }),
};

export const projectFilesApi = {
  list: (projectId: number, path?: string) =>
    request<ProjectDirectoryListingDto>(
      `/api/projects/${projectId}/files${path ? `?path=${encodeURIComponent(path)}` : ''}`
    ),
  readContent: (projectId: number, path: string) =>
    request<ProjectFileContentDto>(`/api/projects/${projectId}/files/content?path=${encodeURIComponent(path)}`),
  saveContent: (projectId: number, req: SaveProjectFileRequest) =>
    request<SaveProjectFileResultDto>(`/api/projects/${projectId}/files/content`, {
      method: 'PUT',
      body: JSON.stringify(req),
    }),
  createEntry: (projectId: number, req: CreateProjectFileEntryRequest) =>
    request<ProjectFileActionResultDto>(`/api/projects/${projectId}/files/entry`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  renameEntry: (projectId: number, req: RenameProjectFileEntryRequest) =>
    request<ProjectFileActionResultDto>(`/api/projects/${projectId}/files/rename`, {
      method: 'POST',
      body: JSON.stringify(req),
    }),
  deleteEntry: (projectId: number, path: string) =>
    request<ProjectFileActionResultDto>(
      `/api/projects/${projectId}/files/entry?path=${encodeURIComponent(path)}`,
      { method: 'DELETE' }
    ),
  uploadFile: async (
    projectId: number,
    parentPath: string,
    file: File,
    overwrite = false
  ): Promise<ProjectFileActionResultDto> => {
    const form = new FormData();
    form.append('parentPath', parentPath);
    form.append('overwrite', String(overwrite));
    form.append('file', file);

    const res = await fetch(`/api/projects/${projectId}/files/upload`, {
      method: 'POST',
      body: form,
    });

    if (!res.ok) {
      let body: { code?: string; message?: string; details?: Record<string, unknown> } = {};
      try {
        body = await res.json();
      } catch {
        body = { message: res.statusText };
      }
      throw new ApiError(
        body.code ?? 'HTTP_ERROR',
        body.message ?? `上传失败 (${res.status})`,
        res.status,
        body.details
      );
    }

    return res.json() as Promise<ProjectFileActionResultDto>;
  },
  getDownloadUrl: (projectId: number, path?: string, archive = false) => {
    const params = new URLSearchParams();
    if (path) params.set('path', path);
    if (archive) params.set('archive', 'true');
    const qs = params.toString();
    return `/api/projects/${projectId}/files/download${qs ? `?${qs}` : ''}`;
  },
};
