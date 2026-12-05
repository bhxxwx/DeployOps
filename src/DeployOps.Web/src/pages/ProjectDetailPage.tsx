import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useParams } from 'react-router-dom';
import {
  ArrowLeft,
  ChevronDown,
  ChevronRight,
  FileText,
  FolderOpen,
  GitCompare,
  Pencil,
  RotateCcw,
  Rocket,
  ShieldCheck,
  Terminal,
  X,
} from 'lucide-react';
import { deploymentsApi, projectsApi } from '../api/client';
import type { DeploymentRunDetailDto, DeploymentRunSummaryDto, SyncDiffPreviewDto } from '../api/types';
import { DiffPreviewModal } from '../components/DiffPreviewModal';
import { ProjectFormModal } from '../components/ProjectFormModal';
import { useAppStore } from '../stores/appStore';
import { formatBytes, formatDateTime, formatDuration, getStatusLabel, getStatusStyles } from '../utils/format';

export function ProjectDetailPage() {
  const { id } = useParams();
  const projectId = Number(id);
  const queryClient = useQueryClient();
  const { startTrackingRun, loadHistoricalLog, openJournal } = useAppStore();

  const projectQuery = useQuery({
    queryKey: ['project', projectId],
    queryFn: () => projectsApi.get(projectId),
    enabled: Number.isFinite(projectId) && projectId > 0,
  });

  const historyQuery = useQuery({
    queryKey: ['project-deployments', projectId],
    queryFn: () => deploymentsApi.historyByProject(projectId, 40),
    enabled: Number.isFinite(projectId) && projectId > 0,
  });

  const project = projectQuery.data;
  const history = historyQuery.data ?? [];

  const [editOpen, setEditOpen] = useState(false);
  const [diffOpen, setDiffOpen] = useState(false);
  const [diffLoading, setDiffLoading] = useState(false);
  const [diffData, setDiffData] = useState<SyncDiffPreviewDto | null>(null);
  const [diffDeployMode, setDiffDeployMode] = useState(false);

  const [deployOptionsOpen, setDeployOptionsOpen] = useState(false);
  const [optRunBuild, setOptRunBuild] = useState(false);
  const [optCreateBackup, setOptCreateBackup] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const [expandedRunId, setExpandedRunId] = useState<string | null>(null);
  const [expandedDetail, setExpandedDetail] = useState<DeploymentRunDetailDto | null>(null);

  if (projectQuery.isLoading) {
    return <div className="py-12 text-center text-sm text-slate-400">正在加载项目详情...</div>;
  }

  if (!project) {
    return (
      <div className="py-12 text-center space-y-3">
        <div className="text-sm text-rose-500">找不到该项目配置</div>
        <Link to="/projects" className="text-xs text-indigo-500 underline">返回项目列表</Link>
      </div>
    );
  }

  const openDiff = async (forDeploy: boolean) => {
    setErrorMsg(null);
    setDiffDeployMode(forDeploy);
    setDiffData(null);
    setDiffOpen(true);
    setDiffLoading(true);
    try {
      const preview = await deploymentsApi.previewDiff(project.id);
      setDiffData(preview);
    } catch (err) {
      setDiffOpen(false);
      setErrorMsg(err instanceof Error ? err.message : '计算差异预览失败');
    } finally {
      setDiffLoading(false);
    }
  };

  const canRunLocalBuild = project.buildEnabled && Boolean(project.buildCommand?.trim());

  const openDeployModal = () => {
    setOptRunBuild(canRunLocalBuild);
    setOptCreateBackup(project.backupBeforeDeploy);
    setDeployOptionsOpen(true);
  };

  const executeDeploy = async (confirmCleanExtra: boolean, overrideBuild?: boolean, overrideBackup?: boolean) => {
    setErrorMsg(null);
    try {
      const { runId } = await deploymentsApi.startDeploy(project.id, {
        runLocalBuild: canRunLocalBuild && (overrideBuild ?? optRunBuild),
        createBackup: overrideBackup ?? optCreateBackup,
        confirmCleanExtraFiles: confirmCleanExtra,
      });
      setDeployOptionsOpen(false);
      setDiffOpen(false);
      startTrackingRun({
        runId,
        projectId: project.id,
        projectName: project.name,
        hostId: project.hostId,
        boundServiceUnit: project.boundServiceUnit,
      });
      void queryClient.invalidateQueries({ queryKey: ['project-deployments', projectId] });
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : '启动部署失败');
    }
  };

  const toggleExpandRun = async (run: DeploymentRunSummaryDto) => {
    if (expandedRunId === run.id) {
      setExpandedRunId(null);
      setExpandedDetail(null);
      return;
    }
    setExpandedRunId(run.id);
    const detail = await deploymentsApi.detail(run.id);
    setExpandedDetail(detail);
  };

  const replayRunLog = async (run: DeploymentRunSummaryDto) => {
    const res = await deploymentsApi.fullLog(run.id);
    loadHistoricalLog({
      runId: run.id,
      projectId: project.id,
      projectName: project.name,
      hostId: project.hostId,
      boundServiceUnit: project.boundServiceUnit,
      status: run.status,
      content: res.content,
    });
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div className="space-y-1">
          <Link to="/projects" className="inline-flex items-center gap-1 text-xs text-slate-500 hover:text-indigo-500">
            <ArrowLeft className="w-3.5 h-3.5" /> 返回项目列表
          </Link>
          <div className="flex items-center gap-3">
            <h1 className="text-2xl font-bold tracking-tight">{project.name}</h1>
            <span className="px-2.5 py-0.5 text-xs rounded-full bg-slate-100 dark:bg-slate-800 text-slate-600 dark:text-slate-300">
              {project.hostName}
            </span>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {project.boundServiceUnit && (
            <button
              type="button"
              onClick={() => openJournal(project.hostId, project.boundServiceUnit!)}
              className="inline-flex items-center gap-1.5 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              <FileText className="w-3.5 h-3.5" />
              journalctl ({project.boundServiceUnit})
            </button>
          )}
          <Link
            to={`/projects/${project.id}/files`}
            className="inline-flex items-center gap-1.5 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <FolderOpen className="w-3.5 h-3.5 text-amber-500" />
            文件管理
          </Link>
          <button
            type="button"
            onClick={() => setEditOpen(true)}
            className="inline-flex items-center gap-1.5 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <Pencil className="w-3.5 h-3.5" />
            编辑配置
          </button>
          <button
            type="button"
            onClick={() => void openDiff(false)}
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20"
          >
            <GitCompare className="w-4 h-4" />
            Diff 差异预览
          </button>
          <button
            type="button"
            onClick={openDeployModal}
            className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
          >
            <Rocket className="w-4 h-4" />
            触发部署
          </button>
        </div>
      </div>

      {errorMsg && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex justify-between">
          <span>{errorMsg}</span>
          <button onClick={() => setErrorMsg(null)} className="text-xs underline">关闭</button>
        </div>
      )}

      {/* Config Summary Card */}
      <div className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 grid grid-cols-1 md:grid-cols-2 gap-4 text-xs">
        <div className="space-y-2">
          <div>
            <span className="text-slate-400 block">本地发布产物目录</span>
            <span className="font-mono text-slate-800 dark:text-slate-200 break-all">{project.localPublishDir}</span>
          </div>
          <div>
            <span className="text-slate-400 block">远端工作目录</span>
            <span className="font-mono text-slate-800 dark:text-slate-200 break-all">{project.remoteWorkDir}</span>
          </div>
          {project.buildEnabled && (
            <div>
              <span className="text-slate-400 block">前置构建命令</span>
              <span className="font-mono text-sky-500 break-all">{project.buildCommand}</span>
            </div>
          )}
        </div>

        <div className="space-y-2">
          <div>
            <span className="text-slate-400 block">关联 systemd 与健康探活</span>
            <span className="font-mono">
              {project.boundServiceUnit || '未绑定服务'}
              {project.healthCheckUrl ? ` · HTTP ${project.healthCheckUrl}` : ''}
            </span>
          </div>
          <div>
            <span className="text-slate-400 block mb-1">保护排除规则 (严格跳过覆盖与清理)</span>
            <div className="flex flex-wrap gap-1.5">
              {project.excludeRules
                .filter((r) => r.enabled)
                .map((r) => (
                  <span
                    key={r.pattern}
                    className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 font-mono"
                  >
                    <ShieldCheck className="w-3 h-3" />
                    {r.pattern}
                  </span>
                ))}
            </div>
          </div>
        </div>
      </div>

      {/* Deployment History */}
      <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 overflow-hidden">
        <div className="px-5 py-4 border-b border-slate-200 dark:border-slate-800 flex items-center justify-between">
          <h2 className="font-semibold text-base">发布历史记录</h2>
          <span className="text-xs text-slate-400">点击记录行展开本次变更文件清单</span>
        </div>

        {history.length === 0 ? (
          <div className="p-12 text-center text-sm text-slate-400">暂无部署历史，点击右上角“触发部署”开始首次发布。</div>
        ) : (
          <div className="divide-y divide-slate-100 dark:divide-slate-800/70">
            {history.map((run) => {
              const isExpanded = expandedRunId === run.id;
              return (
                <div key={run.id}>
                  <div
                    onClick={() => void toggleExpandRun(run)}
                    className="px-5 py-3.5 hover:bg-slate-50/70 dark:hover:bg-slate-800/30 cursor-pointer flex flex-wrap items-center justify-between gap-4"
                  >
                    <div className="flex items-center gap-3 min-w-0">
                      {isExpanded ? <ChevronDown className="w-4 h-4 text-slate-400" /> : <ChevronRight className="w-4 h-4 text-slate-400" />}
                      <span className={`px-2 py-0.5 text-xs rounded-full border ${getStatusStyles(run.status)}`}>
                        {getStatusLabel(run.status)}
                      </span>
                      <div>
                        <div className="font-mono text-xs font-medium">{run.id}</div>
                        <div className="text-xs text-slate-400">
                          {formatDateTime(run.startedAt)} · 耗时 {formatDuration(run.startedAt, run.finishedAt)}
                          {run.includedLocalBuild ? ' · 含本地构建' : ''}
                          {run.backupArchivePath ? ' · 已备份' : ''}
                        </div>
                      </div>
                    </div>

                    <div className="flex items-center gap-4 text-xs">
                      <div className="font-mono">
                        <span className="text-emerald-500">+{run.addedCount}</span>
                        {' / '}
                        <span className="text-amber-500">~{run.modifiedCount}</span>
                        {' / '}
                        <span className="text-rose-500">-{run.deletedCount}</span>
                        <span className="text-slate-400 ml-2">{formatBytes(run.transferredBytes)}</span>
                      </div>

                      <div className="flex items-center gap-2" onClick={(e) => e.stopPropagation()}>
                        {(run.status === 'Failed' || run.status === 'Warning' || run.status === 'Cancelled') && (
                          <button
                            type="button"
                            onClick={() => {
                              if (project.cleanRemoteExtraFiles) {
                                void openDiff(true);
                              } else {
                                void executeDeploy(false, run.includedLocalBuild, false);
                              }
                            }}
                            className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-amber-500/40 text-amber-500 hover:bg-amber-500/10"
                          >
                            <RotateCcw className="w-3 h-3" />
                            断点重试
                          </button>
                        )}
                        <button
                          type="button"
                          onClick={() => void replayRunLog(run)}
                          className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                        >
                          <Terminal className="w-3 h-3" />
                          日志
                        </button>
                      </div>
                    </div>
                  </div>

                  {isExpanded && expandedDetail && expandedDetail.run.id === run.id && (
                    <div className="px-6 py-4 bg-slate-50 dark:bg-slate-950/50 border-t border-slate-200/70 dark:border-slate-800/70 space-y-3">
                      {expandedDetail.run.errorMessage && (
                        <div className="p-2.5 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-400 flex items-center justify-between">
                          <span>{expandedDetail.run.errorMessage}</span>
                          {project.boundServiceUnit && (
                            <button
                              type="button"
                              onClick={() => openJournal(project.hostId, project.boundServiceUnit!)}
                              className="underline font-medium shrink-0 ml-3"
                            >
                              查看 journalctl 日志
                            </button>
                          )}
                        </div>
                      )}

                      {expandedDetail.run.backupArchivePath && (
                        <div className="text-xs text-slate-500 font-mono">
                          远端备份归档：{expandedDetail.run.backupArchivePath}
                        </div>
                      )}

                      {expandedDetail.fileChanges.length === 0 ? (
                        <div className="text-xs text-slate-400">本次部署无文件增删改动。</div>
                      ) : (
                        <div className="max-h-60 overflow-y-auto rounded-lg border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900">
                          <table className="w-full text-xs font-mono">
                            <tbody className="divide-y divide-slate-100 dark:divide-slate-800">
                              {expandedDetail.fileChanges.map((fc) => (
                                <tr key={fc.id}>
                                  <td className="py-1.5 px-3 w-24">
                                    <span
                                      className={
                                        fc.changeType === 'Added'
                                          ? 'text-emerald-500'
                                          : fc.changeType === 'Modified'
                                          ? 'text-amber-500'
                                          : 'text-rose-500'
                                      }
                                    >
                                      {fc.changeType}
                                    </span>
                                  </td>
                                  <td className="py-1.5 px-3 break-all">{fc.relativePath}</td>
                                  <td className="py-1.5 px-3 text-right text-slate-400">{formatBytes(fc.fileSize)}</td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>
                      )}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* Deploy Options Modal */}
      {deployOptionsOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-md rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <h3 className="font-semibold text-base">触发部署 — {project.name}</h3>
              <button onClick={() => setDeployOptionsOpen(false)} className="p-1 text-slate-400 hover:text-slate-200">
                <X className="w-4 h-4" />
              </button>
            </div>
            <div className="p-5 space-y-3 text-sm">
              <label className={`flex items-start gap-2.5 ${canRunLocalBuild ? 'cursor-pointer' : 'cursor-not-allowed text-slate-400'}`}>
                <input
                  type="checkbox"
                  checked={canRunLocalBuild && optRunBuild}
                  disabled={!canRunLocalBuild}
                  onChange={(e) => setOptRunBuild(e.target.checked)}
                  className="mt-1 rounded border-slate-300 text-indigo-600"
                />
                <div>
                  <div className="font-medium">先执行本地构建再部署 (dotnet publish)</div>
                  <div className="text-xs text-slate-400 font-mono">
                    {project.buildEnabled
                      ? project.buildCommand || '请先在项目设置中填写构建命令'
                      : '请先在项目设置中勾选“默认开启前置本地构建”'}
                  </div>
                </div>
              </label>

              <label className="flex items-start gap-2.5 cursor-pointer">
                <input
                  type="checkbox"
                  checked={optCreateBackup}
                  onChange={(e) => setOptCreateBackup(e.target.checked)}
                  className="mt-1 rounded border-slate-300 text-indigo-600"
                />
                <div>
                  <div className="font-medium">同步前先归档备份远端现有版本 (.tar.gz)</div>
                  <div className="text-xs text-slate-400">自动排除保护规则内的 SQLite 与日志文件</div>
                </div>
              </label>

              {project.cleanRemoteExtraFiles && (
                <div className="p-3 rounded-lg bg-amber-500/10 border border-amber-500/30 text-xs text-amber-500">
                  该项目已开启“清理远端多余文件”，点击下一步将先执行实时 Diff 预览以便二次确认待删清单。
                </div>
              )}
            </div>
            <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setDeployOptionsOpen(false)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700"
              >
                取消
              </button>
              <button
                type="button"
                onClick={() => {
                  if (project.cleanRemoteExtraFiles) {
                    setDeployOptionsOpen(false);
                    void openDiff(true);
                  } else {
                    void executeDeploy(false);
                  }
                }}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
              >
                <Rocket className="w-4 h-4" />
                {project.cleanRemoteExtraFiles ? '下一步：Diff 预览确认' : '开始部署'}
              </button>
            </div>
          </div>
        </div>
      )}

      <ProjectFormModal
        open={editOpen}
        editingProject={project}
        onClose={() => setEditOpen(false)}
        onSaved={() => void queryClient.invalidateQueries({ queryKey: ['project', projectId] })}
      />

      <DiffPreviewModal
        open={diffOpen}
        preview={diffData}
        loading={diffLoading}
        deployMode={diffDeployMode}
        onClose={() => setDiffOpen(false)}
        onConfirmDeploy={(confirmClean) => void executeDeploy(confirmClean)}
      />
    </div>
  );
}
