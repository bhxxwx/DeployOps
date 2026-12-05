import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { FolderOpen, Plus, ShieldCheck, Trash2, X, CheckCircle2, AlertTriangle } from 'lucide-react';
import { fsApi, hostsApi, projectsApi, systemdApi } from '../api/client';
import type { ExcludeRuleDto, ProjectDto, SaveProjectRequest } from '../api/types';
import { defaultPublishCommand, updatePublishOutput } from '../utils/publishCommand';
import { ComboSelect, CustomSelect } from './CustomSelect';
import { LocalFolderPickerModal } from './LocalFolderPickerModal';

export interface ProjectInitialPreset {
  hostId?: number;
  name?: string;
  remoteWorkDir?: string;
  boundServiceUnit?: string;
}

interface ProjectFormModalProps {
  open: boolean;
  editingProject?: ProjectDto | null;
  initialPreset?: ProjectInitialPreset | null;
  onSaved: (project: ProjectDto) => void;
  onClose: () => void;
}

export function ProjectFormModal({ open, editingProject, initialPreset, onSaved, onClose }: ProjectFormModalProps) {
  const queryClient = useQueryClient();
  const hostsQuery = useQuery({ queryKey: ['hosts'], queryFn: hostsApi.list, enabled: open });
  const defaultExcludesQuery = useQuery({
    queryKey: ['default-excludes'],
    queryFn: projectsApi.defaultExcludes,
    enabled: open,
  });

  const hosts = hostsQuery.data ?? [];

  const [hostId, setHostId] = useState<number>(0);
  const [name, setName] = useState('');
  const [localPublishDir, setLocalPublishDir] = useState('');
  const [remoteWorkDir, setRemoteWorkDir] = useState('/var/www/');
  const [boundServiceUnit, setBoundServiceUnit] = useState('');
  const [excludeRules, setExcludeRules] = useState<ExcludeRuleDto[]>([]);
  const [newRulePattern, setNewRulePattern] = useState('');
  const [cleanRemoteExtraFiles, setCleanRemoteExtraFiles] = useState(false);
  const [backupBeforeDeploy, setBackupBeforeDeploy] = useState(false);
  const [backupDir, setBackupDir] = useState('');
  const [buildEnabled, setBuildEnabled] = useState(false);
  const [cleanPublishDirBeforeBuild, setCleanPublishDirBeforeBuild] = useState(false);
  const [buildWorkingDir, setBuildWorkingDir] = useState('');
  const [buildCommand, setBuildCommand] = useState(defaultPublishCommand);
  const [preDeployHook, setPreDeployHook] = useState('');
  const [postDeployHook, setPostDeployHook] = useState('');
  const [executablePathsText, setExecutablePathsText] = useState('');
  const [healthCheckUrl, setHealthCheckUrl] = useState('');
  const [healthCheckTimeoutSec, setHealthCheckTimeoutSec] = useState(30);

  const [pickerTarget, setPickerTarget] = useState<'publish' | 'build' | null>(null);
  const [pathCheckMsg, setPathCheckMsg] = useState<string | null>(null);
  const [formError, setFormError] = useState<string | null>(null);

  const hostServicesQuery = useQuery({
    queryKey: ['host-services-hint', hostId],
    queryFn: () => systemdApi.list(hostId, 'custom'),
    enabled: open && hostId > 0,
    retry: false,
  });

  useEffect(() => {
    if (!open) return;
    setFormError(null);
    setPathCheckMsg(null);

    if (editingProject) {
      setHostId(editingProject.hostId);
      setName(editingProject.name);
      setLocalPublishDir(editingProject.localPublishDir);
      setRemoteWorkDir(editingProject.remoteWorkDir);
      setBoundServiceUnit(editingProject.boundServiceUnit ?? '');
      setExcludeRules(editingProject.excludeRules);
      setCleanRemoteExtraFiles(editingProject.cleanRemoteExtraFiles);
      setBackupBeforeDeploy(editingProject.backupBeforeDeploy);
      setBackupDir(editingProject.backupDir ?? '');
      setBuildEnabled(editingProject.buildEnabled);
      setCleanPublishDirBeforeBuild(editingProject.cleanPublishDirBeforeBuild);
      setBuildWorkingDir(editingProject.buildWorkingDir ?? '');
      setBuildCommand(updatePublishOutput(
        editingProject.buildCommand || defaultPublishCommand,
        editingProject.localPublishDir,
        editingProject.buildEnabled ? editingProject.localPublishDir : '',
      ));
      setPreDeployHook(editingProject.preDeployHook ?? '');
      setPostDeployHook(editingProject.postDeployHook ?? '');
      setExecutablePathsText(editingProject.executablePaths.join(', '));
      setHealthCheckUrl(editingProject.healthCheckUrl ?? '');
      setHealthCheckTimeoutSec(editingProject.healthCheckTimeoutSec || 30);
    } else {
      setHostId(initialPreset?.hostId ?? hosts[0]?.id ?? 0);
      setName(initialPreset?.name ?? '');
      setLocalPublishDir('');
      setRemoteWorkDir(initialPreset?.remoteWorkDir || '/var/www/');
      setBoundServiceUnit(initialPreset?.boundServiceUnit ?? '');
      setExcludeRules(defaultExcludesQuery.data ?? []);
      setCleanRemoteExtraFiles(false);
      setBackupBeforeDeploy(false);
      setBackupDir('');
      setBuildEnabled(false);
      setCleanPublishDirBeforeBuild(false);
      setBuildWorkingDir('');
      setBuildCommand(defaultPublishCommand);
      setPreDeployHook('');
      setPostDeployHook('');
      setExecutablePathsText('');
      setHealthCheckUrl('');
      setHealthCheckTimeoutSec(30);
    }
  }, [open, editingProject, initialPreset, hosts, defaultExcludesQuery.data]);

  const saveMutation = useMutation({
    mutationFn: async () => {
      const execPaths = executablePathsText
        .split(/[,;\n]/)
        .map((s) => s.trim())
        .filter(Boolean);

      const req: SaveProjectRequest = {
        hostId,
        name,
        localPublishDir,
        remoteWorkDir,
        boundServiceUnit: boundServiceUnit.trim() || null,
        excludeRules,
        cleanRemoteExtraFiles,
        backupBeforeDeploy,
        backupDir: backupDir.trim() || null,
        buildEnabled,
        cleanPublishDirBeforeBuild: buildEnabled && cleanPublishDirBeforeBuild,
        buildWorkingDir: buildWorkingDir.trim() || null,
        buildCommand: (buildEnabled ? updatePublishOutput(buildCommand, localPublishDir, localPublishDir) : buildCommand).trim() || null,
        preDeployHook: preDeployHook.trim() || null,
        postDeployHook: postDeployHook.trim() || null,
        executablePaths: execPaths,
        healthCheckUrl: healthCheckUrl.trim() || null,
        healthCheckTimeoutSec,
      };

      return editingProject ? projectsApi.update(editingProject.id, req) : projectsApi.create(req);
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ['projects'] });
      void queryClient.invalidateQueries({ queryKey: ['project', saved.id] });
      void queryClient.invalidateQueries({ queryKey: ['systemd-services'] });
      onSaved(saved);
      onClose();
    },
    onError: (err) => {
      setFormError(err instanceof Error ? err.message : '保存项目配置失败');
    },
  });

  if (!open) return null;

  const changePublishDir = (directory: string) => {
    if (buildEnabled) setBuildCommand(updatePublishOutput(buildCommand, localPublishDir, directory));
    setLocalPublishDir(directory);
  };

  const addCustomRule = () => {
    const p = newRulePattern.trim();
    if (!p) return;
    if (excludeRules.some((r) => r.pattern.toLowerCase() === p.toLowerCase())) return;
    setExcludeRules([...excludeRules, { pattern: p, enabled: true, isDefault: false }]);
    setNewRulePattern('');
  };

  const validateLocalDir = async (dir: string) => {
    if (!dir.trim()) return;
    const res = await fsApi.validate(dir);
    setPathCheckMsg(res.message ?? (res.exists ? '目录有效' : '目录不存在'));
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-3xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
        <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
          <h3 className="font-semibold text-base">{editingProject ? `编辑项目 — ${editingProject.name}` : '新建应用发布配置'}</h3>
          <button onClick={onClose} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
            <X className="w-4 h-4" />
          </button>
        </div>

        <form
          onSubmit={(e) => {
            e.preventDefault();
            saveMutation.mutate();
          }}
          className="flex-1 overflow-y-auto p-5 space-y-5"
        >
          {formError && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500">{formError}</div>
          )}

          {/* Basic */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">项目名称 *</label>
              <input
                required
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="例如：OrderApi 生产服务"
                className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
              />
            </div>
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">目标服务器 *</label>
              <CustomSelect<number>
                value={hostId}
                onChange={(val) => setHostId(val)}
                placeholder="请选择服务器"
                emptyText="暂无可用服务器，请先添加"
                className="w-full"
                options={hosts.map((h) => ({
                  value: h.id,
                  label: h.name,
                  description: `${h.username}@${h.address}:${h.port}`,
                  dotClass: h.lastProbe?.sshConnected ? 'bg-emerald-500' : 'bg-slate-400',
                }))}
              />
            </div>
          </div>

          {/* Directories */}
          <div className="space-y-3">
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">本地发布产物目录 (Windows dotnet publish 输出根路径) *</label>
              <div className="flex gap-2">
                <input
                  required
                  value={localPublishDir}
                  onChange={(e) => changePublishDir(e.target.value)}
                  placeholder="D:\Projects\MyApp\bin\Release\net10.0\linux-x64\publish"
                  className="flex-1 px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
                <button
                  type="button"
                  onClick={() => setPickerTarget('publish')}
                  className="inline-flex items-center gap-1 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                >
                  <FolderOpen className="w-4 h-4" />
                  浏览
                </button>
                <button
                  type="button"
                  onClick={() => void validateLocalDir(localPublishDir)}
                  className="px-3 py-2 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                >
                  校验
                </button>
              </div>
              {pathCheckMsg && (
                <div className="mt-1 text-xs text-indigo-500 flex items-center gap-1">
                  <CheckCircle2 className="w-3.5 h-3.5" /> {pathCheckMsg}
                </div>
              )}
            </div>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">远端工作目录 (Ubuntu 绝对路径) *</label>
                <input
                  required
                  value={remoteWorkDir}
                  onChange={(e) => setRemoteWorkDir(e.target.value)}
                  placeholder="/var/www/myapp"
                  className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">绑定 systemd 服务 (可选，支持自发现与自动填充工作目录)</label>
                <ComboSelect
                  value={boundServiceUnit}
                  onChange={(unit) => {
                    setBoundServiceUnit(unit);
                    const matched = (hostServicesQuery.data ?? []).find(
                      (s) => s.unitName.toLowerCase() === unit.trim().toLowerCase()
                    );
                    if (matched) {
                      if (matched.workingDirectory && (!remoteWorkDir.trim() || remoteWorkDir.trim() === '/var/www/')) {
                        setRemoteWorkDir(matched.workingDirectory);
                      }
                      if (!editingProject && !name.trim()) {
                        setName(matched.unitName.replace(/\.service$/i, ''));
                      }
                    }
                  }}
                  placeholder="例如：myapp.service"
                  options={(hostServicesQuery.data ?? []).map((svc) => ({
                    value: svc.unitName,
                    label: svc.unitName,
                    description: `${svc.activeState} (${svc.subState})${svc.workingDirectory ? ` · ${svc.workingDirectory}` : ''}${
                      svc.isProjectBound && svc.boundProjectNames?.length
                        ? ` · 已绑定: ${svc.boundProjectNames.join(', ')}`
                        : ''
                    }`,
                    dotClass:
                      svc.activeState === 'active'
                        ? 'bg-emerald-500'
                        : svc.activeState === 'failed'
                        ? 'bg-rose-500'
                        : 'bg-slate-400',
                  }))}
                />
              </div>
            </div>
          </div>

          {/* Exclude Rules */}
          <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 bg-slate-50/60 dark:bg-slate-950/40 space-y-3">
            <div className="flex items-center gap-2 text-xs font-semibold text-indigo-500">
              <ShieldCheck className="w-4 h-4" />
              <span>核心资产保护与排除规则 (同步与清理双重防线)</span>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
              {excludeRules.map((rule, idx) => (
                <div
                  key={rule.pattern}
                  className="flex items-center justify-between px-3 py-1.5 rounded-lg border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 text-xs"
                >
                  <label className="flex items-center gap-2 cursor-pointer min-w-0">
                    <input
                      type="checkbox"
                      checked={rule.enabled}
                      onChange={(e) => {
                        const next = [...excludeRules];
                        next[idx] = { ...next[idx], enabled: e.target.checked };
                        setExcludeRules(next);
                      }}
                      className="rounded border-slate-300 text-indigo-600"
                    />
                    <span className="font-mono truncate">{rule.pattern}</span>
                    {rule.isDefault && <span className="text-[10px] text-slate-400">预设</span>}
                  </label>
                  {!rule.isDefault && (
                    <button
                      type="button"
                      onClick={() => setExcludeRules(excludeRules.filter((_, i) => i !== idx))}
                      className="text-slate-400 hover:text-rose-500"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  )}
                </div>
              ))}
            </div>

            <div className="flex gap-2">
              <input
                value={newRulePattern}
                onChange={(e) => setNewRulePattern(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    e.preventDefault();
                    addCustomRule();
                  }
                }}
                placeholder="新增自定义 Glob 排除规则，如 uploads/** 或 *.key"
                className="flex-1 px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
              />
              <button
                type="button"
                onClick={addCustomRule}
                className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <Plus className="w-3.5 h-3.5" /> 添加规则
              </button>
            </div>
          </div>

          {/* Sync Safety & Backup */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div className="p-3.5 rounded-xl border border-slate-200 dark:border-slate-800 space-y-2">
              <label className="flex items-start gap-2 text-xs font-medium cursor-pointer">
                <input
                  type="checkbox"
                  checked={cleanRemoteExtraFiles}
                  onChange={(e) => setCleanRemoteExtraFiles(e.target.checked)}
                  className="mt-0.5 rounded border-slate-300 text-rose-600"
                />
                <div>
                  <span>清理远端多余文件</span>
                  <p className="text-[11px] text-slate-400 font-normal mt-0.5">
                    默认关闭（仅新增覆盖）。开启后部署前强制要求预览 Diff 并二次确认删除。
                  </p>
                </div>
              </label>
              {cleanRemoteExtraFiles && (
                <div className="flex items-center gap-1.5 text-[11px] text-amber-500">
                  <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                  <span>请确认运行期动态目录（如 uploads/**）已列入排除规则</span>
                </div>
              )}
            </div>

            <div className="p-3.5 rounded-xl border border-slate-200 dark:border-slate-800 space-y-2">
              <label className="flex items-start gap-2 text-xs font-medium cursor-pointer">
                <input
                  type="checkbox"
                  checked={backupBeforeDeploy}
                  onChange={(e) => setBackupBeforeDeploy(e.target.checked)}
                  className="mt-0.5 rounded border-slate-300 text-indigo-600"
                />
                <div>
                  <span>部署前按需归档备份现有版本 (.tar.gz)</span>
                  <p className="text-[11px] text-slate-400 font-normal mt-0.5">
                    归档时默认跳过保护规则内的数据库与日志文件
                  </p>
                </div>
              </label>
              {backupBeforeDeploy && (
                <input
                  value={backupDir}
                  onChange={(e) => setBackupDir(e.target.value)}
                  placeholder="备份目录（留空默认远端父级 .deployops-backups）"
                  className="w-full px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              )}
            </div>
          </div>

          {/* Optional Local Build */}
          <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 space-y-3">
            <label className="flex items-center gap-2 text-xs font-semibold cursor-pointer">
              <input
                type="checkbox"
                checked={buildEnabled}
                onChange={(e) => {
                  setBuildEnabled(e.target.checked);
                  setBuildCommand(updatePublishOutput(buildCommand, localPublishDir, e.target.checked ? localPublishDir : ''));
                }}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>默认开启前置本地构建 (dotnet publish)</span>
            </label>

            {buildEnabled && (
              <div className="space-y-3 pt-1">
                <div>
                  <label className="block text-xs text-slate-500 mb-1">构建工作目录 (.csproj 或 .sln 所在目录) *</label>
                  <div className="flex gap-2">
                    <input
                      required
                      value={buildWorkingDir}
                      onChange={(e) => setBuildWorkingDir(e.target.value)}
                      placeholder="D:\Projects\MyApp"
                      className="flex-1 px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                    <button
                      type="button"
                      onClick={() => setPickerTarget('build')}
                      className="px-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    >
                      浏览
                    </button>
                  </div>
                </div>
                <div>
                  <label className="block text-xs text-slate-500 mb-1">构建命令 *</label>
                  <input
                    required
                    value={buildCommand}
                    onChange={(e) => setBuildCommand(e.target.value)}
                    className="w-full px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <label className="flex items-start gap-2 text-xs cursor-pointer">
                  <input
                    type="checkbox"
                    checked={cleanPublishDirBeforeBuild}
                    onChange={(e) => setCleanPublishDirBeforeBuild(e.target.checked)}
                    className="mt-0.5 rounded border-slate-300 text-indigo-600"
                  />
                  <span>每次构建前清空本地发布产物目录
                    <span className="block mt-1 text-slate-500 break-all">
                      永久删除{localPublishDir.trim() ? `「${localPublishDir.trim()}」` : '该目录'}中的文件和子目录，保留目录本身。
                    </span>
                  </span>
                </label>
              </div>
            )}
          </div>

          {/* Hooks & Health Check */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">远端 Pre-Deploy Hook (可选)</label>
              <input
                value={preDeployHook}
                onChange={(e) => setPreDeployHook(e.target.value)}
                placeholder="例如：echo preparing"
                className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
              />
            </div>
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">远端 Post-Deploy Hook (可选)</label>
              <input
                value={postDeployHook}
                onChange={(e) => setPostDeployHook(e.target.value)}
                placeholder="例如：nginx -s reload"
                className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
              />
            </div>
            <div>
              <label className="block text-xs font-medium text-slate-500 mb-1">HTTP 健康探活端点 (可选)</label>
              <input
                value={healthCheckUrl}
                onChange={(e) => setHealthCheckUrl(e.target.value)}
                placeholder="http://127.0.0.1:5000/health"
                className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
              />
            </div>
            <div className="grid grid-cols-2 gap-2">
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">探活超时 (秒)</label>
                <input
                  type="number"
                  min={5}
                  max={300}
                  value={healthCheckTimeoutSec}
                  onChange={(e) => setHealthCheckTimeoutSec(Number(e.target.value) || 30)}
                  className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">额外 chmod +x 相对路径</label>
                <input
                  value={executablePathsText}
                  onChange={(e) => setExecutablePathsText(e.target.value)}
                  placeholder="run.sh, bin/tool"
                  className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>
            </div>
          </div>

          <div className="flex justify-end gap-2 pt-2 border-t border-slate-200 dark:border-slate-800">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              取消
            </button>
            <button
              type="submit"
              disabled={saveMutation.isPending || hostId <= 0}
              className="px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
            >
              {saveMutation.isPending ? '保存中...' : '保存项目配置'}
            </button>
          </div>
        </form>
      </div>

      <LocalFolderPickerModal
        open={pickerTarget !== null}
        initialPath={pickerTarget === 'publish' ? localPublishDir : buildWorkingDir}
        onClose={() => setPickerTarget(null)}
        onSelect={(selected) => {
          if (pickerTarget === 'publish') {
            changePublishDir(selected);
            void validateLocalDir(selected);
          } else {
            setBuildWorkingDir(selected);
          }
        }}
      />
    </div>
  );
}
